// Moonlight shell: keyboard + mouse hooks on their own high-priority thread. They only decide and hand work off,
// so every key press and mouse move passes through in microseconds (no stutter, and Windows never drops them).
//  * keybinds from ~/.config/whkdrc (same format whkd used), Super+1..9 / Super+scroll workspaces (with slide)
//  * the Windows Start menu never opens: Super alone, Ctrl+Esc and Super+S are swallowed, plus a backstop
//  * Super + left-drag moves, Super + right-drag resizes, Super + middle-click closes (tiling-aware)
// Keys without Super/Ctrl/Alt (letters, F-keys, media, volume, brightness...) are never touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Moonlight
{
    public class Bind { public uint Vk; public int Mods; public string Command; }

    public static class Input
    {
        public const int MWin = 1, MShift = 2, MCtrl = 4, MAlt = 8;
        static IntPtr kbHook, msHook;
        static HookProc kbProc = KeyHook, msProc = MouseHook;
        static WinEventProc fgProc = OnForeground, showProc = OnShow;
        static uint threadId;
        static readonly Dictionary<long, Bind> binds = new Dictionary<long, Bind>();
        static readonly HashSet<uint> eaten = new HashSet<uint>();
        static bool winHeld, winAlone, swallowMUp;
        // automated tests inject input tagged with this marker; everything else injected (incl. our own) is ignored
        static readonly IntPtr TestMark = new IntPtr(0x4D4C5445);
        public static readonly string WhkdrcPath = Path.Combine(Paths.Config, "whkdrc");
        static FileSystemWatcher bindWatch;

        public static void Start()
        {
            LoadBinds();
            try
            {
                bindWatch = new FileSystemWatcher(Paths.Config, "whkdrc");
                bindWatch.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler h = delegate { Thread.Sleep(150); LoadBinds(); };
                bindWatch.Changed += h; bindWatch.Created += h; bindWatch.EnableRaisingEvents = true;
            }
            catch { }
            var t = new Thread(Loop); t.IsBackground = true; t.Name = "input"; t.Priority = ThreadPriority.Highest; t.Start();
            var m = new Thread(Mover); m.IsBackground = true; m.Name = "mover"; m.Priority = ThreadPriority.AboveNormal; m.Start();
        }

        static readonly List<IntPtr> winEvents = new List<IntPtr>();
        /// <summary>Remove every hook before the process exits, so Windows never calls into a runtime that is shutting down.</summary>
        public static void Unhook()
        {
            if (threadId == 0) return;
            var done = new ManualResetEvent(false);
            stopSignal = done;
            W.PostThreadMessage(threadId, 0x0012, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT: the loop unhooks on its own thread
            done.WaitOne(1500);
        }
        static volatile ManualResetEvent stopSignal;

        static void Loop()
        {
            threadId = W.GetCurrentThreadId();
            // warm the JIT so the very first key press is as fast as the rest
            KeyHook(-1, IntPtr.Zero, IntPtr.Zero); MouseHook(-1, IntPtr.Zero, IntPtr.Zero);
            IntPtr mod = W.GetModuleHandle(null);
            kbHook = W.SetWindowsHookEx(13, kbProc, mod, 0);
            msHook = W.SetWindowsHookEx(14, msProc, mod, 0);
            winEvents.Add(W.SetWinEventHook(3, 3, IntPtr.Zero, fgProc, 0, 0, 2));            // EVENT_SYSTEM_FOREGROUND (Start backstop)
            winEvents.Add(W.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, showProc, 0, 0, 2)); // EVENT_OBJECT_SHOW (taskbar comes back -> gone)
            Log.Write("hooks " + (kbHook != IntPtr.Zero) + " " + (msHook != IntPtr.Zero));
            W.SetTimer(IntPtr.Zero, IntPtr.Zero, 10000, IntPtr.Zero);
            MSG msg;
            while (W.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == 0x0113 && msg.hwnd == IntPtr.Zero) { if (op == null) Rehook(); continue; }
                W.TranslateMessage(ref msg); W.DispatchMessage(ref msg);
            }
            W.UnhookWindowsHookEx(kbHook); W.UnhookWindowsHookEx(msHook); kbHook = msHook = IntPtr.Zero;
            foreach (var h in winEvents) W.UnhookWinEvent(h);
            var s = stopSignal; if (s != null) s.Set();
        }

        /// <summary>Windows silently drops a low-level hook that was ever too slow (one hitch under game load is enough):
        /// re-arm both every 10 s, new one first, so nothing slips between.</summary>
        static void Rehook()
        {
            IntPtr mod = W.GetModuleHandle(null);
            IntPtr k = W.SetWindowsHookEx(13, kbProc, mod, 0); if (k != IntPtr.Zero) { var o = kbHook; kbHook = k; W.UnhookWindowsHookEx(o); }
            IntPtr m = W.SetWindowsHookEx(14, msProc, mod, 0); if (m != IntPtr.Zero) { var o = msHook; msHook = m; W.UnhookWindowsHookEx(o); }
        }

        // ------------------------------------------------------------------ keybinds
        static long Key(uint vk, int mods) { return ((long)mods << 32) | vk; }
        public static void LoadBinds()
        {
            var fresh = new Dictionary<long, Bind>();
            try
            {
                string path = File.Exists(WhkdrcPath) ? WhkdrcPath : Path.Combine(Paths.App, "whkdrc");
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(".")) continue;
                    int c = line.IndexOf(" : "); if (c < 0) c = line.IndexOf(':');
                    if (c < 0) continue;
                    string combo = line.Substring(0, c).Trim(), cmd = line.Substring(c + 1).Trim();
                    if (cmd.StartsWith(":")) cmd = cmd.Substring(1).Trim();
                    int mods = 0; uint vk = 0;
                    foreach (string p in combo.Split('+'))
                    {
                        string k = p.Trim().ToLowerInvariant();
                        if (k == "win" || k == "super" || k == "lwin") mods |= MWin;
                        else if (k == "shift") mods |= MShift;
                        else if (k == "ctrl" || k == "control") mods |= MCtrl;
                        else if (k == "alt") mods |= MAlt;
                        else vk = Vk(k);
                    }
                    if (vk == 0 || mods == 0) continue;   // keys without a modifier are never taken over
                    fresh[Key(vk, mods)] = new Bind { Vk = vk, Mods = mods, Command = cmd };
                }
            }
            catch (Exception e) { Log.Write("binds: " + e.Message); }
            lock (binds) { binds.Clear(); foreach (var kv in fresh) binds[kv.Key] = kv.Value; }
            Log.Write("binds loaded: " + fresh.Count);
        }
        public static uint Vk(string k)
        {
            if (k.Length == 1)
            {
                char ch = char.ToUpperInvariant(k[0]);
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) return ch;
            }
            if (k.Length >= 2 && k[0] == 'f') { int n; if (int.TryParse(k.Substring(1), out n) && n >= 1 && n <= 24) return (uint)(0x6F + n); }
            switch (k)
            {
                case "return": case "enter": return 0x0D;
                case "escape": case "esc": return 0x1B;
                case "space": return 0x20;
                case "tab": return 0x09;
                case "backspace": case "back": return 0x08;
                case "delete": case "del": return 0x2E;
                case "insert": return 0x2D;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": case "prior": return 0x21;
                case "pagedown": case "next": return 0x22;
                case "left": return 0x25; case "up": return 0x26; case "right": return 0x27; case "down": return 0x28;
                case "oem_1": case "semicolon": return 0xBA;
                case "oem_plus": case "equal": case "plus": return 0xBB;
                case "oem_comma": case "comma": return 0xBC;
                case "oem_minus": case "minus": return 0xBD;
                case "oem_period": case "period": return 0xBE;
                case "oem_2": case "slash": return 0xBF;
                case "oem_3": case "grave": case "backtick": return 0xC0;
                case "oem_4": case "lbracket": return 0xDB;
                case "oem_5": case "backslash": return 0xDC;
                case "oem_6": case "rbracket": return 0xDD;
                case "oem_7": case "quote": return 0xDE;
                case "print": case "printscreen": case "snapshot": return 0x2C;
                case "pause": return 0x13;
            }
            return 0;
        }

        // ------------------------------------------------------------------ keyboard hook
        static void Mask()
        {
            // a harmless key while Super is held: Windows then treats Super as "used" and never opens Start on release
            var a = new INPUT[2];
            a[0].type = 1; a[0].ki.wVk = 0xE8; a[1].type = 1; a[1].ki.wVk = 0xE8; a[1].ki.dwFlags = 2;
            W.SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        }
        static void MaskThenRelease(uint winVk)
        {
            var a = new INPUT[3];
            a[0].type = 1; a[0].ki.wVk = 0xE8; a[1].type = 1; a[1].ki.wVk = 0xE8; a[1].ki.dwFlags = 2;
            a[2].type = 1; a[2].ki.wVk = (ushort)winVk; a[2].ki.dwFlags = 2 | 1;  // KEYUP | EXTENDED
            W.SendInput(3, a, Marshal.SizeOf(typeof(INPUT)));
        }

        static IntPtr KeyHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0 || lParam == IntPtr.Zero) return code < 0 && lParam == IntPtr.Zero ? IntPtr.Zero : W.CallNextHookEx(kbHook, code, wParam, lParam);
            var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            if ((k.flags & 0x10) != 0 && k.extra != TestMark) return W.CallNextHookEx(kbHook, code, wParam, lParam);  // injected (incl. our own)
            int msg = wParam.ToInt32();
            bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
            uint vk = k.vk;
            bool block = !Flags.AllowStart;

            if (vk == 0x5B || vk == 0x5C)
            {
                if (down) { if (!winHeld) { winHeld = true; winAlone = true; } return W.CallNextHookEx(kbHook, code, wParam, lParam); }
                if (up)
                {
                    bool alone = winAlone && winHeld; winHeld = false; winAlone = false;
                    if (alone && block)
                    {
                        MaskThenRelease(vk);   // Windows sees Super+(nothing it acts on): no Start menu
                        if (Flags.SuperLauncher) Jobs.Post(delegate { Program.Internal("launcher"); });
                        return (IntPtr)1;
                    }
                }
                return W.CallNextHookEx(kbHook, code, wParam, lParam);
            }
            if (up && eaten.Contains(vk)) { eaten.Remove(vk); return (IntPtr)1; }
            if (!down) return W.CallNextHookEx(kbHook, code, wParam, lParam);

            if (winHeld) winAlone = false;
            bool shift = W.KeyDown(0x10), ctrl = W.KeyDown(0x11), alt = W.KeyDown(0x12);
            // a stale "Super held" (the release went to a secure desktop, e.g. Win+L) must not hijack normal typing
            if (winHeld && !W.KeyDown(0x5B) && !W.KeyDown(0x5C)) { winHeld = false; winAlone = false; }
            int mods = (winHeld ? MWin : 0) | (shift ? MShift : 0) | (ctrl ? MCtrl : 0) | (alt ? MAlt : 0);
            if (mods == 0 || vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5)) return W.CallNextHookEx(kbHook, code, wParam, lParam);

            if (vk == 0x1B && mods == MCtrl && block) { eaten.Add(vk); return (IntPtr)1; }  // Ctrl+Esc opens Start

            Bind b;
            lock (binds) binds.TryGetValue(Key(vk, mods), out b);
            if (b != null)
            {
                eaten.Add(vk); if (winHeld) Mask();
                string cmd = b.Command;
                Jobs.Post(delegate { Run.Command(cmd); });
                return (IntPtr)1;
            }
            if ((mods & MWin) != 0)
            {
                int rest = mods & ~MWin;
                if (rest == 0 && vk >= 0x31 && vk <= 0x39) { int n = (int)vk - 0x31; eaten.Add(vk); Mask(); Jobs.Post(delegate { Workspaces.Goto(n, -1); }); return (IntPtr)1; }
                if (rest == MCtrl && (vk == 0x25 || vk == 0x27)) { int d = vk == 0x27 ? 1 : -1; eaten.Add(vk); Mask(); Jobs.Post(delegate { Workspaces.Step(d, -1); }); return (IntPtr)1; }
                if (rest == 0 && vk == 0x20) { eaten.Add(vk); Mask(); Program.UI(delegate { Program.Internal("launcher"); }); return (IntPtr)1; }
                if (rest == 0 && vk == 0x53 && block) { eaten.Add(vk); Mask(); Program.UI(delegate { Program.Internal("launcher"); }); return (IntPtr)1; }
            }
            return W.CallNextHookEx(kbHook, code, wParam, lParam);
        }

        // ------------------------------------------------------------------ Start menu backstop + taskbar
        static readonly string[] StartExes = { "searchhost.exe", "startmenuexperiencehost.exe" };
        static void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (hwnd == IntPtr.Zero || Flags.AllowStart) return;
            string exe = W.Exe(hwnd);
            if (Array.IndexOf(StartExes, exe) < 0) return;
            Log.Write("start menu appeared (" + exe + "): closing");
            Jobs.Post(delegate
            {
                for (int i = 0; i < 5; i++)
                {
                    IntPtr fg = W.GetForegroundWindow();
                    if (fg == IntPtr.Zero || Array.IndexOf(StartExes, W.Exe(fg)) < 0) return;
                    var a = new INPUT[2]; a[0].type = 1; a[0].ki.wVk = 0x1B; a[0].ki.wScan = 1; a[1] = a[0]; a[1].ki.dwFlags = 2;
                    W.SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
                    Thread.Sleep(60);
                }
            });
        }
        static void OnShow(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj == 0 && Taskbar.Hide && Taskbar.IsTaskbar(hwnd)) W.ShowWindow(hwnd, 0);
        }

        // ------------------------------------------------------------------ mouse: Super+drag, Super+scroll
        class Op { public IntPtr Hwnd; public bool Move, Tiled, Done; public POINT Start, Last; public RECT Rect; public bool Right, Down; public int Wheel; }
        static volatile Op op;
        static int wheelAcc;
        static readonly AutoResetEvent moverWake = new AutoResetEvent(false);
        const int TooSmallW = 90, TooSmallH = 60;
        static readonly HashSet<string> SkipClasses = new HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow" };

        static IntPtr TargetAt(POINT pt)
        {
            IntPtr h = W.WindowFromPoint(pt);
            if (h == IntPtr.Zero) return IntPtr.Zero;
            h = W.GetAncestor(h, 2);
            if (h == IntPtr.Zero || SkipClasses.Contains(W.ClassOf(h)) || W.PidOf(h) == Program.Pid) return IntPtr.Zero;
            if (Program.IsGame(h)) return IntPtr.Zero;   // games are never grabbed; a maximized/fullscreen window IS (Begin un-fullscreens it)
            return h;
        }

        /// <summary>Where the mouse last was, straight from the hook (GetCursorPos can fail inside some callbacks).</summary>
        public static POINT LastPt; public static volatile bool HavePt;
        static IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0 || lParam == IntPtr.Zero) return code < 0 && lParam == IntPtr.Zero ? IntPtr.Zero : W.CallNextHookEx(msHook, code, wParam, lParam);
            var ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
            LastPt = ms.pt; HavePt = true;
            if ((ms.flags & 1) != 0 && ms.extra != TestMark) return W.CallNextHookEx(msHook, code, wParam, lParam);
            int msg = wParam.ToInt32();
            if (msg == 0x200) { Features.MouseAt(ms.pt); if (op == null && !winHeld) GrabBar.MouseAt(ms.pt); }   // hot corner, gap grab zone (a few comparisons)
            var o = op;
            if (o != null)
            {
                if (msg == 0x200) { o.Last = ms.pt; moverWake.Set(); return W.CallNextHookEx(msHook, code, wParam, lParam); }
                if ((o.Move && msg == 0x202) || (!o.Move && msg == 0x205)) { o.Last = ms.pt; End(o); return (IntPtr)1; }
                if (msg == 0x201 || msg == 0x204) return (IntPtr)1;
                return W.CallNextHookEx(msHook, code, wParam, lParam);
            }
            if (msg == 0x208 && swallowMUp) { swallowMUp = false; return (IntPtr)1; }
            if (!winHeld) return W.CallNextHookEx(msHook, code, wParam, lParam);
            if (winHeld && !W.KeyDown(0x5B) && !W.KeyDown(0x5C)) { winHeld = false; return W.CallNextHookEx(msHook, code, wParam, lParam); }

            if (msg == 0x20A)  // Super + scroll: workspaces on the monitor under the mouse
            {
                winAlone = false; Mask();
                wheelAcc += (short)(ms.mouseData >> 16);
                while (Math.Abs(wheelAcc) >= 120)
                {
                    int d = wheelAcc > 0 ? -1 : 1; wheelAcc -= wheelAcc > 0 ? 120 : -120;
                    POINT p = ms.pt;
                    Jobs.Post(delegate { Workspaces.StepAt(d, p); });
                }
                return (IntPtr)1;
            }
            if ((msg == 0x201 || msg == 0x204 || msg == 0x207))
            {
                winAlone = false;
                Mask();   // EVERY Super+click marks Super "used" so Windows never opens the Start menu (even on the desktop or a game)
                if (Flags.NoDrag) { if (Flags.DragTrace) Log.Write("drag: NoDrag flag on, Super+click passes through"); return W.CallNextHookEx(msHook, code, wParam, lParam); }
                IntPtr h = TargetAt(ms.pt);
                if (Flags.DragTrace) { IntPtr raw = W.GetAncestor(W.WindowFromPoint(ms.pt), 2); Log.Write("drag: super+click msg=" + msg.ToString("x") + " target=" + h + " under=" + W.Exe(raw) + "/" + W.ClassOf(raw) + " zoomed=" + (raw != IntPtr.Zero && W.IsZoomed(raw)) + " game=" + (raw != IntPtr.Zero && Program.IsGame(raw))); }
                if (h == IntPtr.Zero) return W.CallNextHookEx(msHook, code, wParam, lParam);   // desktop / game / shell: click passes through, but Super is already masked
                if (msg == 0x207) { swallowMUp = true; W.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); return (IntPtr)1; }
                Begin(h, msg == 0x201, ms.pt);
                return (IntPtr)1;
            }
            return W.CallNextHookEx(msHook, code, wParam, lParam);
        }

        [DllImport("user32.dll")] static extern void NotifyWinEvent(uint ev, IntPtr hwnd, int obj, int child);

        /// <summary>Is the window covering (near enough) its whole monitor work area? (maximized, monocle, borderless).</summary>
        static bool FillsScreen(IntPtr h)
        {
            RECT v = W.VisibleRect(h), wk = W.WorkAreaOf(W.MonitorFromWindow(h, 2));
            if (v.Width <= 0) return false;
            return v.Left <= wk.Left + 40 && v.Top <= wk.Top + 40 && v.Right >= wk.Right - 40 && v.Bottom >= wk.Bottom - 40;
        }
        /// <summary>Take a maximized/fullscreen window to a normal size centred under the cursor, in one step (no flash),
        /// so the Super-drag that follows feels like dragging a title bar. pt is nudged onto the new title-bar area.
        /// Fast OS calls only — this runs on the mouse-hook thread.</summary>
        static void Unfullscreen(IntPtr h, ref POINT pt, bool zoomed)
        {
            RECT work = W.WorkAreaOf(W.MonitorFromWindow(h, 2));
            int w = work.Width * 3 / 5, ht = work.Height * 3 / 5;
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
            bool haveWp = zoomed && W.GetWindowPlacement(h, ref wp);
            if (haveWp && wp.rcNormalPosition.Width > 300 && wp.rcNormalPosition.Height > 200 && wp.rcNormalPosition.Width < work.Width * 0.95)
            { w = wp.rcNormalPosition.Width; ht = wp.rcNormalPosition.Height; }   // a maximized window's own restore size, when sane
            w = Math.Min(w, work.Width); ht = Math.Min(ht, work.Height);
            int x = pt.X - w / 2, y = pt.Y - 24;   // cursor sits on the title bar
            if (x < work.Left) x = work.Left; if (x + w > work.Right) x = work.Right - w;
            if (y < work.Top) y = work.Top; if (y + ht > work.Bottom) y = work.Bottom - ht;
            if (zoomed && haveWp)
            {
                wp.showCmd = 1 /*SW_SHOWNORMAL*/; wp.flags = 0;
                wp.rcNormalPosition = new RECT(x, y, x + w, y + ht);
                W.SetWindowPlacement(h, ref wp);   // un-maximize AND position in one call: no flash to the old spot
            }
            else if (zoomed) { W.ShowWindow(h, 9 /*SW_RESTORE*/); W.SetWindowPos(h, IntPtr.Zero, x, y, w, ht, W.SWP_NOZORDER | W.SWP_NOACTIVATE); }
            else W.SetWindowPos(h, IntPtr.Zero, x, y, w, ht, W.SWP_NOZORDER | W.SWP_NOACTIVATE);
            pt.Y = y + 24; if (pt.X < x + 8) pt.X = x + 8; if (pt.X > x + w - 8) pt.X = x + w - 8;
        }

        static void Begin(IntPtr h, bool move, POINT pt)
        {
            // Super+drag a maximized / fullscreen / monocle window: it leaves fullscreen and follows the mouse, then
            // snaps back into the layout where you drop it (like Hyprland). The tiler drops its full/monocle state first.
            // IMPORTANT: everything here runs on the low-level mouse-hook thread, which Windows kills if a callback is
            // ever slow. So do only fast OS calls here (never wait on the tiler), and tell the tiler asynchronously.
            // Only a genuinely MAXIMIZED window (IsZoomed) is sized out here — a normally tiled window that happens to
            // fill the screen (one window on its workspace) must NOT be shrunk. Monocle is handled by the tiler flag.
            bool zoom = move && W.IsZoomed(h);
            if (zoom) Unfullscreen(h, ref pt, true);
            if (move && !Flags.KomorebiEngine) Tiler.ClearFullFlag(h);   // non-blocking: drops monocle / full so Drop re-tiles
            if (Flags.DragTrace) Log.Write("drag: begin h=" + h + " move=" + move + " zoomed=" + zoom);
            RECT r; W.GetWindowRect(h, out r);
            var o = new Op { Hwnd = h, Move = move, Start = pt, Last = pt, Rect = r, Tiled = Komorebi.State.Tiled.Contains(h) };
            o.Right = pt.X > (r.Left + r.Right) / 2; o.Down = pt.Y > (r.Top + r.Bottom) / 2;
            op = o;
            Jobs.Post(delegate { W.Activate(h); });
            // Moonlight's tiler: neighbours follow a resize live, a moved window is dropped next to the one under the mouse
            if (!Flags.KomorebiEngine) Tiler.DragBegin(h, move, false);
            // komorebi: tell it a user move/resize started, exactly like a title-bar drag: on release it swaps / re-splits
            else if (o.Tiled) NotifyWinEvent(0x000A, h, 0, 0);  // EVENT_SYSTEM_MOVESIZESTART
            moverWake.Set();
        }

        static void End(Op o)
        {
            op = null; moverWake.Set();
            Tiler.HideDropHint();
            if (o.Done) return;
            Apply(o);
            if (!Flags.KomorebiEngine) { IntPtr th = o.Hwnd; POINT tp = o.Last; Tiler.DragEnd(th, tp); }
            else if (o.Tiled)
            {
                IntPtr h = o.Hwnd;
                Jobs.Post(delegate { Thread.Sleep(20); NotifyWinEvent(0x000B, h, 0, 0); });  // EVENT_SYSTEM_MOVESIZEEND
            }
        }

        /// <summary>Moves/resizes the window in step with the screen refresh (never faster), so dragging stays smooth
        /// even with a 1000 Hz mouse and heavy apps; a frozen app is simply skipped instead of stalling the drag.</summary>
        static void Mover()
        {
            POINT applied = new POINT(int.MinValue, 0);
            while (true)
            {
                var o = op;
                if (o == null) { moverWake.WaitOne(); applied.X = int.MinValue; continue; }
                W.DwmFlush();
                o = op; if (o == null || o.Done) continue;
                POINT p = o.Last;
                if (p.X == applied.X && p.Y == applied.Y) { moverWake.WaitOne(50); continue; }
                applied = p;
                Apply(o);
            }
        }

        static void Apply(Op o)
        {
            if (W.IsHungAppWindow(o.Hwnd)) return;
            int dx = o.Last.X - o.Start.X, dy = o.Last.Y - o.Start.Y;
            RECT r = o.Rect;
            if (o.Move)
            {
                W.SetWindowPos(o.Hwnd, IntPtr.Zero, r.Left + dx, r.Top + dy, 0, 0, W.SWP_NOSIZE | W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_ASYNC);
                if (!Flags.KomorebiEngine) { if (o.Tiled) Tiler.ShowDropHint(o.Hwnd, o.Last); else Tiler.ShowFloatSnapHint(o.Hwnd, o.Last); }   // glow where it will land / snap
                return;
            }
            int w = r.Width + (o.Right ? dx : -dx), h = r.Height + (o.Down ? dy : -dy);
            if (w < TooSmallW || h < TooSmallH)
            {
                // too small to see: tuck it away (minimized, the app keeps running; click it in the dock to bring it back)
                o.Done = true; op = null; IntPtr hw = o.Hwnd; bool tiled = o.Tiled;
                Jobs.Post(delegate
                {
                    if (tiled)
                    {
                        // put it back into its tile first, then let komorebi minimize it so the neighbours take the space
                        Komorebi.Command("retile"); Thread.Sleep(40);
                        W.Activate(hw); Thread.Sleep(40);
                        Komorebi.Command("minimize"); Thread.Sleep(150);
                    }
                    if (!W.IsIconic(hw)) W.ShowWindow(hw, 6);
                });
                return;
            }
            int x = o.Right ? r.Left : r.Right - w, y = o.Down ? r.Top : r.Bottom - h;
            W.SetWindowPos(o.Hwnd, IntPtr.Zero, x, y, w, h, W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_ASYNC);
        }

        public static bool Dragging { get { return op != null; } }
        public static IntPtr DragHwnd { get { var o = op; return o == null ? IntPtr.Zero : o.Hwnd; } }
    }
}
