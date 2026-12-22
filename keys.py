"""Super+/ : keybind cheatsheet overlay built live from ~/.config/whkdrc (like Hyprland cheatsheet popups).
Press Super+/ again, Esc, or click away to close it."""
import ctypes, html, os, re, subprocess, sys, time
from ctypes import wintypes
from pathlib import Path

TITLE = "Moonlight Keys"
u32 = ctypes.windll.user32
try:
    u32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    pass
u32.FindWindowW.restype = wintypes.HWND
WHKD = Path.home() / ".config" / "whkdrc"
OUT = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "HyprSettings" / "keys.html"

DESC = [(r"scratchpad toggle", "Scratchpad show / hide"), (r"scratchpad send", "Send to scratchpad"), (r"komorebic pin", "Pin on top (all workspaces)"),
        (r"komorebic opacity", "Window opacity"), (r"toggle-gaps", "Gaps on / off"), (r"toggle-split", "Rotate split"), (r"komorebic equalize", "Equal sizes"),
        (r"komorebic center", "Float + center"), (r"show-desktop", "Show desktop"), (r"close-workspace", "Close all on workspace"),
        (r"workspace-rel prev", "Window to previous workspace"), (r"workspace-rel next", "Window to next workspace"),
        (r"pick-color", "Color picker"), (r"nightshift", "Night Shift"), (r"caffeine", "Caffeine (stay awake)"), (r"next-wallpaper", "Next wallpaper"),
        (r"ask clip", "Clipboard history"), (r"moonlight lock", "Lock (Moonlight screen)"), (r"moonlight files", "Files (Arke)"),
        (r"moonlight close", "Close window under mouse"), (r"moonlight browser", "Web browser"), (r"moonlight wallpapers", "Wallpaper finder"),
        (r"settings_app", "Moonlight Settings"), (r"keys\.py", "This cheatsheet"), (r"power\.py", "Power menu"),
        (r"ms-settings", "Windows Settings"), (r"Flow\.Launcher", "App launcher"), (r"\byazi\b", "yazi (terminal files)"),
        (r"float-term|Floating Terminal", "Floating terminal"), (r"(Start-Process|start \"\") wt\s*$", "Terminal"),
        (r"explorer\s*$", "File manager"), (r"https?:", "Web browser"), (r"\bcode\s*$", "VS Code"), (r"notepad", "Notepad"),
        (r"^(\$null|rem)$", "Blocked (Windows menu)"), (r"keybd_event\(179", "Play / pause"),
        (r"komorebic close", "Close window"), (r"toggle-float", "Toggle floating"), (r"toggle-monocle", "Fullscreen (monocle)"),
        (r"toggle-maximize", "Maximize"), (r"cycle-layout", "Next layout"), (r"retile", "Retile"),
        (r"reload-configuration", "Reload tiling"), (r"komorebic stop", "Quit tiling"), (r"toggle-pause", "Pause tiling"),
        (r"cycle-workspace previous", "Previous workspace"), (r"cycle-workspace next", "Next workspace"),
        (r"cycle-focus", "Cycle focus"), (r"focus-workspace", "Go to workspace"), (r"move-to-workspace", "Send window to workspace"),
        (r"komorebic focus ", "Focus window"), (r"komorebic move ", "Move window"), (r"resize-axis horizontal", "Resize width"),
        (r"resize-axis vertical", "Resize height"), (r"flip-layout", "Flip layout"), (r"promote", "Promote to main"),
        (r"screenshot|SnippingTool|ms-screenclip", "Screenshot"), (r"grim", "Screenshot")]
NAMES = {"win": "super", "return": "enter", "left": "\u2190", "right": "\u2192", "up": "\u2191", "down": "\u2193",
         "oem_2": "/", "oem_3": "`", "oem_4": "[", "oem_6": "]", "oem_comma": ",", "oem_period": "."}
EXTRA = [("Workspaces & launcher", [(["super", "1–9"], "Go to workspace (slides)"), (["super", "ctrl", "← →"], "Previous / next workspace"),
                                    (["super", "scroll"], "Previous / next workspace"), (["super", "space"], "Launcher (press again to close)")]),
         ("Mouse", [(["super", "drag"], "Move any window"), (["super", "right-drag"], "Resize any window"),
                    (["super", "middle-click"], "Close window")]),
         ("Windows (still there)", [(["super", "L"], "Lock"), (["super", "shift", "S"], "Snip screenshot"),
                                    (["super", "."], "Emoji picker"), (["ctrl", "shift", "esc"], "Task Manager"),
                                    (["super", "`"], "Drop-down terminal (when Terminal is open)")]),
         ("Terminal", [(["ctrl", "shift", "C"], "Copy"), (["ctrl", "shift", "V"], "Paste"),
                       (["ctrl", "shift", "F11"], "Tabs / title bar"), (["ctrl", "R"], "Search history (fzf)")])]


