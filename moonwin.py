"""Moonlight's own app window: shows a Moonlight page (served by settings_app.py) in a native window that is
Moonlight's from the very first frame: its own app identity (AppUserModelID) and the moon icon, dark title bar,
no Edge branding anywhere. Uses the WebView2 engine that ships with Windows.

    pythonw moonwin.py <url> <title> [x y w h] [--frameless] [--ontop]

Pages close themselves with window.pywebview.api.close() (see closeWin() in the pages).
"""
import ctypes, os, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ICON = HERE / "brand" / "moonlight-app.ico"
LOG = Path(os.environ.get("LOCALAPPDATA", HERE)) / "Moonlight" / "moonwin.log"
if sys.stdout is None:  # pythonw: no console. Keep libraries that print from crashing, and keep a log.
    LOG.parent.mkdir(parents=True, exist_ok=True)
    sys.stdout = sys.stderr = open(LOG, "a", encoding="utf-8", buffering=1)
print("start", sys.argv[1:3])
# must happen before any window exists: every window of this process is "Moonlight", not Python or Edge
ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("Moonlight.Settings")

import webview  # noqa: E402

args = [a for a in sys.argv[1:] if not a.startswith("--")]
flags = {a for a in sys.argv[1:] if a.startswith("--")}
url, title = args[0], args[1]
geo = [int(v) for v in args[2:6]] if len(args) >= 6 else None


class Api:
    """Called from the page: Esc / Done / clicking outside closes the window."""
    def close(self):
        win.destroy()


def dress(window):
    """Before the window shows: moon icon + dark title bar."""
    try:
        form = window.native
        from System.Drawing import Icon
        form.Icon = Icon(str(ICON))
        hwnd = int(str(form.Handle))
        on = ctypes.c_int(1)
        ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, 20, ctypes.byref(on), 4)  # immersive dark title bar
        black = ctypes.c_int(0x00050505)
        ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, 35, ctypes.byref(black), 4)  # caption colour (Win11)
    except Exception:
        pass


kw = dict(background_color="#050505", text_select=True, js_api=Api(),
          frameless="--frameless" in flags, on_top="--ontop" in flags, easy_drag=False)
if "--frameless" not in flags:
    kw["min_size"] = (520, 360)
if geo:
    kw.update(x=geo[0], y=geo[1], width=geo[2], height=geo[3])
try:
    import logging
    logging.basicConfig(stream=sys.stdout, level=logging.INFO)
    win = webview.create_window(title, url, **kw)
    win.events.before_show += dress
    webview.start(gui="edgechromium", private_mode=False,
                  storage_path=str(Path(os.environ.get("LOCALAPPDATA", HERE)) / "Moonlight" / "webview"))
    print("closed", title)
except BaseException:
    import traceback
    traceback.print_exc()
    raise
