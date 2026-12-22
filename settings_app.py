"""Hypr Control: a monochrome settings app for Windows that goes past the stock one.
Localhost-only server (Python stdlib only) shown in a chromeless Edge window.
Everything is per-user: no admin, no UAC.
"""
import ctypes, json, mimetypes, os, re, secrets, shutil, string, subprocess, sys, time, winreg
from ctypes import wintypes
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse, parse_qs

PORT = 47821
HERE = Path(__file__).resolve().parent
HOME = Path.home()
CFG = HOME / ".config"
KOMO = CFG / "komorebi" / "komorebi.json"
WHKD = CFG / "whkdrc"
PICS = HOME / "Pictures"
NOWIN = 0x08000000
u32, k32 = ctypes.windll.user32, ctypes.windll.kernel32
try:
    u32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))  # per-monitor v2: real pixels
except Exception:
    pass

PERS = r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
ADV = r"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
DWM = r"Software\Microsoft\Windows\DWM"
RUN = r"Software\Microsoft\Windows\CurrentVersion\Run"
APPR = r"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
STUCK = r"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3"
CDM = r"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"
PUSH = r"Software\Microsoft\Windows\CurrentVersion\PushNotifications"
ADS = r"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo"
SRCH = r"Software\Microsoft\Windows\CurrentVersion\Search"
LAYOUTS = ["BSP", "Columns", "Rows", "VerticalStack", "HorizontalStack", "UltrawideVerticalStack", "Grid", "RightMainVerticalStack"]


# ---------------- helpers ----------------
def rget(path, name, default=None, hive=winreg.HKEY_CURRENT_USER):
    try:
        with winreg.OpenKey(hive, path) as k:
            return winreg.QueryValueEx(k, name)[0]
    except OSError:
        return default


def rset(path, name, value, kind=winreg.REG_DWORD):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, path) as k:
        winreg.SetValueEx(k, name, 0, kind, value)


def run(cmd, timeout=20):
    try:
        return subprocess.run(cmd, capture_output=True, text=True, creationflags=NOWIN,
                              shell=isinstance(cmd, str), timeout=timeout).stdout
    except Exception:
        return ""


def ps_json(script):
    out = run(["powershell", "-NoProfile", "-Command", script + " | ConvertTo-Json -Depth 4 -Compress"])
    try:
        v = json.loads(out) if out.strip() else []
        return v if isinstance(v, list) else [v]
    except Exception:
        return []


def notify_settings():
    u32.SendMessageTimeoutW(0xFFFF, 0x001A, 0, "ImmersiveColorSet", 2, 500, None)


def spi_get_int(action):
    v = ctypes.c_int(); u32.SystemParametersInfoW(action, 0, ctypes.byref(v), 0); return v.value


def human(n):
    for u in ("B", "KB", "MB", "GB", "TB"):
        if n < 1024:
            return f"{n:.0f} {u}" if u in ("B", "KB") else f"{n:.1f} {u}"
        n /= 1024
    return f"{n:.1f} PB"


def komo_load():
    try:
        return json.loads(KOMO.read_text(encoding="utf-8"))
    except Exception:
        return {}


def komo_save(cfg):
    KOMO.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    more.shell("tile reload-configuration")   # whichever engine tiles (Moonlight's own or komorebi) reloads it


# ---------------- live stats ----------------
class FT(ctypes.Structure):
    _fields_ = [("lo", wintypes.DWORD), ("hi", wintypes.DWORD)]


def _cpu_times():
    i, k, u = FT(), FT(), FT()
    k32.GetSystemTimes(ctypes.byref(i), ctypes.byref(k), ctypes.byref(u))
    f = lambda t: (t.hi << 32) | t.lo
    return f(i), f(k) + f(u)


_last = _cpu_times()


def cpu_percent():
    global _last
    now = _cpu_times(); di, dt = now[0] - _last[0], now[1] - _last[1]; _last = now
    return round(100 * (1 - di / dt), 1) if dt else 0.0


class MEM(ctypes.Structure):
    _fields_ = [("l", ctypes.c_ulong), ("load", ctypes.c_ulong), ("tp", ctypes.c_ulonglong), ("ap", ctypes.c_ulonglong),
                ("tpf", ctypes.c_ulonglong), ("apf", ctypes.c_ulonglong), ("tv", ctypes.c_ulonglong),
                ("av", ctypes.c_ulonglong), ("ae", ctypes.c_ulonglong)]


def drives():
    out, mask = [], k32.GetLogicalDrives()
    for i, letter in enumerate(string.ascii_uppercase):
        if mask & (1 << i) and k32.GetDriveTypeW(f"{letter}:\\") == 3:
            try:
                t, used, free = shutil.disk_usage(f"{letter}:\\")
                out.append({"name": f"{letter}:", "total": human(t), "free": human(free), "pct": round(used / t * 100)})
            except OSError:
                pass
    return out


def live():
    m = MEM(); m.l = ctypes.sizeof(MEM); k32.GlobalMemoryStatusEx(ctypes.byref(m))
    k32.GetTickCount64.restype = ctypes.c_ulonglong
    up = k32.GetTickCount64() // 1000
    return {"cpu": cpu_percent(), "ram": m.load, "ram_used": human(m.tp - m.ap), "ram_total": human(m.tp),
            "uptime": f"{up // 86400}d {up % 86400 // 3600}h {up % 3600 // 60}m", "drives": drives(),
            "time": time.strftime("%H:%M")}


# ---------------- page data ----------------
def page_overview():
    gpu = ps_json("Get-CimInstance Win32_VideoController | Select-Object Name")
    cpu = ps_json("Get-CimInstance Win32_Processor | Select-Object Name,NumberOfCores,NumberOfLogicalProcessors")
    osn = ps_json("Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version")
    lv = live(); lv["cpu_pct"] = str(lv.pop("cpu")) + "%"
    return {**lv, "user": os.environ.get("USERNAME"), "host": os.environ.get("COMPUTERNAME"),
            "os": (osn[0]["Caption"] + " " + osn[0]["Version"]) if osn else "Windows",
            "cpu": cpu[0]["Name"].strip() if cpu else "?", "cores": cpu[0]["NumberOfLogicalProcessors"] if cpu else os.cpu_count(),
            "gpu": ", ".join(g["Name"] for g in gpu)}


def taskbar_autohide():
    return not (Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "show-taskbar").exists()


WH_FILE = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "wallhaven.json"   # this PC only: never exported or packaged


def wh_load():
    try:
        return json.loads(WH_FILE.read_text(encoding="utf-8"))
    except Exception:
        return {}


def wh_save(d):
    WH_FILE.parent.mkdir(parents=True, exist_ok=True); WH_FILE.write_text(json.dumps(d), encoding="utf-8")


