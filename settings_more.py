"""Extra pages for Moonlight Settings: keybind editor, Control Panel, environment, devices, display, time & region,
fonts, services, File Explorer, sound scheme. Everything is per-user (HKCU / user32), no admin."""
import ctypes, json, os, re, shutil, subprocess, sys, time, winreg
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).resolve().parent
HOME = Path.home()
WHKD = HOME / ".config" / "whkdrc"
NOWIN = 0x08000000
u32 = ctypes.windll.user32
PYW = Path(sys.executable).with_name("pythonw.exe")


def _run(cmd, timeout=25):
    try:
        return subprocess.run(cmd, capture_output=True, text=True, creationflags=NOWIN, shell=isinstance(cmd, str), timeout=timeout).stdout
    except Exception:
        return ""


def _ps_json(script):
    out = _run(["powershell", "-NoProfile", "-Command", script + " | ConvertTo-Json -Depth 3 -Compress"], timeout=40)
    try:
        v = json.loads(out) if out.strip() else []
        return v if isinstance(v, list) else [v]
    except Exception:
        return []


def _rget(path, name, default=None, hive=winreg.HKEY_CURRENT_USER):
    try:
        with winreg.OpenKey(hive, path) as k:
            return winreg.QueryValueEx(k, name)[0]
    except OSError:
        return default


def _rset(path, name, value, kind=winreg.REG_DWORD):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, path) as k:
        winreg.SetValueEx(k, name, 0, kind, value)


def _rdel_tree(path):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path, 0, winreg.KEY_ALL_ACCESS) as k:
            while True:
                try:
                    sub = winreg.EnumKey(k, 0)
                except OSError:
                    break
                _rdel_tree(path + "\\" + sub)
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, path)
    except OSError:
        pass


def _broadcast(area):
    u32.SendMessageTimeoutW(0xFFFF, 0x001A, 0, area, 2, 1000, None)


# =============================== keybinds ===============================
def _app(exe_args):
    return exe_args


# whkd runs these with cmd (starts in ~20 ms; PowerShell took ~500 ms per keypress)
_PYW = '"%LOCALAPPDATA%\\Programs\\Python\\Python313\\pythonw.exe"'


def _key(vk):
    return f'{_PYW} -c "import ctypes;u=ctypes.windll.user32;u.keybd_event({vk},0,0,0);u.keybd_event({vk},0,2,0)"'


ACTIONS = [
    # (id, group, label, command)
    ("term", "Apps", "Terminal", 'start "" wt'),
    ("term_float", "Apps", "Floating terminal", 'start "" wt -w new --title "Floating Terminal" --suppressApplicationTitle --size 110,30'),
    ("files", "Apps", "File manager (Arke)", "moonlight files"),
    ("explorer", "Apps", "File Explorer", 'start "" explorer'),
    ("yazi", "Apps", "yazi (terminal files)", 'start "" wt yazi'),
    ("browser", "Apps", "Default web browser", "moonlight browser"),
    ("wallpapers", "Apps", "Wallpaper finder", "moonlight wallpapers"),
    ("launcher", "Apps", "App launcher", "moonlight launcher"),
    ("settings", "Apps", "Moonlight Settings", "moonlight settings"),
    ("cheatsheet", "Apps", "Keybind cheatsheet", "moonlight keys"),
    ("power", "Apps", "Power menu", "moonlight power"),
    ("notifications", "Apps", "Notification center", "moonlight notifications"),
    ("dnd", "Apps", "Silent mode (do not disturb) on / off", "moonlight dnd"),
    ("taskmgr", "Apps", "Task Manager", 'start "" taskmgr'),
    ("snip", "Apps", "Screenshot (snip)", 'start "" ms-screenclip:'),
    ("code", "Apps", "VS Code", 'start /b "" code'),
    ("notepad", "Apps", "Notepad", 'start "" notepad'),
    ("winsettings", "Apps", "Windows Settings", 'start "" ms-settings:'),
    ("lock", "System", "Lock screen", "rundll32.exe user32.dll,LockWorkStation"),
    ("play", "Media", "Play / pause", _key(179)),
    ("next", "Media", "Next track", _key(176)),
    ("prev", "Media", "Previous track", _key(177)),
    ("volup", "Media", "Volume up", _key(175)),
    ("voldown", "Media", "Volume down", _key(174)),
    ("mute", "Media", "Mute", _key(173)),
    ("close", "Window", "Close window under the mouse", "moonlight close"),
    ("minimize", "Window", "Minimize", "komorebic minimize"),
    ("float", "Window", "Toggle floating", "komorebic toggle-float"),
    ("monocle", "Window", "Fullscreen (monocle)", "komorebic toggle-monocle"),
    ("maximize", "Window", "Maximize / fullscreen", "komorebic toggle-maximize"),
    ("promote", "Window", "Promote to main", "komorebic promote"),
    ("layout", "Layout", "Next layout", "komorebic cycle-layout next"),
    ("flip", "Layout", "Flip layout", "komorebic flip-layout horizontal"),
    ("retile", "Layout", "Retile", "komorebic retile"),
    ("pause", "Layout", "Pause tiling", "komorebic toggle-pause"),
    ("reload", "Layout", "Reload keybinds + tiling config", "moonlight reload"),
    ("quit", "Layout", "Tiling on / off", "moonlight tiling toggle"),
    ("cyclefocus", "Focus", "Cycle focus", "komorebic cycle-focus next"),
    ("monitor", "Focus", "Next monitor", "komorebic cycle-monitor next"),
    ("tomonitor", "Focus", "Send window to next monitor", "komorebic cycle-move-to-monitor next"),
    ("wsprev", "Workspaces", "Previous workspace", "komorebic cycle-workspace previous"),
    ("wsnext", "Workspaces", "Next workspace", "komorebic cycle-workspace next"),
    ("none", "Other", "Do nothing (block Windows shortcut)", "rem"),
]
for _d in ("left", "down", "up", "right"):
    ACTIONS += [(f"focus_{_d}", "Focus", f"Focus {_d}", f"komorebic focus {_d}"),
                (f"move_{_d}", "Move", f"Move window {_d}", f"komorebic move {_d}")]
