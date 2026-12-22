"""Moonlight window host: keeps the web engine (WebView2) warm inside the settings server so every Moonlight window
(Settings, keybind cheatsheet, power menu, .mlt opener) opens almost instantly, and is Moonlight's from the first frame:
the process's app identity is "Moonlight.Settings" and each window gets the moon icon and a dark title bar."""
import ctypes, os, threading, time
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).resolve().parent
ICON = HERE / "brand" / "moonlight-app.ico"
STORE = Path(os.environ.get("LOCALAPPDATA", HERE)) / "Moonlight" / "webview"
u32 = ctypes.windll.user32
u32.FindWindowW.restype = wintypes.HWND
ACTIVE = {"on": False}


def available():
    import importlib.util
    return bool(importlib.util.find_spec("webview"))


_ICONS = {}


def big_icons(hwnd):
    """The bar's dock only trusts a window's own icon when it is big enough (else it shows the program's, i.e.
    Python's), so hand it a large moon as well as the small one for the title bar."""
    u32.LoadImageW.restype = wintypes.HANDLE
    u32.SendMessageW.argtypes = (wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
    for which, size in ((0, 32), (1, 256)):  # ICON_SMALL, ICON_BIG
        if size not in _ICONS:
            _ICONS[size] = u32.LoadImageW(None, str(ICON), 1, size, size, 0x0010)  # IMAGE_ICON, LR_LOADFROMFILE
        if _ICONS[size]:
            u32.SendMessageW(hwnd, 0x0080, which, _ICONS[size])  # WM_SETICON


ON_ESC = {}  # window title -> fn(window): what Esc does; default closes the window


def wire_keys(window):
    """Whenever a Moonlight window is activated (opened, re-shown, Alt+Tab), keyboard focus goes into the page, so
    Esc and typing work at once. If a key still lands on the frame, Esc does the window's close action."""
    form = window.native

    def activated(_s, _e):
        try:
            form.browser.webview.Focus()
        except Exception:
            pass

    last = {"t": 0.0}

    def keydown(_s, e):
        try:
            if int(e.KeyCode) == 27 and time.time() - last["t"] > 0.3:
                last["t"] = time.time()
                print("esc on", window.title, flush=True)
                act = ON_ESC.get(window.title)

                def run():
                    try:
                        act(window) if act else window.destroy()
                    except Exception:
                        pass
                threading.Thread(target=run, daemon=True).start()
        except Exception:
            pass
    try:
        form.KeyPreview = True
        form.Activated += activated
        form.KeyDown += keydown
        try:  # the web engine reports Esc to its host as an accelerator key, wherever focus is in the page
            form.browser.webview.KeyDown += keydown
        except Exception as e:
            print("no webview KeyDown for", window.title, repr(e), flush=True)
        print("wired keys for", window.title, flush=True)
    except Exception as e:
        print("wire_keys failed for", window.title, repr(e), flush=True)


def dress(window):
    """Before a window shows: moon icon + dark title bar."""
    if getattr(window, "_dressed", False):
        return
    window._dressed = True
    try:
        form = window.native
        from System.Drawing import Icon
        form.Icon = Icon(str(ICON))
        hwnd = int(str(form.Handle))
        big_icons(hwnd)
        import aumid
        aumid.tag(hwnd, window.title)  # label it Moonlight BEFORE it shows: the dock reads it at that instant
        wire_keys(window)
        on = ctypes.c_int(1)
        ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, 20, ctypes.byref(on), 4)  # dark title bar
        black = ctypes.c_int(0x00050505)
        ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, 35, ctypes.byref(black), 4)  # caption colour
    except Exception as e:
        import traceback
        print("dress failed for", getattr(window, "title", "?"), repr(e), traceback.format_exc(), flush=True)


class Api:
    """Exposed to the page as window.pywebview.api (Esc / Done / click-away close the window)."""
    def __init__(self):
        self._w = None

    def close(self):
        if self._w:
            self._w.destroy()


def focus_page(win):
    """Keyboard focus into the web page itself (not just its window), so Esc and typing work straight away."""
    try:
        from System import Action
        form = win.native
        form.Invoke(Action(lambda: form.browser.webview.Focus()))
    except Exception:
        pass


