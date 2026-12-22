"""Moonlight Settings: Update (GitHub releases) and Revert to Windows pages."""
import json
import os
import re
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
DATA = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "Moonlight"
NOWIN = 0x08000000
PS = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File"]


def _version():
    try:
        return (HERE / "VERSION").read_text(encoding="utf-8").strip()
    except Exception:
        return "dev"


def _repo():
    for f in (DATA / "update-source.json", HERE / "update-source.json"):
        try:
            r = json.loads(f.read_text(encoding="utf-8")).get("repo", "")
            if r:
                return r
        except Exception:
            pass
    return ""


def _cached():
    try:
        return json.loads((DATA / "update.json").read_text(encoding="utf-8-sig"))
    except Exception:
        return {}


def page_update():
    c = _cached()
    return {"version": _version(), "repo": _repo(), "latest": c.get("latest", ""), "newer": bool(c.get("newer")),
            "notes": (c.get("notes") or "")[:4000], "checked": c.get("checked", ""), "error": c.get("error", ""),
            "page": c.get("page", ""), "update_auto_sw": not (DATA / "no-update-check").exists(), "installed": (HERE.parent.name == "Programs")}


def page_revert():
    return {"version": _version(), "folder": str(HERE),
            "shortcuts": (Path.home() / "Documents" / "Desktop Shortcuts").exists()}


def _check():
    r = subprocess.run([*PS, str(HERE / "update.ps1"), "-Check"], capture_output=True, text=True, timeout=60, creationflags=NOWIN)
    try:
        return json.loads(r.stdout.strip().splitlines()[-1])
    except Exception:
        return {"error": (r.stderr or r.stdout or "check failed").strip()[-300:]}


def apply(key, val):
    """Returns a dict on success, or None if the key isn't ours."""
    if key == "update_check":
        c = _check()
        if c.get("error"):
            return {"msg": c["error"][:140]}
        return {"msg": f"Moonlight {c.get('latest')} is available" if c.get("newer") else f"You're up to date ({c.get('current')})"}
    if key == "update_install":
        zip_path = str(val) if isinstance(val, str) and val.lower().endswith(".zip") else ""
        args = [*PS, str(HERE / "update.ps1"), "-Install", "-Quiet"] + (["-Zip", zip_path] if zip_path else [])
        subprocess.Popen(args, creationflags=NOWIN)
        return {"msg": "Updating... Moonlight restarts by itself in a moment"}
    if key == "update_repo":
        r = str(val).strip()
        r = re.sub(r"^https?://github\.com/", "", r).strip("/")
        if r and not re.fullmatch(r"[\w.-]+/[\w.-]+", r):
            raise ValueError("use owner/name, e.g. yourname/moonlight")
        DATA.mkdir(parents=True, exist_ok=True)
        (DATA / "update-source.json").write_text(json.dumps({"repo": r}), encoding="utf-8")
        return {"msg": f"Updates come from {r}" if r else "Update source cleared"}
    if key == "update_auto":
        f = DATA / "no-update-check"
        f.unlink(missing_ok=True) if val else f.touch()
        return {"msg": "Daily update check " + ("on" if val else "off")}
    if key == "revert_now":
        # its own visible window, so you can watch every step; it closes Settings along the way
        un = HERE / "uninstall.ps1"
        subprocess.Popen(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", str(un)],
                         creationflags=0x00000010)  # CREATE_NEW_CONSOLE
        return {"msg": "Reverting to Windows..."}
    return None


PAGES = {"update": page_update, "revert": page_revert}