for _ax, _dir, _lbl in (("horizontal", "increase", "Wider"), ("horizontal", "decrease", "Narrower"), ("vertical", "increase", "Taller"), ("vertical", "decrease", "Shorter")):
    ACTIONS.append((f"resize_{_ax}_{_dir}", "Resize", _lbl, f"komorebic resize-axis {_ax} {_dir}"))
for _i in range(9):
    ACTIONS += [(f"ws{_i}", "Workspaces", f"Go to workspace {_i + 1}", f"komorebic focus-workspace {_i}"),
                (f"tows{_i}", "Workspaces", f"Send window to workspace {_i + 1}", f"komorebic move-to-workspace {_i}")]
_BY_CMD = {a[3]: a[0] for a in ACTIONS}
_LOOSE = [(r"settings_app|moonlight settings", "settings"), (r"keys\.py|moonlight keys", "cheatsheet"), (r"power\.py|moonlight power", "power"), (r"Flow\.Launcher|moonlight launcher", "launcher"),
          (r"ms-settings", "winsettings"), (r"\byazi\b", "yazi"), (r"Floating Terminal", "term_float"), (r"https?:|moonlight browser", "browser"), (r"moonlight files", "files"),
          (r"^(\$null|rem)$", "none"), (r"keybd_event\(179", "play")]


def _match_action(cmd):
    if cmd in _BY_CMD:
        return _BY_CMD[cmd]
    for pat, aid in _LOOSE:
        if re.search(pat, cmd):
            return aid
    return "custom"


def page_keys():
    t = WHKD.read_text(encoding="utf-8") if WHKD.exists() else ""
    binds, section = [], "Keys"
    for line in t.splitlines():
        s = line.strip()
        m = re.match(r"#\s*-+\s*(.+?)\s*-+\s*$", s)
        if m:
            section = m.group(1); continue
        if not s or s.startswith(("#", ".")) or ":" not in s:
            continue
        k, c = (x.strip() for x in s.split(":", 1))
        binds.append({"keys": re.sub(r"\s*\+\s*", " + ", k.lower()), "cmd": c, "action": _match_action(c), "section": section})
    return {"binds": binds, "actions": [{"id": a[0], "group": a[1], "label": a[2], "cmd": a[3]} for a in ACTIONS], "raw": t}


_KEY_OK = re.compile(r"^(win|ctrl|shift|alt)( \+ (win|ctrl|shift|alt))* \+ [a-z0-9_]+$|^[a-z0-9_]+$")


SHELL = HERE / "bin" / "moonlight-shell.exe"


def shell(action):
    """Tell the running Moonlight shell to do something (it reads keybinds, flags and pins live)."""
    if SHELL.exists():
        subprocess.Popen([str(SHELL), *str(action).split()], creationflags=NOWIN)


def _restart_whkd():
    shell("reload")   # the shell watches the keybind file too; this just makes it immediate