def page_appearance():
    accent = rget(DWM, "AccentColor", 0xff1a1a1a)
    imgs = (".png", ".jpg", ".jpeg", ".bmp", ".webp")
    walls = [str(p) for p in sorted((PICS / "Wallpapers").glob("*")) if p.suffix.lower() in imgs]
    walls += [str(p) for p in sorted(PICS.glob("*"))[:60] if p.suffix.lower() in imgs]
    buf = ctypes.create_unicode_buffer(512); u32.SystemParametersInfoW(0x73, 512, buf, 0)
    return {"dark": rget(PERS, "AppsUseLightTheme", 1) == 0, "transparency": rget(PERS, "EnableTransparency", 1) == 1,
            "accent_gray": accent & 255, "accent_titles": rget(DWM, "ColorPrevalence", 0) == 1,
            "taskbar_autohide": taskbar_autohide(),
            "block_start": not (Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "allow-start").exists(), "taskbar_left": rget(ADV, "TaskbarAl", 1) == 0,
            "desktop_icons": rget(ADV, "HideIcons", 0) == 0, "hide_ext": rget(ADV, "HideFileExt", 1) == 1,
            "show_hidden": rget(ADV, "Hidden", 2) == 1, "animations": rget(r"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1") == "1",
            "wallpaper": buf.value, "walls": walls,
            "wh_sketchy": wh_load().get("sketchy", False), "wh_nsfw": wh_load().get("nsfw", False), "wh_key_set": bool(wh_load().get("key"))}


def page_tiling():
    c = komo_load()
    ws = (c.get("monitors") or [{}])[0].get("workspaces") or [{}]
    return {"gap": c.get("default_container_padding", 6), "pad": c.get("default_workspace_padding", 8),
            "border": c.get("border", True), "border_width": c.get("border_width", 1),
            "border_gray": int(c.get("border_colours", {}).get("single", "#d0d0d0")[1:3], 16),
            "anim": c.get("animation", {}).get("enabled", False), "anim_ms": c.get("animation", {}).get("duration", 140),
            "mff": c.get("mouse_follows_focus", False), "layout": ws[0].get("layout", "BSP"), "layouts": LAYOUTS,
            "engine": "komorebi" if (DAEMON_DIR / "tiler-komorebi").exists() else "moonlight",
            "running": (not (DAEMON_DIR / "tiling-off").exists()) if not (DAEMON_DIR / "tiler-komorebi").exists()
                       else bool(run("tasklist /fi \"imagename eq komorebi.exe\" /nh").count("komorebi"))}


NET_WANT = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "net.json"
NET_STATE = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "net-state.json"
VPN_COUNTRIES = [("us", "United States"), ("ca", "Canada"), ("gb", "United Kingdom"), ("de", "Germany"), ("nl", "Netherlands"),
                 ("fr", "France"), ("ch", "Switzerland"), ("se", "Sweden"), ("no", "Norway"), ("fi", "Finland"), ("at", "Austria"),
                 ("pl", "Poland"), ("ro", "Romania"), ("lu", "Luxembourg"), ("is", "Iceland"), ("jp", "Japan"), ("sg", "Singapore"),
                 ("au", "Australia"), ("br", "Brazil"), ("in", "India")]


def net_load(path=NET_WANT):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except Exception:
        return {}


def page_vpn():
    w, s = net_load(), net_load(NET_STATE)
    exes = sorted({p for p in run("tasklist /fo csv /nh").replace('"', "").splitlines() for p in [p.split(",")[0]]
                   if p.lower().endswith(".exe") and p.lower() not in ("svchost.exe", "conhost.exe", "csrss.exe", "dwm.exe", "lsass.exe",
                                                                        "services.exe", "smss.exe", "wininit.exe", "winlogon.exe", "system")}, key=str.lower)
    return {"adblock_on": bool(w.get("adblock")), "vpn_on": bool(w.get("vpn")), "country": w.get("country", ""), "apps": w.get("apps", []),
            "countries": VPN_COUNTRIES, "running_exes": exes, "state": s,
            "ready": (Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "Moonlight Net" / "moonlight-net.exe").exists()}


def net_save(change):
    w = net_load(); change(w)
    NET_WANT.write_text(json.dumps(w, indent=2), encoding="utf-8")
    more.shell("net apply")


# ---------------- Moonlight Extras (2.5): on/off flags the shell reads live ----------------
EXTRA_FLAGS = {  # key: (flag file, True when the file means "on")
    "x_smart_gaps": ("smart-gaps", True), "x_hot_corner": ("no-hot-corner", False), "x_quiet_hours": ("quiet-hours", True),
    "x_night_auto": ("nightshift-auto", True), "x_wall_shuffle": ("wall-shuffle", True), "x_lowmem": ("no-lowmem", False),
    "x_clip_history": ("no-clip-history", False), "x_lock_sync": ("no-lock-sync", False), "x_ws_back": ("no-ws-back", False)}
IDLE_FILE = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "idle.json"


def page_extras():
    d = {k: (DAEMON_DIR / f).exists() == on for k, (f, on) in EXTRA_FLAGS.items()}
    try:
        idle = json.loads(IDLE_FILE.read_text(encoding="utf-8"))
    except Exception:
        idle = {}
    d["idle_minutes"] = int(idle.get("minutes", 10)); d["idle_lock"] = bool(idle.get("lock", False))
    return d


def parse_hotkeys(text):
    rows = []
    for line in text.splitlines():
        if ":" in line and not line.strip().startswith(("#", ".")):
            k, c = line.split(":", 1); rows.append({"keys": k.strip(), "cmd": c.strip()})
    return rows


def page_hotkeys():
    t = WHKD.read_text(encoding="utf-8") if WHKD.exists() else ""
    return {"raw": t, "rows": parse_hotkeys(t)}


def page_input():
    acc = (ctypes.c_int * 3)(); u32.SystemParametersInfoW(0x03, 0, acc, 0)
    return {"mouse_speed": spi_get_int(0x70), "accel": acc[2] != 0,
            "kb_delay": spi_get_int(0x16), "kb_rate": spi_get_int(0x0A),
            "swap": u32.GetSystemMetrics(23) != 0}


def page_network():
    adapters = ps_json("Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object Name,InterfaceDescription,LinkSpeed,MacAddress")
    ips = ps_json("Get-NetIPAddress -AddressFamily IPv4 | Where-Object {$_.IPAddress -notlike '169.*' -and $_.IPAddress -ne '127.0.0.1'} | Select-Object InterfaceAlias,IPAddress")
    wifi = {}
    for line in run("netsh wlan show interfaces").splitlines():
        if ":" in line:
            k, v = line.split(":", 1); wifi[k.strip()] = v.strip()
    profiles = re.findall(r"All User Profile\s*:\s*(.+)", run("netsh wlan show profiles"))
    return {"adapters": adapters, "ips": ips, "ssid": wifi.get("SSID"), "signal": wifi.get("Signal"), "profiles": [p.strip() for p in profiles]}