def _place(title, x, y, w, h, topmost, win=None):
    """Physical-pixel placement + focus once the window exists (pywebview sizes are DPI-scaled)."""
    for _ in range(200):
        hwnd = u32.FindWindowW(None, title)
        if hwnd and u32.IsWindowVisible(hwnd):
            if win is not None and not getattr(win, "_dressed", False):
                # pywebview only fires before_show for its first window, so dress later ones here, on their UI thread
                try:
                    from System import Action
                    win.native.Invoke(Action(lambda: dress(win)))
                except Exception as e:
                    print("dress invoke failed for", title, repr(e), flush=True)
            try:
                import aumid
                aumid.tag(hwnd, title)  # the window's own Moonlight label (the dock reads it)
                big_icons(hwnd)
            except Exception:
                pass
            u32.SetWindowPos(hwnd, wintypes.HWND(-1) if topmost else None, x, y, w, h, 0x0040 | (0 if topmost else 0x0004))
            u32.keybd_event(0xE8, 0, 0, 0); u32.keybd_event(0xE8, 0, 2, 0)  # an unused key: lets us take the foreground (a lone Alt would arm the menu and eat the next Esc)
            u32.SetForegroundWindow(hwnd)
            if win is not None:  # page load and foreground race each other: settle focus after both
                for delay in (0.15, 0.5, 1.2):
                    time.sleep(delay)
                    if u32.GetForegroundWindow() == hwnd:
                        focus_page(win)
            return hwnd
        time.sleep(0.01)


def open(url, title, x, y, w, h, frameless=False, ontop=False):
    import webview
    api = Api()
    kw = dict(x=x, y=y, width=w, height=h, background_color="#050505", text_select=True, js_api=api,
              frameless=frameless, on_top=ontop, easy_drag=False)
    if not frameless:
        kw["min_size"] = (520, 360)
    win = webview.create_window(title, url, **kw)
    api._w = win
    win.events.before_show += dress
    win.events.loaded += lambda: focus_page(win)
    threading.Thread(target=_place, args=(title, x, y, w, h, frameless and ontop, win), daemon=True).start()
    return win


def run(after=None):
    """Blocks on the main thread: the GUI loop that owns every Moonlight window."""
    import webview
    ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("Moonlight.Settings")
    # The engine only accepts new windows once a first window has been *shown*, so the host shows itself
    # far off-screen (a 1x1 window aborts the engine), kept out of every dock and Alt+Tab.
    host = webview.create_window("Moonlight Host", html="<html><body style='background:#050505'></body></html>",
                                 x=-32000, y=-32000, width=320, height=240, frameless=True, easy_drag=False,
                                 focus=False)  # never takes the keyboard from what you're doing (a game, say)

    def prep_host(window=host):
        dress(window)  # the dock remembers one icon per program, from its FIRST window: make that the moon
        try:  # out of the dock / Alt+Tab via the window style; ShowInTaskbar=False would rebuild the window under the
            # starting web engine and abort it (E_ABORT, then no Moonlight window can open)
            hwnd = int(str(window.native.Handle))
            ex = u32.GetWindowLongW(hwnd, -20)
            u32.SetWindowLongW(hwnd, -20, (ex | 0x80 | 0x08000000) & ~0x40000)  # TOOLWINDOW | NOACTIVATE, not APPWINDOW
        except Exception:
            pass

    def hide_host():
        """Once the engine is up, the starter window can go (hiding it earlier aborts the engine), and whatever you
        were using (a game!) gets the keyboard back: the invisible starter must never keep focus."""
        time.sleep(0.3)
        h = u32.FindWindowW(None, "Moonlight Host")
        if h:
            u32.ShowWindow(h, 0)
        give_back()

    def give_back():
        h = u32.FindWindowW(None, "Moonlight Host")
        prev, fg = before["fg"], _fg.GetForegroundWindow()
        if prev and h and _fg.IsWindow(prev) and (not fg or fg == h):
            u32.keybd_event(0xE8, 0, 0, 0); u32.keybd_event(0xE8, 0, 2, 0)
            _fg.SetForegroundWindow(prev)

    def give_back_soon():  # even if the engine never reports in, the starter never keeps your focus
        for _ in range(200):
            time.sleep(0.02); give_back()

    _fg = ctypes.WinDLL("user32")  # own function objects: typed for 64-bit handles without touching shared ones
    _fg.GetForegroundWindow.restype = wintypes.HWND
    _fg.IsWindow.argtypes = _fg.SetForegroundWindow.argtypes = [wintypes.HWND]
    before = {"fg": _fg.GetForegroundWindow()}
    threading.Thread(target=give_back_soon, daemon=True).start()

    try:  # the library focuses every window once it shows; the invisible starter must not (it would pull you out of a game)
        from webview.platforms import winforms as _wf
        _orig_shown = _wf.BrowserView.BrowserForm.on_shown

        def _on_shown(self, *a):
            if self.pywebview_window is host:
                self.shown.set(); return
            return _orig_shown(self, *a)
        _wf.BrowserView.BrowserForm.on_shown = _on_shown
    except Exception as e:
        print("host focus patch failed", repr(e), flush=True)
    host.events.before_show += prep_host
    host.events.loaded += hide_host
    ACTIVE["on"] = True
    webview.start(after, gui="edgechromium", private_mode=False, storage_path=str(STORE))
