"""Shared launcher for Moonlight overlay windows (cheatsheet, power menu...): pages served by the settings server,
shown in a chromeless Edge app window on the monitor under the mouse, floated out of the tiling layout.
Calling it again while the window is open closes it (toggle, like Hyprland binds)."""
import ctypes, os, socket, subprocess, sys, time
from ctypes import wintypes
from pathlib import Path

u32 = ctypes.windll.user32
try:
    u32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    pass
u32.FindWindowW.restype = wintypes.HWND
u32.MonitorFromPoint.restype = wintypes.HMONITOR
HERE = Path(__file__).resolve().parent
PORT = 47821
PROFILE = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "HyprSettings"
EDGE = next((e for e in (r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                         r"C:\Program Files\Microsoft\Edge\Application\msedge.exe") if os.path.exists(e)), None)


class MONITORINFO(ctypes.Structure):
    _fields_ = [("cbSize", wintypes.DWORD), ("rcMonitor", wintypes.RECT), ("rcWork", wintypes.RECT), ("dwFlags", wintypes.DWORD)]


def monitor_under_mouse():
    pt = wintypes.POINT(); u32.GetCursorPos(ctypes.byref(pt))
    mon = u32.MonitorFromPoint(pt, 2)
    mi = MONITORINFO(); mi.cbSize = ctypes.sizeof(mi); u32.GetMonitorInfoW(mon, ctypes.byref(mi))
    return mi.rcMonitor, mi.rcWork


ICON = HERE / "brand" / "moonlight-app.ico"


def set_icon(hwnd):
    """Give a Moonlight window the moon icon instead of Edge's (title bar, Alt+Tab, the bar's app dock)."""
    if not ICON.exists():
        return
    u32.LoadImageW.restype = wintypes.HANDLE
    for which, size in ((0, 16), (1, 32)):  # ICON_SMALL, ICON_BIG
        h = u32.LoadImageW(None, str(ICON), 1, size, size, 0x0010)  # IMAGE_ICON, LR_LOADFROMFILE
        if h:
            u32.SendMessageW(hwnd, 0x0080, which, h)  # WM_SETICON


def keep_icon(hwnd, seconds=6, background=False):
    """Edge sets its own icon while the page loads; re-apply ours a few times."""
    def run():
        for _ in range(int(seconds / 0.5)):
            if not u32.IsWindow(hwnd):
                return
            set_icon(hwnd); time.sleep(0.5)
    if background:
        import threading
        threading.Thread(target=run, daemon=True).start()
    else:
        run()


def server_up():
    try:
        socket.create_connection(("127.0.0.1", PORT), timeout=0.3).close(); return True
    except OSError:
        return False


def ensure_server():
    if server_up():
        return
    subprocess.Popen([str(Path(sys.executable).with_name("pythonw.exe")), str(HERE / "settings_app.py"), "--no-window"], creationflags=0x08000000)
    for _ in range(40):
        if server_up():
            return
        time.sleep(0.15)


def open_overlay(route, title, size=None, full=False, toggle=True):
    """size=(w, h) for a centered panel; full=True covers the whole monitor under the mouse.
    toggle=True: calling again closes it. toggle=False: an open one is replaced (e.g. a new .mlt was opened)."""
    kind = {"keys": "keys", "power": "power", "open": "opener"}.get(route)
    if kind:  # the settings server keeps Moonlight's window engine warm: ask it (opens almost instantly)
        ensure_server()
        try:
            import json, urllib.request
            r = json.loads(urllib.request.urlopen(f"http://127.0.0.1:{PORT}/win?w={kind}", timeout=4).read())
            if r.get("host"):
                return
        except Exception:
            pass
    hwnd = u32.FindWindowW(None, title)
    if hwnd:
        u32.PostMessageW(hwnd, 0x0010, 0, 0)
        if toggle:
            return
        for _ in range(30):
            if not u32.FindWindowW(None, title):
                break
            time.sleep(0.1)
    import importlib.util
    native = bool(importlib.util.find_spec("webview"))
    if not native and not EDGE:
        return
    ensure_server()
    mon, work = monitor_under_mouse()
    if full:
        x, y, w, h = mon.left, mon.top, mon.right - mon.left, mon.bottom - mon.top
    else:
        mw, mh = work.right - work.left, work.bottom - work.top
        w, h = min(size[0], int(mw * 0.8)), min(size[1], int(mh * 0.8))
        x, y = work.left + (mw - w) // 2, work.top + (mh - h) // 2
    if native:  # Moonlight's own window: moon icon + identity from the first frame, never Edge
        cmd = [str(next((p for p in (Path(sys.executable).with_name("moonlight.exe"), Path(sys.executable).with_name("pythonw.exe")) if p.exists()))), str(HERE / "moonwin.py"), f"http://127.0.0.1:{PORT}/{route}", title,
               str(x), str(y), str(w), str(h)] + (["--frameless", "--ontop"] if full else [])
        subprocess.Popen(cmd, creationflags=0x08000000)
        for _ in range(150):
            hwnd = u32.FindWindowW(None, title)
            if hwnd:
                flags_ = 0x0040 | (0 if full else 0x0004)
                u32.SetWindowPos(hwnd, wintypes.HWND(-1) if full else None, x, y, w, h, flags_)
                u32.keybd_event(0xE8, 0, 0, 0); u32.keybd_event(0xE8, 0, 2, 0)  # an unused key: lets us take the foreground (a lone Alt would arm the menu and eat the next Esc)
                u32.SetForegroundWindow(hwnd)
                return
            time.sleep(0.03)
        return
    subprocess.Popen([EDGE, f"--app=http://127.0.0.1:{PORT}/{route}", f"--window-size={w},{h}", f"--window-position={x},{y}",
                      "--force-dark-mode", f"--user-data-dir={PROFILE}"])
    for _ in range(80):
        hwnd = u32.FindWindowW(None, title)
        if hwnd:
            time.sleep(0.3)
            r = wintypes.RECT(); u32.GetWindowRect(hwnd, ctypes.byref(r))
            if abs(r.left - x) > 40 or abs(r.right - r.left - w) > 40:  # komorebi tiled it: float it
                u32.SetForegroundWindow(hwnd); time.sleep(0.15)
                subprocess.run("komorebic toggle-float", shell=True, creationflags=0x08000000); time.sleep(0.25)
            if full:  # strip the caption so it is a true overlay
                GWL_STYLE = -16
                st = u32.GetWindowLongW(hwnd, GWL_STYLE)
                u32.SetWindowLongW(hwnd, GWL_STYLE, st & ~0x00C00000 & ~0x00040000)  # no WS_CAPTION / WS_THICKFRAME
                u32.SetWindowPos(hwnd, wintypes.HWND(-1), x, y, w, h, 0x0020 | 0x0040)  # TOPMOST, FRAMECHANGED|SHOW
            else:
                u32.SetWindowPos(hwnd, None, x, y, w, h, 0x0004 | 0x0040)
            u32.SetForegroundWindow(hwnd)
            try:
                import aumid
                if aumid.tag(hwnd, title):
                    u32.ShowWindow(hwnd, 0); time.sleep(0.06); u32.ShowWindow(hwnd, 5)  # dock re-reads the icon: moon
            except Exception:
                pass
            keep_icon(hwnd)
            return
        time.sleep(0.1)