def save_keys(binds):
    seen, sections = set(), {}
    for b in binds:
        keys = re.sub(r"\s*\+\s*", " + ", str(b["keys"]).strip().lower())
        cmd = str(b["cmd"]).strip().replace("\n", " ")
        if not keys or not cmd:
            continue
        if not _KEY_OK.match(keys):
            raise ValueError(f"bad key combo: {keys}")
        if keys in seen:
            raise ValueError(f"{keys} is bound twice")
        seen.add(keys)
        sections.setdefault(str(b.get("section") or "Custom"), []).append(f"{keys} : {cmd}")
    out = ["# Moonlight keybinds (edited by Moonlight Settings > Keybinds)", ".shell cmd", ""]
    for name, lines in sections.items():
        out += [f"# ---- {name} ----", *lines, ""]
    WHKD.write_text("\n".join(out), encoding="utf-8")
    proj = HERE / "whkdrc"
    if proj.exists():
        proj.write_text("\n".join(out), encoding="utf-8")
    _restart_whkd()
    return {"msg": f"Saved {len(seen)} keybinds"}


# =============================== Control Panel ===============================
CPL = [  # id, group, label, command
    ("programs", "Apps", "Programs and Features", "control.exe appwiz.cpl"),
    ("features", "Apps", "Windows Features", "optionalfeatures.exe"),
    ("defaults", "Apps", "Default Programs", "control.exe /name Microsoft.DefaultPrograms"),
    ("autoplay", "Apps", "AutoPlay", "control.exe /name Microsoft.AutoPlay"),
    ("sound", "Hardware", "Sound devices", "control.exe mmsys.cpl"),
    ("mouse", "Hardware", "Mouse", "control.exe main.cpl"),
    ("keyboard", "Hardware", "Keyboard", "control.exe keyboard"),
    ("printers", "Hardware", "Devices and Printers", "control.exe printers"),
    ("devmgr", "Hardware", "Device Manager", "devmgmt.msc"),
    ("joy", "Hardware", "Game Controllers", "control.exe joy.cpl"),
    ("color", "Hardware", "Color Management", "colorcpl.exe"),
    ("power", "Hardware", "Power Options", "control.exe powercfg.cpl"),
    ("mobility", "Hardware", "Mobility Center", "mblctr.exe"),
    ("network", "Network", "Network Connections", "control.exe ncpa.cpl"),
    ("netcenter", "Network", "Network and Sharing Center", "control.exe /name Microsoft.NetworkAndSharingCenter"),
    ("inet", "Network", "Internet Options", "control.exe inetcpl.cpl"),
    ("firewall", "Network", "Windows Firewall", "control.exe firewall.cpl"),
    ("system", "System", "System Properties", "SystemPropertiesAdvanced.exe"),
    ("sysname", "System", "Computer Name", "SystemPropertiesComputerName.exe"),
    ("perf", "System", "Performance Options", "SystemPropertiesPerformance.exe"),
    ("protect", "System", "System Protection / Restore", "SystemPropertiesProtection.exe"),
    ("remote", "System", "Remote Settings", "SystemPropertiesRemote.exe"),
    ("envvars", "System", "Environment Variables", "rundll32.exe sysdm.cpl,EditEnvironmentVariables"),
    ("msinfo", "System", "System Information", "msinfo32.exe"),
    ("dxdiag", "System", "DirectX Diagnostics", "dxdiag.exe"),
    ("recovery", "System", "Recovery", "control.exe /name Microsoft.Recovery"),
    ("security", "System", "Security and Maintenance", "control.exe wscui.cpl"),
    ("tools", "Admin tools", "Windows Tools", "control.exe admintools"),
    ("compmgmt", "Admin tools", "Computer Management", "compmgmt.msc"),
    ("disk", "Admin tools", "Disk Management", "diskmgmt.msc"),
    ("services", "Admin tools", "Services", "services.msc"),
    ("events", "Admin tools", "Event Viewer", "eventvwr.msc"),
    ("tasks", "Admin tools", "Task Scheduler", "taskschd.msc"),
    ("perfmon", "Admin tools", "Performance Monitor", "perfmon.msc"),
    ("resmon", "Admin tools", "Resource Monitor", "resmon.exe"),
    ("reliability", "Admin tools", "Reliability Monitor", "perfmon.exe /rel"),
    ("cleanup", "Admin tools", "Disk Cleanup", "cleanmgr.exe"),
    ("defrag", "Admin tools", "Optimize Drives", "dfrgui.exe"),
    ("memtest", "Admin tools", "Memory Diagnostic", "MdSched.exe"),
    ("regedit", "Admin tools", "Registry Editor", "regedit.exe"),
    ("users", "Accounts", "User Accounts", "control.exe /name Microsoft.UserAccounts"),
    ("creds", "Accounts", "Credential Manager", "control.exe /name Microsoft.CredentialManager"),
    ("netplwiz", "Accounts", "Advanced User Accounts", "netplwiz.exe"),
    ("time", "Region", "Date and Time", "control.exe timedate.cpl"),
    ("region", "Region", "Region", "control.exe intl.cpl"),
    ("speech", "Region", "Speech", "control.exe /name Microsoft.SpeechRecognition"),
    ("fonts", "Appearance", "Fonts folder", "control.exe fonts"),
    ("folders", "Appearance", "File Explorer Options", "control.exe folders"),
    ("access", "Appearance", "Ease of Access Center", "control.exe access.cpl"),
    ("indexing", "Appearance", "Indexing Options", "control.exe /name Microsoft.IndexingOptions"),
    ("history", "Files", "File History", "control.exe /name Microsoft.FileHistory"),
    ("sync", "Files", "Sync Center", "control.exe /name Microsoft.SyncCenter"),
    ("charmap", "Files", "Character Map", "charmap.exe"),
    ("control", "Files", "Classic Control Panel", "control.exe"),
    ("godmode", "Files", "All Tasks (God Mode)", "explorer.exe shell:::{ED7BA470-8E54-465E-825C-99712043E01C}"),
]
_CPL = {c[0]: c[3] for c in CPL}


