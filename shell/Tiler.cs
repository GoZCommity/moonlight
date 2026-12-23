// Moonlight shell: Moonlight's own tiling window manager (replaces komorebi, which stays as a fallback engine).
//  * Hyprland-style dwindle tiling (BSP) plus komorebi's list layouts (Columns, Rows, VerticalStack, ...)
//  * 9 workspaces per monitor; windows of hidden workspaces are cloaked by the shell (like virtual desktops)
//  * neighbours resize LIVE while you drag a border; windows glide to their tiles; new windows pop in
//  * reads the same settings as before (~/.config/komorebi/komorebi.json: gaps, borders, layouts, rules)
// Runs on one thread with its own message loop: every window event and every command is handled there, in order,
// so nothing races. Games are never touched (not managed, never moved, never focused).
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    // ------------------------------------------------------------------ shell cloaking (what virtual desktops use)
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProviderML { [PreserveSig] int QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object obj); }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationViewCollection
    {
        [PreserveSig] int GetViews(out IntPtr a);
        [PreserveSig] int GetViewsByZOrder(out IntPtr a);
        [PreserveSig] int GetViewsByAppUserModelId(IntPtr id, out IntPtr a);
        [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IApplicationView view);
    }
    [ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    interface IApplicationView
    {
        [PreserveSig] int SetFocus();
        [PreserveSig] int SwitchTo();
        [PreserveSig] int TryInvokeBack(IntPtr cb);
        [PreserveSig] int GetThumbnailWindow(out IntPtr h);
        [PreserveSig] int GetMonitor(out IntPtr m);
        [PreserveSig] int GetVisibility(out int v);
        [PreserveSig] int SetCloak(int type, int flag);
    }

    // ------------------------------------------------------------------ model
    class TNode
    {
        public IntPtr H; public bool Vert; public double Ratio = 0.5; public TNode A, B, P; public RECT R; public int G = 6;   // G: this leaf's gap
        public bool Leaf { get { return H != IntPtr.Zero; } }
    }
    class TWs
    {
        public string Name = "1"; public string Layout = "BSP"; public TNode Root; public double Main = 0.5; public bool NoTile, NoGaps;
        public List<IntPtr> Floating = new List<IntPtr>(), Minimized = new List<IntPtr>();
        public IntPtr Monocle, Last;
    }
    class TMon
    {
        public string Device = ""; public RECT Size, Work; public bool Primary; public int Cur, Prev = -1;
        public List<TWs> Ws = new List<TWs>();
        public TWs Current { get { return Ws[Math.Max(0, Math.Min(Cur, Ws.Count - 1))]; } }
    }
    class TWin
    {
        public IntPtr H; public TMon M; public TWs Ws; public bool Floating, Min, Full; public uint Pid; public string Exe = "", Cls = "";
        public DateTime Added = DateTime.Now; public int Settles;
    }

    public static class Tiler
    {
        public static volatile bool Running;
        static Thread thread; static uint tid;
        static readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();
        const uint WM_APP_WAKE = 0x8000 + 77;
        static readonly List<IntPtr> hooks = new List<IntPtr>();
        static WinEventProc evProc = OnEvent;

        static List<TMon> mons = new List<TMon>();
        static readonly Dictionary<IntPtr, TWin> wins = new Dictionary<IntPtr, TWin>();
        static readonly HashSet<IntPtr> cloakedByUs = new HashSet<IntPtr>(), hiddenByUs = new HashSet<IntPtr>();
        static readonly Dictionary<IntPtr, DateTime> pending = new Dictionary<IntPtr, DateTime>();   // shown without a title yet
        static TMon focusMon; static IntPtr focused; static bool paused;
        static DateTime quietUntil = DateTime.MinValue;   // ignore "focus went to a hidden workspace" right after our own changes
        static DateTime saveDue = DateTime.MaxValue;

        // settings (komorebi.json, kept so Moonlight Settings and the fallback engine share them)
        static int gap = 6, pad = 8, animMs = 180, resizeDelta = 60;
        static bool border = true, anim = true, mouseFollows;
        static int colFocus = 0xD8D8D8, colUnfocus = 0x262626, colFloat = 0x606060, colMono = 0xFFFFFF;
        static string defaultLayout = "BSP";
        static readonly List<string[]> wsLayouts = new List<string[]>();
        public static readonly string[] Layouts = { "BSP", "Columns", "Rows", "VerticalStack", "HorizontalStack", "UltrawideVerticalStack", "Grid", "RightMainVerticalStack" };

        static string StateFile { get { return Paths.Flag("tiler-state.json"); } }
        static string CfgFile { get { return Path.Combine(Paths.Config, @"komorebi\komorebi.json"); } }

        // ================================================================== lifecycle
        /// <summary>Starts the tiler. seed = komorebi's last state (to keep each window on its workspace when switching engines).</summary>
        public static void Start(KState seed)
        {
            if (Running) return;
            Running = true;
            var ready = new ManualResetEvent(false);
            thread = new Thread(delegate () { Loop(seed, ready); });
            thread.IsBackground = true; thread.Name = "tiler"; thread.Priority = ThreadPriority.AboveNormal;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.WaitOne(5000);
        }

        /// <summary>full = tiling switched off / shell stopping for good: every hidden window comes back, borders reset.
        /// Not full (shell restart, update): hidden windows stay hidden and the next shell picks them up again.</summary>
        public static void Stop(bool full)
        {
            if (!Running) return;
            Invoke(delegate
            {
                SaveNow();
                if (full) ReleaseAll();
                foreach (var h in hooks) W.UnhookWinEvent(h); hooks.Clear();
                Running = false;
                W.PostThreadMessage(tid, 0x0012, IntPtr.Zero, IntPtr.Zero);
            }, true);
            Running = false;
            Komorebi.Publish(new KState(), false);
            if (full) try { File.Delete(StateFile); } catch { }
            Log.Write("tiler stopped" + (full ? " (windows restored)" : ""));
        }

        static void Loop(KState seed, ManualResetEvent ready)
        {
            tid = W.GetCurrentThreadId();
            MSG msg;
            W.PeekMessage(out msg, IntPtr.Zero, 0, 0, 0);   // make the message queue exist
            Reset();
            try
            {
                LoadConfig(); TRules.Load();
                BuildMonitors();
                Adopt(seed);
                uint[][] ranges = { new uint[] { 3, 3 }, new uint[] { 0x0A, 0x0B }, new uint[] { 0x16, 0x17 }, new uint[] { 0x8001, 0x8003 },
                    new uint[] { 0x800B, 0x800C }, new uint[] { 0x8017, 0x8018 } };
                foreach (var r in ranges) hooks.Add(W.SetWinEventHook(r[0], r[1], IntPtr.Zero, evProc, 0, 0, 2));
                W.SetTimer(IntPtr.Zero, IntPtr.Zero, 250, IntPtr.Zero);
                Log.Write("tiler started: " + mons.Count + " monitor(s), " + wins.Count + " window(s)");
            }
            catch (Exception e) { Log.Write("tiler start: " + e); }
            ready.Set();
            while (W.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                try
                {
                    if (msg.hwnd == IntPtr.Zero && msg.message == WM_APP_WAKE) { Drain(); continue; }
                    if (msg.hwnd == IntPtr.Zero && msg.message == 0x0113) { busy = true; try { Tick(); } finally { busy = false; } continue; }
                    W.TranslateMessage(ref msg); W.DispatchMessage(ref msg);
                }
                catch (Exception e) { Log.Write("tiler: " + e); }
            }
            Running = false;
        }

        /// <summary>Every run starts from nothing. The tiler can be stopped and started again inside one shell (Settings
        /// switching the engine to komorebi and back): trees and window records of the previous run must not survive,
        /// or the windows they hold would be tiled twice. The cloaking COM object belonged to the old thread too.</summary>
        static void Reset()
        {
            mons = new List<TMon>(); wins.Clear(); cloakedByUs.Clear(); hiddenByUs.Clear(); pending.Clear(); verify.Clear();
            focusMon = null; focused = IntPtr.Zero; paused = false; drag = null; busy = false;
            quietUntil = DateTime.MinValue; saveDue = DateTime.MaxValue;
            views = null; viewsFailed = false;
            Action stale; while (queue.TryDequeue(out stale)) { }
            Animator.CancelAll();
            scratch = new TWs { Name = "S" }; scratchShown = false; pinned.Clear(); alpha.Clear(); desktopHidden.Clear();
        }

        // ================================================================== 2.5 extras
        // Scratchpad (Hyprland's special workspace): Super+Shift+` sends a window there, Super+` shows / hides it,
        // floating and centered over whatever you are doing.
        static TWs scratch = new TWs { Name = "S" }; static bool scratchShown;
        public static int ScratchCount { get { try { return scratch.Floating.Count; } catch { return 0; } } }
        static void SendScratch(TWin w)
        {
            if (w.Ws == scratch)   // already there: back onto the current workspace, tiled
            {
                RemoveFrom(w); var m = FocusedMon() ?? w.M; w.M = m; w.Ws = m.Current; w.Floating = false; AddTo(w, w.Ws.Last, 0);
                Apply(m, true); Publish(); return;
            }
            var oldM = w.M; var oldWs = w.Ws;
            RemoveFrom(w); w.Ws = scratch; w.Floating = true; if (!scratch.Floating.Contains(w.H)) scratch.Floating.Add(w.H);
            if (!scratchShown) Hide(w.H);
            if (oldM.Current == oldWs) { Apply(oldM, true); quietUntil = DateTime.Now.AddMilliseconds(600); FocusIn(oldWs, oldM); }
            Toast("In the scratchpad", "Super+` shows it over anything, again to hide it");
            Publish();
        }
        static void ToggleScratch()
        {
            var list = scratch.Floating.Where(W.IsWindow).ToList();
            if (list.Count == 0) { Toast("The scratchpad is empty", "Super+Shift+` sends the focused window there"); return; }
            scratchShown = !scratchShown; quietUntil = DateTime.Now.AddMilliseconds(500);
            if (!scratchShown) { foreach (var h in list) Hide(h); var fm = FocusedMon(); if (fm != null) FocusIn(fm.Current, fm); return; }
            var m = FocusedMon() ?? mons.FirstOrDefault(); if (m == null) return;
            RECT a = m.Work; int fw = a.Width * 3 / 5, fh = a.Height * 13 / 20, i = 0;
            foreach (var h in list)
            {
                TWin w; if (wins.TryGetValue(h, out w)) w.M = m;
                RECT t = new RECT(a.Left + (a.Width - fw) / 2 + i * 28, a.Top + (a.Height - fh) / 2 + i * 28, 0, 0); t.Right = t.Left + fw; t.Bottom = t.Top + fh; i++;
                Show(h); Animator.Move(h, ToWindowRect(h, t), anim && !Program.NoAnim ? animMs : 0, null);
                W.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
            }
            Activate(list[list.Count - 1]);
        }
        // Pin (Super+Shift+T): floating, always on top, and it follows you to every workspace.
        static readonly HashSet<IntPtr> pinned = new HashSet<IntPtr>();
        static void TogglePin(TWin w)
        {
            bool on = !pinned.Contains(w.H);
            if (on) { pinned.Add(w.H); if (!w.Floating) SetFloating(w, true); } else pinned.Remove(w.H);
            W.SetWindowPos(w.H, new IntPtr(on ? -1 : -2), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
            Toast(on ? "Pinned on top" : "Unpinned", on ? "It stays above everything and comes along to every workspace" : "");
        }
        // Opacity (Super+O): 100 -> 90 -> 75 -> 100 %.
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte a, uint f);
        static readonly Dictionary<IntPtr, int> alpha = new Dictionary<IntPtr, int>();
        static void CycleOpacity(TWin w)
        {
            int cur; alpha.TryGetValue(w.H, out cur); if (cur == 0) cur = 100;
            int next = cur == 100 ? 90 : cur == 90 ? 75 : 100;
            uint ex = W.ExStyle(w.H);
            if (next == 100)
            {
                alpha.Remove(w.H);
                SetLayeredWindowAttributes(w.H, 0, 255, 2);
                if (!layeredBefore.Contains(w.H)) W.SetWindowLongPtr(w.H, W.GWL_EXSTYLE, new IntPtr(ex & ~W.WS_EX_LAYERED));
            }
            else
            {
                if (cur == 100) { if ((ex & W.WS_EX_LAYERED) != 0) layeredBefore.Add(w.H); else W.SetWindowLongPtr(w.H, W.GWL_EXSTYLE, new IntPtr(ex | W.WS_EX_LAYERED)); }
                SetLayeredWindowAttributes(w.H, 0, (byte)(next * 255 / 100), 2); alpha[w.H] = next;
            }
            Toast("Opacity " + next + " %", "Super+O again for the next step");
        }
        static readonly HashSet<IntPtr> layeredBefore = new HashSet<IntPtr>();
        static void Equalize(TNode n) { if (n == null || n.Leaf) return; n.Ratio = 0.5; Equalize(n.A); Equalize(n.B); }
        static void CenterFloat(TWin w)
        {
            if (!w.Floating) { SetFloating(w, true); return; }   // a tiled window becomes floating, centered
            RECT r = W.VisibleRect(w.H), a = w.M.Work;
            var t = new RECT(a.Left + (a.Width - r.Width) / 2, a.Top + (a.Height - r.Height) / 2, 0, 0); t.Right = t.Left + r.Width; t.Bottom = t.Top + r.Height;
            Animator.Move(w.H, ToWindowRect(w.H, t), anim && !Program.NoAnim ? animMs : 0, null);
        }
        // Show desktop (Super+Ctrl+D): every window of this workspace tucked away; again brings them all back.
        static readonly Dictionary<TMon, List<IntPtr>> desktopHidden = new Dictionary<TMon, List<IntPtr>>();
        static void ShowDesktop(TMon m)
        {
            // second press: everything it tucked away comes back, wherever the focus went in between (when all the
            // windows of a workspace minimize, Windows hands focus to another monitor: that must not be the target)
            if (desktopHidden.Count > 0)
            {
                var all = desktopHidden.Values.SelectMany(x => x).ToList(); desktopHidden.Clear();
                foreach (var h in all) if (W.IsWindow(h)) W.ShowWindowAsync(h, 4);
                if (all.Count > 0 && W.IsWindow(all[all.Count - 1])) Activate(all[all.Count - 1]);
                return;
            }
            // first press: the monitor under the mouse (that's the desktop you want to see)
            POINT p; if (W.GetCursorPos(out p)) { var mm = MonAt(p.X, p.Y); if (mm != null) m = mm; }
            var list = Members(m.Current).Where(h => W.IsWindow(h) && !W.IsIconic(h)).ToList();
            if (list.Count == 0) return;
            quietUntil = DateTime.Now.AddMilliseconds(800);
            foreach (var h in list) W.ShowWindowAsync(h, 6);
            desktopHidden[m] = list;
        }

        /// <summary>Run on the tiler thread (directly when already there). wait = block until done (max 1.5 s).</summary>
        public static void Invoke(Action a, bool wait)
        {
            if (!Running) return;
            if (W.GetCurrentThreadId() == tid) { a(); return; }
            ManualResetEvent done = wait ? new ManualResetEvent(false) : null;
            queue.Enqueue(delegate { try { a(); } finally { if (done != null) done.Set(); } });
            W.PostThreadMessage(tid, WM_APP_WAKE, IntPtr.Zero, IntPtr.Zero);
            if (done != null) done.WaitOne(1500);
        }
        /// <summary>True while an operation runs. A cross-process call (cloaking goes through Explorer) can let window
        /// events in halfway through: those wait in the queue and run right after, never in the middle.</summary>
        static bool busy;
        static void Drain()
        {
            Action a;
            while (queue.TryDequeue(out a))
            {
                busy = true;
                try { a(); } catch (Exception e) { Log.Write("tiler cmd: " + e); }
                finally { busy = false; }
            }
        }

        static void Tick()
        {
            if (DateTime.Now >= saveDue) SaveNow();
            if (pending.Count > 0)
                foreach (var h in pending.Keys.ToList())
                {
                    if ((DateTime.Now - pending[h]).TotalSeconds > 4 || !W.IsWindow(h)) { pending.Remove(h); continue; }
                    if (W.GetWindowTextLength(h) > 0) { pending.Remove(h); Track(h, true); }
                }
            if (drag != null && !W.IsWindow(drag.H)) drag = null;
            if (verify.Count > 0) Verify();
            GlideWatch();
            if (overlapDue.Count > 0) OverlapGuard();
        }

        // ================================================================== config
        public static void LoadConfig()
        {
            try
            {
                var c = Json.Parse(File.ReadAllText(CfgFile));
                if (Json.Get(c, "default_container_padding") != null) gap = Json.Int(c, "default_container_padding");
                if (Json.Get(c, "default_workspace_padding") != null) pad = Json.Int(c, "default_workspace_padding");
                if (Json.Get(c, "resize_delta") != null) resizeDelta = Math.Max(10, Json.Int(c, "resize_delta"));
                border = !(Json.Get(c, "border") is bool) || (bool)Json.Get(c, "border");
                var a = Json.Get(c, "animation");
                anim = a == null || !(Json.Get(a, "enabled") is bool) || (bool)Json.Get(a, "enabled");
                if (Json.Get(a, "duration") != null) animMs = Math.Max(60, Math.Min(600, Json.Int(a, "duration")));
                mouseFollows = Json.Get(c, "mouse_follows_focus") is bool && (bool)Json.Get(c, "mouse_follows_focus");
                colFocus = Hex(Json.Str(c, "border_colours", "single"), colFocus);
                colUnfocus = Hex(Json.Str(c, "border_colours", "unfocused"), colUnfocus);
                colFloat = Hex(Json.Str(c, "border_colours", "floating"), colFloat);
                colMono = Hex(Json.Str(c, "border_colours", "monocle"), colMono);
                wsLayouts.Clear();
                foreach (var m in Json.List(c, "monitors"))
                {
                    var l = new List<string>();
                    foreach (var w in Json.List(m, "workspaces")) l.Add(Json.Str(w, "layout"));
                    wsLayouts.Add(l.ToArray());
                }
                if (wsLayouts.Count > 0 && wsLayouts[0].Length > 0 && Layouts.Contains(wsLayouts[0][0])) defaultLayout = wsLayouts[0][0];
            }
            catch (Exception e) { Log.Write("tiler config: " + e.Message); }
        }
        static int Hex(string s, int def)
        {
            s = (s ?? "").Trim().TrimStart('#');
            int v; return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out v) ? v : def;
        }

        // ================================================================== monitors
        static void BuildMonitors()
        {
            var old = mons; var fresh = new List<TMon>();
            var scr = Screen.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.Left).ToList();
            for (int i = 0; i < scr.Count; i++)
            {
                var s = scr[i];
                var m = old.FirstOrDefault(o => o.Device == s.DeviceName) ?? new TMon { Device = s.DeviceName };
                m.Primary = s.Primary;
                m.Size = new RECT(s.Bounds.Left, s.Bounds.Top, s.Bounds.Right, s.Bounds.Bottom);
                int barH = 0;
                foreach (var b in Program.Bars.ToArray()) if (b.Scr.Bounds == s.Bounds) barH = b.H;
                if (barH == 0) barH = 40;
                m.Work = new RECT(m.Size.Left, m.Size.Top + barH, m.Size.Right, m.Size.Bottom);
                while (m.Ws.Count < 9)
                {
                    var w = new TWs { Name = (m.Ws.Count + 1).ToString(), Layout = defaultLayout };
                    if (i < wsLayouts.Count && m.Ws.Count < wsLayouts[i].Length && Layouts.Contains(wsLayouts[i][m.Ws.Count])) w.Layout = wsLayouts[i][m.Ws.Count];
                    m.Ws.Add(w);
                }
                fresh.Add(m);
            }
            // a monitor that went away: its windows move to the same workspace on the primary monitor
            foreach (var o in old)
            {
                if (fresh.Contains(o) || fresh.Count == 0) continue;
                var to = fresh[0];
                for (int i = 0; i < o.Ws.Count && i < to.Ws.Count; i++)
                    foreach (var h in Members(o.Ws[i]))
                    {
                        TWin w; if (!wins.TryGetValue(h, out w)) continue;
                        RemoveFrom(w); w.M = to; w.Ws = to.Ws[i]; AddTo(w, IntPtr.Zero, 0);
                    }
            }
            mons = fresh;
            if (focusMon == null || !mons.Contains(focusMon)) focusMon = mons.FirstOrDefault();
        }
        public static void MonitorsChanged()
        {
            Invoke(delegate
            {
                BuildMonitors();
                foreach (var m in mons) { ShowWs(m); Apply(m, false); }
                Publish();
            }, false);
        }
        /// <summary>Explorer restarted: the shell's cloaking service is new, so hidden windows are hidden again and all re-tiled.</summary>
        public static void Resync()
        {
            Invoke(delegate
            {
                views = null; viewsFailed = false;
                var was = cloakedByUs.ToList(); cloakedByUs.Clear();
                foreach (var h in was) if (W.IsWindow(h)) Hide(h);
                foreach (var m in mons) { ShowWs(m); Apply(m, false); }
                Publish();
                Log.Write("tiler: resynced after Explorer restart");
            }, false);
        }
        static TMon MonAt(int x, int y) { foreach (var m in mons) if (m.Size.Contains(x, y)) return m; return null; }
        static TMon MonOf(IntPtr h)
        {
            RECT r; if (!W.GetWindowRect(h, out r)) return focusMon ?? mons.FirstOrDefault();
            if (r.Left <= -30000) return focusMon ?? mons.FirstOrDefault();   // minimized
            var m = MonAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            if (m != null) return m;
            var hm = W.MonitorRectOf(W.MonitorFromWindow(h, 2));
            return MonAt(hm.Left + 1, hm.Top + 1) ?? mons.FirstOrDefault();
        }
        static TMon FocusedMon()
        {
            IntPtr fg = W.GetForegroundWindow(); TWin w;
            if (fg != IntPtr.Zero && wins.TryGetValue(fg, out w)) return w.M;
            return focusMon ?? mons.FirstOrDefault();
        }

        // ================================================================== which windows are managed
        static readonly HashSet<string> SkipClass = new HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland", "ForegroundStaging",
            "MultitaskingViewFrame", "NotifyIconOverflowWindow", "TaskListThumbnailWnd", "Shell_InputSwitchTopLevelWindow", "tooltips_class32",
            "IME", "MSCTFIME UI", "SysShadow", "#32768" };
        /// <summary>-1 leave alone, 0 tile, 1 float.</summary>
        static int Classify(IntPtr h, bool allowCloaked)
        {
            if (!W.IsWindow(h) || !W.IsWindowVisible(h)) return -1;
            if (W.GetAncestor(h, 2) != h) return -1;
            uint pid = W.PidOf(h); if (pid == Program.Pid) return -1;
            uint ex = W.ExStyle(h), st = W.Style(h);
            if ((ex & W.WS_EX_TOOLWINDOW) != 0 || (ex & W.WS_EX_NOACTIVATE) != 0 || (ex & W.WS_EX_TOPMOST) != 0) return -1;
            if (W.GetWindow(h, 4) != IntPtr.Zero && (ex & W.WS_EX_APPWINDOW) == 0) return -1;   // owned popups / dialogs
            int cloak = W.Cloaked(h);
            if (cloak != 0 && !(allowCloaked && cloak == 2)) return -1;
            string cls = W.ClassOf(h); if (SkipClass.Contains(cls)) return -1;
            if (W.GetWindowTextLength(h) == 0) return -2;   // decide once it has a title
            if (Program.IsGame(h)) return -1;
            string exe = W.Exe(h), title = W.Title(h), path = "";
            if (TRules.Ignore(exe, cls, title, path)) return -1;
            bool manage = TRules.Manage(exe, cls, title, path);
            bool caption = (st & 0x00C00000) == 0x00C00000, edge = (ex & 0x100) != 0, modal = (ex & 0x1) != 0;
            if (!manage)
            {
                if (!caption || modal) return -1;
                if ((ex & W.WS_EX_LAYERED) != 0 && !TRules.Layered(exe, cls, title, path)) return -1;
                if (!edge && cls != "ApplicationFrameWindow") return -1;
            }
            RECT r; W.GetWindowRect(h, out r);
            if (r.Width < 60 || r.Height < 40) return -1;
            if (TRules.Float(exe, cls, title, path)) return 1;
            if ((st & 0x00040000) == 0) return 1;   // not resizable: keep it floating (but on its workspace)
            return 0;
        }

        /// <summary>A window appeared (or got its title): put it on the current workspace of the monitor it opened on.</summary>
        static void Track(IntPtr h, bool animate)
        {
            if (wins.ContainsKey(h) || mons.Count == 0) return;
            int c = Classify(h, false);
            if (c == -2) { if (!pending.ContainsKey(h)) pending[h] = DateTime.Now; return; }
            if (c < 0) return;
            var m = MonOf(h); if (m == null) return;
            var w = new TWin { H = h, M = m, Ws = m.Current, Floating = c == 1, Pid = W.PidOf(h), Exe = W.Exe(h), Cls = W.ClassOf(h), Min = W.IsIconic(h) };
            wins[h] = w;
            if (w.Ws.Monocle != IntPtr.Zero && !w.Floating) { SetMonocle(w.Ws, IntPtr.Zero); ShowWs(m); }
            IntPtr fg = W.GetForegroundWindow(); TWin f;
            IntPtr near = fg != h && wins.TryGetValue(fg, out f) && f.Ws == w.Ws && !f.Floating ? fg : w.Ws.Last;
            AddTo(w, near, 0);
            if (!w.Floating && !w.Min) { Apply(m, animate, h); verify[h] = DateTime.Now.AddMilliseconds(animMs + 220); }
            Border(h);
            Publish();
        }
        /// <summary>A window that just opened can report its frame size only once it is really on screen: once its
        /// pop-in is done its visible frame is checked against the tile and corrected (once) if it is off.</summary>
        static readonly Dictionary<IntPtr, DateTime> verify = new Dictionary<IntPtr, DateTime>();
        static void Verify()
        {
            foreach (var h in verify.Keys.ToList())
            {
                if (DateTime.Now < verify[h]) continue;
                verify.Remove(h);
                TWin w; if (!wins.TryGetValue(h, out w) || w.Floating || w.Min || w.Full || w.M.Current != w.Ws || Animator.Has(h) || (drag != null && drag.H == h)) continue;
                var n = Find(w.Ws.Root, h); if (n == null || w.Ws.Monocle != IntPtr.Zero) continue;
                RECT v = W.VisibleRect(h), t = TileOf(n);
                if (Math.Abs(v.Left - t.Left) > 1 || Math.Abs(v.Top - t.Top) > 1 || Math.Abs(v.Right - t.Right) > 1 || Math.Abs(v.Bottom - t.Bottom) > 1) Place(h, t, 0, false);
            }
        }
        static void Untrack(IntPtr h, bool refocus)
        {
            TWin w; if (!wins.TryGetValue(h, out w)) return;
            wins.Remove(h); cloakedByUs.Remove(h); hiddenByUs.Remove(h); pinned.Remove(h); alpha.Remove(h);
            if (drag != null && drag.H == h) drag = null;
            var ws = w.Ws; bool wasTiled = !w.Floating && !w.Min;
            RemoveFrom(w);
            if (ws.Last == h) ws.Last = IntPtr.Zero;
            Animator.Cancel(h);
            if (w.M.Current == ws)
            {
                if (wasTiled) Apply(w.M, true);
                if (refocus && (focused == h || W.GetForegroundWindow() == IntPtr.Zero)) { quietUntil = DateTime.Now.AddMilliseconds(700); FocusIn(ws, w.M); }
            }
            Publish();
        }

        // ================================================================== tree
        static void Leaves(TNode n, List<TNode> o) { if (n == null) return; if (n.Leaf) { o.Add(n); return; } Leaves(n.A, o); Leaves(n.B, o); }
        static List<IntPtr> Order(TWs ws) { var l = new List<TNode>(); Leaves(ws.Root, l); return l.Select(x => x.H).ToList(); }
        static TNode Find(TNode n, IntPtr h)
        {
            if (n == null) return null; if (n.Leaf) return n.H == h ? n : null;
            return Find(n.A, h) ?? Find(n.B, h);
        }
        static IEnumerable<IntPtr> Members(TWs ws)
        {
            var l = Order(ws); l.AddRange(ws.Floating); l.AddRange(ws.Minimized); return l.Distinct().ToList();
        }
        /// <summary>Splits the leaf of `near` (else the last focused / last window) in two; side 0 = by shape (Hyprland
        /// dwindle), 1 left, 2 right, 3 above, 4 below.</summary>
        static void Insert(TWs ws, IntPtr h, IntPtr near, int side)
        {
            if (ws.Root == null) { ws.Root = new TNode { H = h, R = WorkOf(ws) }; return; }
            if (Find(ws.Root, h) != null) { Log.Write("tiler: " + h + " is already tiled here (not added twice)"); return; }
            Compute(ws, WorkOf(ws));   // real tile sizes, so the split direction follows each tile's shape
            TNode t = near != IntPtr.Zero ? Find(ws.Root, near) : null;
            if (t == null && ws.Last != IntPtr.Zero) t = Find(ws.Root, ws.Last);
            if (t == null) { var l = new List<TNode>(); Leaves(ws.Root, l); t = l[l.Count - 1]; }
            RECT r = t.R.Width > 0 ? t.R : WorkOf(ws);
            bool vert = side == 0 ? r.Height > r.Width : side >= 3;
            bool first = side == 1 || side == 3;
            var oldLeaf = new TNode { H = t.H, P = t, R = r }; var leaf = new TNode { H = h, P = t, R = r };
            t.H = IntPtr.Zero; t.Vert = vert; t.Ratio = 0.5;
            t.A = first ? leaf : oldLeaf; t.B = first ? oldLeaf : leaf;
        }
        static bool Remove(TWs ws, IntPtr h)
        {
            var n = Find(ws.Root, h); if (n == null) return false;
            if (n.P == null) { ws.Root = null; return true; }
            var p = n.P; var sib = p.A == n ? p.B : p.A;
            p.H = sib.H; p.Vert = sib.Vert; p.Ratio = sib.Ratio; p.A = sib.A; p.B = sib.B;
            if (p.A != null) p.A.P = p; if (p.B != null) p.B.P = p;
            return true;
        }
        static RECT WorkOf(TWs ws) { foreach (var m in mons) if (m.Ws.Contains(ws)) return Inset(m.Work, PadOf(ws)); return new RECT(0, 0, 1280, 720); }
        /// <summary>Gaps for this workspace: none when switched off for it (Super+Shift+G), or with "smart gaps" when one window is alone.</summary>
        static bool Gapless(TWs ws) { if (ws.NoGaps) return true; if (!Flags.SmartGaps) return false; var l = new List<TNode>(); Leaves(ws.Root, l); return l.Count == 1 || ws.Monocle != IntPtr.Zero; }
        static int GapOf(TWs ws) { return Gapless(ws) ? 0 : gap; }
        static int PadOf(TWs ws) { return Gapless(ws) ? 0 : pad; }
        static RECT AreaOf(TMon m, TWs ws) { return Inset(m.Work, PadOf(ws)); }
        static RECT Inset(RECT r, int d) { return new RECT(r.Left + d, r.Top + d, r.Right - d, r.Bottom - d); }

        static void RemoveFrom(TWin w)
        {
            Remove(w.Ws, w.H); w.Ws.Floating.Remove(w.H); w.Ws.Minimized.Remove(w.H);
            if (w.Ws.Monocle == w.H) w.Ws.Monocle = IntPtr.Zero;
        }
        static void AddTo(TWin w, IntPtr near, int side)
        {
            if (w.Min) { if (!w.Ws.Minimized.Contains(w.H)) w.Ws.Minimized.Add(w.H); }
            else if (w.Floating) { if (!w.Ws.Floating.Contains(w.H)) w.Ws.Floating.Add(w.H); }
            else if (Find(w.Ws.Root, w.H) == null) Insert(w.Ws, w.H, near, side);
        }

        // ================================================================== minimum sizes
        // Many Windows apps refuse to get smaller than their own minimum (Discord ~800 px wide, Claude ~600). Cutting
        // what sticks out doesn't work (apps drawn by the GPU ignore the cut: it turns into a gray box you still see).
        // So the tiler learns each app's minimum (an app that stays bigger than its tile after being asked twice) and
        // never lays out a tile smaller than that: a dragged split stops there, and a window that can't fit beside the
        // others on its workspace floats on top instead of overlapping them.
        static readonly Dictionary<IntPtr, int[]> minOf = new Dictionary<IntPtr, int[]>();   // per window: visible w, h
        static Dictionary<string, int[]> exeMin;                                              // per app, kept on disk
        static string MinFile { get { return Paths.Flag("min-sizes.txt"); } }
        static Dictionary<string, int[]> ExeMins()
        {
            if (exeMin != null) return exeMin;
            exeMin = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(MinFile))
                    foreach (var line in File.ReadAllLines(MinFile))
                    {
                        var p = line.Split('|'); int mw, mh;
                        if (p.Length == 3 && int.TryParse(p[1], out mw) && int.TryParse(p[2], out mh)) exeMin[p[0]] = new[] { mw, mh };
                    }
            }
            catch { }
            return exeMin;
        }
        static void SaveMins()
        {
            try { File.WriteAllLines(MinFile, ExeMins().Select(kv => kv.Key + "|" + kv.Value[0] + "|" + kv.Value[1]).ToArray()); } catch { }
        }
        /// <summary>Remember a window (and its app) won't go below w x h, so the tiler never lays it out smaller again.</summary>
        static void LearnMin(IntPtr h, int w, int ht)
        {
            TWin x; if (!wins.TryGetValue(h, out x)) return;
            int[] old; minOf.TryGetValue(h, out old);
            var nm = new[] { Math.Max(w, old == null ? 0 : old[0]), Math.Max(ht, old == null ? 0 : old[1]) };
            minOf[h] = nm;
            if (x.Exe != "") { int[] e; ExeMins().TryGetValue(x.Exe, out e); ExeMins()[x.Exe] = new[] { Math.Max(nm[0], e == null ? 0 : e[0]), Math.Max(nm[1], e == null ? 0 : e[1]) }; SaveMins(); }
        }
        static int[] MinOf(IntPtr h)
        {
            int[] m; if (minOf.TryGetValue(h, out m)) return m;
            TWin w; if (wins.TryGetValue(h, out w) && w.Exe != "" && ExeMins().TryGetValue(w.Exe, out m)) return m;
            return null;
        }
        static int NeedW(IntPtr h) { var m = MinOf(h); return Math.Max(HideW, m == null ? 0 : m[0]); }
        static int NeedH(IntPtr h) { var m = MinOf(h); return Math.Max(HideH, m == null ? 0 : m[1]); }
        /// <summary>The narrowest / shortest a subtree can be laid out (gaps included).</summary>
        static int MinW(TNode n) { if (n == null) return 0; if (n.Leaf) return NeedW(n.H) + 2 * n.G; return !n.Vert ? MinW(n.A) + MinW(n.B) : Math.Max(MinW(n.A), MinW(n.B)); }
        static int MinH(TNode n) { if (n == null) return 0; if (n.Leaf) return NeedH(n.H) + 2 * n.G; return n.Vert ? MinH(n.A) + MinH(n.B) : Math.Max(MinH(n.A), MinH(n.B)); }
        /// <summary>Where a split may sit: between both sides' minimums; when both can't fit, shared by their minimums.</summary>
        static int Fit(int a, int minA, int minB, int total)
        {
            int lo = minA, hi = total - minB;
            if (lo <= hi) return Math.Max(lo, Math.Min(hi, a));
            return (int)Math.Round(total * (double)minA / Math.Max(1, minA + minB));
        }

        /// <summary>A tiled window is bigger than its tile: ask once more, and if it still is, that's its minimum.</summary>
        static readonly HashSet<IntPtr> minCheck = new HashSet<IntPtr>();
        static bool TooBig(TWin w, out RECT v, out RECT t)
        {
            v = t = new RECT();
            if (w.Floating || w.Min || w.Full || w.M.Current != w.Ws || w.Ws.Monocle != IntPtr.Zero || w.Ws.Layout != "BSP") return false;
            if (drag != null || gapOp != null || Animator.Has(w.H) || W.IsIconic(w.H) || W.IsZoomed(w.H) || FullScreen(w.H)) return false;
            var n = Find(w.Ws.Root, w.H); if (n == null || n.R.Width <= 0) return false;
            t = TileOf(n); v = W.VisibleRect(w.H);
            return v.Width > t.Width + 4 || v.Height > t.Height + 4;
        }
        static void CheckMin(TWin w)
        {
            RECT v, t; if (!TooBig(w, out v, out t) || minCheck.Contains(w.H)) return;
            minCheck.Add(w.H); IntPtr h = w.H;
            Later.Run(250, delegate { Invoke(delegate { ConfirmMin(h, 0); }, false); });
        }
        static void ConfirmMin(IntPtr h, int stage)
        {
            TWin w; RECT v, t;
            if (!wins.TryGetValue(h, out w) || !TooBig(w, out v, out t)) { minCheck.Remove(h); return; }
            if (stage == 0)
            {
                Animator.Move(h, ToWindowRect(h, t), 0, null);   // ask for the tile once more, plainly
                Later.Run(300, delegate { Invoke(delegate { ConfirmMin(h, 1); }, false); });
                return;
            }
            minCheck.Remove(h);
            RECT area = AreaOf(w.M, w.Ws);
            int mw = v.Width > t.Width + 4 ? Math.Min(v.Width, area.Width - 2 * GapOf(w.Ws)) : 0;
            int mh = v.Height > t.Height + 4 ? Math.Min(v.Height, area.Height - 2 * GapOf(w.Ws)) : 0;
            int[] old; minOf.TryGetValue(h, out old);
            var nm = new[] { Math.Max(mw, old == null ? 0 : old[0]), Math.Max(mh, old == null ? 0 : old[1]) };
            minOf[h] = nm;
            if (w.Exe != "")
            {
                int[] e; ExeMins().TryGetValue(w.Exe, out e);
                ExeMins()[w.Exe] = new[] { Math.Max(nm[0], e == null ? 0 : e[0]), Math.Max(nm[1], e == null ? 0 : e[1]) };
                SaveMins();
            }
            Log.Write("tiler: " + w.Exe + " won't go below " + nm[0] + " x " + nm[1] + " (tile was " + t.Width + " x " + t.Height + ")");
            Apply(w.M, true);
            Publish();
        }

        /// <summary>Tests: the layout with made-up minimums, into shell.log (nothing on screen changes).</summary>
        public static void LayoutTest()
        {
            Invoke(delegate
            {
                var A = new IntPtr(-901); var B = new IntPtr(-902); var C = new IntPtr(-903);
                var area = new RECT(0, 0, 1424, 840);
                Action<string, TWs> dump = (name, ws) =>
                {
                    Compute(ws, area); var l = new List<TNode>(); Leaves(ws.Root, l);
                    Log.Write("layout test " + name + ": " + string.Join("   ", l.Select(x => { var t = TileOf(x); var m = MinOf(x.H); return "#" + (-x.H.ToInt64() - 900) + " " + t.Width + "x" + t.Height + (m != null ? " (min " + m[0] + ")" : ""); }).ToArray()));
                };
                try
                {
                    minOf[A] = new[] { 800, 400 };
                    var ws = new TWs(); ws.Root = new TNode { Vert = false, Ratio = 0.5, A = new TNode { H = A }, B = new TNode { H = B } }; ws.Root.A.P = ws.Root; ws.Root.B.P = ws.Root;
                    dump("half/half, #1 needs 800", ws);
                    ws.Root.Ratio = 0.2; dump("split dragged to 20 %", ws);
                    ws.Root.Ratio = 0.95; dump("split dragged to 95 %", ws);
                    SetSplit(ws.Root.A, false, true, 100); Log.Write("layout test: drag to x=100 stops at ratio " + Math.Round(ws.Root.Ratio, 3));
                    minOf[B] = new[] { 700, 300 }; ws.Root.Ratio = 0.5; dump("both too big (800 + 700)", ws);
                    minOf.Remove(B);
                    var inner = new TNode { Vert = true, Ratio = 0.5, A = new TNode { H = B }, B = new TNode { H = C }, P = ws.Root };
                    inner.A.P = inner; inner.B.P = inner; ws.Root.B = inner; minOf[C] = new[] { 300, 600 }; ws.Root.Ratio = 0.5;
                    dump("3 windows, #3 needs 600 tall", ws);
                }
                finally { minOf.Remove(A); minOf.Remove(B); minOf.Remove(C); }
            }, true);
        }

        // ================================================================== layout
        static void LayoutTree(TNode n, RECT r)
        {
            n.R = r; if (n.Leaf) return;
            if (!n.Vert)
            {
                int a = Fit((int)Math.Round(r.Width * n.Ratio), MinW(n.A), MinW(n.B), r.Width);
                LayoutTree(n.A, new RECT(r.Left, r.Top, r.Left + a, r.Bottom)); LayoutTree(n.B, new RECT(r.Left + a, r.Top, r.Right, r.Bottom));
            }
            else
            {
                int a = Fit((int)Math.Round(r.Height * n.Ratio), MinH(n.A), MinH(n.B), r.Height);
                LayoutTree(n.A, new RECT(r.Left, r.Top, r.Right, r.Top + a)); LayoutTree(n.B, new RECT(r.Left, r.Top + a, r.Right, r.Bottom));
            }
        }
        static List<RECT> Split(RECT r, int n, bool vert)
        {
            var o = new List<RECT>();
            for (int i = 0; i < n; i++)
            {
                if (!vert) o.Add(new RECT(r.Left + r.Width * i / n, r.Top, r.Left + r.Width * (i + 1) / n, r.Bottom));
                else o.Add(new RECT(r.Left, r.Top + r.Height * i / n, r.Right, r.Top + r.Height * (i + 1) / n));
            }
            return o;
        }
        /// <summary>Gives every leaf of the workspace its rect (gaps not applied yet).</summary>
        static void Compute(TWs ws, RECT area)
        {
            if (ws.Root == null) return;
            { int g = GapOf(ws); var all = new List<TNode>(); Leaves(ws.Root, all); foreach (var x in all) x.G = g; }
            if (ws.Layout == "BSP") { LayoutTree(ws.Root, area); return; }
            var l = new List<TNode>(); Leaves(ws.Root, l); int n = l.Count;
            LayoutTree(ws.Root, area);   // keeps split rects sane for later BSP use
            var rs = new List<RECT>();
            double main = Math.Max(0.15, Math.Min(0.85, ws.Main));
            switch (ws.Layout)
            {
                case "Columns": rs = Split(area, n, false); break;
                case "Rows": rs = Split(area, n, true); break;
                case "Grid":
                    {
                        int cols = (int)Math.Ceiling(Math.Sqrt(n)), idx = 0;
                        var colR = Split(area, cols, false);
                        for (int c = 0; c < cols; c++)
                        {
                            int inCol = n / cols + (c < n % cols ? 1 : 0);
                            foreach (var cr in Split(colR[c], Math.Max(1, inCol), true)) if (idx++ < n) rs.Add(cr);
                        }
                        break;
                    }
                case "HorizontalStack":
                    if (n == 1) rs.Add(area);
                    else
                    {
                        int a = (int)(area.Height * main);
                        rs.Add(new RECT(area.Left, area.Top, area.Right, area.Top + a));
                        rs.AddRange(Split(new RECT(area.Left, area.Top + a, area.Right, area.Bottom), n - 1, false));
                    }
                    break;
                case "UltrawideVerticalStack":
                    if (n == 1) rs.Add(area);
                    else if (n == 2)
                    {
                        int a = (int)(area.Width * main);
                        rs.Add(new RECT(area.Left, area.Top, area.Left + a, area.Bottom)); rs.Add(new RECT(area.Left + a, area.Top, area.Right, area.Bottom));
                    }
                    else
                    {
                        int side = (int)(area.Width * (1 - main) / 2);
                        rs.Add(new RECT(area.Left + side, area.Top, area.Right - side, area.Bottom));
                        rs.Add(new RECT(area.Left, area.Top, area.Left + side, area.Bottom));
                        rs.AddRange(Split(new RECT(area.Right - side, area.Top, area.Right, area.Bottom), n - 2, true));
                    }
                    break;
                case "RightMainVerticalStack":
                    if (n == 1) rs.Add(area);
                    else
                    {
                        int a = (int)(area.Width * main);
                        rs.Add(new RECT(area.Right - a, area.Top, area.Right, area.Bottom));
                        rs.AddRange(Split(new RECT(area.Left, area.Top, area.Right - a, area.Bottom), n - 1, true));
                    }
                    break;
                default:   // VerticalStack (master + stack)
                    if (n == 1) rs.Add(area);
                    else
                    {
                        int a = (int)(area.Width * main);
                        rs.Add(new RECT(area.Left, area.Top, area.Left + a, area.Bottom));
                        rs.AddRange(Split(new RECT(area.Left + a, area.Top, area.Right, area.Bottom), n - 1, true));
                    }
                    break;
            }
            for (int i = 0; i < n && i < rs.Count; i++) l[i].R = rs[i];
        }
        static RECT TileOf(TNode leaf) { return Inset(leaf.R, leaf.G); }
        const int HideW = 150, HideH = 100;   // smaller than this and a tile is too small to use

        /// <summary>Puts every tiled window of the monitor's current workspace on its tile. skip = a window being dragged.</summary>
        static void Apply(TMon m, bool animate, IntPtr opened = default(IntPtr), IntPtr skip = default(IntPtr), bool dragging = false)
        {
            var ws = m.Current; if (ws.NoTile) return;
            RECT area = AreaOf(m, ws);
            int dur = animate && anim && !Program.NoAnim && !Program.Playing() ? animMs : 0;
            if (ws.Monocle != IntPtr.Zero && W.IsWindow(ws.Monocle))
            {
                Place(ws.Monocle, Inset(area, GapOf(ws)), dur, false);
                return;
            }
            Compute(ws, area);
            var l = new List<TNode>(); Leaves(ws.Root, l);
            bool live = skip != IntPtr.Zero || dragging;
            // not enough room for every app's minimum: the newest one that can't fit floats on top (no overlap, no cut).
            // Runs for EVERY layout (BSP and the stacks): a Rows / Columns stack of apps that refuse to shrink used to
            // overlap — now the ones that can't fit float instead.
            if (!live && l.Count > 1)
            {
                TWin over = null;
                foreach (var n in l)
                {
                    var mm = MinOf(n.H); if (mm == null) continue;
                    RECT t = TileOf(n); TWin x;
                    if ((t.Width < mm[0] - 4 || t.Height < mm[1] - 4) && wins.TryGetValue(n.H, out x) && (over == null || x.Added > over.Added)) over = x;
                }
                if (over != null)
                {
                    string title = W.Title(over.H); if (title.Length > 40) title = title.Substring(0, 40) + "…";
                    Log.Write("tiler: no room to tile " + over.Exe + " here, it floats");
                    SetFloating(over, true);   // lays the rest out again
                    Toast(title + " floats on top", "There isn't room to tile it beside the others here. Move it to another workspace, or toggle floating to tile it again.");
                    return;
                }
            }
            foreach (var n in l)
            {
                if (n.H == skip || (drag != null && drag.H == n.H && drag.Live)) continue;
                RECT t = TileOf(n);
                // squeezed so small it would be hard to grab again: tucked away (minimized, still running) until it is
                // clicked in the dock. Not mid-drag, so a window doesn't vanish while you are still deciding.
                if (!live && l.Count > 1 && (t.Width < HideW || t.Height < HideH))
                {
                    IntPtr hh = n.H; string title = W.Title(hh);
                    W.ShowWindowAsync(hh, 6);
                    Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = (title.Length > 40 ? title.Substring(0, 40) + "…" : title) + " is tucked away", Body = "It got too small to use. Click it in the bar to bring it back." }); });
                    continue;
                }
                if (live) { TWin lw; if (wins.TryGetValue(n.H, out lw) && (lw.Min || lw.Full)) continue; if (W.IsIconic(n.H) || W.IsZoomed(n.H)) continue; if (gliding.Remove(n.H)) { glideTo.Remove(n.H); glideAt.Remove(n.H); } Ghosts.Live(n.H, t); Animator.Live(n.H, ToWindowRect(n.H, t)); }
                else Place(n.H, t, dur, n.H == opened);
            }
            if (!live && l.Count > 1) overlapDue[ws] = DateTime.Now.AddMilliseconds(Math.Max(dur, 0) + 340);   // safety net: catch any app that refused its tile
        }

        // ---- never-overlap safety net: a moment after a layout is applied, the windows' REAL frames are checked; if an
        // app refused its tile and now overlaps a neighbour, the newest window in the overlap is floated (and its minimum
        // learned), then the rest are laid out again. Works for every layout and every stubborn app.
        static readonly Dictionary<TWs, DateTime> overlapDue = new Dictionary<TWs, DateTime>();
        static readonly Dictionary<TWs, int> overlapTries = new Dictionary<TWs, int>();
        static void OverlapGuard()
        {
            if (overlapDue.Count == 0) return;
            foreach (var kv in overlapDue.ToList())
            {
                if (DateTime.Now < kv.Value) continue;
                var ws = kv.Key; overlapDue.Remove(ws);
                TMon m = mons.FirstOrDefault(x => x.Current == ws); if (m == null) { overlapTries.Remove(ws); continue; }
                if (ws.Monocle != IntPtr.Zero || ws.NoTile || (drag != null) || gapOp != null) { overlapTries.Remove(ws); continue; }
                Compute(ws, AreaOf(m, ws));   // fresh tiles to compare against
                var l = new List<TNode>(); Leaves(ws.Root, l);
                var items = new List<KeyValuePair<IntPtr, RECT[]>>();   // [tile, actual]
                bool settling = false;
                foreach (var n in l)
                {
                    if (!W.IsWindow(n.H) || W.IsIconic(n.H) || Animator.Has(n.H) || gliding.Contains(n.H)) { settling = true; break; }
                    items.Add(new KeyValuePair<IntPtr, RECT[]>(n.H, new[] { TileOf(n), W.VisibleRect(n.H) }));
                }
                if (settling) { overlapDue[ws] = DateTime.Now.AddMilliseconds(200); continue; }   // still animating: look again soon
                if (items.Count < 2) { overlapTries.Remove(ws); continue; }
                bool anyOverlap = false;
                for (int i = 0; i < items.Count && !anyOverlap; i++)
                    for (int j = i + 1; j < items.Count && !anyOverlap; j++)
                        if (Overlap(items[i].Value[1], items[j].Value[1], 10)) anyOverlap = true;
                if (!anyOverlap) { overlapTries.Remove(ws); continue; }
                // float the real offender: the (non-floating) window whose actual frame most exceeds its tile
                IntPtr worst = IntPtr.Zero; int worstOver = 0; DateTime newest = DateTime.MinValue; RECT worstTile = new RECT(), worstVis = new RECT();
                foreach (var it in items)
                {
                    TWin x; if (!wins.TryGetValue(it.Key, out x) || x.Floating) continue;
                    RECT t = it.Value[0], v = it.Value[1];
                    int over = Math.Max(0, v.Width - t.Width) + Math.Max(0, v.Height - t.Height);
                    if (over > worstOver || (over == worstOver && over > 0 && x.Added > newest)) { worstOver = over; worst = it.Key; newest = x.Added; worstTile = t; worstVis = v; }
                }
                if (worst == IntPtr.Zero) { overlapTries.Remove(ws); continue; }
                int tries; overlapTries.TryGetValue(ws, out tries);
                if (tries >= 6) { overlapTries.Remove(ws); Log.Write("tiler: overlap guard gave up on this workspace"); continue; }
                overlapTries[ws] = tries + 1;
                TWin ovr; if (!wins.TryGetValue(worst, out ovr)) continue;
                // learn ONLY the dimension it refused (not its incidental full width/height), so it isn't over-constrained later
                int lw = worstVis.Width > worstTile.Width + 4 ? worstVis.Width : 0, lh = worstVis.Height > worstTile.Height + 4 ? worstVis.Height : 0;
                LearnMin(worst, lw, lh);
                Log.Write("tiler: " + ovr.Exe + " (" + worstVis.Width + "x" + worstVis.Height + ") refused its tile " + worstTile.Width + "x" + worstTile.Height + " and overlapped a neighbour; floating it (learned min " + lw + "x" + lh + ")");
                SetFloating(ovr, true);   // re-lays out the rest; overlapDue is re-armed by that Apply, so it keeps going until clean
            }
        }
        static bool Overlap(RECT a, RECT b, int slop) { return a.Left < b.Right - slop && a.Right > b.Left + slop && a.Top < b.Bottom - slop && a.Bottom > b.Top + slop; }

        static void Place(IntPtr h, RECT tile, int dur, bool pop)
        {
            TWin w; if (wins.TryGetValue(h, out w) && (w.Min || w.Full)) return;
            if (W.IsIconic(h) || W.IsZoomed(h) || FullScreen(h)) return;
            if (Ghosts.Has(h)) { Ghosts.Retarget(h, tile); dur = 0; pop = false; }   // hidden behind its ghost: no glide needed
            RECT to = ToWindowRect(h, tile);
            if (dur > 0 && GlideWith(h, tile, to, dur, pop)) return;
            if (pop && dur > 0)
            {
                int dx = to.Width / 14, dy = to.Height / 14;
                Animator.Move(h, to, dur + 40, new RECT(to.Left + dx, to.Top + dy, to.Right - dx, to.Bottom - dy));
            }
            else Animator.Move(h, to, dur, null);
        }
        // ---- GPU glides (Ghost.cs): the window's picture glides, the real window jumps to its tile once hidden
        static readonly HashSet<IntPtr> gliding = new HashSet<IntPtr>();
        static readonly Dictionary<IntPtr, RECT> glideTo = new Dictionary<IntPtr, RECT>();
        static readonly Dictionary<IntPtr, DateTime> glideAt = new Dictionary<IntPtr, DateTime>();
        static bool GlideWith(IntPtr h, RECT tile, RECT to, int dur, bool pop)
        {
            if (!Ghosts.GlideOk || hiddenByUs.Contains(h) || W.IsHungAppWindow(h)) return false;
            bool flying = gliding.Contains(h) || Ghosts.Gliding(h);
            if (cloakedByUs.Contains(h) && !gliding.Contains(h)) return false;   // hidden on another workspace: nobody sees it move
            RECT from = W.VisibleRect(h);
            if (pop && !flying) { int dx = tile.Width / 20, dy = tile.Height / 20; from = new RECT(tile.Left + dx, tile.Top + dy, tile.Right - dx, tile.Bottom - dy); }
            else if (!flying)
            {
                if (from.Width <= 0 || from.Height <= 0) return false;
                if (Math.Abs(from.Left - tile.Left) < 2 && Math.Abs(from.Top - tile.Top) < 2 && Math.Abs(from.Right - tile.Right) < 2 && Math.Abs(from.Bottom - tile.Bottom) < 2)
                { Animator.Move(h, to, 0, null); return true; }   // already there
                // far off screen (just restored, another monitor's corner): nothing to see, the classic way is fine
                if (W.MonitorFromRect(ref from, 0) == IntPtr.Zero) return false;
            }
            Animator.Cancel(h);
            glideTo[h] = to; glideAt[h] = DateTime.Now;
            if (gliding.Contains(h)) Animator.Move(h, to, 0, null);   // already behind its ghost: take the new tile at once
            else if (pop && !flying)
            {
                // a new window: hidden right away (it never shows at the spot it opened), placed, then its picture pops in
                if (!CloakCall(h, true)) { glideTo.Remove(h); glideAt.Remove(h); return false; }
                cloakedByUs.Add(h); gliding.Add(h); ghosted.Add(h); SaveGhosted();
                Animator.Move(h, to, 0, null);
            }
            Ghosts.Glide(h, from, tile, Ghosts.Duration(dur), pop && !flying);
            return true;
        }
        /// <summary>Ghost thread: the ghost covers the window now. Hide the real one and put it on its tile.</summary>
        public static void GlideReady(IntPtr h)
        {
            Invoke(delegate
            {
                TWin w; RECT to;
                if (!glideTo.TryGetValue(h, out to)) { Ghosts.Drop(h); return; }
                if (!wins.TryGetValue(h, out w) || w.M.Current != w.Ws || hiddenByUs.Contains(h)) { Ghosts.Drop(h); GlideDone(h); return; }
                if (!gliding.Contains(h))
                {
                    if (cloakedByUs.Contains(h) || !CloakCall(h, true)) { Ghosts.Drop(h); glideTo.Remove(h); glideAt.Remove(h); Animator.Move(h, to, animMs, null); return; }   // the classic glide instead
                    cloakedByUs.Add(h); gliding.Add(h); ghosted.Add(h); SaveGhosted();
                }
                Animator.Move(h, to, 0, null);
            }, false);
        }
        /// <summary>The glide is over (or its ghost failed): the real window shows again, if it belongs on screen.</summary>
        public static void GlideDone(IntPtr h)
        {
            Invoke(delegate
            {
                glideTo.Remove(h); glideAt.Remove(h);
                if (!gliding.Remove(h)) return;
                ghosted.Remove(h); SaveGhosted();
                TWin w;
                if (!wins.TryGetValue(h, out w) || w.Min) { if (cloakedByUs.Remove(h) && W.IsWindow(h)) CloakCall(h, false); return; }
                bool belongs = w.M.Current == w.Ws && (w.Ws.Monocle == IntPtr.Zero || w.Ws.Monocle == h || w.Floating);
                if (belongs) Show(h);   // otherwise it stays hidden with its workspace
            }, false);
        }
        /// <summary>From Tick: a glide must never keep a window hidden (a ghost that never reported back).</summary>
        static void GlideWatch()
        {
            if (glideAt.Count == 0) return;
            foreach (var kv in glideAt.ToList()) if ((DateTime.Now - kv.Value).TotalMilliseconds > 2500) { Ghosts.Drop(kv.Key); if (!gliding.Contains(kv.Key)) glideAt.Remove(kv.Key); else GlideDone(kv.Key); }
        }

        /// <summary>Windows 10/11 frames have invisible resize borders: the visible frame is what must line up with the tile.</summary>
        static RECT ToWindowRect(IntPtr h, RECT tile)
        {
            RECT wr; if (!W.GetWindowRect(h, out wr)) return tile;
            RECT vr = W.VisibleRect(h);
            int l = Clamp(vr.Left - wr.Left), t = Clamp(vr.Top - wr.Top), r = Clamp(wr.Right - vr.Right), b = Clamp(wr.Bottom - vr.Bottom);
            return new RECT(tile.Left - l, tile.Top - t, tile.Right + r, tile.Bottom + b);
        }
        static int Clamp(int v) { return v < 0 ? 0 : v > 24 ? 24 : v; }
        static bool FullScreen(IntPtr h)
        {
            RECT r; if (!W.GetWindowRect(h, out r)) return false;
            RECT m = W.MonitorRectOf(W.MonitorFromWindow(h, 2));
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom && (W.Style(h) & 0x00C00000) != 0x00C00000;
        }

        // ================================================================== showing / hiding workspaces
        static IApplicationViewCollection views; static bool viewsFailed;
        static IApplicationViewCollection Views()
        {
            if (views != null || viewsFailed) return views;
            try
            {
                var shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239")));
                var sp = (IServiceProviderML)shell; Guid g = typeof(IApplicationViewCollection).GUID; object o;
                if (sp.QueryService(ref g, ref g, out o) == 0) views = (IApplicationViewCollection)o;
            }
            catch (Exception e) { Log.Write("tiler: cloaking unavailable (" + e.Message + "), hiding windows instead"); }
            if (views == null) viewsFailed = true;
            return views;
        }
        static bool CloakCall(IntPtr h, bool hide)
        {
            var v = Views(); if (v == null) return false;
            IApplicationView view = null;
            try
            {
                if (v.GetViewForHwnd(h, out view) != 0 || view == null) return false;
                return view.SetCloak(1, hide ? 2 : 0) == 0;
            }
            catch (InvalidComObjectException) { views = null; return false; }
            catch (COMException) { views = null; return false; }
            finally { if (view != null) try { Marshal.ReleaseComObject(view); } catch { } }
        }
        static void Hide(IntPtr h)
        {
            if (gliding.Remove(h)) { ghosted.Remove(h); glideTo.Remove(h); glideAt.Remove(h); Ghosts.Drop(h); SaveGhosted(); return; }   // already hidden behind its ghost: it just stays hidden
            if (Ghosts.Gliding(h)) { Ghosts.Drop(h); glideTo.Remove(h); glideAt.Remove(h); }
            if (cloakedByUs.Contains(h) || hiddenByUs.Contains(h)) return;
            Animator.Cancel(h);
            if (CloakCall(h, true)) cloakedByUs.Add(h);
            else { hiddenByUs.Add(h); W.ShowWindowAsync(h, 0); }
        }
        static void Show(IntPtr h)
        {
            if (gliding.Contains(h)) return;   // its ghost is still gliding: it shows when the glide ends
            bool was = false;
            if (cloakedByUs.Remove(h)) { was = true; if (!CloakCall(h, false)) { views = null; CloakCall(h, false); } }
            if (hiddenByUs.Remove(h)) { was = true; W.ShowWindowAsync(h, 8); }
            if (was && Animator.Chromium(h)) Animator.Kick(h, 120);   // it may have been resized while hidden
        }
        /// <summary>The monitor's current workspace visible, every other one hidden (monocle hides the rest of its own too).</summary>
        static void ShowWs(TMon m)
        {
            for (int i = 0; i < m.Ws.Count; i++)
            {
                var ws = m.Ws[i]; bool cur = i == m.Cur;
                foreach (var h in Members(ws))
                {
                    if (!W.IsWindow(h)) continue;
                    bool show = cur && (ws.Monocle == IntPtr.Zero || ws.Monocle == h || ws.Floating.Contains(h));
                    if (show) Show(h); else Hide(h);
                }
            }
        }
        static void ReleaseAll()
        {
            foreach (var h in cloakedByUs.ToList()) CloakCall(h, false);
            foreach (var h in hiddenByUs.ToList()) W.ShowWindowAsync(h, 8);
            cloakedByUs.Clear(); hiddenByUs.Clear(); zones = new GrabZone[0];
            foreach (var h in gliding) Ghosts.Drop(h); gliding.Clear(); glideTo.Clear(); glideAt.Clear();
            foreach (var h in wins.Keys) BorderFx.Set(h, unchecked((int)0xFFFFFFFF), false);
            Animator.CancelAll();
        }

        static void Switch(TMon m, int target)
        {
            if (target < 0 || target >= m.Ws.Count) return;
            focusMon = m;
            if (m.Cur == target) return;
            quietUntil = DateTime.Now.AddMilliseconds(600);
            var from = m.Current;
            m.Prev = m.Cur; m.Cur = target;
            // pinned windows (Super+Shift+T) come along to every workspace
            foreach (var pw in wins.Values.Where(x => x.M == m && x.Ws == from && pinned.Contains(x.H)).ToList()) { RemoveFrom(pw); pw.Ws = m.Current; AddTo(pw, IntPtr.Zero, 0); }
            Apply(m, false);   // place the arriving windows before they show
            ShowWs(m);
            FocusIn(m.Current, m);
            Publish();
        }
        static void FocusIn(TWs ws, TMon m)
        {
            // a game in front keeps the focus, always (switching workspaces on the other monitor mid-game must not
            // hand the keyboard to another window or the desktop)
            IntPtr fgw = W.GetForegroundWindow(); if (fgw != IntPtr.Zero && Program.IsGame(fgw)) return;
            IntPtr t = ws.Last;
            if (t == IntPtr.Zero || !W.IsWindow(t) || ws.Minimized.Contains(t) || !Members(ws).Contains(t))
            {
                var o = Order(ws); t = o.Count > 0 ? o[0] : ws.Floating.FirstOrDefault();
            }
            if (t != IntPtr.Zero && W.IsWindow(t)) Activate(t);
            else
            {
                IntPtr desk = W.FindWindow("Progman", null);
                if (desk != IntPtr.Zero) W.SetForegroundWindow(desk);
            }
        }
        static void Activate(IntPtr h)
        {
            if (Program.IsGame(W.GetForegroundWindow()) && Program.Playing()) return;   // never yank focus out of a game
            W.Activate(h);
            if (mouseFollows) { RECT r = W.VisibleRect(h); W.SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2); }
        }

        // ================================================================== borders (Windows 11 native frame colour)
        static void SetBorderColor(IntPtr h, int bgr) { int v = bgr; W.DwmSetWindowAttribute(h, 34, ref v, 4); }
        static int Bgr(int rgb) { return ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF); }
        static void Border(IntPtr h) { Border(h, false); }
        static void Border(IntPtr h, bool flash)
        {
            TWin w; if (!wins.TryGetValue(h, out w)) return;
            if (!border) { BorderFx.Set(h, unchecked((int)0xFFFFFFFF), false); return; }
            int c = h != focused ? colUnfocus : w.Ws.Monocle == h ? colMono : w.Floating ? colFloat : colFocus;
            BorderFx.Set(h, Bgr(c), flash && h == focused && !Program.Playing());
        }

        // ================================================================== window events
        static void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || child != 0 || h == IntPtr.Zero || !Running) return;
            if (busy)
            {
                if (ev == 0x800B && !wins.ContainsKey(h)) return;
                queue.Enqueue(delegate { Handle(ev, h); });
                W.PostThreadMessage(tid, WM_APP_WAKE, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            busy = true;
            try { Handle(ev, h); } finally { busy = false; }
        }
        static void Handle(uint ev, IntPtr h)
        {
            try
            {
                if (paused && ev != 0x8001) return;
                TWin w; bool known = wins.TryGetValue(h, out w);
                switch (ev)
                {
                    case 0x800B: if (known) OnMove(w); break;                                // location change
                    case 0x8002: case 0x8018:                                               // show / uncloaked
                        if (known) { if (ev == 0x8002 && hiddenByUs.Contains(h)) break; }
                        else Track(h, true);
                        break;
                    case 0x8001: if (known) Untrack(h, true); pending.Remove(h); break;     // destroyed
                    case 0x8003:                                                            // hidden (closed to tray, ...)
                        if (known && !hiddenByUs.Contains(h) && !W.IsWindowVisible(h)) Untrack(h, true);
                        break;
                    case 0x8017:                                                            // cloaked by someone else (UWP closed, other virtual desktop)
                        if (known && !cloakedByUs.Contains(h) && W.Cloaked(h) != 0 && w.M.Current == w.Ws) Untrack(h, true);
                        break;
                    case 0x800C:                                                            // title change
                        if (pending.ContainsKey(h)) { if (W.GetWindowTextLength(h) > 0) { pending.Remove(h); Track(h, true); } }
                        else if (known && (DateTime.Now - w.Added).TotalSeconds < 3) Recheck(w);
                        break;
                    case 0x16: if (known) OnMinimize(w, true); break;
                    case 0x17: if (known) OnMinimize(w, false); else Track(h, true); break;
                    case 0x0A: if (known) DragBegin(h, null, true); break;
                    case 0x0B: if (known && drag != null && drag.H == h && drag.Native) { POINT p; W.GetCursorPos(out p); DragEnd(h, p); } break;
                    case 3: OnForeground(h, known ? w : null); break;
                }
            }
            catch (Exception e) { Log.Write("tiler event " + ev.ToString("X") + ": " + e.Message); }
        }
        /// <summary>A title change right after opening can match a float/ignore rule (e.g. "Floating Terminal").</summary>
        static void Recheck(TWin w)
        {
            int c = Classify(w.H, true);
            if (c == -1) { Untrack(w.H, false); return; }
            if (c == 1 && !w.Floating) { SetFloating(w, true); Publish(); }
        }
        static void OnForeground(IntPtr h, TWin w)
        {
            var prev = focused;
            if (w == null)
            {
                string cls = W.ClassOf(h);
                if (cls != "Progman" && cls != "WorkerW" && W.PidOf(h) != Program.Pid) { var m = MonOf(h); if (m != null) focusMon = m; }
                if (prev != IntPtr.Zero && wins.ContainsKey(prev)) { focused = IntPtr.Zero; Border(prev); }
                return;
            }
            focused = h; focusMon = w.M;
            if (prev != h && prev != IntPtr.Zero) Border(prev);
            Border(h, prev != h);   // the newly focused window's border lights up, then settles
            if (w.Ws == scratch) { if (!scratchShown && DateTime.Now >= quietUntil) ToggleScratch(); return; }   // clicked in the dock: the scratchpad opens
            if (w.M.Current != w.Ws && !w.Min)
            {
                // something brought a window of a hidden workspace forward (a link opened in the browser, the dock): go there
                if (DateTime.Now < quietUntil) { FocusIn(w.M.Current, w.M); return; }
                int wi = w.M.Ws.IndexOf(w.Ws), mi = mons.IndexOf(w.M);
                Jobs.Post(delegate { Workspaces.Goto(wi, mi); });
                return;
            }
            w.Ws.Last = h;
            if (w.Ws.Monocle != IntPtr.Zero && w.Ws.Monocle != h && !w.Floating) { SetMonocle(w.Ws, IntPtr.Zero); ShowWs(w.M); Apply(w.M, true); }
            Publish();
        }
        static void OnMinimize(TWin w, bool min)
        {
            if (w.Min == min) return;
            if (drag != null && drag.H == w.H) drag = null;
            bool cur = w.M.Current == w.Ws;
            RemoveFrom(w); w.Min = min;
            if (!min && w.M.Current != w.Ws)
            {
                // restored while its workspace is hidden: it comes to the current one
                w.Ws = w.M.Current; Show(w.H);
            }
            AddTo(w, w.Ws.Last, 0);
            if (cur || !min) Apply(w.M, true);
            Publish();
        }
        /// <summary>A managed window moved by itself: maximize / fullscreen are left alone; when it comes back it is
        /// re-tiled; an app that jumps away from its tile right after opening is put back (a few times at most).</summary>
        static void OnMove(TWin w)
        {
            IntPtr h = w.H;
            if (drag != null && drag.H == h) { if (!drag.MoveOnly) DragUpdate(); return; }
            if (w.Floating || w.Min || Animator.Has(h)) return;
            bool full = W.IsZoomed(h) || FullScreen(h);
            if (full != w.Full)
            {
                w.Full = full;
                if (!full && w.M.Current == w.Ws) Apply(w.M, true);
                return;
            }
            if (!full) CheckMin(w);   // bigger than its tile? it may be an app that can't get that small
            if (full || w.M.Current != w.Ws || (DateTime.Now - w.Added).TotalSeconds > 2.5 || w.Settles >= 3) return;
            var n = Find(w.Ws.Root, h); if (n == null || w.Ws.Monocle != IntPtr.Zero) return;
            RECT v = W.VisibleRect(h), t = TileOf(n);
            if (Math.Abs(v.Left - t.Left) > 4 || Math.Abs(v.Top - t.Top) > 4 || Math.Abs(v.Right - t.Right) > 4 || Math.Abs(v.Bottom - t.Bottom) > 4)
            {
                w.Settles++; Place(h, t, 0, false);
            }
        }

        // ================================================================== dragging (title bar, borders, Super+drag)
        class DragOp { public IntPtr H; public bool Native, Live, MoveOnly, Gap; public bool? Move; public RECT StartVis; public long LastTick; }
        static DragOp drag;
        public static IntPtr DragHwnd { get { var d = drag; return d == null ? IntPtr.Zero : d.H; } }
        /// <summary>Super+drag began on a window that fills the screen (the hook already sized it out): drop its monocle /
        /// fullscreen state so the drag and the drop treat it as an ordinary tiled window. Non-blocking (the caller is on
        /// the mouse-hook thread, which must never wait).</summary>
        public static void ClearFullFlag(IntPtr h)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(h, out w) || w.Floating || w.Min) return;
                if (w.Ws.Monocle == h) { SetMonocle(w.Ws, IntPtr.Zero); ShowWs(w.M); }
                w.Full = false;
            }, false);
        }
        /// <summary>During a Super-move drag of a tiled window: show the drop indicator over the half of the tile under
        /// the cursor where the window will land (matches Drop's side logic). Hides it over nothing tileable.</summary>
        public static void ShowDropHint(IntPtr dragged, POINT pt)
        {
            Invoke(delegate
            {
                TWin w;
                if (!wins.TryGetValue(dragged, out w) || w.Floating || w.Min) { DropHint.Hide(); return; }
                var tm = MonAt(pt.X, pt.Y) ?? w.M; var tws = tm.Current;
                if (tws.NoTile || tws.Monocle != IntPtr.Zero) { DropHint.Hide(); return; }
                Compute(tws, AreaOf(tm, tws));
                var l = new List<TNode>(); Leaves(tws.Root, l);
                TNode target = null;
                foreach (var n in l) if (n.H != dragged && n.R.Width > 0 && n.R.Contains(pt.X, pt.Y)) target = n;
                if (target == null) { DropHint.Hide(); return; }
                RECT r = TileOf(target);
                double dx = (pt.X - (r.Left + r.Right) / 2.0) / Math.Max(1, r.Width), dy = (pt.Y - (r.Top + r.Bottom) / 2.0) / Math.Max(1, r.Height);
                int side = Math.Abs(dx) >= Math.Abs(dy) ? (dx < 0 ? 1 : 2) : (dy < 0 ? 3 : 4);
                int mx = (r.Left + r.Right) / 2, my = (r.Top + r.Bottom) / 2;
                RECT region = side == 1 ? new RECT(r.Left, r.Top, mx, r.Bottom)
                            : side == 2 ? new RECT(mx, r.Top, r.Right, r.Bottom)
                            : side == 3 ? new RECT(r.Left, r.Top, r.Right, my)
                                        : new RECT(r.Left, my, r.Right, r.Bottom);
                DropHint.Show(region);
            }, false);
        }
        public static void HideDropHint() { DropHint.Hide(); }
        /// <summary>During a Super-move drag of a FLOATING window: if it's near a screen edge/corner, glow the half/quarter
        /// it would snap to (matches SnapFloating). Otherwise hide the hint.</summary>
        public static void ShowFloatSnapHint(IntPtr h, POINT pt)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(h, out w) || !w.Floating) { DropHint.Hide(); return; }
                var tm = MonAt(pt.X, pt.Y) ?? w.M; RECT a = tm.Work; int ex = 48, g = gap;
                bool left = pt.X < a.Left + ex, right = pt.X > a.Right - ex, top = pt.Y < a.Top + ex, bot = pt.Y > a.Bottom - ex;
                if (!(left || right || top || bot)) { DropHint.Hide(); return; }
                int hw = (a.Width - g) / 2, hh = (a.Height - g) / 2; int x, y, ww, hht;
                if ((left || right) && (top || bot)) { ww = hw; hht = hh; x = left ? a.Left : a.Right - hw; y = top ? a.Top : a.Bottom - hh; }
                else if (left || right) { ww = hw; hht = a.Height; x = left ? a.Left : a.Right - hw; y = a.Top; }
                else { ww = a.Width; hht = hh; x = a.Left; y = top ? a.Top : a.Bottom - hh; }
                DropHint.Show(Inset(new RECT(x, y, x + ww, y + hht), g / 2));
            }, false);
        }

        /// <summary>move: true = moving, false = resizing, null = not known yet (a native drag: decided by what changes).</summary>
        public static void DragBegin(IntPtr h, bool? move, bool native)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(h, out w) || w.Min) return;
                drag = new DragOp { H = h, Native = native, Move = move, MoveOnly = move == true, StartVis = W.VisibleRect(h) };
                Animator.Cancel(h);
            }, false);
        }
        public static void DragEnd(IntPtr h, POINT pt)
        {
            Invoke(delegate
            {
                var d = drag; if (d == null || d.H != h) return;
                drag = null; Animator.LiveDone();
                TWin w; if (!wins.TryGetValue(h, out w)) return;
                RECT v = W.VisibleRect(h);
                bool resized = Math.Abs(v.Width - d.StartVis.Width) > 2 || Math.Abs(v.Height - d.StartVis.Height) > 2;
                if (d.Move == false || resized) { if (!w.Floating) { DragUpdate(d, v); Apply(w.M, true); } EndGhosts(); Publish(); return; }
                EndGhosts();
                Drop(w, pt);
            }, false);
        }
        static void DragUpdate()
        {
            var d = drag; if (d == null) return;
            long now = Environment.TickCount;
            if (now - d.LastTick < 7) return;   // at most once per frame-ish: the end event settles the rest
            d.LastTick = now;
            DragUpdate(d, W.VisibleRect(d.H));
        }
        /// <summary>Live resize: the dragged edge moves the split it belongs to, and the neighbours follow right away.</summary>
        static void DragUpdate(DragOp d, RECT v)
        {
            TWin w; if (!wins.TryGetValue(d.H, out w) || w.Floating || w.Min || w.Full) return;
            RECT s = d.StartVis;
            bool sizeChanged = Math.Abs(v.Width - s.Width) > 1 || Math.Abs(v.Height - s.Height) > 1;
            if (d.Move == null) { if (!sizeChanged) return; d.Move = false; }
            if (d.Move == true) return;
            d.Live = true;
            var ws = w.Ws; var n = Find(ws.Root, d.H); if (n == null) return;
            bool l = Math.Abs(v.Left - s.Left) > 1, r = Math.Abs(v.Right - s.Right) > 1, t = Math.Abs(v.Top - s.Top) > 1, b = Math.Abs(v.Bottom - s.Bottom) > 1;
            if (ws.Layout == "BSP")
            {
                if (r) SetSplit(n, false, true, v.Right + n.G);
                if (l) SetSplit(n, false, false, v.Left - n.G);
                if (b) SetSplit(n, true, true, v.Bottom + n.G);
                if (t) SetSplit(n, true, false, v.Top - n.G);
            }
            else
            {
                var order = Order(ws); RECT area = AreaOf(w.M, ws); bool master = order.Count > 0 && order[0] == d.H;
                if (ws.Layout == "VerticalStack" && r && master) ws.Main = (v.Right + n.G - area.Left) / (double)area.Width;
                if (ws.Layout == "VerticalStack" && l && !master) ws.Main = (v.Left - n.G - area.Left) / (double)area.Width;
                if (ws.Layout == "RightMainVerticalStack" && l && master) ws.Main = (area.Right - v.Left + n.G) / (double)area.Width;
                if (ws.Layout == "RightMainVerticalStack" && r && !master) ws.Main = (area.Right - v.Right - n.G) / (double)area.Width;
                if (ws.Layout == "HorizontalStack" && b && master) ws.Main = (v.Bottom + n.G - area.Top) / (double)area.Height;
                if (ws.Layout == "HorizontalStack" && t && !master) ws.Main = (v.Top - n.G - area.Top) / (double)area.Height;
                ws.Main = Math.Max(0.15, Math.Min(0.85, ws.Main));
            }
            if (d.Gap) Apply(w.M, false, IntPtr.Zero, IntPtr.Zero, true);
            else Apply(w.M, false, IntPtr.Zero, d.H);
        }

        // ================================================================== the wide grab zone between tiles
        // Like Hyprland's extend_border_grab_area: the whole gap between two tiles, plus a few pixels into each window,
        // shows the resize cursor and drags the split, so you don't have to hit an app's thin border exactly.
        public class GrabZone { public RECT R; public IntPtr A, B; public bool Vert; }
        static volatile GrabZone[] zones = new GrabZone[0];
        public static GrabZone[] Zones { get { return zones; } }
        const int GrabIn = 9;   // how far the zone reaches into each window, beyond the gap
        static void BuildZones()
        {
            var list = new List<GrabZone>();
            if (!paused)
                foreach (var m in mons)
                {
                    var ws = m.Current; if (ws.NoTile || ws.Monocle != IntPtr.Zero) continue;
                    var l = new List<TNode>(); Leaves(ws.Root, l); if (l.Count < 2) continue;
                    IntPtr master = l[0].H;
                    foreach (var a in l)
                        foreach (var b in l)
                        {
                            if (a == b || a.R.Width <= 0 || b.R.Width <= 0) continue;
                            RECT ta = TileOf(a), tb = TileOf(b); int most = Math.Min(40, a.G + b.G + 4);
                            int gx = tb.Left - ta.Right, gy = tb.Top - ta.Bottom;
                            if (gx >= 0 && gx <= most)
                            {
                                int top = Math.Max(ta.Top, tb.Top), bot = Math.Min(ta.Bottom, tb.Bottom);
                                if (bot - top > 30 && Draggable(ws, a.H, b.H, master, true))
                                    list.Add(new GrabZone { R = new RECT(ta.Right - GrabIn, top, tb.Left + GrabIn, bot), A = a.H, B = b.H, Vert = true });
                            }
                            if (gy >= 0 && gy <= most)
                            {
                                int lft = Math.Max(ta.Left, tb.Left), rgt = Math.Min(ta.Right, tb.Right);
                                if (rgt - lft > 30 && Draggable(ws, a.H, b.H, master, false))
                                    list.Add(new GrabZone { R = new RECT(lft, ta.Bottom - GrabIn, rgt, tb.Top + GrabIn), A = a.H, B = b.H, Vert = false });
                            }
                        }
                }
            zones = list.ToArray();
        }
        /// <summary>Only lines that dragging actually moves (every split in BSP; the main/stack line in the stack layouts).</summary>
        static bool Draggable(TWs ws, IntPtr a, IntPtr b, IntPtr master, bool vert)
        {
            switch (ws.Layout)
            {
                case "BSP": return true;
                case "VerticalStack": return vert && a == master;
                case "RightMainVerticalStack": return vert && b == master;
                case "HorizontalStack": return !vert && a == master;
                default: return false;
            }
        }
        public static bool GapDragging { get { return gapOp != null; } }
        static DragOp gapOp; static POINT gapFrom, gapLast; static bool gapVert; static int gapQueued;
        public static void GapBegin(GrabZone z, POINT pt)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(z.A, out w) || w.Floating || w.Min || w.Full || w.M.Current != w.Ws) return;
                var n = Find(w.Ws.Root, z.A); if (n == null) return;
                gapOp = new DragOp { H = z.A, Move = false, Gap = true, StartVis = TileOf(n) };
                gapFrom = pt; gapLast = pt; gapVert = z.Vert;
            }, false);
        }
        public static void GapMove(POINT pt)
        {
            gapLast = pt;
            if (Interlocked.Exchange(ref gapQueued, 1) == 1) return;   // one update in flight at a time: always the newest point
            Invoke(delegate
            {
                Interlocked.Exchange(ref gapQueued, 0);
                var d = gapOp; if (d == null) return;
                POINT p = gapLast; RECT v = d.StartVis;
                if (gapVert) v.Right += p.X - gapFrom.X; else v.Bottom += p.Y - gapFrom.Y;
                DragUpdate(d, v);
            }, false);
        }
        public static void GapEnd()
        {
            Invoke(delegate
            {
                var d = gapOp; gapOp = null; Interlocked.Exchange(ref gapQueued, 0); Animator.LiveDone();
                TWin w; if (d != null && wins.TryGetValue(d.H, out w)) Apply(w.M, true);
                EndGhosts();
                Publish();
            }, false);
        }

        // ---- smooth live resize (Ghost.cs): the real windows hide behind their ghosts during a drag
        static readonly HashSet<IntPtr> ghosted = new HashSet<IntPtr>();
        static string GhostFile { get { return Paths.Flag("ghosted.txt"); } }
        public static void GhostReady(IntPtr h)
        {
            Invoke(delegate
            {
                TWin w;
                if ((drag == null && gapOp == null) || !wins.TryGetValue(h, out w) || w.M.Current != w.Ws || cloakedByUs.Contains(h) || hiddenByUs.Contains(h)) { Ghosts.Drop(h); return; }
                if (CloakCall(h, true)) { cloakedByUs.Add(h); ghosted.Add(h); SaveGhosted(); }
                else Ghosts.Drop(h);   // can't hide it: no ghost (it would only cover a window that still shows)
            }, false);
        }
        static void EndGhosts()
        {
            Ghosts.EndAll(300);
            if (ghosted.Count == 0) return;
            var gs = ghosted.Where(x => !gliding.Contains(x)).ToList(); ghosted.RemoveWhere(x => !gliding.Contains(x));
            // the real windows are already on their final tiles: show them under their ghosts, which leave once the apps redrew
            Later.Run(120, delegate
            {
                Invoke(delegate
                {
                    foreach (var h in gs)
                    {
                        if (!cloakedByUs.Contains(h)) continue;
                        TWin w;
                        if (!wins.TryGetValue(h, out w)) { cloakedByUs.Remove(h); if (W.IsWindow(h)) CloakCall(h, false); continue; }
                        bool belongs = w.M.Current == w.Ws && (w.Ws.Monocle == IntPtr.Zero || w.Ws.Monocle == h || w.Floating);
                        if (belongs) Show(h);
                    }
                    if (ghosted.Count == 0) SaveGhosted();
                }, false);
            });
        }
        /// <summary>Written while windows hide behind ghosts: if the shell ever died mid-drag, the next start shows them again.</summary>
        static void SaveGhosted()
        {
            try { if (ghosted.Count == 0) { if (File.Exists(GhostFile)) File.Delete(GhostFile); } else File.WriteAllLines(GhostFile, ghosted.Select(x => x.ToInt64().ToString()).ToArray()); } catch { }
        }
        static void UnghostLeftovers()
        {
            try
            {
                if (!File.Exists(GhostFile)) return;
                foreach (var line in File.ReadAllLines(GhostFile)) { long v; if (long.TryParse(line.Trim(), out v)) { var h = new IntPtr(v); if (W.IsWindow(h) && W.Cloaked(h) == 2) CloakCall(h, false); } }
                File.Delete(GhostFile);
            }
            catch { }
        }
        /// <summary>Moves the nearest split of the right orientation where this leaf is on the given side to the line at `at`.</summary>
        static void SetSplit(TNode n, bool vert, bool leafFirst, int at)
        {
            for (TNode c = n, p = n.P; p != null; c = p, p = p.P)
            {
                if (p.Vert != vert || (p.A == c) != leafFirst) continue;
                double size = vert ? p.R.Height : p.R.Width; if (size <= 0) return;
                // the split stops where either side would get smaller than its apps allow (no dead zone coming back)
                int pos = Fit(at - (vert ? p.R.Top : p.R.Left), vert ? MinH(p.A) : MinW(p.A), vert ? MinH(p.B) : MinW(p.B), (int)size);
                p.Ratio = Math.Max(0.02, Math.Min(0.98, pos / size));
                return;
            }
        }
        /// <summary>A tiled window dropped somewhere: next to the window under the mouse (on the side the mouse is on),
        /// onto another monitor, or back into its own tile.</summary>
        /// <summary>A floating window Super-dragged to a screen edge snaps to that half; to a corner, that quarter
        /// (like Windows Snap / Hyprland). Dropped away from the edges it just stays where you put it.</summary>
        static void SnapFloating(TWin w, TMon tm, POINT pt)
        {
            RECT a = tm.Work; int ex = 48, g = gap;
            bool left = pt.X < a.Left + ex, right = pt.X > a.Right - ex, top = pt.Y < a.Top + ex, bot = pt.Y > a.Bottom - ex;
            if (!(left || right || top || bot)) return;
            int hw = (a.Width - g) / 2, hh = (a.Height - g) / 2;
            int x, y, ww, hht;
            if ((left || right) && (top || bot)) { ww = hw; hht = hh; x = left ? a.Left : a.Right - hw; y = top ? a.Top : a.Bottom - hh; }      // corner -> quarter
            else if (left || right) { ww = hw; hht = a.Height; x = left ? a.Left : a.Right - hw; y = a.Top; }                                   // side -> half
            else { ww = a.Width; hht = hh; x = a.Left; y = top ? a.Top : a.Bottom - hh; }                                                       // top/bottom -> half
            RECT t = Inset(new RECT(x, y, x + ww, y + hht), g / 2);
            Animator.Move(w.H, ToWindowRect(w.H, t), anim && !Program.NoAnim ? animMs : 0, null);
        }
        static void Drop(TWin w, POINT pt)
        {
            var tm = MonAt(pt.X, pt.Y) ?? w.M;
            if (w.Floating)
            {
                if (tm != w.M) { RemoveFrom(w); w.M = tm; w.Ws = tm.Current; AddTo(w, IntPtr.Zero, 0); }
                SnapFloating(w, tm, pt);   // dropped near an edge / corner: snap to that half / quarter
                Publish(); return;
            }
            var tws = tm.Current; TNode target = null;
            if (tws.Monocle == IntPtr.Zero)
            {
                Compute(tws, AreaOf(tm, tws));
                var l = new List<TNode>(); Leaves(tws.Root, l);
                foreach (var n in l) if (n.H != w.H && n.R.Contains(pt.X, pt.Y)) target = n;
            }
            if (target == null && tm == w.M) { Apply(w.M, true); return; }
            var oldM = w.M;
            RemoveFrom(w);
            w.M = tm; w.Ws = tws;
            if (oldM != tm) { w.Added = DateTime.Now; w.Settles = 0; }
            if (target != null)
            {
                RECT r = target.R; double dx = (pt.X - (r.Left + r.Right) / 2.0) / Math.Max(1, r.Width), dy = (pt.Y - (r.Top + r.Bottom) / 2.0) / Math.Max(1, r.Height);
                int side = Math.Abs(dx) >= Math.Abs(dy) ? (dx < 0 ? 1 : 2) : (dy < 0 ? 3 : 4);
                Insert(tws, w.H, target.H, side);
            }
            else Insert(tws, w.H, tws.Last, 0);
            Apply(tm, true);
            if (oldM != tm) Apply(oldM, true);
            Publish();
        }

        // ================================================================== commands (komorebic-style)
        /// <summary>Runs a komorebic-style command line ("focus left", "move-to-workspace 2", "toggle-float"...).</summary>
        public static void Command(string args)
        {
            var a = Run.Split(args ?? ""); if (a.Count == 0) return;
            IntPtr fg = W.GetForegroundWindow();
            Invoke(delegate { try { Exec(a, fg); } catch (Exception e) { Log.Write("tiler " + args + ": " + e.Message); } }, false);
        }
        public static void FocusMonitorWorkspace(int mon, int ws) { Invoke(delegate { if (mon >= 0 && mon < mons.Count) Switch(mons[mon], ws); }, true); }
        // ---- workspace overview (Overview.cs, Super+Tab)
        public class OvWin { public IntPtr H; public RECT R; public bool Floating, Focused; }
        public class OvWs { public int Index; public List<OvWin> Wins = new List<OvWin>(); }
        public class OvMon { public int Index; public RECT Size; public int Cur; public List<OvWs> Ws = new List<OvWs>(); }
        /// <summary>Every monitor's workspaces with their windows' visible frames (hidden workspaces' windows keep theirs).</summary>
        public static List<OvMon> Snapshot()
        {
            var o = new List<OvMon>();
            Invoke(delegate
            {
                for (int mi = 0; mi < mons.Count; mi++)
                {
                    var m = mons[mi]; var om = new OvMon { Index = mi, Size = m.Size, Cur = m.Cur };
                    for (int i = 0; i < m.Ws.Count; i++)
                    {
                        var ws = m.Ws[i]; var ow = new OvWs { Index = i };
                        var tiled = Order(ws);
                        if (ws.Monocle != IntPtr.Zero && tiled.Contains(ws.Monocle)) tiled = new List<IntPtr> { ws.Monocle };
                        foreach (var h in tiled.Concat(ws.Floating))
                        {
                            if (!W.IsWindow(h) || ws.Minimized.Contains(h)) continue;
                            RECT r = W.VisibleRect(h); if (r.Width < 20 || r.Height < 20) continue;
                            ow.Wins.Add(new OvWin { H = h, R = r, Floating = ws.Floating.Contains(h), Focused = h == focused });
                        }
                        om.Ws.Add(ow);
                    }
                    o.Add(om);
                }
            }, true);
            return o;
        }
        /// <summary>Overview: go to the window's workspace and focus it.</summary>
        public static void FocusWindow(IntPtr h)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(h, out w)) { W.Activate(h); return; }
                int i = w.M.Ws.IndexOf(w.Ws);
                if (i >= 0 && w.M.Current != w.Ws) Switch(w.M, i);
                w.Ws.Last = h; Activate(h); Publish();
            }, false);
        }
        /// <summary>Overview drag and drop: the window moves to workspace `ws` of monitor `mon` (stays where you are).</summary>
        public static void MoveWindowTo(IntPtr h, int mon, int ws)
        {
            Invoke(delegate
            {
                TWin w; if (!wins.TryGetValue(h, out w) || mon < 0 || mon >= mons.Count || w.Floating && w.Ws == scratch) return;
                MoveToWorkspace(w, mons[mon], ws, false);
            }, false);
        }
        public static void FocusMonitor(int mon) { Invoke(delegate { if (mon >= 0 && mon < mons.Count) { focusMon = mons[mon]; FocusIn(focusMon.Current, focusMon); Publish(); } }, false); }

        static void Exec(List<string> a, IntPtr fg)
        {
            string c = a[0].ToLowerInvariant(), x = a.Count > 1 ? a[1].ToLowerInvariant() : "", y = a.Count > 2 ? a[2].ToLowerInvariant() : "";
            int n; int.TryParse(x, out n);
            TWin w; wins.TryGetValue(fg, out w);
            if (c == "toggle-pause") { paused = !paused; Publish(); return; }
            if (paused) return;
            var m = w != null ? w.M : FocusedMon(); if (m == null) return;
            switch (c)
            {
                case "focus": FocusDir(w, fg, x); break;
                case "move": MoveDir(w, x); break;
                case "cycle-focus": CycleFocus(w, m, x == "previous" ? -1 : 1); break;
                case "cycle-move": if (w != null && !w.Floating) { var o = Order(w.Ws); int i = o.IndexOf(fg); if (i >= 0 && o.Count > 1) Swap(w.Ws, fg, o[(i + (x == "previous" ? -1 : 1) + o.Count) % o.Count]); Apply(w.M, true); } break;
                case "promote": if (w != null && !w.Floating) { var o = Order(w.Ws); if (o.Count > 1 && o[0] != fg) { Swap(w.Ws, fg, o[0]); Apply(w.M, true); } } break;
                case "close": if (fg != IntPtr.Zero) W.PostMessage(fg, 0x0010, IntPtr.Zero, IntPtr.Zero); break;
                case "minimize": if (fg != IntPtr.Zero && !Program.IsGame(fg)) W.ShowWindowAsync(fg, 6); break;
                case "retile": LoadConfig(); BuildMonitors(); foreach (var mm in mons) Apply(mm, true); break;
                case "toggle-float": if (w != null && !w.Min) SetFloating(w, !w.Floating); break;
                case "toggle-monocle": if (w != null && !w.Floating) { SetMonocle(w.Ws, w.Ws.Monocle == fg ? IntPtr.Zero : fg); ShowWs(w.M); Apply(w.M, true); Border(fg); } break;
                case "toggle-maximize": if (w != null) { if (W.IsZoomed(fg)) W.ShowWindowAsync(fg, 9); else W.ShowWindowAsync(fg, 3); } break;
                case "toggle-tiling": m.Current.NoTile = !m.Current.NoTile; Apply(m, true); break;
                case "cycle-layout": { var ws = m.Current; int i = Array.IndexOf(Layouts, ws.Layout); ws.Layout = Layouts[(i + (x == "previous" ? Layouts.Length - 1 : 1)) % Layouts.Length]; Apply(m, true); Toast("Layout: " + Pretty(ws.Layout)); } break;
                case "change-layout": { string l = LayoutName(x); if (l != null) { m.Current.Layout = l; Apply(m, true); } } break;
                case "focus-workspace": Switch(m, n); break;
                case "cycle-workspace": Switch(m, (m.Cur + (x == "previous" ? 8 : 1)) % m.Ws.Count); break;
                case "focus-monitor": if (n >= 0 && n < mons.Count) { focusMon = mons[n]; FocusIn(focusMon.Current, focusMon); } break;
                case "cycle-monitor": if (mons.Count > 1) { int i = (mons.IndexOf(m) + 1) % mons.Count; focusMon = mons[i]; FocusIn(focusMon.Current, focusMon); } break;
                case "focus-monitor-workspace": { int mi; if (int.TryParse(x, out mi) && mi >= 0 && mi < mons.Count && int.TryParse(y, out n)) Switch(mons[mi], n); } break;
                case "move-to-workspace": case "send-to-workspace": if (w != null) MoveToWorkspace(w, w.M, n, c == "move-to-workspace"); break;
                case "flip-layout": Flip(m.Current.Root, x != "vertical", x != "horizontal"); Apply(m, true); break;
                // ---- 2.5 extras
                case "scratchpad": if (x == "toggle" || x == "show") ToggleScratch(); else if (w != null) SendScratch(w); break;
                case "pin": if (w != null) TogglePin(w); break;
                case "opacity": if (w != null) CycleOpacity(w); break;
                case "toggle-gaps": m.Current.NoGaps = !m.Current.NoGaps; Apply(m, true); Toast(m.Current.NoGaps ? "Gaps off on this workspace" : "Gaps back"); break;
                case "toggle-split": if (w != null && !w.Floating) { var nd = Find(w.Ws.Root, fg); if (nd != null && nd.P != null) { nd.P.Vert = !nd.P.Vert; Apply(w.M, true); } } break;
                case "equalize": { var ws = m.Current; Equalize(ws.Root); ws.Main = 0.5; Apply(m, true); } break;
                case "center": if (w != null) CenterFloat(w); break;
                case "close-workspace": foreach (var h in Members(m.Current)) if (W.IsWindow(h)) W.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); break;
                case "show-desktop": ShowDesktop(m); break;
                case "move-to-workspace-rel": if (w != null && w.Ws != scratch) { int cur = w.M.Ws.IndexOf(w.Ws), cnt = w.M.Ws.Count; MoveToWorkspace(w, w.M, ((cur + (x == "prev" || x == "previous" ? -1 : 1)) % cnt + cnt) % cnt, true); } break;
                case "cycle-move-to-monitor": if (w != null && mons.Count > 1) { var tm = mons[(mons.IndexOf(w.M) + (x == "previous" ? mons.Count - 1 : 1)) % mons.Count]; MoveToWorkspace(w, tm, tm.Cur, true); } break;
                case "move-to-monitor": case "send-to-monitor": if (w != null && n >= 0 && n < mons.Count) MoveToWorkspace(w, mons[n], mons[n].Cur, c == "move-to-monitor"); break;
                case "resize-axis": if (w != null) ResizeAxis(w, x, y == "increase"); break;
                case "resize-edge": if (w != null) ResizeEdge(w, x, y == "increase"); break;
                case "reload-configuration": LoadConfig(); TRules.Load(); BuildMonitors(); foreach (var mm in mons) { Apply(mm, true); } foreach (var h in wins.Keys.ToList()) Border(h); break;
                case "restore-windows": ReleaseAll(); break;
                case "stop": Jobs.Post(delegate { Stop(true); }); return;
                default: Log.Write("tiler: unknown command " + string.Join(" ", a)); return;
            }
            Publish();
        }
        static string LayoutName(string s)
        {
            string k = s.Replace("-", "").Replace("_", "").ToLowerInvariant();
            foreach (var l in Layouts) if (l.ToLowerInvariant() == k) return l;
            return null;
        }
        static string Pretty(string l) { var sb = new StringBuilder(); foreach (char ch in l) { if (char.IsUpper(ch) && sb.Length > 0) sb.Append(' '); sb.Append(ch); } return sb.ToString(); }
        static void Toast(string t) { Toast(t, ""); }
        static void Toast(string t, string b) { Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = t, Body = b }); }); }

        static void Flip(TNode n, bool horizontal, bool vertical)
        {
            if (n == null || n.Leaf) return;
            if ((!n.Vert && horizontal) || (n.Vert && vertical)) { var t = n.A; n.A = n.B; n.B = t; n.Ratio = 1 - n.Ratio; }
            Flip(n.A, horizontal, vertical); Flip(n.B, horizontal, vertical);
        }
        static void Swap(TWs ws, IntPtr a, IntPtr b)
        {
            var na = Find(ws.Root, a); var nb = Find(ws.Root, b); if (na == null || nb == null) return;
            na.H = b; nb.H = a;
        }
        static void SetMonocle(TWs ws, IntPtr h) { ws.Monocle = h; }
        static void SetFloating(TWin w, bool on)
        {
            if (w.Floating == on) return;
            RemoveFrom(w); w.Floating = on; AddTo(w, w.Ws.Last, 0);
            if (on)
            {
                RECT a = w.M.Work; int fw = a.Width * 3 / 5, fh = a.Height * 3 / 5;
                RECT t = new RECT(a.Left + (a.Width - fw) / 2, a.Top + (a.Height - fh) / 2, 0, 0); t.Right = t.Left + fw; t.Bottom = t.Top + fh;
                Animator.Move(w.H, ToWindowRect(w.H, t), anim && !Program.NoAnim ? animMs : 0, null);
                W.SetWindowPos(w.H, IntPtr.Zero, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNC);   // on top of the tiles
            }
            Apply(w.M, true);
            Border(w.H);
        }

        /// <summary>Rect used for direction finding: a tiled window's tile, else where it really is.</summary>
        static RECT Where(IntPtr h)
        {
            TWin w; if (wins.TryGetValue(h, out w) && !w.Floating && !w.Min) { var n = Find(w.Ws.Root, h); if (n != null && n.R.Width > 0) return TileOf(n); }
            return W.VisibleRect(h);
        }
        /// <summary>The closest visible window in that direction, on any monitor. tiledOnly for moves.</summary>
        static IntPtr Neighbor(RECT from, string dir, IntPtr self, bool tiledOnly)
        {
            IntPtr best = IntPtr.Zero; double bestScore = double.MaxValue;
            foreach (var m in mons)
            {
                var ws = m.Current;
                var cands = new List<IntPtr>();
                if (ws.Monocle != IntPtr.Zero) cands.Add(ws.Monocle); else cands.AddRange(Order(ws));
                if (!tiledOnly) cands.AddRange(ws.Floating);
                foreach (var h in cands)
                {
                    if (h == self || !W.IsWindow(h) || W.IsIconic(h)) continue;
                    RECT r = Where(h); double dist, off; bool overlap;
                    switch (dir)
                    {
                        case "left": if (r.Right > from.Left + 24 || r.Left >= from.Left) continue; dist = from.Left - r.Right; overlap = r.Top < from.Bottom && r.Bottom > from.Top; off = Math.Abs((r.Top + r.Bottom) - (from.Top + from.Bottom)) / 2.0; break;
                        case "right": if (r.Left < from.Right - 24 || r.Right <= from.Right) continue; dist = r.Left - from.Right; overlap = r.Top < from.Bottom && r.Bottom > from.Top; off = Math.Abs((r.Top + r.Bottom) - (from.Top + from.Bottom)) / 2.0; break;
                        case "up": if (r.Bottom > from.Top + 24 || r.Top >= from.Top) continue; dist = from.Top - r.Bottom; overlap = r.Left < from.Right && r.Right > from.Left; off = Math.Abs((r.Left + r.Right) - (from.Left + from.Right)) / 2.0; break;
                        case "down": if (r.Top < from.Bottom - 24 || r.Bottom <= from.Bottom) continue; dist = r.Top - from.Bottom; overlap = r.Left < from.Right && r.Right > from.Left; off = Math.Abs((r.Left + r.Right) - (from.Left + from.Right)) / 2.0; break;
                        default: return IntPtr.Zero;
                    }
                    double score = Math.Max(0, dist) + off * 0.25 + (overlap ? 0 : 100000);
                    if (score < bestScore) { bestScore = score; best = h; }
                }
            }
            return best;
        }
        static TMon MonitorToward(TMon m, string dir)
        {
            TMon best = null; int bestD = int.MaxValue;
            foreach (var o in mons)
            {
                if (o == m) continue; int d;
                switch (dir)
                {
                    case "left": if (o.Size.Right > m.Size.Left + 2) continue; d = m.Size.Left - o.Size.Right; break;
                    case "right": if (o.Size.Left < m.Size.Right - 2) continue; d = o.Size.Left - m.Size.Right; break;
                    case "up": if (o.Size.Bottom > m.Size.Top + 2) continue; d = m.Size.Top - o.Size.Bottom; break;
                    case "down": if (o.Size.Top < m.Size.Bottom - 2) continue; d = o.Size.Top - m.Size.Bottom; break;
                    default: continue;
                }
                if (d < bestD) { bestD = d; best = o; }
            }
            return best;
        }
        static void FocusDir(TWin w, IntPtr fg, string dir)
        {
            RECT from; TMon m;
            if (w != null && !w.Min) { from = Where(fg); m = w.M; }
            else { m = FocusedMon(); if (m == null) return; int cx = (m.Work.Left + m.Work.Right) / 2, cy = (m.Work.Top + m.Work.Bottom) / 2; from = new RECT(cx, cy, cx + 1, cy + 1); }
            if (w != null && w.Ws.Monocle == fg) { var om = MonitorToward(m, dir); if (om != null) { focusMon = om; FocusIn(om.Current, om); } return; }
            IntPtr t = Neighbor(from, dir, fg, false);
            if (t != IntPtr.Zero) { Activate(t); return; }
            var tm = MonitorToward(m, dir);
            if (tm != null) { focusMon = tm; FocusIn(tm.Current, tm); }
        }
        static void CycleFocus(TWin w, TMon m, int d)
        {
            var ws = w != null ? w.Ws : m.Current;
            var l = Order(ws); l.AddRange(ws.Floating); if (l.Count == 0) return;
            int i = w != null ? l.IndexOf(w.H) : -1;
            Activate(l[((i < 0 ? 0 : i + d) % l.Count + l.Count) % l.Count]);
        }
        static void MoveDir(TWin w, string dir)
        {
            if (w == null || w.Min) return;
            if (w.Floating)
            {
                RECT r; W.GetWindowRect(w.H, out r); int s = resizeDelta;
                int dx = dir == "left" ? -s : dir == "right" ? s : 0, dy = dir == "up" ? -s : dir == "down" ? s : 0;
                Animator.Move(w.H, new RECT(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy), anim && !Program.NoAnim ? 120 : 0, null);
                return;
            }
            IntPtr t = Neighbor(Where(w.H), dir, w.H, true);
            TWin tw = null; if (t != IntPtr.Zero) wins.TryGetValue(t, out tw);
            if (tw != null && tw.Ws == w.Ws) { Swap(w.Ws, w.H, t); Apply(w.M, true); return; }
            TMon tm = tw != null ? tw.M : MonitorToward(w.M, dir);
            if (tm == null || tm == w.M) return;
            var oldM = w.M;
            RemoveFrom(w); w.M = tm; w.Ws = tm.Current;
            int side = dir == "right" ? 1 : dir == "left" ? 2 : dir == "down" ? 3 : 4;   // land on the edge you came from
            Insert(w.Ws, w.H, tw != null ? tw.H : IntPtr.Zero, tw != null ? side : 0);
            w.Added = DateTime.Now; w.Settles = 0;   // a DPI change can make the app resize itself: settle it back
            Apply(oldM, true); Apply(tm, true);
            focusMon = tm; Activate(w.H);
        }
        static void MoveToWorkspace(TWin w, TMon tm, int target, bool follow)
        {
            if (target < 0 || target >= tm.Ws.Count) return;
            var tws = tm.Ws[target]; if (tws == w.Ws) return;
            var oldM = w.M; var oldWs = w.Ws; bool wasFocused = focused == w.H;
            RemoveFrom(w); if (oldWs.Last == w.H) oldWs.Last = IntPtr.Zero;
            w.M = tm; w.Ws = tws; AddTo(w, tws.Last, 0); tws.Last = w.H;
            if (tm.Current != tws) Hide(w.H);
            Apply(oldM, true); if (tm != oldM) Apply(tm, true);
            Publish();
            if (follow)
            {
                int mi = mons.IndexOf(tm);
                if (tm.Current == tws) Activate(w.H);
                else Jobs.Post(delegate { Workspaces.Goto(target, mi); });
            }
            else if (wasFocused) { quietUntil = DateTime.Now.AddMilliseconds(600); FocusIn(oldWs, oldM); }
        }
        static void ResizeAxis(TWin w, string axis, bool grow)
        {
            if (w.Floating) { ResizeFloating(w, axis == "vertical" ? 0 : 1, axis == "horizontal" ? 0 : 1, grow); return; }
            var ws = w.Ws; var n = Find(ws.Root, w.H); if (n == null) return;
            if (ws.Layout != "BSP") { ws.Main = Math.Max(0.15, Math.Min(0.85, ws.Main + (Order(ws).IndexOf(w.H) == 0 == grow ? 0.05 : -0.05))); Apply(w.M, true); return; }
            bool done = false;
            foreach (bool vert in new[] { false, true })
            {
                if (axis == "horizontal" && vert || axis == "vertical" && !vert) continue;
                for (TNode c = n, p = n.P; p != null; c = p, p = p.P)
                {
                    if (p.Vert != vert) continue;
                    double size = vert ? p.R.Height : p.R.Width; if (size <= 0) break;
                    double d = resizeDelta / size * (grow ? 1 : -1) * (p.A == c ? 1 : -1);
                    p.Ratio = Math.Max(0.02, Math.Min(0.98, p.Ratio + d)); done = true; break;
                }
            }
            if (done) Apply(w.M, true);
        }
        static void ResizeEdge(TWin w, string edge, bool grow)
        {
            if (w.Floating) { ResizeFloating(w, edge == "left" || edge == "right" ? 1 : 0, edge == "up" || edge == "down" ? 1 : 0, grow); return; }
            var n = Find(w.Ws.Root, w.H); if (n == null || w.Ws.Layout != "BSP") { ResizeAxis(w, edge == "left" || edge == "right" ? "horizontal" : "vertical", grow); return; }
            bool vert = edge == "up" || edge == "down", first = edge == "right" || edge == "down";
            for (TNode c = n, p = n.P; p != null; c = p, p = p.P)
            {
                if (p.Vert != vert || (p.A == c) != first) continue;
                double size = vert ? p.R.Height : p.R.Width; if (size <= 0) return;
                double d = resizeDelta / size * (grow ? 1 : -1) * (first ? 1 : -1);
                p.Ratio = Math.Max(0.02, Math.Min(0.98, p.Ratio + d)); Apply(w.M, true); return;
            }
        }
        static void ResizeFloating(TWin w, int sx, int sy, bool grow)
        {
            RECT r; W.GetWindowRect(w.H, out r); int d = (grow ? 1 : -1) * resizeDelta / 2;
            Animator.Move(w.H, new RECT(r.Left - d * sx, r.Top - d * sy, r.Right + d * sx, r.Bottom + d * sy), anim && !Program.NoAnim ? 120 : 0, null);
        }

        // ================================================================== state for the bar, dock, clip
        static void Publish()
        {
            var s = new KState { Paused = paused };
            for (int i = 0; i < mons.Count; i++)
            {
                var m = mons[i];
                var km = new KMonitor { Index = i, Size = m.Size, WorkArea = m.Work, Device = m.Device, Focused = m.Cur, Previous = m.Prev };
                for (int j = 0; j < m.Ws.Count; j++)
                {
                    var ws = m.Ws[j];
                    var kw = new KWorkspace { Index = j, Name = ws.Name, Monocle = ws.Monocle != IntPtr.Zero };
                    var l = new List<TNode>(); Leaves(ws.Root, l);
                    foreach (var n in l) { kw.Hwnds.Add(n.H); s.Tiled.Add(n.H); if (n.R.Width > 0) kw.Tiles[n.H] = TileOf(n); }
                    foreach (var h in ws.Floating) { kw.Hwnds.Add(h); kw.Floating.Add(h); }
                    foreach (var h in ws.Minimized) if (!kw.Hwnds.Contains(h)) kw.Hwnds.Add(h);
                    kw.Windows = kw.Hwnds.Count;
                    km.Workspaces.Add(kw);
                }
                s.Monitors.Add(km);
            }
            s.FocusedMonitor = Math.Max(0, mons.IndexOf(focusMon));
            Komorebi.Publish(s, true);
            if (saveDue == DateTime.MaxValue) saveDue = DateTime.Now.AddMilliseconds(600);
            BuildZones(); GrabBar.Recheck();
        }

        // ================================================================== saved state (survives shell restarts and crashes)
        static object NodeJson(TNode n)
        {
            var d = new Dictionary<string, object>();
            if (n.Leaf) d["h"] = n.H.ToInt64();
            else { d["v"] = n.Vert; d["r"] = Math.Round(n.Ratio, 4); d["a"] = NodeJson(n.A); d["b"] = NodeJson(n.B); }
            return d;
        }
        static void SaveNow()
        {
            saveDue = DateTime.MaxValue;
            try
            {
                var ms = new List<object>();
                foreach (var m in mons)
                {
                    var wl = new List<object>();
                    foreach (var ws in m.Ws)
                    {
                        var d = new Dictionary<string, object>();
                        d["layout"] = ws.Layout; d["main"] = Math.Round(ws.Main, 4); d["last"] = ws.Last.ToInt64(); d["mono"] = ws.Monocle.ToInt64();
                        if (ws.Root != null) d["tree"] = NodeJson(ws.Root);
                        d["float"] = ws.Floating.Select(h => (object)h.ToInt64()).ToList();
                        d["min"] = ws.Minimized.Select(h => (object)h.ToInt64()).ToList();
                        wl.Add(d);
                    }
                    var md = new Dictionary<string, object>(); md["dev"] = m.Device; md["cur"] = m.Cur; md["ws"] = wl; ms.Add(md);
                }
                var pids = new Dictionary<string, object>(); foreach (var kv in wins) pids[kv.Key.ToInt64().ToString()] = (long)kv.Value.Pid;
                var root = new Dictionary<string, object>(); root["v"] = 1; root["mons"] = ms; root["pids"] = pids;
                root["hidden"] = cloakedByUs.Concat(hiddenByUs).Select(h => (object)h.ToInt64()).ToList();
                string tmp = StateFile + ".tmp"; File.WriteAllText(tmp, Json.Write(root));
                if (File.Exists(StateFile)) File.Delete(StateFile); File.Move(tmp, StateFile);
            }
            catch (Exception e) { Log.Write("tiler save: " + e.Message); }
        }
        static TNode NodeFrom(object o, Func<IntPtr, bool> ok)
        {
            if (o == null) return null;
            if (Json.Get(o, "h") != null) { var h = new IntPtr(Json.Long(o, "h")); return ok(h) ? new TNode { H = h } : null; }
            var a = NodeFrom(Json.Get(o, "a"), ok); var b = NodeFrom(Json.Get(o, "b"), ok);
            if (a == null) return b; if (b == null) return a;
            var n = new TNode { Vert = Json.Get(o, "v") is bool && (bool)Json.Get(o, "v"), A = a, B = b };
            try { n.Ratio = Convert.ToDouble(Json.Get(o, "r")); } catch { }
            if (n.Ratio <= 0.05 || n.Ratio >= 0.95) n.Ratio = 0.5;
            a.P = n; b.P = n; return n;
        }

        /// <summary>Takes every open window: back onto its workspace from the saved state (or komorebi's), the rest onto
        /// the current workspace of the monitor it is on. Then hides what belongs to hidden workspaces and tiles.</summary>
        static void Adopt(KState seed)
        {
            var placed = new HashSet<IntPtr>();
            UnghostLeftovers();
            var hiddenBefore = new HashSet<IntPtr>();
            object st = null;
            try { if (File.Exists(StateFile)) st = Json.Parse(File.ReadAllText(StateFile)); } catch { }
            if (st != null)
            {
                var pids = Json.Get(st, "pids") as IDictionary<string, object>;
                foreach (var o in Json.List(st, "hidden")) hiddenBefore.Add(new IntPtr(Convert.ToInt64(o)));
                Func<IntPtr, bool> ok = delegate (IntPtr h)
                {
                    if (placed.Contains(h) || !W.IsWindow(h)) return false;
                    object p; if (pids != null && pids.TryGetValue(h.ToInt64().ToString(), out p) && Convert.ToInt64(p) != W.PidOf(h)) return false;
                    if (!hiddenBefore.Contains(h)) { int c = Classify(h, false); if (c == -1) return false; }   // (-2: no title yet, still ours)
                    placed.Add(h); return true;
                };
                foreach (var md in Json.List(st, "mons"))
                {
                    var m = mons.FirstOrDefault(x => x.Device == Json.Str(md, "dev")) ?? mons.FirstOrDefault(); if (m == null) break;
                    var wl = Json.List(md, "ws");
                    if (m.Device == Json.Str(md, "dev")) m.Cur = Math.Max(0, Math.Min(8, Json.Int(md, "cur")));
                    for (int i = 0; i < wl.Count && i < m.Ws.Count; i++)
                    {
                        var ws = m.Ws[i]; var d = wl[i];
                        string lay = Json.Str(d, "layout"); if (Layouts.Contains(lay)) ws.Layout = lay;
                        try { ws.Main = Convert.ToDouble(Json.Get(d, "main")); } catch { }
                        if (ws.Main < 0.15 || ws.Main > 0.85) ws.Main = 0.5;
                        var tree = NodeFrom(Json.Get(d, "tree"), ok);
                        if (tree != null)
                        {
                            if (ws.Root == null) ws.Root = tree;
                            else { var l = new List<TNode>(); Leaves(tree, l); foreach (var x in l) Insert(ws, x.H, IntPtr.Zero, 0); }
                        }
                        foreach (var o in Json.List(d, "float")) { var h = new IntPtr(Convert.ToInt64(o)); if (ok(h)) ws.Floating.Add(h); }
                        foreach (var o in Json.List(d, "min")) { var h = new IntPtr(Convert.ToInt64(o)); if (ok(h)) ws.Minimized.Add(h); }
                        var last = new IntPtr(Json.Long(d, "last")); if (placed.Contains(last)) ws.Last = last;
                        var mono = new IntPtr(Json.Long(d, "mono")); if (placed.Contains(mono) && Find(ws.Root, mono) != null) ws.Monocle = mono;
                    }
                }
            }
            else if (seed != null && seed.Monitors.Count > 0)
            {
                // first start after komorebi: keep its workspaces
                foreach (var km in seed.Monitors)
                {
                    var m = mons.FirstOrDefault(x => x.Size.Left == km.Size.Left && x.Size.Top == km.Size.Top) ?? mons.FirstOrDefault(); if (m == null) break;
                    m.Cur = Math.Max(0, Math.Min(8, km.Focused));
                    for (int i = 0; i < km.Workspaces.Count && i < m.Ws.Count; i++)
                    {
                        var kw = km.Workspaces[i];
                        foreach (var h in kw.Hwnds)
                        {
                            if (placed.Contains(h) || !W.IsWindow(h) || Classify(h, true) < 0) continue;
                            placed.Add(h);
                            if (W.Cloaked(h) == 2) { cloakedByUs.Add(h); hiddenBefore.Add(h); }   // komorebi left it cloaked: ours now
                            if (kw.Floating.Contains(h)) m.Ws[i].Floating.Add(h);
                            else if (W.IsIconic(h)) m.Ws[i].Minimized.Add(h);
                            else Insert(m.Ws[i], h, IntPtr.Zero, 0);
                        }
                    }
                }
            }
            // build the window records for everything placed
            foreach (var m in mons)
                foreach (var ws in m.Ws)
                    foreach (var h in Members(ws))
                    {
                        var w = new TWin { H = h, M = m, Ws = ws, Floating = ws.Floating.Contains(h), Min = ws.Minimized.Contains(h), Pid = W.PidOf(h), Exe = W.Exe(h), Cls = W.ClassOf(h), Added = DateTime.MinValue };
                        if (W.IsIconic(h) && !w.Min) { Remove(ws, h); ws.Floating.Remove(h); w.Min = true; ws.Minimized.Add(h); }
                        w.Full = W.IsZoomed(h) || FullScreen(h);
                        wins[h] = w;
                        if (hiddenBefore.Contains(h) && W.Cloaked(h) == 2) cloakedByUs.Add(h);
                        else if (hiddenBefore.Contains(h) && !W.IsWindowVisible(h)) hiddenByUs.Add(h);
                    }
            // anything else that is open
            var rest = new List<IntPtr>();
            W.EnumWindows(delegate (IntPtr h, IntPtr l) { if (!wins.ContainsKey(h)) rest.Add(h); return true; }, IntPtr.Zero);
            rest.Reverse();   // bottom of the z-order first: the window in front ends up last (focused side)
            foreach (var h in rest)
            {
                if (W.IsIconic(h))
                {
                    if (Classify(h, false) < 0) continue;
                    var m = MonOf(h); if (m == null) continue;
                    var w = new TWin { H = h, M = m, Ws = m.Current, Min = true, Pid = W.PidOf(h), Exe = W.Exe(h), Cls = W.ClassOf(h), Added = DateTime.MinValue };
                    wins[h] = w; m.Current.Minimized.Add(h); continue;
                }
                int c = Classify(h, false); if (c < 0) continue;
                var mm = MonOf(h); if (mm == null) continue;
                var tw = new TWin { H = h, M = mm, Ws = mm.Current, Floating = c == 1, Pid = W.PidOf(h), Exe = W.Exe(h), Cls = W.ClassOf(h), Added = DateTime.MinValue };
                tw.Full = W.IsZoomed(h) || FullScreen(h);
                wins[h] = tw; AddTo(tw, IntPtr.Zero, 0);
            }
            // anything we had hidden that no longer belongs anywhere comes back
            foreach (var h in hiddenBefore) if (W.IsWindow(h) && !wins.ContainsKey(h)) { if (W.Cloaked(h) == 2) CloakCall(h, false); else if (!W.IsWindowVisible(h)) W.ShowWindowAsync(h, 8); }
            focused = W.GetForegroundWindow();
            foreach (var m in mons) { ShowWs(m); Apply(m, false); }
            foreach (var h in wins.Keys.ToList()) Border(h);
            TWin fw; if (wins.TryGetValue(focused, out fw)) { focusMon = fw.M; fw.Ws.Last = focused; }
            Publish(); SaveNow();
        }

        // ================================================================== status (for Settings)
        public static string Describe()
        {
            int tiled = 0, fl = 0; foreach (var w in wins.Values) if (w.Floating) fl++; else if (!w.Min) tiled++;
            return "moonlight tiler: " + mons.Count + " monitors, " + tiled + " tiled, " + fl + " floating" + (paused ? " (paused)" : "");
        }
    }

    // ------------------------------------------------------------------ rules (komorebi's format)
    static class TRules
    {
        class R { public string Kind = "", Id = "", How = ""; }
        static List<List<R>> ignore = new List<List<R>>(), floating = new List<List<R>>(), manage = new List<List<R>>(), layered = new List<List<R>>();
        public static void Load()
        {
            var ig = new List<List<R>>(); var fl = new List<List<R>>(); var mg = new List<List<R>>(); var ly = new List<List<R>>();
            try
            {
                string cfgf = Path.Combine(Paths.Config, @"komorebi\komorebi.json");
                if (File.Exists(cfgf))
                {
                    var c = Json.Parse(File.ReadAllText(cfgf));
                    Add(Json.Get(c, "ignore_rules"), ig); Add(Json.Get(c, "floating_applications"), fl); Add(Json.Get(c, "float_rules"), fl);
                    Add(Json.Get(c, "manage_rules"), mg); Add(Json.Get(c, "layered_applications"), ly);
                }
                string appf = Path.Combine(Paths.Config, @"komorebi\applications.json");
                if (File.Exists(appf))
                {
                    var a = Json.Parse(File.ReadAllText(appf)) as IDictionary<string, object>;
                    if (a != null) foreach (var kv in a)
                        {
                            if (kv.Key.StartsWith("$")) continue;
                            Add(Json.Get(kv.Value, "ignore"), ig); Add(Json.Get(kv.Value, "floating"), fl); Add(Json.Get(kv.Value, "float"), fl);
                            Add(Json.Get(kv.Value, "manage"), mg); Add(Json.Get(kv.Value, "layered"), ly);
                        }
                }
                string uf = Path.Combine(Paths.Config, @"moonlight\rules.json");
                if (File.Exists(uf))
                    foreach (var r in Json.List(Json.Parse(File.ReadAllText(uf))))
                    {
                        string kind = Json.Str(r, "kind"), id = Json.Str(r, "id");
                        if (kind == "" || id == "") continue;
                        var one = new R { Kind = char.ToUpperInvariant(kind[0]) + kind.Substring(1).ToLowerInvariant(), Id = id, How = "Legacy" };
                        (Json.Str(r, "rule") == "ignore" ? ig : fl).Add(new List<R> { one });
                    }
            }
            catch (Exception e) { Log.Write("tiler rules: " + e.Message); }
            ignore = ig; floating = fl; manage = mg; layered = ly;
        }
        static void Add(object list, List<List<R>> into)
        {
            foreach (var e in Json.List(list))
            {
                var g = new List<R>();
                if (e is IList) { foreach (var x in (IList)e) { var r = One(x); if (r != null) g.Add(r); } }
                else { var r = One(e); if (r != null) g.Add(r); }
                if (g.Count > 0) into.Add(g);
            }
        }
        static R One(object o)
        {
            string k = Json.Str(o, "kind"), id = Json.Str(o, "id"); if (k == "" || id == "") return null;
            string how = Json.Str(o, "matching_strategy"); return new R { Kind = k, Id = id, How = how == "" ? "Legacy" : how };
        }
        public static bool Ignore(string exe, string cls, string title, string path) { return Any(ignore, exe, cls, title, path); }
        public static bool Float(string exe, string cls, string title, string path) { return Any(floating, exe, cls, title, path); }
        public static bool Manage(string exe, string cls, string title, string path) { return Any(manage, exe, cls, title, path); }
        public static bool Layered(string exe, string cls, string title, string path) { return Any(layered, exe, cls, title, path); }
        static bool Any(List<List<R>> rules, string exe, string cls, string title, string path)
        {
            foreach (var g in rules)
            {
                bool all = true;
                foreach (var r in g) if (!Match(r, exe, cls, title, path)) { all = false; break; }
                if (all) return true;
            }
            return false;
        }
        static bool Match(R r, string exe, string cls, string title, string path)
        {
            string v;
            switch (r.Kind) { case "Exe": v = exe; break; case "Class": v = cls; break; case "Title": v = title; break; case "Path": v = path; break; default: return false; }
            v = v ?? ""; string id = r.Id; var cmp = StringComparison.OrdinalIgnoreCase;
            switch (r.How)
            {
                case "Equals": return string.Equals(v, id, cmp);
                case "DoesNotEqual": return !string.Equals(v, id, cmp);
                case "StartsWith": return v.StartsWith(id, cmp);
                case "DoesNotStartWith": return !v.StartsWith(id, cmp);
                case "EndsWith": return v.EndsWith(id, cmp);
                case "DoesNotEndWith": return !v.EndsWith(id, cmp);
                case "Contains": return v.IndexOf(id, cmp) >= 0;
                case "DoesNotContain": return v.IndexOf(id, cmp) < 0;
                case "Regex": try { return System.Text.RegularExpressions.Regex.IsMatch(v, id); } catch { return false; }
                default: return r.Kind == "Exe" ? string.Equals(v, id, cmp) : v.IndexOf(id, cmp) >= 0;   // Legacy
            }
        }
    }

    // ------------------------------------------------------------------ smooth window moves
    /// <summary>Glides windows to their new place in step with the screen refresh (ease-out). Moves are posted to the
    /// app (never waits on it), so a busy or frozen app can't stall anything.</summary>
    public static class Animator
    {
        class Item { public RECT From, To; public double Start; public int Dur; }
        static readonly Dictionary<IntPtr, Item> items = new Dictionary<IntPtr, Item>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Thread thread;
        public static bool Busy { get { lock (items) return items.Count > 0; } }
        public static bool Has(IntPtr h) { lock (items) return items.ContainsKey(h); }
        public static void Cancel(IntPtr h) { lock (items) items.Remove(h); }
        public static void CancelAll() { lock (items) items.Clear(); }

        /// <summary>dur 0 = jump there now. from = start rect (default: where the window is, or where its glide is).</summary>
        public static void Move(IntPtr h, RECT to, int dur, RECT? from)
        {
            RECT cur;
            lock (items)
            {
                Item it;
                if (from.HasValue) cur = from.Value;
                else if (items.TryGetValue(h, out it)) cur = At(it, clock.Elapsed.TotalMilliseconds);
                else if (!W.GetWindowRect(h, out cur)) return;
                bool same = Math.Abs(cur.Left - to.Left) < 2 && Math.Abs(cur.Top - to.Top) < 2 && Math.Abs(cur.Right - to.Right) < 2 && Math.Abs(cur.Bottom - to.Bottom) < 2;
                if (dur <= 0 || (same && !from.HasValue))
                {
                    items.Remove(h);
                    RECT now; W.GetWindowRect(h, out now);
                    if (now.Left != to.Left || now.Top != to.Top || now.Right != to.Right || now.Bottom != to.Bottom) Set(h, to);
                    return;
                }
                items[h] = new Item { From = cur, To = to, Start = clock.Elapsed.TotalMilliseconds, Dur = dur };
                if (from.HasValue) Set(h, cur);
                if (thread == null) { thread = new Thread(Loop, 256 * 1024); thread.IsBackground = true; thread.Name = "animator"; thread.Priority = ThreadPriority.AboveNormal; thread.Start(); }
            }
            wake.Set();
        }
        static RECT At(Item it, double now)
        {
            double k = Math.Min(1, (now - it.Start) / it.Dur), e = 1 - Math.Pow(1 - k, 3);
            return new RECT(L(it.From.Left, it.To.Left, e), L(it.From.Top, it.To.Top, e), L(it.From.Right, it.To.Right, e), L(it.From.Bottom, it.To.Bottom, e));
        }
        static int L(int a, int b, double e) { return (int)Math.Round(a + (b - a) * e); }
        static void Set(IntPtr h, RECT r)
        {
            if (W.IsHungAppWindow(h)) return;
            RECT was; bool resized = W.GetWindowRect(h, out was) && (was.Width != r.Width || was.Height != r.Height);
            W.SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_ASYNC | 0x200);
            if (resized && Chromium(h)) Kick(h, 200);
        }

        // ---- live resize (dragging a border or the gap): the neighbours follow the mouse. Slow apps (Chrome / Electron
        // redraw on every size) can't keep up with a new size per mouse move, the sizes queue up and the window lags
        // further and further behind. So a window only gets the NEWEST size, once it has taken the one before.
        class Sent { public RECT R; public int T; public RECT Next; public bool HasNext; }
        static readonly Dictionary<IntPtr, Sent> sent = new Dictionary<IntPtr, Sent>();
        static bool flushing;
        public static void Live(IntPtr h, RECT to)
        {
            lock (items) items.Remove(h);
            lock (sent)
            {
                Sent s;
                if (sent.TryGetValue(h, out s))
                {
                    if (Same(s.R, to) && !s.HasNext) return;
                    if (!Arrived(h, s)) { s.Next = to; s.HasNext = true; if (!flushing) { flushing = true; Later.Run(8, Flush); } return; }
                }
                else { s = new Sent(); sent[h] = s; if (sent.Count > 64) sent.Clear(); sent[h] = s; }
                s.R = to; s.T = Environment.TickCount; s.HasNext = false;
            }
            Set(h, to);
        }
        static bool Arrived(IntPtr h, Sent s)
        {
            if (unchecked(Environment.TickCount - s.T) > 90) return true;   // never wait on a window for long
            RECT now; return !W.GetWindowRect(h, out now) || Same(now, s.R);
        }
        static void Flush()
        {
            var go = new List<KeyValuePair<IntPtr, RECT>>(); bool more = false;
            lock (sent)
            {
                foreach (var kv in sent)
                {
                    var s = kv.Value; if (!s.HasNext) continue;
                    if (Arrived(kv.Key, s)) { s.R = s.Next; s.T = Environment.TickCount; s.HasNext = false; go.Add(new KeyValuePair<IntPtr, RECT>(kv.Key, s.R)); }
                    else more = true;
                }
                flushing = more;
            }
            foreach (var g in go) if (W.IsWindow(g.Key)) Set(g.Key, g.Value);
            if (more) Later.Run(8, Flush);
        }
        /// <summary>The drag is over: forget what was sent (the final layout is placed normally).</summary>
        public static void LiveDone() { lock (sent) sent.Clear(); }
        static bool Same(RECT a, RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

        // ---- Chrome / Electron (Discord, Spotify, VS Code...): after quick resizes, or a resize while the window was
        // hidden on another workspace, they can keep drawing at an older size: an empty gray strip at the bottom.
        // A moment after the last size change, a real 1-pixel size change and back makes them draw at their true size.
        static readonly Dictionary<IntPtr, bool> chromium = new Dictionary<IntPtr, bool>();
        static readonly Dictionary<IntPtr, int> kickDue = new Dictionary<IntPtr, int>();
        public static bool Chromium(IntPtr h)
        {
            lock (chromium)
            {
                bool c; if (chromium.TryGetValue(h, out c)) return c;
                if (chromium.Count > 400) chromium.Clear();
                c = W.ClassOf(h).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal); chromium[h] = c; return c;
            }
        }
        /// <summary>Asks for the redraw nudge `ms` after the last call for this window (calls in between only push it later).</summary>
        public static void Kick(IntPtr h, int ms)
        {
            lock (kickDue) { bool waiting = kickDue.ContainsKey(h); kickDue[h] = Environment.TickCount + ms; if (waiting) return; }
            Later.Run(ms, delegate { KickFire(h); });
        }
        static void KickFire(IntPtr h)
        {
            int left;
            lock (kickDue)
            {
                int due; if (!kickDue.TryGetValue(h, out due)) return;
                left = unchecked(due - Environment.TickCount);
                if (left <= 5 && !Has(h)) kickDue.Remove(h);
            }
            if (left > 5 || Has(h)) { Later.Run(Math.Max(30, left), delegate { KickFire(h); }); return; }
            if (!W.IsWindow(h) || !W.IsWindowVisible(h) || W.Cloaked(h) != 0 || W.IsHungAppWindow(h) || W.IsIconic(h) || W.IsZoomed(h)) return;
            if (Program.IsGame(h) || Clip.IsClipped(h) || Tiler.DragHwnd != IntPtr.Zero || Tiler.GapDragging) return;   // cut windows can't shrink anyway; never mid-drag
            RECT r; if (!W.GetWindowRect(h, out r) || r.Height < 50) return;
            uint f = W.SWP_NOMOVE | W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_ASYNC | 0x200;
            W.SetWindowPos(h, IntPtr.Zero, 0, 0, r.Width, r.Height - 1, f);
            W.SetWindowPos(h, IntPtr.Zero, 0, 0, r.Width, r.Height, f);
        }
        static void Loop()
        {
            var batch = new List<KeyValuePair<IntPtr, RECT>>();
            while (true)
            {
                bool any; lock (items) any = items.Count > 0;
                if (!any) { wake.WaitOne(); continue; }
                W.DwmFlush();
                double now = clock.Elapsed.TotalMilliseconds;
                batch.Clear(); var finished = new List<KeyValuePair<IntPtr, RECT>>();
                lock (items)
                {
                    foreach (var kv in items.ToList())
                    {
                        batch.Add(new KeyValuePair<IntPtr, RECT>(kv.Key, At(kv.Value, now)));
                        if (now - kv.Value.Start >= kv.Value.Dur) { items.Remove(kv.Key); finished.Add(new KeyValuePair<IntPtr, RECT>(kv.Key, kv.Value.To)); }
                    }
                }
                foreach (var b in batch) if (W.IsWindow(b.Key)) Set(b.Key, b.Value);
                foreach (var f in finished) { var ff = f; Later.Run(140, delegate { Settle(ff.Key, ff.Value); }); }
            }
        }
        /// <summary>After a glide: Chrome / Electron apps (Discord, Spotify...) can miss the last of the quick resize steps
        /// and keep drawing at an older size (an empty strip at the bottom). So the final size is set once more for
        /// real (not posted), and the frame is told to re-measure, which makes them redraw at their true size.</summary>
        static void Settle(IntPtr h, RECT to)
        {
            if (Has(h) || !W.IsWindow(h) || W.IsHungAppWindow(h) || W.IsIconic(h) || W.IsZoomed(h)) return;
            RECT now; if (!W.GetWindowRect(h, out now)) return;
            if (now.Left != to.Left || now.Top != to.Top || now.Right != to.Right || now.Bottom != to.Bottom)
                W.SetWindowPos(h, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, W.SWP_NOZORDER | W.SWP_NOACTIVATE | 0x200);
            W.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_FRAMECHANGED | W.SWP_ASYNC | 0x200);
        }
    }

    /// <summary>Window borders fade between colours (DWM's own frame line, DWMWA_BORDER_COLOR), and the window that
    /// just got the focus flashes white for a moment, like Hyprland's border animation. data\no-border-anim = instant.</summary>
    public static class BorderFx
    {
        class B { public int From, To, Cur, Then = -1, ThenDur; public double T0; public int Dur; }
        static readonly Dictionary<IntPtr, B> live = new Dictionary<IntPtr, B>();
        static readonly Dictionary<IntPtr, int> shown = new Dictionary<IntPtr, int>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Thread thread;
        static bool Enabled { get { return !Program.NoAnim && !File.Exists(Paths.Flag("no-border-anim")); } }
        static void Put(IntPtr h, int bgr) { int v = bgr; W.DwmSetWindowAttribute(h, 34, ref v, 4); }
        static bool Special(int c) { return unchecked((uint)c) >= 0xFFFFFFFE; }
        public static void Set(IntPtr h, int bgr, bool flash)
        {
            bool now = false;
            lock (live)
            {
                if (shown.Count > 600) shown.Clear();
                int cur; bool known = shown.TryGetValue(h, out cur) && !Special(cur);
                B b; bool moving = live.TryGetValue(h, out b);
                if (moving) cur = b.Cur;
                if (Special(bgr) || !Enabled || (!known && !moving && !flash)) { live.Remove(h); shown[h] = bgr; now = true; }
                else
                {
                    if (!known && !moving) cur = bgr;
                    if (cur == bgr && !flash) { live.Remove(h); shown[h] = bgr; return; }
                    var nb = new B { From = cur, Cur = cur, T0 = clock.Elapsed.TotalMilliseconds };
                    if (flash) { nb.To = 0xFFFFFF; nb.Dur = 90; nb.Then = bgr; nb.ThenDur = 320; } else { nb.To = bgr; nb.Dur = 200; }
                    live[h] = nb;
                }
            }
            if (now) { Put(h, bgr); return; }
            if (thread == null) { thread = new Thread(Loop) { IsBackground = true, Name = "borders", Priority = ThreadPriority.BelowNormal }; thread.Start(); }
            wake.Set();
        }
        static int Mix(int a, int b, double t)
        {
            int r = (int)Math.Round((a & 0xFF) + ((b & 0xFF) - (a & 0xFF)) * t), g = (int)Math.Round(((a >> 8) & 0xFF) + (((b >> 8) & 0xFF) - ((a >> 8) & 0xFF)) * t),
                bl = (int)Math.Round(((a >> 16) & 0xFF) + (((b >> 16) & 0xFF) - ((a >> 16) & 0xFF)) * t);
            return r | (g << 8) | (bl << 16);
        }
        static void Loop()
        {
            var go = new List<KeyValuePair<IntPtr, int>>();
            while (true)
            {
                bool any; lock (live) any = live.Count > 0;
                if (!any) { wake.WaitOne(); continue; }
                if (W.DwmFlush() != 0) Thread.Sleep(12);
                double t = clock.Elapsed.TotalMilliseconds; go.Clear();
                lock (live)
                {
                    foreach (var kv in live.ToList())
                    {
                        var b = kv.Value; double k = Math.Min(1, (t - b.T0) / b.Dur), e = 1 - Math.Pow(1 - k, 3);
                        int c = Mix(b.From, b.To, e); b.Cur = c; shown[kv.Key] = c; go.Add(new KeyValuePair<IntPtr, int>(kv.Key, c));
                        if (k >= 1)
                        {
                            if (b.Then >= 0) { b.From = b.To; b.To = b.Then; b.Then = -1; b.Dur = b.ThenDur; b.T0 = t; }
                            else live.Remove(kv.Key);
                        }
                    }
                }
                foreach (var g in go) if (W.IsWindow(g.Key)) Put(g.Key, g.Value); else lock (live) live.Remove(g.Key);
            }
        }
    }
}