def page_power():
    plans = [{"guid": m.group(1), "name": m.group(2), "active": bool(m.group(3))}
             for m in re.finditer(r"GUID: ([0-9a-f-]{36})\s+\((.+?)\)(\s+\*)?", run("powercfg /list"))]
    return {"plans": plans, "game_mode": rget(r"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1}


def page_notifications():
    return {"toasts": rget(PUSH, "ToastEnabled", 1) == 1,
            "lock_toasts": rget(r"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", "NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK", 1) == 1}


def page_privacy():
    return {"ads_id": rget(ADS, "Enabled", 1) == 1, "start_suggest": rget(CDM, "SubscribedContent-338388Enabled", 1) == 1,
            "tips": rget(CDM, "SubscribedContent-338389Enabled", 1) == 1, "silent_apps": rget(CDM, "SilentInstalledAppsEnabled", 1) == 1,
            "web_search": rget(SRCH, "BingSearchEnabled", 1) != 0,
            "recent_files": rget(ADV, "Start_TrackDocs", 1) == 1}


def startup_items():
    items = []
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN) as k:
            i = 0
            while True:
                n, v, _ = winreg.EnumValue(k, i); i += 1
                st = rget(APPR, n)
                items.append({"name": n, "cmd": str(v), "enabled": not (bool(st) and st[0] % 2 == 1)})
    except OSError:
        pass
    return items


_APPS = {}


def installed_apps():
    _APPS.clear()
    roots = [(winreg.HKEY_LOCAL_MACHINE, r"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
             (winreg.HKEY_LOCAL_MACHINE, r"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
             (winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\CurrentVersion\Uninstall")]
    seen, out = set(), []
    for hive, path in roots:
        try:
            with winreg.OpenKey(hive, path) as root:
                for i in range(winreg.QueryInfoKey(root)[0]):
                    sub = winreg.EnumKey(root, i); full = path + "\\" + sub
                    name = rget(full, "DisplayName", None, hive)
                    if not name or name in seen or rget(full, "SystemComponent", 0, hive) == 1:
                        continue
                    seen.add(name); aid = str(len(_APPS))
                    _APPS[aid] = rget(full, "QuietUninstallString", None, hive) or rget(full, "UninstallString", None, hive)
                    size = rget(full, "EstimatedSize", 0, hive) or 0
                    out.append({"id": aid, "name": name, "ver": rget(full, "DisplayVersion", "", hive) or "",
                                "pub": rget(full, "Publisher", "", hive) or "", "size": human(size * 1024) if size else ""})
        except OSError:
            pass
    return sorted(out, key=lambda a: a["name"].lower())


def page_storage():
    tmp = Path(os.environ.get("TEMP", ""))
    total = 0
    for p in tmp.rglob("*"):
        try:
            if p.is_file():
                total += p.stat().st_size
        except OSError:
            pass
    return {"drives": drives(), "temp": human(total)}


BAR_CFG = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "bar.json"   # the native bar reads this live
BAR_OPTIONAL = {"dock": "Open apps dock", "media": "Now playing", "tray": "Tray", "cpu": "CPU usage",
                "mem": "Memory usage", "net": "Network", "vol": "Volume", "bell": "Notifications", "gear": "Settings button"}


def bar_read():
    try:
        return json.loads(BAR_CFG.read_text(encoding="utf-8"))
    except Exception:
        return {"hide": []}


def page_bar():
    cfg = bar_read(); hide = set(cfg.get("hide", []))
    return {"height": 40, "widgets": [{"id": k, "name": v, "on": k not in hide} for k, v in BAR_OPTIONAL.items()]}


def bar_write(cfg):
    BAR_CFG.parent.mkdir(parents=True, exist_ok=True); BAR_CFG.write_text(json.dumps(cfg), encoding="utf-8")


YASB_CSS = CFG / "yasb" / "styles.css"
FLOW_SETTINGS = Path(os.environ.get("APPDATA", HOME)) / "FlowLauncher" / "Settings" / "Settings.json"
DAEMON_DIR = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight"   # moonlightd reads its switches from here


def daemon_flag(name, on):
    """moonlightd switches are files: present = on."""
    DAEMON_DIR.mkdir(parents=True, exist_ok=True)
    f = DAEMON_DIR / name
    f.touch() if on else f.unlink(missing_ok=True)


def wt_settings():
    hits = list((Path(os.environ.get("LOCALAPPDATA", HOME)) / "Packages").glob("Microsoft.WindowsTerminal_*/LocalState/settings.json"))
    return hits[0] if hits else None


def ps_script(name, *args):
    subprocess.Popen(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(HERE / name), *args], creationflags=NOWIN)


def page_personal():
    cur = rget(r"Control Panel\Cursors", "", "Windows Default") or "Windows Default"
    cursor = "Classic" if "Classic" in cur else "Ice" if "Ice" in cur else "Default"
    launcher = "Moonlight"
    m = None
    wt = wt_settings(); focus = False
    if wt:
        try:
            focus = json.loads(wt.read_text(encoding="utf-8-sig")).get("launchMode") == "focus"
        except Exception:
            pass
    return {"cursor": cursor, "launcher": launcher, "bar_style": "floating", "term_focus": focus,
            "altsnap": not (DAEMON_DIR / "no-superdrag").exists(), "super_launcher": (DAEMON_DIR / "super-launcher").exists()}


def set_bar_style(style):
    return  # the native bar has one style (floating pills)
    styles = json.loads((HERE / "yasb" / "bar-styles.json").read_text(encoding="utf-8"))
    if style not in styles:
        raise ValueError("unknown bar style")
    block = f"/*BAR-STYLE-START {style}*/\n{styles[style]}/*BAR-STYLE-END*/"
    for css in (YASB_CSS, HERE / "yasb" / "styles.css"):
        if css.exists():
            t = css.read_text(encoding="utf-8")
            t = re.sub(r"/\*BAR-STYLE-START \w+\*/.*?/\*BAR-STYLE-END\*/", lambda _: block, t, count=1, flags=re.S)
            css.write_text(t, encoding="utf-8")


def set_term_focus(on):
    wt = wt_settings()
    if not wt:
        raise ValueError("Windows Terminal settings not found")
    j = json.loads(wt.read_text(encoding="utf-8-sig"))
    j["launchMode"] = "focus" if on else "default"
    d = j.setdefault("profiles", {}).setdefault("defaults", {})
    d["scrollbarState"] = "hidden" if on else "visible"
    d["padding"] = "14" if on else "10"
    acts = [a for a in j.get("actions", []) if a.get("id") != "User.toggleFocusMode"]
    acts.append({"command": "toggleFocusMode", "id": "User.toggleFocusMode"}); j["actions"] = acts
    kb = [k for k in j.get("keybindings", []) if k.get("keys") != "ctrl+shift+f11"]
    kb.append({"id": "User.toggleFocusMode", "keys": "ctrl+shift+f11"}); j["keybindings"] = kb
    wt.write_text(json.dumps(j, indent=4), encoding="utf-8")


PAGES = {"overview": page_overview, "bar": page_bar, "personal": page_personal, "appearance": page_appearance, "tiling": page_tiling, "hotkeys": page_hotkeys,
         "input": page_input, "network": page_network, "power": page_power, "notifications": page_notifications,
         "privacy": page_privacy, "startup": lambda: {"items": startup_items()}, "apps": lambda: {"apps": installed_apps()},
         "storage": page_storage, "vpn": page_vpn, "extras": page_extras}
import settings_more as more  # keybind editor, Control Panel, env, devices, display, time, fonts, services, explorer, sound
PAGES.update(more.PAGES)
import settings_moon as moon
PAGES.update(moon.PAGES)

OPEN = {"wifi": "ms-settings:network-wifi", "bluetooth": "ms-settings:bluetooth", "display": "ms-settings:display",
        "sound": "ms-settings:sound", "update": "ms-settings:windowsupdate", "accounts": "ms-settings:yourinfo",
        "defaults": "ms-settings:defaultapps", "nightlight": "ms-settings:nightlight", "printers": "ms-settings:printers",
        "taskmgr": "taskmgr.exe", "devmgr": "devmgmt.msc", "diskmgr": "diskmgmt.msc", "control": "control.exe",
        "env": "rundll32.exe sysdm.cpl,EditEnvironmentVariables", "pictures": str(PICS), "config": str(CFG)}


# ---------------- actions ----------------
def restart_explorer():
    run("taskkill /f /im explorer.exe"); time.sleep(1); subprocess.Popen("explorer.exe", creationflags=NOWIN)


def gray_hex(g):
    g = max(0, min(255, int(g))); return f"#{g:02x}{g:02x}{g:02x}"


class _OFN(ctypes.Structure):
    _fields_ = [("lStructSize", wintypes.DWORD), ("hwndOwner", wintypes.HWND), ("hInstance", wintypes.HINSTANCE),
                ("lpstrFilter", wintypes.LPCWSTR), ("lpstrCustomFilter", wintypes.LPWSTR), ("nMaxCustFilter", wintypes.DWORD),
                ("nFilterIndex", wintypes.DWORD), ("lpstrFile", wintypes.LPWSTR), ("nMaxFile", wintypes.DWORD),
                ("lpstrFileTitle", wintypes.LPWSTR), ("nMaxFileTitle", wintypes.DWORD), ("lpstrInitialDir", wintypes.LPCWSTR),
                ("lpstrTitle", wintypes.LPCWSTR), ("Flags", wintypes.DWORD), ("nFileOffset", wintypes.WORD), ("nFileExtension", wintypes.WORD),
                ("lpstrDefExt", wintypes.LPCWSTR), ("lCustData", wintypes.LPARAM), ("lpfnHook", ctypes.c_void_p),
                ("lpTemplateName", wintypes.LPCWSTR), ("pvReserved", ctypes.c_void_p), ("dwReserved", wintypes.DWORD), ("FlagsEx", wintypes.DWORD)]


def pick_picture():
    """The native Windows open dialog, straight through comdlg32: opens instantly, owned by the Settings window."""
    buf = ctypes.create_unicode_buffer(1024)
    o = _OFN(); o.lStructSize = ctypes.sizeof(_OFN)
    o.hwndOwner = u32.FindWindowW(None, "Moonlight Settings") or None
    o.lpstrFilter = "Pictures\0*.png;*.jpg;*.jpeg;*.bmp;*.webp\0All files\0*.*\0\0"
    o.lpstrFile = ctypes.cast(buf, wintypes.LPWSTR); o.nMaxFile = 1024
    o.lpstrInitialDir = str(PICS); o.lpstrTitle = "Choose a wallpaper"
    o.Flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008  # EXPLORER | FILEMUSTEXIST | PATHMUSTEXIST | NOCHANGEDIR
    ok = ctypes.windll.comdlg32.GetOpenFileNameW(ctypes.byref(o))
    return buf.value if ok else ""


def apply(key, val):
    b = bool(val)
    if key == "dark":
        rset(PERS, "AppsUseLightTheme", 0 if b else 1); rset(PERS, "SystemUsesLightTheme", 0 if b else 1); notify_settings()
    elif key == "transparency":
        rset(PERS, "EnableTransparency", int(b)); notify_settings()
    elif key == "accent_gray":
        g = max(0, min(255, int(val))); rset(DWM, "AccentColor", (0xff << 24) | (g << 16) | (g << 8) | g)
        rset(r"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", (0xff << 24) | (g << 16) | (g << 8) | g); notify_settings()
    elif key == "accent_titles":
        rset(DWM, "ColorPrevalence", int(b)); notify_settings()
    elif key == "taskbar_autohide":  # moonlightd hides the Windows taskbar completely while this is on
        daemon_flag("show-taskbar", not b)
    elif key == "block_start":  # read live by moonlightd, no restart needed
        daemon_flag("allow-start", not b)
    elif key == "taskbar_left":
        rset(ADV, "TaskbarAl", 0 if b else 1)
    elif key == "desktop_icons":
        rset(ADV, "HideIcons", 0 if b else 1); restart_explorer()
    elif key == "hide_ext":
        rset(ADV, "HideFileExt", int(b))
    elif key == "show_hidden":
        rset(ADV, "Hidden", 1 if b else 2)
    elif key == "animations":
        rset(r"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1" if b else "0", winreg.REG_SZ)
        rset(ADV, "TaskbarAnimations", int(b))
    elif key == "wallpaper":
        p = Path(val).resolve()
        if p.is_file() and p.suffix.lower() in (".png", ".jpg", ".jpeg", ".bmp", ".webp"):
            u32.SystemParametersInfoW(20, 0, str(p), 3)
        else:
            raise ValueError("not an image")
    elif key in ("wh_sketchy", "wh_nsfw"):
        d = wh_load(); d[key[3:]] = b; wh_save(d)
    elif key == "wh_key":
        k = str(val or "").strip()
        if k and not re.fullmatch(r"[A-Za-z0-9]{16,64}", k):
            raise ValueError("That does not look like a Wallhaven API key")
        d = wh_load(); d["key"] = k; wh_save(d)
        return {"msg": "API key saved" if k else "API key removed"}
    elif key == "wallpaper_browse":
        # any picture on the PC: copied into Pictures\Wallpapers so it stays in the grid, then applied
        pick = pick_picture()
        if not pick:
            return {"msg": "No picture chosen"}
        src = Path(pick)
        if not src.is_file() or src.suffix.lower() not in (".png", ".jpg", ".jpeg", ".bmp", ".webp"):
            raise ValueError("not an image")
        dst_dir = PICS / "Wallpapers"; dst_dir.mkdir(parents=True, exist_ok=True)
        dst = dst_dir / src.name
        if src.resolve() != dst.resolve():
            shutil.copy2(src, dst)
        rset(r"Control Panel\Desktop", "WallpaperStyle", "10", winreg.REG_SZ); rset(r"Control Panel\Desktop", "TileWallpaper", "0", winreg.REG_SZ)
        u32.SystemParametersInfoW(20, 0, str(dst), 3)
        return {"msg": "Wallpaper set: " + src.name}
    elif key == "lockscreen":
        buf = ctypes.create_unicode_buffer(512); u32.SystemParametersInfoW(0x73, 512, buf, 0)
        if not Path(buf.value).is_file():
            raise ValueError("no wallpaper set")
        run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(HERE / "lockscreen.ps1"), "-Path", buf.value], timeout=40)
        return {"msg": "Lock screen now matches the wallpaper"}
    elif key == "gen_wallpaper":
        a, z = gray_hex(val[0]), gray_hex(val[1]); out = PICS / f"mono-{a[1:]}-{z[1:]}.png"
        script = ("Add-Type -AssemblyName System.Drawing;$b=New-Object Drawing.Bitmap 2560,1440;$g=[Drawing.Graphics]::FromImage($b);"
                  f"$r=New-Object Drawing.Drawing2D.LinearGradientBrush((New-Object Drawing.Rectangle 0,0,2560,1440),[Drawing.ColorTranslator]::FromHtml('{a}'),[Drawing.ColorTranslator]::FromHtml('{z}'),45.0);"
                  f"$g.FillRectangle($r,0,0,2560,1440);$b.Save('{out}')")
        run(["powershell", "-NoProfile", "-Command", script]); u32.SystemParametersInfoW(20, 0, str(out), 3)
    elif key in ("gap", "pad", "border_width"):
        c = komo_load(); c[{"gap": "default_container_padding", "pad": "default_workspace_padding", "border_width": "border_width"}[key]] = int(val); komo_save(c)
    elif key == "border":
        c = komo_load(); c["border"] = b; komo_save(c)
    elif key == "border_gray":
        c = komo_load(); c.setdefault("border_colours", {})["single"] = gray_hex(val); komo_save(c)
    elif key == "anim":
        c = komo_load(); c.setdefault("animation", {})["enabled"] = b; komo_save(c)
    elif key == "anim_ms":
        c = komo_load(); c.setdefault("animation", {})["duration"] = int(val); komo_save(c)
    elif key == "mff":
        c = komo_load(); c["mouse_follows_focus"] = b; komo_save(c)
    elif key == "layout":
        if val not in LAYOUTS:
            raise ValueError("bad layout")
        c = komo_load()
        for m in c.get("monitors", []):
            for w in m.get("workspaces", []):
                w["layout"] = val
        komo_save(c); more.shell("tile change-layout " + ("bsp" if val == "BSP" else re.sub(r"(?<!^)(?=[A-Z])", "-", val).lower()))
    elif key == "tiling":
        more.shell("tiling on" if b else "tiling off")
    elif key == "engine":
        if val not in ("moonlight", "komorebi"):
            raise ValueError("bad engine")
        f = DAEMON_DIR / "tiler-komorebi"   # the shell watches this flag and hands the windows over
        if val == "komorebi":
            f.write_text("", encoding="utf-8")
        elif f.exists():
            f.unlink()
        return {"msg": "Tiling with " + ("komorebi" if val == "komorebi" else "Moonlight's own tiler")}
    elif key == "retile":
        more.shell("tile retile")
    elif key in EXTRA_FLAGS:
        f, on = EXTRA_FLAGS[key]; daemon_flag(f, b if on else not b)
    elif key in ("idle_minutes", "idle_lock"):
        try:
            idle = json.loads(IDLE_FILE.read_text(encoding="utf-8"))
        except Exception:
            idle = {}
        if key == "idle_minutes":
            m = int(val)
            if m not in (0, 2, 5, 10, 15, 30, 60):
                raise ValueError("bad minutes")
            idle["minutes"] = m
        else:
            idle["lock"] = b
        IDLE_FILE.write_text(json.dumps(idle), encoding="utf-8")
    elif key in ("x_idle_preview", "x_lock_now_sync", "x_lock"):
        more.shell({"x_idle_preview": "idle-preview", "x_lock_now_sync": "lock-sync", "x_lock": "lock"}[key])
    elif key in ("adblock_on", "vpn_on"):
        net_save(lambda w: w.__setitem__("adblock" if key == "adblock_on" else "vpn", b))
        return {"msg": ("Ad Block " if key == "adblock_on" else "VPN ") + ("on" if b else "off")}
    elif key == "vpn_country":
        cc = str(val or "").lower()
        if cc and cc not in dict(VPN_COUNTRIES):
            raise ValueError("bad country")
        net_save(lambda w: w.__setitem__("country", cc))
    elif key == "vpn_apps":
        rules = []
        for r in (val or [])[:40]:
            exe, cc = str(r.get("exe", "")).strip(), str(r.get("country", "")).lower()
            if not re.fullmatch(r"[\w .()+-]{1,80}\.exe", exe, re.I) or (cc != "direct" and cc not in dict(VPN_COUNTRIES)):
                raise ValueError("bad app rule: " + exe)
            rules.append({"exe": exe, "country": cc})
        net_save(lambda w: w.__setitem__("apps", rules))
    elif key == "hotkeys":
        WHKD.write_text(val.replace("\r\n", "\n"), encoding="utf-8"); more._restart_whkd()
    elif key == "mouse_speed":
        u32.SystemParametersInfoW(0x71, 0, ctypes.c_void_p(max(1, min(20, int(val)))), 3)
    elif key == "accel":
        arr = (ctypes.c_int * 3)(6, 10, 1) if b else (ctypes.c_int * 3)(0, 0, 0); u32.SystemParametersInfoW(0x04, 0, arr, 3)
    elif key == "kb_delay":
        u32.SystemParametersInfoW(0x17, max(0, min(3, int(val))), None, 3)
    elif key == "kb_rate":
        u32.SystemParametersInfoW(0x0B, max(0, min(31, int(val))), None, 3)
    elif key == "swap":
        u32.SwapMouseButton(int(b)); rset(r"Control Panel\Mouse", "SwapMouseButtons", "1" if b else "0", winreg.REG_SZ)
    elif key == "volume":
        vk = {"up": 0xAF, "down": 0xAE, "mute": 0xAD}[val]
        for _ in range(5 if val != "mute" else 1):
            u32.keybd_event(vk, 0, 0, 0); u32.keybd_event(vk, 0, 2, 0)
    elif key == "media":
        vk = {"play": 0xB3, "next": 0xB0, "prev": 0xB1}[val]; u32.keybd_event(vk, 0, 0, 0); u32.keybd_event(vk, 0, 2, 0)
    elif key == "plan":
        if re.fullmatch(r"[0-9a-f-]{36}", val):
            run(["powercfg", "/setactive", val])
    elif key == "game_mode":
        rset(r"Software\Microsoft\GameBar", "AutoGameModeEnabled", int(b))
    elif key in ("monitor_timeout", "sleep_timeout"):
        what = "monitor-timeout-ac" if key == "monitor_timeout" else "standby-timeout-ac"
        run(["powercfg", "/change", what, str(int(val))])
    elif key == "toasts":
        rset(PUSH, "ToastEnabled", int(b))
    elif key == "lock_toasts":
        rset(r"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", "NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK", int(b))
    elif key == "ads_id":
        rset(ADS, "Enabled", int(b))
    elif key in ("start_suggest", "tips"):
        rset(CDM, "SubscribedContent-338388Enabled" if key == "start_suggest" else "SubscribedContent-338389Enabled", int(b))
        if key == "start_suggest":
            rset(CDM, "SystemPaneSuggestionsEnabled", int(b))
    elif key == "silent_apps":
        rset(CDM, "SilentInstalledAppsEnabled", int(b))
    elif key == "web_search":
        rset(SRCH, "BingSearchEnabled", int(b))
    elif key == "recent_files":
        rset(ADV, "Start_TrackDocs", int(b))
    elif key == "startup":
        rset(APPR, val["name"], bytes([2 if val["enabled"] else 3]) + bytes(11), winreg.REG_BINARY)
    elif key == "uninstall":
        cmd = _APPS.get(str(val))
        if not cmd:
            raise ValueError("unknown app")
        subprocess.Popen(cmd, shell=True)
    elif key == "clean_temp":
        tmp, freed, cutoff = Path(os.environ["TEMP"]), 0, time.time() - 86400
        for p in sorted(tmp.rglob("*"), key=lambda x: len(x.parts), reverse=True):
            try:
                if p.is_file() and p.stat().st_mtime < cutoff:
                    s = p.stat().st_size; p.unlink(); freed += s
                elif p.is_dir():
                    p.rmdir()
            except OSError:
                pass
        return {"msg": f"Freed {human(freed)}"}
    elif key == "recycle":
        ctypes.windll.shell32.SHEmptyRecycleBinW(None, None, 0x7)
        return {"msg": "Recycle bin emptied"}
    elif key == "bar_widget":
        name, on = val["id"], bool(val["on"])
        if name not in BAR_OPTIONAL:
            raise ValueError("unknown widget")
        cfg = bar_read(); hide = set(cfg.get("hide", []))
        hide.discard(name) if on else hide.add(name)
        cfg["hide"] = sorted(hide); bar_write(cfg)
    elif key == "bar_height":
        return {"msg": "The bar height follows display scaling"}
    elif key == "cursor":
        if val not in ("Classic", "Ice", "Default"):
            raise ValueError("unknown cursor")
        ps_script("cursor.ps1", "-Theme", val)
        return {"msg": f"Cursor: {val}"}
    elif key == "launcher":
        return {"msg": "The launcher follows the Moonlight look"}
    elif key == "bar_style":
        set_bar_style(val)
    elif key == "term_focus":
        set_term_focus(b)
    elif key == "altsnap":
        daemon_flag("no-superdrag", not b)
    elif key == "super_launcher":
        daemon_flag("super-launcher", b)
    elif key == "bar_reload":
        more.shell("reload")
    elif key == "open":
        if val in OPEN:
            subprocess.Popen(OPEN[val], shell=True, creationflags=NOWIN)
    elif key == "restart_explorer":
        restart_explorer()
    elif key == "lock":
        u32.LockWorkStation()
    elif key == "hide_window":
        hide_window()
    elif key.startswith("mlt_"):
        return mlt_action(key, val)
    elif key == "setup_run":
        import settings_setup
        return settings_setup.run_setup(val, apply)
    else:
        r = moon.apply(key, val)
        if r is None:
            r = more.apply(key, val)
        if r is None:
            raise ValueError("unknown setting")
        return r
    return {}


# ---------------- Moonlight files (.mlt) ----------------
import mlt

MLT_PW = {}  # path -> password typed in the opener (kept in memory only, never written)


def _pending():
    return mlt.PENDING.read_text(encoding="utf-8").strip() if mlt.PENDING.exists() else ""


def mlt_action(key, val):
    p = _pending(); pw = MLT_PW.get(p)
    if key == "mlt_unlock":
        mlt.inspect(p, str(val)); MLT_PW[p] = str(val); return {"msg": "Unlocked"}
    if key == "mlt_install":
        r = mlt.install(str(val.get("path") or p), apply_fn=apply, apply_now=bool(val.get("apply", True)), password=MLT_PW.get(str(val.get("path") or p)))
        return {"msg": f"Installed {r['name']}" + (" and applied it" if r["applied"] else ""), **r}
    if key == "mlt_save_doc":
        np = val.get("new_password")
        r = mlt.save_document(p, str(val.get("text", "")), pw, np)
        if np is not None:
            MLT_PW[p] = np or None
        return r
    if key == "mlt_extract":
        out = mlt.extract(p, None, pw); subprocess.Popen(["explorer.exe", str(out)]); return {"msg": f"Extracted to Downloads\\{out.name}"}
    if key == "mlt_open_member":
        mlt.open_member(p, str(val), pw); return {"msg": f"Opening {Path(str(val)).name}"}
    if key == "mlt_run":
        return mlt.run_app(p, pw)
    if key == "mlt_apply":
        return mlt.apply(str(val), apply)
    if key == "mlt_remove":
        return mlt.remove(str(val))
    if key == "mlt_export":
        out = mlt.export_current(str(val.get("name") or "My look"), sys.modules[__name__], include_sounds=bool(val.get("sounds", True)))
        subprocess.Popen(["explorer.exe", "/select,", str(out)])
        return {"msg": f"Saved {out.name} to Documents", "path": str(out)}
    if key == "mlt_folder":
        mlt.PKGS.mkdir(parents=True, exist_ok=True); os.startfile(mlt.PKGS); return {}
    raise ValueError("unknown .mlt action")


def page_packages():
    starters = []
    for f in sorted((HERE / "themes").glob("*.mlt")):
        try:
            i = mlt.inspect(f); starters.append({"path": str(f), "id": i.get("id"), "name": i["name"], "description": i["description"]})
        except Exception:
            pass
    active = (mlt.ROOT / "active-theme.txt").read_text(encoding="utf-8").strip() if (mlt.ROOT / "active-theme.txt").exists() else ""
    return {"installed": mlt.installed(), "starters": starters, "active": active}


def page_mlt():
    p = _pending()
    try:
        return {"ok": True, **mlt.inspect(p, MLT_PW.get(p))}
    except mlt.NeedPassword as e:
        return {"ok": False, "need_password": True, "error": str(e), "file_name": Path(p).name}
    except Exception as e:
        return {"ok": False, "error": str(e), "file_name": Path(p).name if p else ""}


PAGES.update({"packages": page_packages, "mlt": page_mlt})
import settings_setup
PAGES["setup"] = settings_setup.page_setup


# ---------------- page cache: slow pages answer instantly ----------------
# Pages that ask PowerShell/WMI for data take 1-3 s. They are prefetched in the background, served from cache,
# and refreshed behind the scenes (stale-while-revalidate). Any change made in the app drops the cache.
import threading
TTL = {"overview": 30, "network": 20, "about": 600, "disks": 30, "firewall": 30, "tasks": 30, "accounts": 60, "logs": 60,
       "devices": 120, "services": 20, "fonts": 900, "apps": 120, "display": 20, "time": 300, "storage": 60, "sound": 60,
       "power": 30, "defaults": 60, "startup": 30, "rules": 5, "packages": 20}
KEEP = {"about", "fonts"}  # don't change when settings are applied
_cache, _lock, _busy = {}, threading.Lock(), set()


def _refresh(name):
    fn = PAGES.get(name)
    if not fn:
        return {}
    try:
        data = fn()
    except Exception as e:
        data = {"error": str(e)}
    with _lock:
        _cache[name] = (time.time(), data); _busy.discard(name)
    return data


def page_data(name):
    if name not in TTL:
        fn = PAGES.get(name)
        return fn() if fn else {}
    with _lock:
        hit = _cache.get(name)
    if hit and time.time() - hit[0] < TTL[name]:
        return hit[1]
    if hit:  # stale: answer now, refresh in the background
        with _lock:
            if name not in _busy:
                _busy.add(name); threading.Thread(target=_refresh, args=(name,), daemon=True).start()
        return hit[1]
    return _refresh(name)


def invalidate():
    with _lock:
        for k in [k for k in _cache if k not in KEEP]:
            _cache.pop(k, None)


def prefetch():
    for name in ("overview", "about", "network", "disks", "firewall", "apps", "devices", "fonts", "services", "tasks", "display", "time",
                 "storage", "accounts", "logs", "defaults", "sound", "power", "startup"):
        if name not in _cache:
            _refresh(name)
        time.sleep(0.2)


# ---------------- server ----------------
class H(BaseHTTPRequestHandler):
    token = ""

    def log_message(self, *a):
        pass

    def _host_ok(self):
        return self.headers.get("Host", "") in (f"127.0.0.1:{PORT}", f"localhost:{PORT}")

    def _send(self, code, body, ctype="application/json"):
        data = body if isinstance(body, bytes) else body.encode()
        self.send_response(code); self.send_header("Content-Type", ctype)
        self.send_header("Cache-Control", "no-store"); self.end_headers(); self.wfile.write(data)

    def do_GET(self):
        if not self._host_ok():
            return self._send(403, "{}")
        url = urlparse(self.path); q = parse_qs(url.query)
        if url.path == "/win":  # open/toggle a Moonlight window in the warm host (used by hotkeys and launchers)
            import winhost
            if not winhost.ACTIVE["on"]:
                return self._send(200, json.dumps({"host": False}))
            kind = q.get("w", [""])[0]
            page = re.sub(r"[^a-z]", "", q.get("page", [""])[0])
            try:
                r = toggle_settings(page) if kind == "settings" else open_popup(kind) if kind in POPUPS else "unknown"
            except Exception as e:
                r = f"error: {e}"
            return self._send(200, json.dumps({"host": True, "result": r}))
        if url.path == "/keys":  # read-only keybind cheatsheet (Super+/)
            import importlib, keys
            return self._send(200, importlib.reload(keys).render(), "text/html; charset=utf-8")
        if url.path in ("/favicon.png", "/favicon.ico"):
            return self._send(200, (HERE / "brand" / "moonlight-app-256.png").read_bytes(), "image/png")
        if url.path == "/logo.svg":
            return self._send(200, (HERE / "brand" / "moonlight.svg").read_bytes(), "image/svg+xml")
        if url.path == "/open":  # Moonlight opener for .mlt files
            page = (HERE / "mlt_open.html").read_text(encoding="utf-8").replace("__TOKEN__", self.token)
            return self._send(200, page, "text/html; charset=utf-8")
        if url.path == "/power":  # Super+Escape power menu
            who = f"{os.environ.get('USERNAME', '')}@{os.environ.get('COMPUTERNAME', '').lower()}"
            page = (HERE / "power.html").read_text(encoding="utf-8").replace("__TOKEN__", self.token).replace("__USER__", who)
            return self._send(200, page, "text/html; charset=utf-8")
        if url.path.startswith("/api/") or url.path == "/img":
            if self.headers.get("X-Token") != self.token and q.get("t", [""])[0] != self.token:
                return self._send(403, "{}")
        if url.path == "/api/page":
            return self._send(200, json.dumps(page_data(q.get("p", [""])[0])))
        if url.path == "/api/goto":  # page requested by a second launch (settings_app.py --page X)
            p = GOTO.read_text(encoding="utf-8").strip() if GOTO.exists() else ""
            GOTO.unlink(missing_ok=True)
            return self._send(200, json.dumps({"page": p}))
        if url.path == "/api/mlt-icon":  # preview image inside the pending .mlt
            try:
                with mlt.open_zip(_pending(), MLT_PW.get(_pending())) as z:
                    name = next(n for n in ("icon.png", "preview.png") if n in z.namelist())
                    return self._send(200, z.read(name), "image/png")
            except Exception:
                return self._send(404, "{}")
        if url.path == "/api/pkg-icon":
            pid = re.sub(r"[^a-z0-9._-]", "", q.get("id", [""])[0])
            for n in ("icon.png", "preview.png"):
                f = mlt.PKGS / pid / n
                if pid and f.is_file():
                    return self._send(200, f.read_bytes(), "image/png")
            return self._send(404, "{}")
        if url.path == "/api/live":
            return self._send(200, json.dumps(live()))
        if url.path == "/img":
            p = Path(q.get("path", [""])[0]).resolve()
            thumb = p.parent / ".thumbs" / p.name
            if PICS.resolve() in p.parents and thumb.is_file():
                return self._send(200, thumb.read_bytes(), "image/png")
            if PICS.resolve() in p.parents and p.is_file():
                return self._send(200, p.read_bytes(), mimetypes.guess_type(p.name)[0] or "image/png")
            return self._send(404, "{}")
        page = (HERE / "settings_ui.html").read_text(encoding="utf-8").replace("__TOKEN__", self.token)
        self._send(200, page, "text/html; charset=utf-8")

    def do_POST(self):
        if not self._host_ok() or self.headers.get("X-Token") != self.token:
            return self._send(403, "{}")
        try:
            body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
            res = apply(body["key"], body["value"]) or {}
            invalidate()
            self._send(200, json.dumps(res))
        except Exception as e:
            self._send(400, json.dumps({"error": str(e)}))


TITLE = "Moonlight Settings"
u32.FindWindowW.restype = wintypes.HWND


def panel_rect():
    """Centered on the monitor under the mouse, like a Noctalia panel."""
    import overlay
    _, wa = overlay.monitor_under_mouse()
    mw, mh = wa.right - wa.left, wa.bottom - wa.top
    w, h = min(1240, int(mw * 0.66)), min(820, int(mh * 0.78))
    return wa.left + (mw - w) // 2, wa.top + (mh - h) // 2, w, h


def force_foreground(hwnd):
    u32.keybd_event(0xE8, 0, 0, 0); u32.keybd_event(0xE8, 0, 2, 0)  # an unused key: lets us take the foreground (a lone Alt would arm the menu and eat the next Esc)
    u32.SetForegroundWindow(hwnd)


def float_window(x, y, w, h):
    """Wait for our window and place it. komorebi's ignore rules keep it floating from the first frame."""
    def work():
        for _ in range(300):
            hwnd = u32.FindWindowW(None, TITLE)
            if hwnd:
                try:
                    import aumid
                    aumid.tag(hwnd)  # own app identity -> moon icon in the bar's dock (moonwin.py sets it from birth)
                except Exception:
                    pass
                u32.SetWindowPos(hwnd, None, x, y, w, h, 0x0004 | 0x0040)
                force_foreground(hwnd)
                try:
                    import overlay
                    overlay.keep_icon(hwnd, 6)
                except Exception:
                    pass
                return
            time.sleep(0.03)
    import threading
    t = threading.Thread(target=work, daemon=True); t.start()
    return t


def hide_window():
    hwnd = u32.FindWindowW(None, TITLE)
    if hwnd:
        u32.ShowWindow(hwnd, 0)  # SW_HIDE: reopening is instant
        HIDDEN_AT["t"] = time.time()


def esc_settings(win):
    """Esc caught by the window: let the page use it first (close a dialog, clear the search), else hide."""
    import threading
    res = {}

    def ask():
        try:
            res["busy"] = win.evaluate_js("(()=>{if(document.querySelector('.modal'))return 1;const q=document.getElementById('q');"
                                          "if(q&&document.activeElement===q&&q.value){q.value='';q.dispatchEvent(new Event('input'));return 1}return 0})()")
        except Exception:
            res["busy"] = 0
    t = threading.Thread(target=ask, daemon=True); t.start(); t.join(0.25)  # never let a busy page delay the hide
    if not res.get("busy"):
        hide_window()


def esc_opener(win):
    """Esc closes the .mlt opener, unless a document there has unsaved edits (same rule as the page)."""
    import threading
    res = {}

    def ask():
        try:
            res["keep"] = win.evaluate_js("(()=>typeof D!=='undefined'&&D&&D.type==='document'&&typeof dirty!=='undefined'&&dirty?1:0)()")
        except Exception:
            res["keep"] = 0
    t = threading.Thread(target=ask, daemon=True); t.start(); t.join(0.25)
    if not res.get("keep"):
        win.destroy()


HIDDEN_AT = {"t": None}


def reaper():
    """A hidden settings window is closed after 3 minutes so it doesn't sit in RAM."""
    while True:
        time.sleep(30)
        hwnd = u32.FindWindowW(None, TITLE)
        if hwnd and not u32.IsWindowVisible(hwnd):
            if HIDDEN_AT["t"] is None:
                HIDDEN_AT["t"] = time.time()
            elif time.time() - HIDDEN_AT["t"] > 180:
                u32.PostMessageW(hwnd, 0x0010, 0, 0); HIDDEN_AT["t"] = None
        else:
            HIDDEN_AT["t"] = None


GOTO = Path(os.environ.get("LOCALAPPDATA", HOME)) / "HyprSettings" / "goto.txt"


def want_page():
    a = sys.argv
    return re.sub(r"[^a-z]", "", a[a.index("--page") + 1].lower()) if "--page" in a and a.index("--page") + 1 < len(a) else ""


def open_window(page=""):
    page = page or want_page()
    url = f"http://127.0.0.1:{PORT}/" + (f"#{page}" if page else "")
    import winhost
    if winhost.ACTIVE["on"]:  # warm in-process host: opens almost instantly
        x, y, w, h = panel_rect()
        winhost.open(url, TITLE, x, y, w, h)
        return None
    import importlib.util
    if importlib.util.find_spec("webview"):  # Moonlight's own window: moon icon + identity from the first frame
        x, y, w, h = panel_rect()
        subprocess.Popen([str(next((p for p in (Path(sys.executable).with_name("moonlight.exe"), Path(sys.executable).with_name("pythonw.exe")) if p.exists()))), str(HERE / "moonwin.py"), url, TITLE, str(x), str(y), str(w), str(h)],
                         creationflags=NOWIN)
        return float_window(x, y, w, h)
    for exe in (r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"):
        if os.path.exists(exe):
            x, y, w, h = panel_rect()
            subprocess.Popen([exe, f"--app={url}", f"--window-size={w},{h}", f"--window-position={x},{y}", "--force-dark-mode", "--disable-extensions", "--disable-sync", "--no-first-run", "--no-default-browser-check", "--disable-background-networking", "--disable-component-update", "--disable-default-apps", "--renderer-process-limit=2", "--disable-breakpad", "--disable-features=msEdgeShopping,EdgeCollections,msEdgeSidebarV2,Translate,MediaRouter,OptimizationHints,msUndersideButton", 
                              f"--user-data-dir={Path(os.environ.get('LOCALAPPDATA', HOME)) / 'HyprSettings'}"])
            return float_window(x, y, w, h)
    os.startfile(url)


def toggle_settings(page=""):
    hwnd = u32.FindWindowW(None, TITLE)
    if hwnd:
        if page:
            GOTO.parent.mkdir(parents=True, exist_ok=True); GOTO.write_text(page, encoding="utf-8")
        elif u32.IsWindowVisible(hwnd) and u32.GetForegroundWindow() == hwnd:
            u32.ShowWindow(hwnd, 0); HIDDEN_AT["t"] = time.time(); return "hidden"
        x, y, w, h = panel_rect()
        u32.SetWindowPos(hwnd, None, x, y, w, h, 0x0004 | 0x0040)
        u32.ShowWindow(hwnd, 5); force_foreground(hwnd); return "shown"
    open_window(page); return "opened"


POPUPS = {"keys": ("Moonlight Keys", "keys", (1220, 760), False), "power": ("Moonlight Power", "power", None, True),
          "opener": ("Moonlight Opener", "open", (900, 720), False)}


def open_popup(kind):
    import overlay, winhost
    title, route, size, full = POPUPS[kind]
    hwnd = u32.FindWindowW(None, title)
    if hwnd:
        u32.PostMessageW(hwnd, 0x0010, 0, 0)
        if kind != "opener":
            return "closed"  # toggle, like Hyprland binds
        for _ in range(50):
            if not u32.FindWindowW(None, title):
                break
            time.sleep(0.02)
    mon, work = overlay.monitor_under_mouse()
    if full:
        x, y, w, h = mon.left, mon.top, mon.right - mon.left, mon.bottom - mon.top
    else:
        mw, mh = work.right - work.left, work.bottom - work.top
        w, h = min(size[0], int(mw * 0.8)), min(size[1], int(mh * 0.8))
        x, y = work.left + (mw - w) // 2, work.top + (mh - h) // 2
    winhost.open(f"http://127.0.0.1:{PORT}/{route}", title, x, y, w, h, frameless=full, ontop=full)
    return "opened"


class ExclusiveServer(ThreadingHTTPServer):
    """Python's server allows address reuse, which on Windows lets a SECOND copy bind the same port and run in
    parallel. Exclusive binding makes a second launch fail fast, so it asks the running one to open the window."""
    allow_reuse_address = False

    def server_bind(self):
        import socket
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()


def main():
    try:
        srv = ExclusiveServer(("127.0.0.1", PORT), H)
    except OSError:  # server already running: ask its warm window host first (instant)
        try:
            import urllib.request
            page = want_page()
            r = json.loads(urllib.request.urlopen(f"http://127.0.0.1:{PORT}/win?w=settings" + (f"&page={page}" if page else ""), timeout=3).read())
            if r.get("host"):
                return
        except Exception:
            pass
        hwnd = u32.FindWindowW(None, TITLE)
        if hwnd:  # already open (maybe hidden): toggle it, instantly
            if want_page():
                GOTO.parent.mkdir(parents=True, exist_ok=True); GOTO.write_text(want_page(), encoding="utf-8")
            elif u32.IsWindowVisible(hwnd) and u32.GetForegroundWindow() == hwnd:
                u32.ShowWindow(hwnd, 0); return  # Super+Z again hides it
            x, y, w, h = panel_rect()
            u32.SetWindowPos(hwnd, None, x, y, w, h, 0x0004 | 0x0040)
            u32.ShowWindow(hwnd, 5); force_foreground(hwnd); return
        t = open_window()
        if t:
            t.join(timeout=12)
        return
    moon = Path(sys.executable).with_name("moonlight.exe")
    if moon.exists() and Path(sys.executable).name.lower() != "moonlight.exe":
        # Become the server as moonlight.exe (pythonw with the moon icon), so the dock shows the moon from
        # the very first frame of every Moonlight window. Built by make_exe.py.
        srv.server_close()
        si = subprocess.STARTUPINFO(); si.dwFlags |= 1; si.wShowWindow = 4  # USESHOWWINDOW, SW_SHOWNOACTIVATE: never takes focus
        subprocess.Popen([str(moon), str(Path(__file__).resolve()), *sys.argv[1:]], creationflags=NOWIN, startupinfo=si)
        return
    H.token = secrets.token_urlsafe(24)
    if sys.stdout is None:  # pythonw: no console. Libraries that print must not crash the server.
        log = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "settings.log"
        log.parent.mkdir(parents=True, exist_ok=True)
        sys.stdout = sys.stderr = open(log, "w", encoding="utf-8", buffering=1)
    import threading
    threading.Thread(target=reaper, daemon=True).start()
    threading.Thread(target=prefetch, daemon=True).start()
    import winhost
    winhost.ON_ESC[TITLE] = esc_settings  # Esc hides Settings (instant to bring back), pop-ups close
    winhost.ON_ESC["Moonlight Opener"] = esc_opener
    if winhost.available():  # GUI loop on the main thread, web server beside it
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        winhost.run(None if "--no-window" in sys.argv else open_window)
        return
    if "--no-window" not in sys.argv:
        open_window()
    srv.serve_forever()


if __name__ == "__main__":
    main()