# Control Panel tiles that open a Moonlight page instead of the Windows applet
CPL_PAGE = {"programs": "apps", "defaults": "defaults", "autoplay": "advanced", "sound": "sound", "mouse": "input", "keyboard": "input",
            "printers": "devices", "devmgr": "devices", "joy": "devices", "color": "display", "power": "power", "mobility": "power",
            "network": "network", "netcenter": "network", "inet": "advanced", "firewall": "firewall", "system": "about", "sysname": "about",
            "perf": "about", "protect": "about", "envvars": "env", "msinfo": "about", "dxdiag": "about", "recovery": "about",
            "security": "privacy", "compmgmt": "about", "disk": "disks", "services": "services", "events": "logs", "tasks": "tasks",
            "perfmon": "overview", "resmon": "overview", "reliability": "logs", "cleanup": "storage", "defrag": "disks",
            "users": "accounts", "creds": "accounts", "netplwiz": "accounts", "time": "time", "region": "time", "fonts": "fonts",
            "folders": "explorer", "access": "advanced"}


def page_controlpanel():
    return {"items": [{"id": c[0], "group": c[1], "label": c[2], "page": CPL_PAGE.get(c[0], "")} for c in CPL]}


# =============================== environment ===============================
ENV = r"Environment"
SYSENV = r"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"


def _env_list(hive, path):
    out = []
    try:
        with winreg.OpenKey(hive, path) as k:
            i = 0
            while True:
                n, v, t = winreg.EnumValue(k, i); i += 1
                out.append({"name": n, "value": str(v), "expand": t == winreg.REG_EXPAND_SZ})
    except OSError:
        pass
    return sorted(out, key=lambda e: e["name"].lower())


def page_env():
    user = _env_list(winreg.HKEY_CURRENT_USER, ENV)
    path = next((e["value"] for e in user if e["name"].lower() == "path"), "")
    return {"user": [e for e in user if e["name"].lower() != "path"], "path": [p for p in path.split(";") if p],
            "system": _env_list(winreg.HKEY_LOCAL_MACHINE, SYSENV)}


def env_set(name, value):
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_()]*", name or ""):
        raise ValueError("bad variable name")
    _rset(ENV, name, value, winreg.REG_EXPAND_SZ if "%" in value else winreg.REG_SZ); _broadcast("Environment")


def env_del(name):
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, ENV, 0, winreg.KEY_SET_VALUE) as k:
        winreg.DeleteValue(k, name)
    _broadcast("Environment")


def path_set(entries):
    clean = [str(e).strip() for e in entries if str(e).strip() and ";" not in str(e)]
    _rset(ENV, "Path", ";".join(clean), winreg.REG_EXPAND_SZ); _broadcast("Environment")


# =============================== devices / services / fonts ===============================
def page_devices():
    devs = _ps_json("Get-PnpDevice -PresentOnly | Where-Object Class | Select-Object Class,FriendlyName,Status")
    groups = {}
    for d in devs:
        if d.get("FriendlyName"):
            groups.setdefault(d.get("Class") or "Other", []).append({"name": d["FriendlyName"], "ok": d.get("Status") == "OK"})
    return {"groups": [{"cls": k, "items": sorted(v, key=lambda x: x["name"])} for k, v in sorted(groups.items())]}


def page_services():
    svc = _ps_json("Get-Service | Select-Object Name,DisplayName,@{n='St';e={[string]$_.Status}},@{n='Start';e={[string]$_.StartType}}")
    return {"items": sorted(({"name": s["Name"], "label": s["DisplayName"], "running": s["St"] == "Running", "start": s["Start"]} for s in svc), key=lambda s: s["label"].lower())}


