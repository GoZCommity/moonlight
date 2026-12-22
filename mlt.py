"""Moonlight files (.mlt): a format only Moonlight can read.

On disk a .mlt is:  MOONLIGHT\x01 | flags | salt(16) | nonce(16) | tag(32) | ciphertext
The ciphertext is a compressed archive, encrypted with a SHAKE-256 keystream and sealed with a keyed BLAKE2b tag,
so anything other than Moonlight (7-Zip, Notepad, another OS) sees random bytes.
  * no password: the key is built into Moonlight, so any Moonlight can open it (a Moonlight-only lock, not a secret)
  * password:    the key comes from the password (scrypt) - only Moonlight + the password opens it

What can be inside (moonlight.json "type"):
  document    text/notes  -> opens in Moonlight's editor, saved back encrypted
  files       anything    -> browse, open a file, extract all            (default when there is no manifest)
  app         a program   -> run straight from the .mlt, or install with a Start menu shortcut
  theme / wallpapers / sounds / keybinds   -> install (and apply) in one click

    {"format": 1, "type": "theme", "id": "you.midnight", "name": "Midnight", "version": "1.0", "author": "you",
     "description": "...", "theme": {"wallpaper": "wall.png", "accent_gray": 26, "bar_style": "floating", "gap": 6,
     "border_gray": 208, "cursor": "Classic", "sounds": "sounds/"},
     "app": {"entry": "bin/app.exe", "args": "", "shortcut": true, "float": false},
     "wallpapers": ["walls/a.png"], "sounds": "sounds/", "keybinds": [{"keys": "win + b", "cmd": "Start-Process firefox"}]}

CLI:  python mlt.py pack <paths...> [-o out.mlt] [--password] | unpack <f> [dest] | cat <f> | info <f> | install <f>
                   | remove <id> | list | new-doc <f> | export <name> | open <f>
"""
import hashlib, io, json, os, re, secrets, shutil, subprocess, sys, tempfile, time, zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
HOME = Path.home()
ROOT = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight"
PKGS = ROOT / "packages"
RUNS = ROOT / "run"
PENDING = ROOT / "pending.txt"
WALLS = HOME / "Pictures" / "Wallpapers"
STARTMENU = Path(os.environ.get("APPDATA", HOME)) / "Microsoft" / "Windows" / "Start Menu" / "Programs" / "Moonlight"
MAGIC = b"MOONLIGHT\x01"
F_PASSWORD = 1
_BUILTIN = bytes.fromhex("6d6f6f6e6c696768742d6d6c742d76312d3f9a1e44c2b87d0e5f6a31c9d47b28e1")
MAX_BYTES = 1024 ** 3
TYPES = ("document", "files", "app", "theme", "wallpapers", "sounds", "keybinds")
INSTALLABLE = ("app", "theme", "wallpapers", "sounds", "keybinds")
THEME_KEYS = {"dark": bool, "transparency": bool, "accent_gray": int, "bar_style": str, "bar_height": int, "gap": int, "pad": int,
              "border": bool, "border_width": int, "border_gray": int, "anim": bool, "layout": str, "cursor": str,
              "launcher": str, "term_focus": bool}
LABELS = {"wallpaper": "Wallpaper", "dark": "Dark mode", "transparency": "Transparency", "accent_gray": "Accent shade",
          "bar_style": "Bar style", "bar_height": "Bar height", "gap": "Window gaps", "pad": "Screen edge gap",
          "border": "Focus border", "border_width": "Border width", "border_gray": "Border brightness", "anim": "Window animations",
          "layout": "Tiling layout", "cursor": "Cursor", "launcher": "Launcher style", "sounds": "Sound scheme",
          "lockscreen": "Lock screen picture", "term_focus": "Terminal kitty mode"}
TEXT_EXT = (".txt", ".md", ".markdown", ".log", ".json", ".csv", ".ini", ".cfg", ".yaml", ".yml", ".ps1", ".py", ".sh", ".js", ".html", ".css")
NOWIN = 0x08000000


