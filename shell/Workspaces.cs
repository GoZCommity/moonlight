// Moonlight shell: workspace switching with a Hyprland-style slide, the Windows taskbar kept hidden, tiling kept
// alive, and the "no overlap" clip for apps that refuse to get as small as their tile.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace Moonlight
{
    public static class Workspaces
    {
        static readonly object gate = new object();
        public static int SlideMs = 220;

        public static void Goto(int target, int mon)
        {
            var st = Komorebi.State;
            if (mon < 0) mon = st.FocusedMonitor;
            if (mon < 0 || mon >= st.Monitors.Count) { Komorebi.Command("focus-workspace " + target); return; }
            var m = st.Monitors[mon];
            if (target < 0 || target >= m.Workspaces.Count) return;
            int cur = m.Focused;
            // Super+number on the workspace you're already on: back to the one you came from (Hyprland's back-and-forth)
            if (cur == target) { if (m.Previous < 0 || m.Previous == cur || m.Previous >= m.Workspaces.Count || File.Exists(Paths.Flag("no-ws-back"))) return; target = m.Previous; }
            int to = target;
            Slide(m, to > cur ? 1 : -1, delegate { Komorebi.FocusMonitorWorkspace(mon, to); });
        }
        public static void Step(int d, int mon)
        {
            var st = Komorebi.State;
            if (mon < 0) mon = st.FocusedMonitor;
            if (mon < 0 || mon >= st.Monitors.Count) { Komorebi.Command("cycle-workspace " + (d > 0 ? "next" : "previous")); return; }
            var m = st.Monitors[mon];
            int n = m.Workspaces.Count; if (n == 0) return;
            int target = (m.Focused + d + n) % n;
            Slide(m, d, delegate { Komorebi.FocusMonitorWorkspace(mon, target); });
        }
        /// <summary>Super+scroll. Each notch only moves the target (where you want to end up); one slide runs at a time
        /// and goes straight to the target, so fast scrolling never queues up slides that keep going after you stop.</summary>
        public static void StepAt(int d, POINT p)
        {
            var st = Komorebi.State;
            var m = st.MonitorAt(p.X, p.Y);
            if (m == null) { Step(d, -1); return; }
            int n = m.Workspaces.Count; if (n == 0) return;
            int mi = m.Index;
            lock (scrollGate)
            {
                int from = scrollTarget.ContainsKey(mi) ? scrollTarget[mi] : m.Focused;
                int target = from + d;
                if (target < 0 || target >= n) return;   // scrolling stops at the first / last workspace
                scrollTarget[mi] = target;
                if (scrollBusy.Contains(mi)) return;     // a slide is running: it picks up the new target when done
                scrollBusy.Add(mi);
            }
            Drive(mi, () => { var mm = Komorebi.State.Monitors.FirstOrDefault(x => x.Index == mi); return mm == null ? -1 : mm.Focused; },
                (cur, to) => { var mm = Komorebi.State.Monitors.FirstOrDefault(x => x.Index == mi); if (mm != null) Slide(mm, to > cur ? 1 : -1, delegate { Komorebi.FocusMonitorWorkspace(mi, to); }); });
        }
        static readonly object scrollGate = new object();
        static readonly Dictionary<int, int> scrollTarget = new Dictionary<int, int>();
        static readonly HashSet<int> scrollBusy = new HashSet<int>();
        /// <summary>Slides until the monitor is on the latest target (normally one slide, at most one more).</summary>
        static void Drive(int mi, Func<int> current, Action<int, int> slide)
        {
            for (int guard = 0; guard < 12; guard++)
            {
                int target, cur = current();
                lock (scrollGate)
                {
                    if (!scrollTarget.TryGetValue(mi, out target) || cur < 0 || target == cur) { scrollTarget.Remove(mi); scrollBusy.Remove(mi); return; }
                }
                slide(cur, target);
                if (current() == cur) Thread.Sleep(30);   // the switch is applied on the tiler thread: give it a moment
            }
            lock (scrollGate) { scrollTarget.Remove(mi); scrollBusy.Remove(mi); }
        }
        /// <summary>Tests: the same logic with a fake 250 ms "slide", nothing on screen changes. Logs every slide.</summary>
        public static void ScrollDryRun(int notches, int d, int gapMs)
        {
            int fake = 4; const int mi = 99;
            new Thread(delegate ()
            {
                Log.Write("scroll test: start on " + (fake + 1) + ", " + notches + " notches " + (d > 0 ? "down" : "up") + " every " + gapMs + " ms");
                for (int i = 0; i < notches; i++)
                {
                    bool start = false;
                    lock (scrollGate)
                    {
                        int from = scrollTarget.ContainsKey(mi) ? scrollTarget[mi] : fake, t = from + d;
                        if (t >= 0 && t < 9) { scrollTarget[mi] = t; if (!scrollBusy.Contains(mi)) { scrollBusy.Add(mi); start = true; } }
                    }
                    if (start) Jobs.Post(delegate { Drive(mi, () => fake, (cur, to) => { Log.Write("scroll test: slide " + (cur + 1) + " -> " + (to + 1)); Thread.Sleep(250); fake = to; }); Log.Write("scroll test: settled on " + (fake + 1)); });
                    Thread.Sleep(gapMs);
                }
            }) { IsBackground = true }.Start();
        }

        static SlideWindow win;
        public static void InitSlide() { win = new SlideWindow(); }

        /// <summary>Snapshot the monitor, cover it, switch underneath, then slide the snapshot away.</summary>
        static void Slide(KMonitor m, int dir, Action doSwitch)
        {
            lock (gate)
            {
                if (Flags.NoSlide || win == null || Program.Playing()) { doSwitch(); return; }
                RECT wa = m.Size;
                var bar = Program.Bars.FirstOrDefault(b => b.Scr.Bounds.Contains(m.Size.Left + m.Size.Width / 2, m.Size.Top + m.Size.Height / 2));
                if (bar != null) wa.Top += bar.H;   // everything below the bar
                int x = wa.Left, y = wa.Top, w = wa.Width, h = wa.Height;
                if (w <= 0 || h <= 0) { doSwitch(); return; }
                Bitmap snap = null;
                try
                {
                    snap = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(snap)) g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                }
                catch { if (snap != null) snap.Dispose(); doSwitch(); return; }
                var done = new ManualResetEvent(false);
                Program.UI(delegate { win.Present(snap, x, y, 255); W.ShowWindow(win.Handle, 4); W.SetWindowPos(win.Handle, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE); done.Set(); });
                done.WaitOne(300);
                doSwitch();
                Thread.Sleep(35);   // let the new workspace's windows appear under the cover
                var sw = Stopwatch.StartNew();
                while (true)
                {
                    double k = Math.Min(1.0, sw.Elapsed.TotalMilliseconds / SlideMs);
                    double e = 1 - Math.Pow(1 - k, 3);
                    int px = (int)(x - dir * w * e);
                    byte a = (byte)Math.Max(0, Math.Min(255, 255 * (1 - k * k)));
                    win.MoveTo(px, y, a);
                    if (k >= 1) break;
                    W.DwmFlush();
                }
                Program.UI(delegate { W.ShowWindow(win.Handle, 0); });
                snap.Dispose();
            }
        }

        class SlideWindow : LayerWindow
        {
            public SlideWindow() { ClickThrough = true; NoActivate = true; Topmost = true; Text = "Moonlight Slide"; CreateHandle(); }
        }
    }

    public static class Taskbar
    {
        public static volatile bool Hide = true;
        static volatile IntPtr[] bars = new IntPtr[0];
        public static bool IsTaskbar(IntPtr h) { foreach (var b in bars) if (b == h) return true; return false; }

        static IntPtr[] Find()
        {
            var o = new List<IntPtr>();
            foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                IntPtr h = IntPtr.Zero;
                while ((h = W.FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
                    if (W.PidOf(h) != Program.Pid) o.Add(h);
            }
            return o.ToArray();
        }
        /// <summary>Explorer remembers auto-hide in StuckRects3 (byte 8: 3 = auto-hide, 2 = always shown), so an
        /// Explorer restart keeps it too.</summary>
        static void RememberAutoHide(bool on)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3", true))
                {
                    var b = k == null ? null : k.GetValue("Settings") as byte[];
                    if (b != null && b.Length > 8 && b[8] != (on ? 3 : 2)) { b[8] = (byte)(on ? 3 : 2); k.SetValue("Settings", b, Microsoft.Win32.RegistryValueKind.Binary); }
                }
            }
            catch { }
        }
        static void SetAutoHide(bool on)
        {
            RememberAutoHide(on);
            var abd = new APPBARDATA(); abd.cbSize = Marshal.SizeOf(abd);
            foreach (var b in bars) if (W.ClassOf(b) == "Shell_TrayWnd") abd.hWnd = b;
            abd.lParam = (IntPtr)(on ? 1 : 2);
            W.SHAppBarMessage(0x0A, ref abd);
        }

        public static void Guard()
        {
            var t = new Thread(delegate ()
            {
                bool? was = null; IntPtr lastMain = IntPtr.Zero;
                while (true)
                {
                    try
                    {
                        bool want = !Flags.ShowTaskbar;
                        bars = Find(); Hide = want;
                        IntPtr main = bars.FirstOrDefault(b => W.ClassOf(b) == "Shell_TrayWnd");
                        if (main != lastMain) { lastMain = main; was = null; }   // Explorer (re)started
                        if (want)
                        {
                            if (was != true) SetAutoHide(true);   // a hidden taskbar must not reserve screen space
                            foreach (var b in bars) if (W.IsWindowVisible(b)) W.ShowWindow(b, 0);
                        }
                        else if (was == true) { foreach (var b in bars) W.ShowWindow(b, 5); SetAutoHide(false); }
                        was = want;

                    }
                    catch { }
                    Thread.Sleep(1500);
                }
            });
            t.IsBackground = true; t.Name = "taskbar"; t.Start();
        }
        public static void Restore()
        {
            bars = Find(); foreach (var b in bars) W.ShowWindow(b, 5);
        }
    }

    /// <summary>Hyprland never lets tiled windows overlap. Some Windows apps refuse to shrink below their own minimum
    /// size and would cover their neighbour, so a tiled window bigger than its tile is visually cut to exactly its
    /// tile, and the cut is lifted the moment it fits again. Driven by komorebi's own change events, no polling.</summary>
    public static class Clip
    {
        static readonly Dictionary<IntPtr, RECT> clipped = new Dictionary<IntPtr, RECT>();
        static volatile Dictionary<IntPtr, RECT> layout = new Dictionary<IntPtr, RECT>();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static WinEventProc locProc = OnLocation;

        public static void Start()
        {
            Komorebi.Changed += delegate
            {
                var d = new Dictionary<IntPtr, RECT>();
                foreach (var m in Komorebi.State.Monitors) { var w = m.Current; if (w != null && !w.Monocle) foreach (var kv in w.Tiles) d[kv.Key] = kv.Value; }
                layout = d; wake.Set();
            };
            var t = new Thread(Loop); t.IsBackground = true; t.Name = "clip"; t.Start();
            Program.UI(delegate { W.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, locProc, 0, 0, 2); });  // EVENT_OBJECT_LOCATIONCHANGE
        }
        static void OnLocation(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj == 0 && child == 0 && layout.ContainsKey(hwnd)) wake.Set();
        }
        static void Loop()
        {
            while (true)
            {
                wake.WaitOne(1500);
                Thread.Sleep(60);   // let a burst of moves (tiling animation, drag) settle: judge it once, no flicker
                if (Animator.Busy) { wake.Set(); continue; }   // windows still gliding to their tiles: judge them once they arrive
                try { Pass(); } catch (Exception e) { Log.Write("clip: " + e.Message); }
            }
        }
        static void Pass()
        {
            var lay = layout; IntPtr busy = Input.DragHwnd;
            // mid-drag (a border, the gap): re-cutting the neighbours on every step makes them repaint and stutter;
            // the end of the drag publishes the new tiles, which wakes this up again
            if (Tiler.DragHwnd != IntPtr.Zero || Tiler.GapDragging) return;
            if (Flags.NoClip || !Komorebi.Online || Tiler.Running) {   // Moonlight's own tiler never cuts: it keeps tiles at least as big as each app allows
                 foreach (var h in new List<IntPtr>(clipped.Keys)) Unclip(h); return; }
            foreach (var kv in lay)
            {
                IntPtr h = kv.Key; RECT tile = kv.Value;
                if (h == busy || h == Tiler.DragHwnd || !W.IsWindow(h) || W.IsIconic(h)) continue;
                if (FullOrMax(h))   // app fullscreen (video, call, F11) or maximized: never cut, also not by an older shell
                {
                    RECT rb; if (clipped.ContainsKey(h) || W.GetWindowRgnBox(h, out rb) != 0) Unclip(h);
                    continue;
                }
                RECT v = W.VisibleRect(h);
                bool over = v.Width > tile.Width + 3 || v.Height > tile.Height + 3 || v.Left < tile.Left - 3 || v.Top < tile.Top - 3;
                if (over)
                {
                    RECT wr; W.GetWindowRect(h, out wr);
                    var key = new RECT(tile.Left - wr.Left, tile.Top - wr.Top, tile.Left - wr.Left + tile.Width, tile.Top - wr.Top + tile.Height);
                    // Chrome / Electron apps (Discord...) drop the cut themselves on every resize: check the real one
                    RECT cur, rb; int kind = W.GetWindowRgnBox(h, out rb);
                    bool have = clipped.TryGetValue(h, out cur) && Same(cur, key) && kind != 0 && Same(rb, key);
                    if (!have)
                    {
                        W.SetWindowRgn(h, W.CreateRectRgn(key.Left, key.Top, key.Right, key.Bottom), true); clipped[h] = key;
                    }
                }
                else if (clipped.ContainsKey(h)) Unclip(h);
            }
            foreach (var h in new List<IntPtr>(clipped.Keys)) if (!lay.ContainsKey(h)) { if (W.IsWindow(h)) Unclip(h); else clipped.Remove(h); }
            snap = new HashSet<IntPtr>(clipped.Keys);
        }
        /// <summary>A window that went fullscreen by itself (Discord call, YouTube, F11) stays in komorebi's tile list but
        /// covers its whole monitor; a maximized one wants to be big too. Cutting either to its old tile is wrong.</summary>
        static bool FullOrMax(IntPtr h)
        {
            if (W.IsZoomed(h)) return true;
            RECT wr; if (!W.GetWindowRect(h, out wr)) return false;
            RECT m = W.MonitorRectOf(W.MonitorFromWindow(h, 2));
            return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
        }
        static bool Same(RECT a, RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }
        /// <summary>Is this window cut to its tile right now (too big for it)? The redraw nudge leaves those alone.</summary>
        static volatile HashSet<IntPtr> snap = new HashSet<IntPtr>();
        public static bool IsClipped(IntPtr h) { return snap.Contains(h); }
        public static void Poke() { wake.Set(); }
        static void Unclip(IntPtr h) { W.SetWindowRgn(h, IntPtr.Zero, true); clipped.Remove(h); }
        public static void ReleaseAll() { foreach (var h in new List<IntPtr>(clipped.Keys)) Unclip(h); }
    }
}