def page_fonts():
    fams = set()
    for hive in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
        try:
            with winreg.OpenKey(hive, r"Software\Microsoft\Windows NT\CurrentVersion\Fonts") as k:
                i = 0
                while True:
                    n = winreg.EnumValue(k, i)[0]; i += 1
                    n = re.sub(r"\s*\((TrueType|OpenType|All res)\)$", "", n)
                    for part in n.split(" & "):
                        fam = re.sub(r"\s+(Bold Italic|Bold|Italic|Light|Semilight|Semibold|SemiBold|Black|Regular|Medium|ExtraLight|Thin|Oblique|Condensed|Heavy|ExtraBold|Variable.*)+$", "", part.strip())
                        if fam:
                            fams.add(fam)
        except OSError:
            pass
    return {"fonts": sorted(fams, key=str.lower)}


# =============================== display ===============================
class DEVMODE(ctypes.Structure):
    _fields_ = [("dmDeviceName", wintypes.WCHAR * 32), ("dmSpecVersion", wintypes.WORD), ("dmDriverVersion", wintypes.WORD),
                ("dmSize", wintypes.WORD), ("dmDriverExtra", wintypes.WORD), ("dmFields", wintypes.DWORD),
                ("dmPositionX", wintypes.LONG), ("dmPositionY", wintypes.LONG), ("dmDisplayOrientation", wintypes.DWORD),
                ("dmDisplayFixedOutput", wintypes.DWORD), ("dmColor", ctypes.c_short), ("dmDuplex", ctypes.c_short),
                ("dmYResolution", ctypes.c_short), ("dmTTOption", ctypes.c_short), ("dmCollate", ctypes.c_short),
                ("dmFormName", wintypes.WCHAR * 32), ("dmLogPixels", wintypes.WORD), ("dmBitsPerPel", wintypes.DWORD),
                ("dmPelsWidth", wintypes.DWORD), ("dmPelsHeight", wintypes.DWORD), ("dmDisplayFlags", wintypes.DWORD),
                ("dmDisplayFrequency", wintypes.DWORD), ("dmICMMethod", wintypes.DWORD), ("dmICMIntent", wintypes.DWORD),
                ("dmMediaType", wintypes.DWORD), ("dmDitherType", wintypes.DWORD), ("dmReserved1", wintypes.DWORD),
                ("dmReserved2", wintypes.DWORD), ("dmPanningWidth", wintypes.DWORD), ("dmPanningHeight", wintypes.DWORD)]


class DISPLAY_DEVICE(ctypes.Structure):
    _fields_ = [("cb", wintypes.DWORD), ("DeviceName", wintypes.WCHAR * 32), ("DeviceString", wintypes.WCHAR * 128),
                ("StateFlags", wintypes.DWORD), ("DeviceID", wintypes.WCHAR * 128), ("DeviceKey", wintypes.WCHAR * 128)]


def page_display():
    mons, i = [], 0
    while True:
        dd = DISPLAY_DEVICE(); dd.cb = ctypes.sizeof(dd)
        if not u32.EnumDisplayDevicesW(None, i, ctypes.byref(dd), 0):
            break
        i += 1
        if not dd.StateFlags & 1:  # attached to desktop
            continue
        cur = DEVMODE(); cur.dmSize = ctypes.sizeof(DEVMODE)
        u32.EnumDisplaySettingsW(dd.DeviceName, -1, ctypes.byref(cur))
        modes, j = set(), 0
        while True:
            m = DEVMODE(); m.dmSize = ctypes.sizeof(DEVMODE)
            if not u32.EnumDisplaySettingsW(dd.DeviceName, j, ctypes.byref(m)):
                break
            j += 1
            if m.dmBitsPerPel == 32 and m.dmPelsWidth >= 800:
                modes.add((m.dmPelsWidth, m.dmPelsHeight, m.dmDisplayFrequency))
        mon = DISPLAY_DEVICE(); mon.cb = ctypes.sizeof(mon); u32.EnumDisplayDevicesW(dd.DeviceName, 0, ctypes.byref(mon), 0)
        mons.append({"device": dd.DeviceName, "gpu": dd.DeviceString, "name": mon.DeviceString or dd.DeviceName,
                     "primary": bool(dd.StateFlags & 4), "w": cur.dmPelsWidth, "h": cur.dmPelsHeight, "hz": cur.dmDisplayFrequency,
                     "x": cur.dmPositionX, "y": cur.dmPositionY,
                     "res": sorted({f"{w}x{h}" for w, h, _ in modes}, key=lambda r: -int(r.split("x")[0]) * int(r.split("x")[1])),
                     "rates": sorted({hz for w, h, hz in modes if w == cur.dmPelsWidth and h == cur.dmPelsHeight}, reverse=True)})
    return {"monitors": mons}