class MltError(ValueError):
    pass


class NeedPassword(MltError):
    pass


# ================================================================ the container
def _keys(salt, password):
    base = hashlib.scrypt(password.encode("utf-8"), salt=salt, n=2 ** 14, r=8, p=1, dklen=64) if password \
        else hashlib.blake2b(_BUILTIN + salt).digest()
    return hashlib.blake2b(base, person=b"mlt-enc").digest(), hashlib.blake2b(base, person=b"mlt-mac").digest()


def _xor(data, key, nonce):
    out, step = bytearray(), 1 << 20
    for i in range(0, len(data), step):
        chunk = data[i:i + step]
        ks = hashlib.shake_256(key + nonce + (i // step).to_bytes(8, "little")).digest(len(chunk))
        out += (int.from_bytes(chunk, "little") ^ int.from_bytes(ks, "little")).to_bytes(len(chunk), "little")
    return bytes(out)


def is_mlt(path):
    try:
        with open(path, "rb") as f:
            head = f.read(len(MAGIC))
        return head == MAGIC or os.path.getsize(path) == 0
    except OSError:
        return False


def needs_password(path):
    with open(path, "rb") as f:
        h = f.read(len(MAGIC) + 1)
    return len(h) > len(MAGIC) and bool(h[len(MAGIC)] & F_PASSWORD)


def seal(plain, password=None):
    salt, nonce = secrets.token_bytes(16), secrets.token_bytes(16)
    ek, mk = _keys(salt, password)
    head = MAGIC + bytes([F_PASSWORD if password else 0]) + salt + nonce
    ct = _xor(plain, ek, nonce)
    tag = hashlib.blake2b(head + ct, key=mk, digest_size=32).digest()
    return head + tag + ct


def unseal(blob, password=None):
    if not blob:
        return b""
    if not blob.startswith(MAGIC):
        raise MltError("not a Moonlight file")
    flags = blob[len(MAGIC)]
    if flags & F_PASSWORD and not password:
        raise NeedPassword("this .mlt is locked with a password")
    p = len(MAGIC) + 1
    salt, nonce, tag, ct = blob[p:p + 16], blob[p + 16:p + 32], blob[p + 32:p + 64], blob[p + 64:]
    ek, mk = _keys(salt, password if flags & F_PASSWORD else None)
    if not secrets.compare_digest(tag, hashlib.blake2b(blob[:p + 32] + ct, key=mk, digest_size=32).digest()):
        raise NeedPassword("wrong password") if flags & F_PASSWORD else MltError("this .mlt is damaged")
    return _xor(ct, ek, nonce)


def _zip_bytes(files):
    """files: dict of archive name -> bytes"""
    bio = io.BytesIO()
    with zipfile.ZipFile(bio, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for name, data in files.items():
            z.writestr(name, data)
    return bio.getvalue()


def write_container(out, files, password=None):
    blob = seal(_zip_bytes(files), password)
    out = Path(out); tmp = out.with_name(out.name + ".tmp")
    tmp.write_bytes(blob); os.replace(tmp, out)
    return out


def open_zip(path, password=None):
    p = Path(path)
    if p.stat().st_size > MAX_BYTES:
        raise MltError("too large (over 1 GB)")
    plain = unseal(p.read_bytes(), password)
    if not plain:
        return None  # brand-new empty .mlt (Explorer > New > Moonlight file)
    return zipfile.ZipFile(io.BytesIO(plain))


# ================================================================ manifests
def _manifest(z):
    names = set(z.namelist())
    if "moonlight.json" in names:
        try:
            m = json.loads(z.read("moonlight.json").decode("utf-8-sig"))
        except Exception as e:
            raise MltError(f"moonlight.json is not valid JSON: {e}")
        return validate(m, names)
    # no manifest: a single text file is a document, anything else is a bag of files
    real = [n for n in names if not n.endswith("/")]
    if len(real) == 1 and real[0].lower().endswith(TEXT_EXT):
        return {"format": 1, "type": "document", "name": Path(real[0]).stem, "doc": real[0], "keybinds": []}
    return {"format": 1, "type": "files", "name": "", "keybinds": []}


def validate(m, names=None):
    if m.get("format") != 1:
        raise MltError("unsupported .mlt format (expected format: 1)")
    if m.get("type") not in TYPES:
        raise MltError(f"type must be one of {', '.join(TYPES)}")
    for k in ("name", "version", "author", "description"):
        m[k] = str(m.get(k, ""))[:300]
    if m["type"] in INSTALLABLE:
        if not re.fullmatch(r"[a-z0-9][a-z0-9._-]{2,63}", str(m.get("id", ""))):
            raise MltError("installable .mlt files need an id of 3-64 chars: a-z 0-9 . _ -")
        if not m["name"]:
            raise MltError("name is required")

    def need(rel, what):
        rel = str(rel).replace("\\", "/").lstrip("/")
        if names is not None and rel not in names and not any(n.startswith(rel.rstrip("/") + "/") for n in names):
            raise MltError(f"{what} '{rel}' is missing")
        return rel
    if m["type"] == "document":
        m["doc"] = need(m.get("doc") or "document.md", "document")
    t = m.get("theme") or {}
    if m["type"] == "theme" and not t:
        raise MltError("a theme needs a \"theme\" section")
    for k, v in list(t.items()):
        if k == "wallpaper":
            t[k] = need(v, "wallpaper")
        elif k == "sounds":
            if v not in ("Moonlight", "Windows", "Silent"):
                t[k] = need(v, "sounds folder")
        elif k == "lockscreen":
            t[k] = bool(v)
        elif k in THEME_KEYS:
            try:
                t[k] = THEME_KEYS[k](v)
            except (TypeError, ValueError):
                raise MltError(f"theme.{k} has the wrong type")
        else:
            t.pop(k)
    m["theme"] = t
    if m["type"] == "app":
        a = m.get("app") or {}
        if not a.get("entry"):
            raise MltError("an app needs app.entry (the program to run)")
        a["entry"] = need(a["entry"], "app entry"); m["app"] = a
    if m.get("wallpapers"):
        m["wallpapers"] = [need(w, "wallpaper") for w in m["wallpapers"]]
    if m.get("sounds"):
        m["sounds"] = need(m["sounds"], "sounds folder")
    kb = []
    for b in m.get("keybinds") or []:
        keys, cmd = str(b.get("keys", "")).strip().lower(), str(b.get("cmd", "")).strip()
        if keys and cmd and "\n" not in cmd:
            kb.append({"keys": re.sub(r"\s*\+\s*", " + ", keys), "cmd": cmd})
    m["keybinds"] = kb
    return m


def inspect(path, password=None):
    """Everything the Moonlight opener shows."""
    p = Path(path)
    if not p.is_file():
        raise MltError(f"no such file: {path}")
    if not is_mlt(p):
        raise MltError("not a Moonlight file")
    base = {"path": str(p), "file_name": p.name, "locked": needs_password(p) if p.stat().st_size else False}
    z = open_zip(p, password)
    if z is None:  # empty new file
        return {**base, "type": "document", "name": p.stem, "text": "", "size": 0, "files": 0, "list": [], "changes": [], "warnings": [], "new": True}
    with z:
        m = _manifest(z)
        infos = [i for i in z.infolist() if not i.filename.endswith("/") and i.filename != "moonlight.json"]
        icon = next((n for n in ("icon.png", "preview.png") if n in z.namelist()), None)
        text = z.read(m["doc"]).decode("utf-8", "replace") if m["type"] == "document" else None
    total = sum(i.file_size for i in infos)
    changes, warnings = [], []
    for k, v in (m.get("theme") or {}).items():
        changes.append({"what": LABELS.get(k, k), "to": Path(v).name if k == "wallpaper" else ("its own sounds" if k == "sounds" and v not in ("Moonlight", "Windows", "Silent") else str(v))})
    if m.get("wallpapers"):
        changes.append({"what": "Adds wallpapers", "to": f"{len(m['wallpapers'])} to Pictures\\Wallpapers"})
    if m.get("sounds"):
        changes.append({"what": "Sound scheme", "to": "its own sounds"})
    if m["type"] == "app":
        changes.append({"what": "Program", "to": m["app"]["entry"]})
        if m["app"].get("shortcut", True):
            changes.append({"what": "Start menu (on install)", "to": f"Moonlight › {m['name']}"})
        warnings.append(f"Runs a program ({m['app']['entry']}). Only run apps from people you trust.")
    if m["keybinds"]:
        taken = _keybind_conflicts(m["keybinds"])
        for b in m["keybinds"]:
            changes.append({"what": f"Keybind {b['keys']}", "to": b["cmd"][:80] + (" (already used, skipped)" if b["keys"] in taken else "")})
        warnings.append("Adds keybinds that run commands. Check them above.")
    exe = [i.filename for i in infos if i.filename.lower().endswith((".exe", ".bat", ".cmd", ".ps1", ".vbs", ".msi", ".scr"))]
    if exe and m["type"] in ("theme", "wallpapers", "sounds", "keybinds"):
        warnings.append(f"Contains {len(exe)} program file(s) a {m['type']} doesn't need. They are never run.")
    installed = _installed_manifest(m["id"]) if m.get("id") else None
    return {**base, **m, "name": m.get("name") or p.stem, "text": text, "size": total, "files": len(infos), "icon": icon,
            "list": [{"name": i.filename, "size": i.file_size} for i in infos[:800]], "changes": changes, "warnings": warnings,
            "installed_version": installed.get("version") if installed else None}


def _keybind_conflicts(binds):
    whkd = HOME / ".config" / "whkdrc"
    have = set()
    if whkd.exists():
        for line in whkd.read_text(encoding="utf-8").splitlines():
            s = line.strip()
            if ":" in s and not s.startswith(("#", ".")):
                have.add(re.sub(r"\s*\+\s*", " + ", s.split(":", 1)[0].strip().lower()))
    return {b["keys"] for b in binds if b["keys"] in have}


# ================================================================ documents & files
def save_document(path, text, password=None, new_password=None):
    """Write a document .mlt. new_password: None = keep current lock, "" = remove the lock, str = lock with it."""
    p = Path(path)
    name, doc = p.stem, "document.md"
    if p.exists() and p.stat().st_size:
        z = open_zip(p, password)
        if z:
            with z:
                m = _manifest(z)
                if m["type"] != "document":
                    raise MltError("this .mlt is not a document")
                name, doc = m.get("name") or name, m["doc"]
    pw = password if new_password is None else (new_password or None)
    manifest = {"format": 1, "type": "document", "name": name, "doc": doc, "saved": time.strftime("%Y-%m-%d %H:%M")}
    write_container(p, {"moonlight.json": json.dumps(manifest, indent=2).encode(), doc: text.encode("utf-8")}, pw)
    return {"msg": "Saved", "locked": bool(pw)}


def _safe_extract(z, dest, members=None):
    dest = Path(dest).resolve()
    for info in z.infolist():
        if members and info.filename not in members:
            continue
        target = (dest / info.filename).resolve()
        if dest != target and dest not in target.parents:
            raise MltError(f"refusing unsafe path inside: {info.filename}")
    z.extractall(dest, members=members)


def extract(path, dest=None, password=None):
    p = Path(path)
    dest = Path(dest) if dest else HOME / "Downloads" / p.stem
    z = open_zip(p, password)
    if z is None:
        raise MltError("this .mlt is empty")
    with z:
        names = [n for n in z.namelist() if n != "moonlight.json"]
        dest.mkdir(parents=True, exist_ok=True)
        _safe_extract(z, dest, names)
    return dest


def open_member(path, name, password=None):
    """Decrypt one file to a private temp folder and open it with its normal app."""
    z = open_zip(path, password)
    with z:
        if name not in z.namelist():
            raise MltError("no such file inside")
        d = Path(tempfile.mkdtemp(prefix="moonlight-"))
        _safe_extract(z, d, [name])
    os.startfile(d / name)
    return d / name


def run_app(path, password=None):
    """Run an app straight from its .mlt (unpacked once into a cache, like an AppImage)."""
    p = Path(path)
    digest = hashlib.blake2b(p.read_bytes()[:1 << 20] + str(p.stat().st_size).encode(), digest_size=8).hexdigest()
    z = open_zip(p, password)
    with z:
        m = _manifest(z)
        if m["type"] != "app":
            raise MltError("this .mlt is not an app")
        dest = RUNS / digest
        if not dest.exists():
            _safe_extract(z, dest)
    exe = (dest / m["app"]["entry"]).resolve()
    subprocess.Popen([str(exe)] + ([m["app"]["args"]] if m["app"].get("args") else []), cwd=str(exe.parent))
    return {"msg": f"Started {m['name'] or exe.name}"}


# ================================================================ installing
def _installed_manifest(pid):
    f = PKGS / pid / "moonlight.json"
    try:
        return json.loads(f.read_text(encoding="utf-8")) if f.exists() else None
    except Exception:
        return None


def installed():
    out = []
    if PKGS.exists():
        for d in sorted(PKGS.iterdir()):
            m = _installed_manifest(d.name)
            if m:
                out.append({k: m.get(k) for k in ("id", "name", "version", "author", "description", "type")}
                           | {"has_icon": (d / "icon.png").exists() or (d / "preview.png").exists()})
    return out


def install(path, apply_fn=None, apply_now=True, password=None):
    info = inspect(path, password)
    if info["type"] not in INSTALLABLE:
        raise MltError(f"a {info['type']} is opened, not installed")
    pid = info["id"]; dest = PKGS / pid
    if dest.exists():
        remove(pid, quiet=True)
    dest.mkdir(parents=True, exist_ok=True)
    with open_zip(path, password) as z:
        _safe_extract(z, dest)
    m = validate(json.loads((dest / "moonlight.json").read_text(encoding="utf-8-sig")), None)
    record = {"copied": [], "shortcut": None, "keybind_section": None}
    for w in m.get("wallpapers") or []:
        src = dest / w
        if src.is_file():
            WALLS.mkdir(parents=True, exist_ok=True)
            tgt = WALLS / f"{pid}-{src.name}"; shutil.copy2(src, tgt); record["copied"].append(str(tgt))
    if m["type"] == "app":
        a = m["app"]; exe = (dest / a["entry"]).resolve()
        if a.get("shortcut", True):
            STARTMENU.mkdir(parents=True, exist_ok=True)
            lnk = STARTMENU / f"{re.sub(r'[^\w .-]', '', m['name']) or pid}.lnk"
            icon = dest / "icon.ico"
            ps = (f"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnk}');$s.TargetPath='{exe}';"
                  f"$s.Arguments='{str(a.get('args', '')).replace(chr(39), '')}';$s.WorkingDirectory='{exe.parent}';"
                  + (f"$s.IconLocation='{icon}';" if icon.exists() else "") + "$s.Save()")
            subprocess.run(["powershell", "-NoProfile", "-Command", ps], creationflags=NOWIN, timeout=30)
            record["shortcut"] = str(lnk)
        if a.get("float"):
            import settings_more
            settings_more.rules_add("exe", exe.name, "float")
    if m["keybinds"]:
        import settings_more
        cur = settings_more.page_keys()["binds"]
        taken = {b["keys"] for b in cur}
        section = f"{m['name']} (package)"
        add = [b for b in m["keybinds"] if b["keys"] not in taken]
        if add:
            settings_more.save_keys([{"keys": b["keys"], "cmd": b["cmd"], "section": b["section"]} for b in cur]
                                    + [{"keys": b["keys"], "cmd": b["cmd"], "section": section} for b in add])
            record["keybind_section"] = section
    (dest / ".installed.json").write_text(json.dumps(record, indent=2), encoding="utf-8")
    applied = False
    if m["type"] in ("theme", "sounds") and apply_now and apply_fn:
        apply(pid, apply_fn); applied = True
    return {"id": pid, "name": m["name"], "type": m["type"], "applied": applied}


def apply(pid, apply_fn):
    dest = PKGS / pid
    m = _installed_manifest(pid)
    if not m:
        raise MltError(f"{pid} is not installed")
    m = validate(m, None)
    t = dict(m.get("theme") or {})
    if m.get("sounds"):
        t.setdefault("sounds", m["sounds"])
    done = []
    for k in ("dark", "transparency", "accent_gray", "gap", "pad", "border", "border_width", "border_gray", "anim", "layout",
              "bar_style", "bar_height", "cursor", "launcher", "term_focus"):
        if k in t:
            try:
                apply_fn(k, t[k]); done.append(k)
            except Exception as e:
                done.append(f"{k} (skipped: {e})")
    if t.get("wallpaper"):
        apply_fn("wallpaper", str(dest / t["wallpaper"])); done.append("wallpaper")
        if t.get("lockscreen"):
            try:
                apply_fn("lockscreen", 1); done.append("lockscreen")
            except Exception:
                pass
    if t.get("sounds"):
        import sounds
        s = t["sounds"]
        sounds.apply_scheme(s) if s in ("Moonlight", "Windows", "Silent") else sounds.apply_scheme("Moonlight", folder=dest / s)
        done.append("sounds")
    ROOT.mkdir(parents=True, exist_ok=True)
    (ROOT / "active-theme.txt").write_text(pid, encoding="utf-8")
    return {"msg": f"Applied {m['name']}", "done": done}


def remove(pid, quiet=False):
    dest = PKGS / pid
    if not dest.exists():
        if quiet:
            return {}
        raise MltError(f"{pid} is not installed")
    try:
        rec = json.loads((dest / ".installed.json").read_text(encoding="utf-8"))
    except Exception:
        rec = {}
    for f in rec.get("copied") or []:
        Path(f).unlink(missing_ok=True); (Path(f).parent / ".thumbs" / Path(f).name).unlink(missing_ok=True)
    if rec.get("shortcut"):
        Path(rec["shortcut"]).unlink(missing_ok=True)
    if rec.get("keybind_section"):
        import settings_more
        settings_more.save_keys([b for b in settings_more.page_keys()["binds"] if b["section"] != rec["keybind_section"]])
    shutil.rmtree(dest, ignore_errors=True)
    return {"msg": f"Removed {pid}"}


# ================================================================ making .mlt files
def pack(paths, out=None, password=None):
    """Pack files/folders into a .mlt. A single folder with a moonlight.json becomes a package; one text file a document."""
    paths = [Path(p).resolve() for p in (paths if isinstance(paths, (list, tuple)) else [paths])]
    for p in paths:
        if not p.exists():
            raise MltError(f"no such file: {p}")
    files = {}
    if len(paths) == 1 and paths[0].is_dir() and (paths[0] / "moonlight.json").exists():
        root = paths[0]
        for f in sorted(root.rglob("*")):
            if f.is_file():
                files[str(f.relative_to(root)).replace("\\", "/")] = f.read_bytes()
        validate(json.loads(files["moonlight.json"].decode("utf-8-sig")), set(files))
    else:
        for p in paths:
            if p.is_dir():
                for f in sorted(p.rglob("*")):
                    if f.is_file():
                        files[str(f.relative_to(p.parent)).replace("\\", "/")] = f.read_bytes()
            else:
                files[p.name] = p.read_bytes()
    if sum(len(v) for v in files.values()) > MAX_BYTES:
        raise MltError("too large (over 1 GB)")
    first = paths[0]
    out = Path(out) if out else first.parent / f"{first.stem if first.is_file() else first.name}.mlt"
    return write_container(out, files, password)


def new_package_folder(kind, name, where="."):
    if kind not in TYPES:
        raise MltError(f"kind must be one of {', '.join(TYPES)}")
    slug = re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-") or "package"
    d = Path(where) / slug; d.mkdir(parents=True, exist_ok=True)
    m = {"format": 1, "type": kind, "id": f"{os.environ.get('USERNAME', 'me').lower()}.{slug}"[:64], "name": name,
         "version": "1.0", "author": os.environ.get("USERNAME", ""), "description": ""}
    if kind == "theme":
        m["theme"] = {"dark": True, "accent_gray": 26, "bar_style": "floating", "gap": 6, "pad": 8, "border_gray": 208, "cursor": "Classic"}
    elif kind == "app":
        m["app"] = {"entry": "app.exe", "args": "", "shortcut": True, "float": False}
    elif kind == "wallpapers":
        m["wallpapers"] = []; (d / "walls").mkdir(exist_ok=True)
    elif kind == "sounds":
        m["sounds"] = "sounds/"; (d / "sounds").mkdir(exist_ok=True)
    elif kind == "keybinds":
        m["keybinds"] = [{"keys": "win + b", "cmd": "Start-Process firefox"}]
    elif kind == "document":
        m["doc"] = "document.md"; (d / "document.md").write_text(f"# {name}\n", encoding="utf-8")
    (d / "moonlight.json").write_text(json.dumps(m, indent=2), encoding="utf-8")
    return d


def export_current(name, s, out_dir=None, include_sounds=True):
    """Snapshot the current look into a theme .mlt. `s` is the settings_app module (reads live state)."""
    import sounds, winreg
    app_, til, per, bar = s.page_appearance(), s.page_tiling(), s.page_personal(), s.page_bar()
    slug = re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-") or "my-look"
    files = {}
    theme = {"dark": app_["dark"], "transparency": app_["transparency"], "accent_gray": app_["accent_gray"],
             "gap": til["gap"], "pad": til["pad"], "border": til["border"], "border_width": til["border_width"],
             "border_gray": til["border_gray"], "anim": til["anim"], "layout": til["layout"],
             "bar_style": per["bar_style"], "bar_height": bar["height"], "cursor": per["cursor"], "term_focus": per["term_focus"]}
    if per.get("launcher") and per["launcher"] != "?":
        theme["launcher"] = per["launcher"]
    wp = Path(app_.get("wallpaper") or "")
    if wp.is_file():
        files[f"wallpaper{wp.suffix.lower()}"] = wp.read_bytes(); theme["wallpaper"] = f"wallpaper{wp.suffix.lower()}"
        thumb = wp.parent / ".thumbs" / wp.name
        if thumb.is_file():
            files["preview.png"] = thumb.read_bytes()
    scheme = sounds.current_scheme()
    if scheme == "Moonlight" and include_sounds:
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"AppEvents\Schemes\Apps\.Default\Notification.Default\.Current") as k:
                folder = Path(winreg.QueryValueEx(k, "")[0]).parent
        except OSError:
            folder = sounds.OUT
        for snd in sounds.SOUNDS:
            f = folder / f"{snd}.wav" if (folder / f"{snd}.wav").exists() else sounds.OUT / f"{snd}.wav"
            if f.exists():
                files[f"sounds/{f.name}"] = f.read_bytes()
        theme["sounds"] = "sounds/"
    else:
        theme["sounds"] = scheme
    m = {"format": 1, "type": "theme", "id": f"{os.environ.get('USERNAME', 'me').lower()}.{slug}"[:64], "name": name,
         "version": time.strftime("%Y.%m.%d"), "author": os.environ.get("USERNAME", ""),
         "description": f"{name}: a Moonlight look", "theme": theme}
    files["moonlight.json"] = json.dumps(m, indent=2).encode()
    out_dir = Path(out_dir) if out_dir else HOME / "Documents"
    out_dir.mkdir(parents=True, exist_ok=True)
    return write_container(out_dir / f"{slug}.mlt", files)


# ================================================================ entry points
def open_in_moonlight(path):
    """Double-click handler: show the Moonlight opener window for this file."""
    ROOT.mkdir(parents=True, exist_ok=True)
    PENDING.write_text(str(Path(path).resolve()), encoding="utf-8")
    sys.path.insert(0, str(HERE))
    import overlay
    overlay.open_overlay("open", "Moonlight Opener", size=(900, 720), toggle=False)


def _cli(argv):
    import argparse, getpass
    ap = argparse.ArgumentParser(prog="moon", description="Moonlight .mlt files")
    sub = ap.add_subparsers(dest="cmd", required=True)
    pk = sub.add_parser("pack"); pk.add_argument("paths", nargs="+"); pk.add_argument("-o", "--out"); pk.add_argument("--password", action="store_true")
    up = sub.add_parser("unpack"); up.add_argument("file"); up.add_argument("dest", nargs="?")
    for c in ("cat", "info", "install", "open", "new-doc"):
        sub.add_parser(c).add_argument("file")
    sub.add_parser("remove").add_argument("id")
    sub.add_parser("list")
    sub.add_parser("export").add_argument("name")
    nw = sub.add_parser("new"); nw.add_argument("kind"); nw.add_argument("name")
    a = ap.parse_args(argv)

    def pw_for(f):
        return getpass.getpass("password: ") if needs_password(f) else None
    try:
        if a.cmd == "pack":
            pw = None
            if a.password:
                pw = getpass.getpass("set a password: ")
                if pw != getpass.getpass("again: "):
                    print("passwords don't match"); return 1
            print(f"packed {pack(a.paths, a.out, pw)}" + ("  (locked)" if pw else ""))
        elif a.cmd == "unpack":
            print(f"unpacked to {extract(a.file, a.dest, pw_for(a.file))}")
        elif a.cmd == "cat":
            i = inspect(a.file, pw_for(a.file))
            print(i["text"] if i["type"] == "document" else "\n".join(f"{x['size']:>12,}  {x['name']}" for x in i["list"]))
        elif a.cmd == "info":
            i = inspect(a.file, pw_for(a.file))
            print(f"{i['name']}  [{i['type']}]  {i['files']} files, {i['size']:,} bytes" + ("  locked" if i["locked"] else ""))
            for c in i["changes"]:
                print(f"  {c['what']}: {c['to']}")
            for w in i["warnings"]:
                print(f"  ! {w}")
        elif a.cmd == "install":
            sys.path.insert(0, str(HERE)); import settings_app
            print(install(a.file, settings_app.apply, password=pw_for(a.file)))
        elif a.cmd == "remove":
            print(remove(a.id)["msg"])
        elif a.cmd == "list":
            for p in installed():
                print(f"  {p['id']:<36} {p['type']:<11} {p['name']} {p['version'] or ''}")
        elif a.cmd == "export":
            sys.path.insert(0, str(HERE)); import settings_app
            print(f"saved {export_current(a.name, settings_app)}")
        elif a.cmd == "new":
            d = new_package_folder(a.kind, a.name); print(f"created {d}  - edit moonlight.json, then: moon pack \"{d}\"")
        elif a.cmd == "new-doc":
            f = Path(a.file if a.file.lower().endswith(".mlt") else a.file + ".mlt")
            save_document(f, f"# {f.stem}\n"); print(f"created {f}")
        elif a.cmd == "open":
            open_in_moonlight(a.file)
    except MltError as e:
        print(f"moon: {e}"); return 1
    return 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args and args[0] == "--pack":  # Explorer right-click > Pack into .mlt
        out = pack(args[1:])
        subprocess.Popen(["explorer.exe", "/select,", str(out)])
    elif args and args[0].lower().endswith(".mlt") and len(args) == 1:  # double-click
        open_in_moonlight(args[0])
    else:
        sys.exit(_cli(args))