def describe(cmd):
    for pat, d in DESC:
        if re.search(pat, cmd):
            return d
    return cmd[:40]


def parse():
    sections, cur = [], None
    for line in WHKD.read_text(encoding="utf-8").splitlines():
        s = line.strip()
        m = re.match(r"#\s*-+\s*(.+?)\s*-+\s*$", s)
        if m:
            cur = (re.sub(r"\(.*?\)", "", m.group(1)).strip(), []); sections.append(cur); continue
        if not s or s.startswith(("#", ".")) or ":" not in s:
            continue
        keys, cmd = (x.strip() for x in s.split(":", 1))
        if cur is None:
            cur = ("Keys", []); sections.append(cur)
        toks = [NAMES.get(k.strip(), k.strip().upper() if len(k.strip()) == 1 else k.strip()) for k in keys.split("+")]
        cur[1].append((toks, describe(cmd)))
    merged = []
    for name, rows in sections:  # fold rows that only differ in the last key (hjkl, arrows, 1..9)
        out = []
        for toks, d in rows:
            if out and out[-1][1] == d and out[-1][0][:-1] == toks[:-1]:
                out[-1][0][-1].append(toks[-1])
            else:
                out.append((toks[:-1] + [[toks[-1]]], d))
        if out:
            merged.append((name, out))
    # put workspace rows (in their own section) together with the other section of the same name
    return merged


def last_key(alts):
    if len(alts) > 2 and all(a.isdigit() for a in alts):
        return f"{alts[0]}\u2013{alts[-1]}"
    return " ".join(alts)


def render():
    def row(toks, d):
        caps = "".join(f"<kbd>{html.escape(t)}</kbd><i>+</i>" for t in toks[:-1])
        last = toks[-1]
        caps += f"<kbd>{html.escape(last_key(last) if isinstance(last, list) else last)}</kbd>"
        return f"<div class=r><span class=k>{caps}</span><span class=d>{html.escape(d)}</span></div>"
    secs = parse()
    named = {}
    for n, rows in secs:
        named.setdefault(n or "Keys", []).extend(rows)
    blocks = [f"<section><h2>{html.escape(n)}</h2>{''.join(row(t, d) for t, d in rows)}</section>" for n, rows in named.items()]
    blocks += [f"<section><h2>{html.escape(n)}</h2>{''.join(row(t, d) for t, d in rows)}</section>" for n, rows in EXTRA]
    return f"""<!doctype html><html><head><meta charset=utf-8><title>{TITLE}</title><link rel="icon" type="image/png" href="/favicon.png"><style>
*{{box-sizing:border-box;margin:0}}html,body{{background:#0a0a0a;color:#d8d8d8;font:13px 'JetBrainsMono Nerd Font',Consolas,monospace;height:100%;overflow:auto}}
body{{padding:26px 30px;border:1px solid #232323}}
header{{display:flex;align-items:baseline;gap:14px;margin-bottom:18px}}h1{{font-size:20px;color:#fff;font-weight:600}}
header span{{color:#666}}.grid{{columns:3 300px;column-gap:34px}}
section{{break-inside:avoid;margin-bottom:20px}}h2{{font-size:11px;letter-spacing:.18em;text-transform:uppercase;color:#7a7a7a;margin-bottom:8px;font-weight:500}}
.r{{display:flex;justify-content:space-between;align-items:center;gap:12px;padding:4px 0;border-bottom:1px solid #151515}}
.k{{white-space:nowrap}}kbd{{display:inline-block;min-width:22px;text-align:center;padding:2px 7px;border:1px solid #2e2e2e;border-bottom-width:2px;border-radius:6px;background:#141414;color:#f2f2f2;font:inherit;font-size:12px}}
i{{color:#444;font-style:normal;margin:0 3px}}.d{{color:#9a9a9a;text-align:right}}
footer{{position:fixed;bottom:14px;right:30px;color:#555;font-size:11px}}
</style></head><body><header><h1>\U000F0594  keybinds</h1><span>live from ~/.config/whkdrc</span></header>
<div class=grid>{''.join(blocks)}</div><footer>esc / super+/ to close</footer>
<script>const closeWin=()=>{{try{{if(window.pywebview&&window.pywebview.api)return window.pywebview.api.close()}}catch(e){{}}window.close()}}; addEventListener('keydown',e=>{{if(e.key==='Escape')closeWin()}});</script>
</body></html>"""


def main():
    if "--html" in sys.argv:
        OUT.parent.mkdir(parents=True, exist_ok=True); OUT.write_text(render(), encoding="utf-8"); print(OUT); return
    import overlay  # served by the settings server: Edge app windows paint reliably over http, not file://
    overlay.open_overlay("keys", TITLE, size=(1220, 760))


if __name__ == "__main__":
    main()