def set_display_mode(device, w, h, hz):
    dm = DEVMODE(); dm.dmSize = ctypes.sizeof(DEVMODE)
    if not u32.EnumDisplaySettingsW(device, -1, ctypes.byref(dm)):
        raise ValueError("unknown display")
    dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency = int(w), int(h), int(hz)
    dm.dmFields = 0x80000 | 0x100000 | 0x400000
    if u32.ChangeDisplaySettingsExW(device, ctypes.byref(dm), None, 2, None) != 0:  # CDS_TEST
        raise ValueError("display can't do that mode")
    r = u32.ChangeDisplaySettingsExW(device, ctypes.byref(dm), None, 1, None)  # CDS_UPDATEREGISTRY
    if r != 0:
        raise ValueError(f"mode change failed ({r})")


# =============================== time & region ===============================
INTL = r"Control Panel\International"


def page_time():
    zones = []
    lines = [l.strip() for l in _run("tzutil /l").splitlines()]
    for a, b in zip(lines, lines[1:]):
        if a.startswith("(UTC") and b and not b.startswith("(UTC"):
            zones.append({"id": b, "label": a})
    return {"tz": _run("tzutil /g").strip(), "zones": zones,
            "clock24": "H" in (_rget(INTL, "sShortTime", "h:mm tt") or ""),
            "first_day": _rget(INTL, "iFirstDayOfWeek", "6"), "date_fmt": _rget(INTL, "sShortDate", "M/d/yyyy"),
            "now": time.strftime("%A %d %B %Y, %H:%M")}


BAR_CLOCK = {True: ('"{%H:%M}"', '"{%A, %B %#d  %H:%M:%S}"'), False: ('"{%#I:%M %p}"', '"{%A, %B %#d  %#I:%M:%S %p}"')}


def set_bar_clock(h24):
    """The bar's clock follows the 12/24-hour setting (the shell watches this switch file)."""
    f = Path(os.environ.get("LOCALAPPDATA", HOME)) / "Moonlight" / "clock-24h"
    f.parent.mkdir(parents=True, exist_ok=True)
    f.touch() if h24 else f.unlink(missing_ok=True)


def set_time(key, val):
    if key == "tz":
        if not re.fullmatch(r"[\w .()+-]+", val):
            raise ValueError("bad zone")
        _run(["tzutil", "/s", val])
    elif key == "clock24":
        _rset(INTL, "sShortTime", "HH:mm" if val else "h:mm tt", winreg.REG_SZ)
        _rset(INTL, "sTimeFormat", "HH:mm:ss" if val else "h:mm:ss tt", winreg.REG_SZ)
        set_bar_clock(bool(val))
    elif key == "first_day":
        _rset(INTL, "iFirstDayOfWeek", str(int(val) % 7), winreg.REG_SZ)
    elif key == "date_fmt":
        if val not in ("yyyy-MM-dd", "dd/MM/yyyy", "M/d/yyyy", "dd.MM.yyyy", "d MMM yyyy"):
            raise ValueError("bad format")
        _rset(INTL, "sShortDate", val, winreg.REG_SZ)
    _broadcast("intl")


# =============================== File Explorer ===============================
ADV = r"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
CLS = r"Software\Classes"
GALLERY = CLS + r"\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}"
HOMEPANE = CLS + r"\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}"
CLASSIC = CLS + r"\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"
CTX = {  # our right-click entries: key path -> (label, command)
    CLS + r"\Directory\Background\shell\MoonlightYazi": ("Open in yazi", 'wt.exe -d "%V" yazi'),
    CLS + r"\Directory\shell\MoonlightYazi": ("Open in yazi", 'wt.exe -d "%1" yazi'),
    CLS + r"\Directory\Background\shell\MoonlightBash": ("Open bash here", 'wt.exe -d "%V" -p "{3b5a1c7e-9a7f-4b0e-8f2a-0a5c1e7d2b11}"'),
    CLS + r"\*\shell\MoonlightNano": ("Edit with nano", 'wt.exe nano "%1"'),
    CLS + r"\*\shell\MoonlightCopyPath": ("Copy Linux path", f'powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "{HERE / "linuxpath.ps1"}" "%1"'),
}


