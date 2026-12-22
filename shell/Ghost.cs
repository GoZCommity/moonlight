// Moonlight shell: GPU-smooth window animation. A "ghost" is a plain window of ours showing an app's live picture
// (a DWM thumbnail) that the compositor scales for us, so it moves at the monitor's refresh rate (DwmFlush = once
// per frame) however slowly the app itself redraws.
//  * Glides (2.6): when tiles change (a window opens, closes, swaps, a split moves), each moving window is first
//    covered by its ghost, the real window is hidden (cloaked, DWM keeps drawing its picture) and put on its final
//    tile at once (one resize instead of one per frame), the ghost glides there on a Hyprland-style curve, and the
//    real window is shown again under it. New windows pop in: scale up from 90 % while fading in.
//  * Live drags (2.5.5): while a split is dragged, every following window is shown through its ghost.
// The ghost window is "glass" (DwmExtendFrameIntoClientArea): only the thumbnail is visible, so it can fade.
// Flag files: data\no-smooth-resize = no ghosts at all, data\no-gpu-anim = classic glides (the real window moves).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public static class Ghosts
    {
        [StructLayout(LayoutKind.Sequential)] struct TP { public int Flags; public RECT Dst, Src; public byte Opacity; public bool Visible, ClientOnly; }
        [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref TP p);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);

        class G
        {
            public IntPtr Src, Hw, Thumb; public GhostForm F; public RECT Target, Placed;
            public volatile bool Ready, Ending, Dead; public int DieAt;
            // glides
            public bool Glide, Fade, Done; public RECT From; public double T0; public int Dur; public double A0 = 1;
        }
        class GhostForm : Form
        {
            public GhostForm() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Color.Black; }
            protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= (int)(W.WS_EX_TOOLWINDOW | W.WS_EX_NOACTIVATE | 0x20 /*click-through*/); return c; } }
            protected override bool ShowWithoutActivation { get { return true; } }
        }

        static readonly Dictionary<IntPtr, G> all = new Dictionary<IntPtr, G>();
        static readonly Stack<GhostForm> pool = new Stack<GhostForm>();   // ghost windows are reused (creating one costs a few ms)
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Thread thread;

        public static bool Enabled { get { return !Program.NoAnim && !File.Exists(Paths.Flag("no-smooth-resize")); } }
        public static bool GlideOk { get { return Enabled && !File.Exists(Paths.Flag("no-gpu-anim")); } }
        /// <summary>Is this window shown through a ghost right now (its real moves can be instant: nobody sees them)?</summary>
        public static bool Has(IntPtr h) { lock (all) { G g; return all.TryGetValue(h, out g) && g.Ready && !g.Dead && !g.Glide; } }
        public static bool Gliding(IntPtr h) { lock (all) { G g; return all.TryGetValue(h, out g) && g.Glide && !g.Dead && !g.Ending; } }
        public static int Count { get { lock (all) return all.Count; } }

        static void EnsureThread()
        {
            if (thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "ghosts", Priority = ThreadPriority.AboveNormal };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }

        /// <summary>Tiler thread, during a drag: this window should now look like it fills `tile` (its visible frame).</summary>
        public static void Live(IntPtr src, RECT tile)
        {
            if (!Enabled || tile.Width < 40 || tile.Height < 40) return;
            lock (all)
            {
                G g;
                if (!all.TryGetValue(src, out g)) { g = new G { Src = src, Target = tile }; all[src] = g; }
                else if (g.Glide) { g.Glide = false; g.Done = true; g.Target = tile; }   // a glide turns into a live drag ghost
                else if (!g.Ending) g.Target = tile;
            }
            EnsureThread(); wake.Set();
        }

        /// <summary>Tiler thread: glide this window's picture from `from` to `to` (visible frames) in `dur` ms. fade = a new
        /// window popping in. The tiler hides the real window and places it once the ghost covers it (Tiler.GlideReady).</summary>
        public static void Glide(IntPtr src, RECT from, RECT to, int dur, bool fade)
        {
            if (to.Width < 20 || to.Height < 20) return;
            double now = clock.Elapsed.TotalMilliseconds;
            lock (all)
            {
                G g;
                if (all.TryGetValue(src, out g) && !g.Dead && !g.Ending)
                {
                    if (!g.Glide) { g.Target = to; return; }   // a drag ghost: it follows on its own
                    if (g.Ready) { g.From = At(g, now); g.A0 = Alpha(g, now); }
                    g.Target = to; g.T0 = now; g.Dur = dur; g.Done = false;
                    return;
                }
                if (g != null) { g.Ending = true; g.DieAt = Environment.TickCount; all.Remove(src); Retire(g); }
                g = new G { Src = src, Glide = true, From = from, Target = to, T0 = now, Dur = Math.Max(60, dur), Fade = fade, A0 = fade ? 0 : 1 };
                all[src] = g;
            }
            EnsureThread(); wake.Set();
        }
        public static void Retarget(IntPtr src, RECT tile) { lock (all) { G g; if (all.TryGetValue(src, out g) && !g.Glide) g.Target = tile; } }
        /// <summary>The drag is over: every drag ghost goes away `ms` from now (the tiler shows the real windows before that).</summary>
        public static void EndAll(int ms)
        {
            lock (all) foreach (var g in all.Values) if (!g.Ending && !g.Glide) { g.Ending = true; g.DieAt = Environment.TickCount + ms; }
            wake.Set();
        }
        /// <summary>A ghost that can't be used (the real window couldn't be hidden, it went to another workspace): gone at once.</summary>
        public static void Drop(IntPtr src) { lock (all) { G g; if (all.TryGetValue(src, out g)) { g.Ending = true; g.Done = true; g.DieAt = Environment.TickCount; } } wake.Set(); }
        static readonly List<G> retired = new List<G>();
        static void Retire(G g) { lock (retired) retired.Add(g); }

        // ---- curves (Settings > Tiling > Animation, data\anim.json {"style":"moonlight","speed":1})
        static string style = "moonlight"; static double speed = 1; static DateTime styleAt;
        static void ReadStyle()
        {
            if ((DateTime.Now - styleAt).TotalSeconds < 5) return; styleAt = DateTime.Now;
            try
            {
                string f = Paths.Flag("anim.json");
                if (!File.Exists(f)) { style = "moonlight"; speed = 1; return; }
                var o = Json.Parse(File.ReadAllText(f));
                string s = Json.Str(o, "style"); style = string.IsNullOrEmpty(s) ? "moonlight" : s.ToLowerInvariant();
                object sp = Json.Get(o, "speed"); speed = sp == null ? 1 : Math.Max(0.3, Math.Min(3, Convert.ToDouble(sp)));
            }
            catch { style = "moonlight"; speed = 1; }
        }
        /// <summary>How long a glide of the tiler's base duration takes in the current style.</summary>
        public static int Duration(int baseMs)
        {
            ReadStyle();
            double d = style == "snappy" ? baseMs * 0.8 : style == "smooth" ? baseMs * 1.25 : style == "bouncy" ? baseMs * 2.0 : baseMs * 1.7;
            return (int)Math.Max(60, Math.Min(1200, d / speed));
        }
        public static double Ease(double t)
        {
            if (t <= 0) return 0; if (t >= 1) return 1;
            switch (style)
            {
                case "snappy": return 1 - Math.Pow(1 - t, 5);
                case "smooth": return 1 - Math.Pow(1 - t, 3);
                case "bouncy": { const double c1 = 1.55, c3 = c1 + 1; double x = t - 1; return 1 + c3 * x * x * x + c1 * x * x; }
                default: return Bezier(0.05, 0.9, 0.1, 1.05, t);   // Hyprland's favourite: fast out, a hair of overshoot
            }
        }
        /// <summary>CSS-style cubic-bezier(x1, y1, x2, y2) at time t (Newton steps on x, then y).</summary>
        static double Bezier(double x1, double y1, double x2, double y2, double t)
        {
            double u = t;
            for (int i = 0; i < 8; i++)
            {
                double x = Cub(x1, x2, u) - t, dx = 3 * (1 - u) * (1 - u) * x1 + 6 * (1 - u) * u * (x2 - x1) + 3 * u * u * (1 - x2);
                if (Math.Abs(x) < 1e-5) break; if (Math.Abs(dx) < 1e-6) break;
                u = Math.Max(0, Math.Min(1, u - x / dx));
            }
            return Cub(y1, y2, u);
        }
        static double Cub(double a, double b, double u) { return 3 * (1 - u) * (1 - u) * u * a + 3 * (1 - u) * u * u * b + u * u * u; }

        static RECT At(G g, double now)
        {
            double k = Math.Min(1, Math.Max(0, (now - g.T0) / g.Dur)), e = Ease(k);
            return new RECT(L(g.From.Left, g.Target.Left, e), L(g.From.Top, g.Target.Top, e), L(g.From.Right, g.Target.Right, e), L(g.From.Bottom, g.Target.Bottom, e));
        }
        static double Alpha(G g, double now)
        {
            if (g.A0 >= 1) return 1;
            double k = Math.Min(1, Math.Max(0, (now - g.T0) / (g.Dur * 0.6)));
            return g.A0 + (1 - g.A0) * (1 - Math.Pow(1 - k, 2));
        }
        static int L(int a, int b, double e) { return (int)Math.Round(a + (b - a) * e); }

        static void Loop()
        {
            while (true)
            {
                List<G> list; lock (all) list = all.Values.ToList();
                List<G> old; lock (retired) { old = retired.ToList(); retired.Clear(); }
                foreach (var g in old) Destroy(g);
                if (list.Count == 0) { Application.DoEvents(); wake.WaitOne(); continue; }
                int now = Environment.TickCount; double ms = clock.Elapsed.TotalMilliseconds;
                foreach (var g in list)
                {
                    try
                    {
                        if (g.Ending && unchecked(now - g.DieAt) >= 0) { Destroy(g); lock (all) { G cur; if (all.TryGetValue(g.Src, out cur) && cur == g) all.Remove(g.Src); } continue; }
                        if (g.F == null && !g.Dead && !g.Ending) Create(g, ms);
                        if (g.Ready && !g.Dead) { if (g.Glide) Step(g, ms); else Update(g); }
                        if (g.Dead) { Destroy(g); lock (all) { G cur; if (all.TryGetValue(g.Src, out cur) && cur == g) all.Remove(g.Src); } }
                    }
                    catch (Exception e) { Log.Write("ghost: " + e.Message); g.Dead = true; }
                }
                Application.DoEvents();
                int t0 = Environment.TickCount;
                W.DwmFlush();   // once per screen refresh
                if (unchecked(Environment.TickCount - t0) < 3) Thread.Sleep(8);   // nothing composing: don't spin
            }
        }
        static GhostForm NewForm(RECT r)
        {
            GhostForm f = pool.Count > 0 ? pool.Pop() : null;
            if (f == null || f.IsDisposed)
            {
                f = new GhostForm(); f.Bounds = new Rectangle(r.Left, r.Top, Math.Max(1, r.Width), Math.Max(1, r.Height));
                IntPtr hw = f.Handle;
                int round = 2; W.DwmSetWindowAttribute(hw, 33, ref round, 4);              // rounded like the apps
                int none = unchecked((int)0xFFFFFFFE); W.DwmSetWindowAttribute(hw, 34, ref none, 4);   // no frame line of its own
                var m = new MARGINS { L = -1, R = -1, T = -1, B = -1 }; DwmExtendFrameIntoClientArea(hw, ref m);   // glass: only the picture shows
            }
            return f;
        }
        static void Create(G g, double ms)
        {
            if (!W.IsWindow(g.Src)) { g.Dead = true; return; }
            RECT v = g.Glide ? g.From : W.VisibleRect(g.Src);
            if (v.Width <= 0 || v.Height <= 0) { g.Dead = true; return; }
            var f = NewForm(v); IntPtr hw = f.Handle;
            IntPtr th; if (DwmRegisterThumbnail(hw, g.Src, out th) != 0) { pool.Push(f); g.Dead = true; return; }
            g.F = f; g.Hw = hw; g.Thumb = th; g.Placed = v;
            if (g.Glide) g.T0 = ms;   // the glide starts once it can be seen
            Thumb(g, v, g.Glide ? Alpha(g, ms) : 1);
            IntPtr above = W.GetWindow(g.Src, 3);   // GW_HWNDPREV: the ghost goes right above its window
            W.SetWindowPos(hw, above == IntPtr.Zero || above == hw ? IntPtr.Zero : above, v.Left, v.Top, v.Width, v.Height, W.SWP_NOACTIVATE | 0x40 /*SHOWWINDOW*/);
            g.Ready = true;
            if (g.Glide) Tiler.GlideReady(g.Src);   // the tiler hides the real window and puts it on its tile
            else Tiler.GhostReady(g.Src);           // the tiler hides the real window if the drag is still going
        }
        static void Step(G g, double ms)
        {
            RECT t = At(g, ms);
            if (t.Left != g.Placed.Left || t.Top != g.Placed.Top || t.Right != g.Placed.Right || t.Bottom != g.Placed.Bottom)
            {
                W.SetWindowPos(g.Hw, IntPtr.Zero, t.Left, t.Top, Math.Max(1, t.Width), Math.Max(1, t.Height), W.SWP_NOZORDER | W.SWP_NOACTIVATE | 0x200);
                g.Placed = t;
            }
            Thumb(g, t, Alpha(g, ms));
            if (!g.Done && ms - g.T0 >= g.Dur)
            {
                g.Done = true;
                Tiler.GlideDone(g.Src);   // the real window shows again, right under its ghost
                g.Ending = true; g.DieAt = Environment.TickCount + 70;   // the ghost leaves once the real one is on screen
            }
        }
        static void Update(G g)
        {
            RECT t = g.Target;
            if (t.Left != g.Placed.Left || t.Top != g.Placed.Top || t.Right != g.Placed.Right || t.Bottom != g.Placed.Bottom)
            {
                W.SetWindowPos(g.Hw, IntPtr.Zero, t.Left, t.Top, t.Width, t.Height, W.SWP_NOZORDER | W.SWP_NOACTIVATE | 0x200);
                g.Placed = t;
            }
            Thumb(g, t, 1);
        }
        /// <summary>The app's visible frame (not its invisible resize borders), scaled into the ghost.</summary>
        static void Thumb(G g, RECT to, double alpha)
        {
            RECT wr; if (!W.GetWindowRect(g.Src, out wr)) { g.Dead = true; return; }
            RECT vr = W.VisibleRect(g.Src);
            var src = new RECT(Math.Max(0, vr.Left - wr.Left), Math.Max(0, vr.Top - wr.Top), Math.Max(1, vr.Right - wr.Left), Math.Max(1, vr.Bottom - wr.Top));
            if (vr.Width <= 0) src = new RECT(0, 0, wr.Width, wr.Height);
            var p = new TP { Flags = 1 | 2 | 4 | 8, Dst = new RECT(0, 0, Math.Max(1, to.Width), Math.Max(1, to.Height)), Src = src, Opacity = (byte)Math.Max(0, Math.Min(255, alpha * 255)), Visible = true };
            DwmUpdateThumbnailProperties(g.Thumb, ref p);
        }
        static void Destroy(G g)
        {
            bool notify = g.Glide && !g.Done;
            g.Dead = true; g.Ready = false; g.Done = true;
            if (g.Thumb != IntPtr.Zero) { DwmUnregisterThumbnail(g.Thumb); g.Thumb = IntPtr.Zero; }
            if (g.F != null)
            {
                try { W.ShowWindow(g.Hw, 0); if (pool.Count < 12) pool.Push(g.F); else { g.F.Close(); g.F.Dispose(); } } catch { }
                g.F = null;
            }
            if (notify) Tiler.GlideDone(g.Src);   // never leave a real window hidden because its ghost failed
        }
    }
}