def page_explorer():
    return {"launch_pc": _rget(ADV, "LaunchTo", 2) == 1, "compact": _rget(ADV, "UseCompactMode", 0) == 1,
            "full_path": _rget(r"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 0) == 1,
            "checkboxes": _rget(ADV, "AutoCheckSelect", 0) == 1, "sep_process": _rget(ADV, "SeparateProcess", 0) == 1,
            "gallery": _rget(GALLERY, "System.IsPinnedToNameSpaceTree", 1) != 0, "home": _rget(HOMEPANE, "System.IsPinnedToNameSpaceTree", 1) != 0,
            "classic_menu": _rget(CLASSIC, "", None) is not None,
            "ctx": all(_rget(k, "", None) for k in CTX), "ext": _rget(ADV, "HideFileExt", 1) == 0, "hidden": _rget(ADV, "Hidden", 2) == 1,
            "sys_files": _rget(ADV, "ShowSuperHidden", 0) == 1, "drive_first": _rget(r"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowDriveLettersFirst", 0) == 4,
            "status_bar": _rget(ADV, "ShowStatusBar", 1) == 1, "sync_ads": _rget(ADV, "ShowSyncProviderNotifications", 1) == 1}


def set_explorer(key, on):
    if key == "launch_pc":
        _rset(ADV, "LaunchTo", 1 if on else 2)
    elif key in ("compact", "checkboxes", "sep_process", "status_bar", "sync_ads"):
        _rset(ADV, {"compact": "UseCompactMode", "checkboxes": "AutoCheckSelect", "sep_process": "SeparateProcess",
                    "status_bar": "ShowStatusBar", "sync_ads": "ShowSyncProviderNotifications"}[key], int(on))
    elif key == "full_path":
        _rset(r"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", int(on))
    elif key in ("gallery", "home"):
        _rset(GALLERY if key == "gallery" else HOMEPANE, "System.IsPinnedToNameSpaceTree", int(on))
    elif key == "classic_menu":
        if on:
            _rset(CLASSIC, "", "", winreg.REG_SZ)
        else:
            _rdel_tree(CLASSIC.rsplit("\\", 1)[0])
    elif key == "ctx":
        for path, (label, cmd) in CTX.items():
            if on:
                _rset(path, "", label, winreg.REG_SZ); _rset(path, "Icon", "wt.exe", winreg.REG_SZ)
                _rset(path + r"\command", "", cmd, winreg.REG_SZ)
            else:
                _rdel_tree(path)
    elif key == "ext":
        _rset(ADV, "HideFileExt", 0 if on else 1)
    elif key == "hidden":
        _rset(ADV, "Hidden", 1 if on else 2)
    elif key == "sys_files":
        _rset(ADV, "ShowSuperHidden", int(on))
    elif key == "drive_first":
        _rset(r"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowDriveLettersFirst", 4 if on else 0)
    ctypes.windll.shell32.SHChangeNotify(0x08000000, 0, None, None)  # SHCNE_ASSOCCHANGED: refresh views


# =============================== sound ===============================
def page_sound():
    import sounds
    devs = _ps_json("Get-CimInstance Win32_SoundDevice | Select-Object Name,Status")
    return {"scheme": sounds.current_scheme(), "sounds": [{"id": k, "label": v[1]} for k, v in sounds.SOUNDS.items()],
            "devices": [{"name": d.get("Name"), "ok": d.get("Status") == "OK"} for d in devs]}


# =============================== dispatcher ===============================
PAGES = {"keys": page_keys, "controlpanel": page_controlpanel, "env": page_env, "devices": page_devices, "services": page_services,
         "fonts": page_fonts, "display": page_display, "time": page_time, "explorer": page_explorer, "sound": page_sound}


def apply(key, val):
    """Returns a dict on success, or None if the key isn't ours."""
    if key == "keys_save":
        return save_keys(val)
    if key == "cpl":
        cmd = _CPL.get(str(val))
        if not cmd:
            raise ValueError("unknown applet")
        subprocess.Popen(cmd, shell=True, creationflags=NOWIN); return {"msg": "Opening..."}
    if key == "env_set":
        env_set(val["name"], str(val["value"])); return {"msg": f"{val['name']} saved"}
    if key == "env_del":
        env_del(str(val)); return {"msg": f"{val} removed"}
    if key == "path_set":
        path_set(val); return {"msg": "PATH saved (new terminals see it)"}
    if key == "display_mode":
        set_display_mode(val["device"], val["w"], val["h"], val["hz"]); return {"msg": "Display changed"}
    if key in ("tz", "clock24", "first_day", "date_fmt"):
        set_time(key, val); return {}
    if key.startswith("ex_"):
        set_explorer(key[3:], bool(val)); return {}
    if key == "sound_scheme":
        import sounds
        if val not in ("Moonlight", "Windows", "Silent"):
            raise ValueError("unknown scheme")
        if val == "Moonlight" and not (sounds.OUT / "notify.wav").exists():
            sounds.build()
        sounds.apply_scheme(val); return {"msg": f"Sounds: {val}"}
    if key == "sound_play":
        import sounds
        sounds.play(str(val)); return {}
    if key == "power":
        return power(str(val))
    r = cp.apply(key, val)
    if r is not None:
        return r
    if key == "launch":
        if str(val) not in ("power", "keys", "launcher"):
            raise ValueError("unknown overlay")
        shell(str(val)); return {}
    if key == "rule_add":
        rules_add(val["kind"], val["id"], val["rule"]); return {"msg": f"{val['rule'].title()}: {val['id']}"}
    if key == "rule_del":
        rules_del(int(val)); return {"msg": "Rule removed (applies after tiling restarts)"}
    if key == "tiling_restart":
        restart_tiling(); return {"msg": "Tiling restarted"}
    return None


# =============================== power ===============================
def reload_desktop():
    shell("reload")


def power(what):
    if what == "lock":
        u32.LockWorkStation()
    elif what == "sleep":
        time.sleep(0.6); ctypes.windll.powrprof.SetSuspendState(False, False, False)
    elif what == "reload":
        reload_desktop(); return {"msg": "Desktop reloaded"}
    elif what == "signout":
        _run("shutdown /l")
    elif what == "restart":
        _run("shutdown /r /t 0")
    elif what == "shutdown":
        _run("shutdown /s /t 0")
    else:
        raise ValueError("unknown power action")
    return {}


# =============================== window rules ===============================
RULES = HOME / ".config" / "moonlight" / "rules.json"
BUILTIN_RULES = [("title", "Moonlight Settings"), ("title", "Moonlight Keys"),
                 ("title", "Floating Terminal"), ("exe", "Taskmgr.exe"), ("class", "OperationStatusWindow"), ("title", "Picture-in-Picture")]


def rules_load():
    try:
        return json.loads(RULES.read_text(encoding="utf-8"))
    except Exception:
        return []


def rules_save(rules):
    RULES.parent.mkdir(parents=True, exist_ok=True)
    RULES.write_text(json.dumps(rules, indent=2), encoding="utf-8")


def _komo_rule(kind, ident, rule):
    shell("tile reload-configuration")   # Moonlight's tiler re-reads rules.json
    if (Path(os.environ.get("LOCALAPPDATA", Path.home())) / "Moonlight" / "tiler-komorebi").exists():
        _run(["komorebic", "float-rule" if rule == "float" else "ignore-rule", kind, ident])


def rules_add(kind, ident, rule):
    if kind not in ("exe", "title", "class") or rule not in ("float", "ignore") or not ident or len(ident) > 200:
        raise ValueError("bad rule")
    rules = [r for r in rules_load() if not (r["kind"] == kind and r["id"] == ident)]
    rules.append({"kind": kind, "id": ident, "rule": rule}); rules_save(rules)
    _komo_rule(kind, ident, rule)


def rules_del(i):
    rules = rules_load()
    if 0 <= i < len(rules):
        rules.pop(i); rules_save(rules)


def restart_tiling():
    shell("tiling restart")


def open_windows():
    """Visible top-level app windows: exe, title, class (to make rules from)."""
    out, seen = [], set()
    k32 = ctypes.windll.kernel32
    PROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def cb(hwnd, _):
        if not u32.IsWindowVisible(hwnd) or u32.GetWindow(hwnd, 4):  # skip hidden + owned popups
            return True
        n = u32.GetWindowTextLengthW(hwnd)
        if not n:
            return True
        t = ctypes.create_unicode_buffer(n + 1); u32.GetWindowTextW(hwnd, t, n + 1)
        c = ctypes.create_unicode_buffer(256); u32.GetClassNameW(hwnd, c, 256)
        pid = wintypes.DWORD(); u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        exe = ""
        h = k32.OpenProcess(0x1000, False, pid.value)
        if h:
            buf = ctypes.create_unicode_buffer(520); sz = wintypes.DWORD(520)
            if k32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(sz)):
                exe = Path(buf.value).name
            k32.CloseHandle(h)
        if c.value in ("Progman", "Shell_TrayWnd", "WorkerW") or exe.lower() in ("yasb.exe", "komorebi.exe", "textinputhost.exe", "applicationframehost.exe"):
            return True
        key = (exe, t.value)
        if key not in seen:
            seen.add(key); out.append({"exe": exe, "title": t.value[:90], "cls": c.value})
        return True
    u32.EnumWindows(PROC(cb), 0)
    return sorted(out, key=lambda w: w["exe"].lower())


def page_rules():
    return {"rules": rules_load(), "builtin": [{"kind": k, "id": i} for k, i in BUILTIN_RULES], "windows": open_windows()}


PAGES["rules"] = page_rules


import settings_cp as cp  # native pages replacing classic Control Panel applets
PAGES.update(cp.PAGES)
