// Moonlight shell: toasts (top right, right under the bar, a bar underneath that drains, then they slide away),
// the power menu, and brightness keys for external monitors (DDC/CI) with an on-screen display.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public class ToastWin : LayerWindow
    {
        public Note N; public double Left_ = 6.0, Total = 6.0; public bool Paused, Gone; public int TargetY, CurX, CurY; public int Wd, Ht;
        public float S; public int Drawn = -1; bool opened;
        public ToastWin(Note n, float s) { N = n; S = s; NoActivate = true; Topmost = true; Text = "Moonlight Toast"; CreateHandle(); }
        protected override void OnMouseEnter(EventArgs e) { Paused = true; }
        protected override void OnMouseLeave(EventArgs e) { Paused = false; if (overX) { overX = false; Repaint(); } }
        // the X in the top right corner: closes the toast right away (it stays in the notification center)
        bool overX;
        RectangleF XBox { get { float d = 24 * S; return new RectangleF(Wd - 10 * S - d, 9 * S, d, d); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var b = XBox; b.Inflate(3 * S, 3 * S);
            bool o = b.Contains(e.Location);
            if (o != overX) { overX = o; Cursor = o ? Cursors.Hand : Cursors.Default; Repaint(); }
        }
        void Repaint() { if (Drawn >= 0 && !Gone) PaintToast(Drawn); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            { var b = XBox; b.Inflate(3 * S, 3 * S); if (b.Contains(e.Location)) { Toasts.Dismiss(this); return; } }
            // left click opens the app it came from (or runs its action); right click just sends it away
            if (e.Button == MouseButtons.Left && !opened) { opened = true; if (N.Id != 0) Notifications.Remove(N.Id); Notifications.Open(N); }
            Toasts.Dismiss(this);
        }

        public int Measure()
        {
            Wd = (int)(380 * S);
            using (var b = new Bitmap(1, 1)) using (var g = Graphics.FromImage(b))
            {
                float tw = Wd - 32 * S;
                var th = g.MeasureString(N.Title, Theme.Ui(15 * S, FontStyle.Bold), (int)tw).Height;
                float bh = string.IsNullOrEmpty(N.Body) ? 0 : Math.Min(g.MeasureString(N.Body, Theme.Ui(13 * S), (int)tw).Height, 3 * 19 * S);
                Ht = (int)(14 * S + 16 * S + th + (bh > 0 ? 3 * S + bh : 0) + 14 * S + 3 * S + ImgH(tw));
            }
            return Ht;
        }
        float ImgH(float tw) { return N.Image == null ? 0 : Math.Min(tw * N.Image.Height / (float)N.Image.Width, 190 * S) + 10 * S; }
        public void PaintToast(int barPx)
        {
            using (var bmp = new Bitmap(Wd, Ht, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var r = new RectangleF(0.5f, 0.5f, Wd - 1, Ht - 1); float rad = 12 * S;
                    Gfx.Fill(g, r, rad, Color.FromArgb(255, 11, 11, 11));
                    // the draining bar, clipped to the rounded card
                    using (var clip = Gfx.Round(r, rad))
                    {
                        g.SetClip(clip);
                        using (var b = new SolidBrush(Color.FromArgb(24, 24, 24))) g.FillRectangle(b, 0, Ht - 3 * S, Wd, 3 * S);
                        using (var b = new SolidBrush(Color.FromArgb(242, 242, 242))) g.FillRectangle(b, 0, Ht - 3 * S, barPx, 3 * S);
                        g.ResetClip();
                    }
                    Gfx.Stroke(g, r, rad, Color.FromArgb(42, 42, 42));
                    float x = 16 * S, y = 13 * S, tw = Wd - 32 * S;
                    Gfx.Text(g, N.App.ToUpperInvariant(), Theme.Ui(10.5f * S, FontStyle.Bold), Color.FromArgb(150, 150, 150), new RectangleF(x, y, tw - 30 * S, 15 * S), Gfx.Left);
                    {   // close button
                        var xb = XBox; float cx = xb.X + xb.Width / 2, cy = xb.Y + xb.Height / 2, k = 4.5f * S;
                        if (overX) using (var hb = new SolidBrush(Color.FromArgb(44, 44, 44))) g.FillEllipse(hb, xb);
                        using (var p = new Pen(overX ? Color.FromArgb(242, 242, 242) : Color.FromArgb(130, 130, 130), 1.6f * S) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                        { g.DrawLine(p, cx - k, cy - k, cx + k, cy + k); g.DrawLine(p, cx + k, cy - k, cx - k, cy + k); }
                    }
                    y += 18 * S;
                    var tf = Theme.Ui(15 * S, FontStyle.Bold);
                    var th = g.MeasureString(N.Title, tf, (int)tw).Height;
                    using (var b = new SolidBrush(Color.FromArgb(242, 242, 242))) g.DrawString(N.Title, tf, b, new RectangleF(x, y, tw, th + 2), Gfx.Wrap);
                    y += th + 3 * S;
                    if (!string.IsNullOrEmpty(N.Body))
                        using (var b = new SolidBrush(Color.FromArgb(160, 160, 160))) g.DrawString(N.Body, Theme.Ui(13 * S), b, new RectangleF(x, y, tw, Math.Min(3 * 19 * S, Ht - y - 14 * S - ImgH(tw))), Gfx.Wrap);
                    if (N.Image != null)
                    {
                        // screenshot preview: a rounded picture under the text
                        float ih = ImgH(tw) - 10 * S, iw = Math.Min(tw, ih * N.Image.Width / (float)N.Image.Height);
                        var ir = new RectangleF(x + (tw - iw) / 2, Ht - 17 * S - ih, iw, ih);
                        using (var clip = Gfx.Round(ir, 8 * S)) { g.SetClip(clip); g.DrawImage(N.Image, ir); g.ResetClip(); }
                        Gfx.Stroke(g, ir, 8 * S, Color.FromArgb(48, 48, 48));
                    }
                }
                Present(bmp, CurX, CurY);
            }
            Drawn = barPx;
        }
    }

    public static class Toasts
    {
        static readonly List<ToastWin> list = new List<ToastWin>();
        static Thread anim; static readonly AutoResetEvent wake = new AutoResetEvent(false);
        public const double Duration = 6.0;

        public static void Start()
        {
            Notifications.Arrived += n => Program.UI(delegate { Show(n); });
            anim = new Thread(Loop); anim.IsBackground = true; anim.Name = "toasts"; anim.Start();
        }
        static Bar Host() { return Program.PrimaryBar; }
        static int Right() { var b = Host(); return b != null ? (int)b.RightEdge : Screen.PrimaryScreen.WorkingArea.Right - 8; }
        static int Top() { var b = Host(); return b != null ? b.PillBottom + (int)(6 * b.S) : Screen.PrimaryScreen.WorkingArea.Top + 8; }

        public static void Show(Note n)
        {
            if (Program.Playing() && n.Click == null) { Log.Debug("toast held back (game in front): " + n.Title); return; }
            if (Flags.Dnd && n.Click == null) { Log.Debug("toast held back (silent mode): " + n.Title); return; }
            if (Features.QuietNow && n.Click == null && n.App != "Moonlight") { Log.Debug("toast held back (quiet hours): " + n.Title); return; }
            float s = Host() != null ? Host().S : 1f;
            var t = new ToastWin(n, s); t.Measure();
            int y = Top(); lock (list) foreach (var o in list) if (!o.Gone) y += o.Ht + (int)(8 * s);
            t.TargetY = y; t.CurY = y; t.CurX = Screen.FromPoint(new Point(Right() - 5, y)).Bounds.Right + 4;
            t.Total = t.Left_ = Duration;
            t.PaintToast(t.Wd);
            W.ShowWindow(t.Hwnd, 4);
            lock (list) list.Add(t);
            Sound();
            wake.Set();
        }
        static void Sound() { }
        public static void Dismiss(ToastWin t) { if (!t.Gone) { t.Gone = true; t.Left_ = 0; wake.Set(); } }

        static void Loop()
        {
            var sw = Stopwatch.StartNew(); double last = 0;
            while (true)
            {
                int n; lock (list) n = list.Count;
                if (n == 0) { wake.WaitOne(); sw.Restart(); last = 0; continue; }
                W.DwmFlush();
                double now = sw.Elapsed.TotalSeconds, dt = Math.Min(0.1, now - last); last = now;
                List<ToastWin> cur; lock (list) cur = list.ToList();
                int right = Right(), y = Top();
                foreach (var t in cur)
                {
                    int restX = right - t.Wd, offX = Screen.FromPoint(new Point(right - 5, t.CurY)).Bounds.Right + 4;
                    if (!t.Gone)
                    {
                        if (!t.Paused) t.Left_ -= dt;
                        if (t.Left_ <= 0) t.Gone = true;
                        t.TargetY = y; y += t.Ht + (int)(8 * t.S);
                    }
                    int tx = t.Gone ? offX : restX;
                    int nx = Ease(t.CurX, tx, dt, t.Gone ? 14 : 18), ny = Ease(t.CurY, t.TargetY, dt, 16);
                    int bar = (int)Math.Round(t.Wd * Math.Max(0, t.Left_ / t.Total));
                    if (nx != t.CurX || ny != t.CurY || bar != t.Drawn)
                    {
                        t.CurX = nx; t.CurY = ny;
                        if (bar != t.Drawn) Program.UIWait(delegate { t.PaintToast(bar); });
                        else t.MoveTo(nx, ny);
                    }
                    if (t.Gone && t.CurX >= offX - 1)
                    {
                        lock (list) list.Remove(t);
                        Program.UI(delegate { t.Close(); t.Dispose(); });
                    }
                }
            }
        }
        static int Ease(int from, int to, double dt, double speed)
        {
            if (from == to) return to;
            double k = 1 - Math.Exp(-speed * dt);
            int d = (int)Math.Round((to - from) * k);
            if (d == 0) d = Math.Sign(to - from);
            return from + d;
        }
    }

    /// <summary>Super+Esc / the power button: lock, sleep, sign out, restart, shut down.</summary>
    public class PowerMenu : LayerWindow
    {
        int sel = -1; float S = 1; Rectangle area; RectangleF[] boxes = new RectangleF[0]; DateTime shownAt;
        static readonly string[] Names = { "Lock", "Sleep", "Sign out", "Restart", "Shut down" };
        static readonly int[] Glyphs = { 0xF033E, 0xF04B2, 0xF0343, 0xF0709, 0xF0425 };
        public PowerMenu() { NoActivate = false; Topmost = true; Animated = true; AnimDy = 0; Text = "Moonlight Power"; KeyPreview = true; CreateHandle(); }
        public void Toggle() { if (IsOpen) Hide(); else Show_(); }
        void Show_()
        {
            POINT p; W.GetCursorPos(out p); var scr = Screen.FromPoint(new Point(p.X, p.Y)); area = scr.Bounds; S = Program.ScaleFor(scr);
            sel = -1; Draw(); shownAt = DateTime.Now; Show(); W.Activate(Hwnd); Activate();
        }
        protected override void OnDeactivate(EventArgs e) { if ((DateTime.Now - shownAt).TotalMilliseconds > 200) Hide(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            Keys key = k & Keys.KeyCode;
            if (key == Keys.Escape) { Hide(); return true; }
            if (key == Keys.Right || key == Keys.Tab || key == Keys.Down) { sel = (sel + 1) % Names.Length; Draw(); return true; }
            if (key == Keys.Left || key == Keys.Up) { sel = sel <= 0 ? Names.Length - 1 : sel - 1; Draw(); return true; }
            if (key == Keys.Enter && sel >= 0) { Do(sel); return true; }
            if (key == Keys.L) { Do(0); return true; } if (key == Keys.S) { Do(1); return true; } if (key == Keys.O) { Do(2); return true; }
            if (key == Keys.R) { Do(3); return true; } if (key == Keys.P) { Do(4); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnMouseMove(MouseEventArgs e) { int i = Array.FindIndex(boxes, b => b.Contains(e.Location)); if (i != sel) { sel = i; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e) { int i = Array.FindIndex(boxes, b => b.Contains(e.Location)); if (i >= 0) Do(i); else Hide(); }
        void Do(int i)
        {
            Hide();
            switch (i)
            {
                case 0: LockScreen.Lock(); break;
                case 1: Jobs.Post(delegate { Thread.Sleep(300); W.SetSuspendState(false, false, false); }); break;
                case 2: W.ExitWindowsEx(0, 0); break;
                case 3: Run.Hidden("shutdown.exe", "/r /t 0"); break;
                case 4: Run.Hidden("shutdown.exe", "/s /t 0"); break;
            }
        }
        void Draw()
        {
            int w = area.Width, h = area.Height;
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.FromArgb(215, 0, 0, 0));
                    float bw = 132 * S, bh = 118 * S, gap = 18 * S, total = Names.Length * bw + (Names.Length - 1) * gap;
                    float x = (w - total) / 2, y = (h - bh) / 2;
                    boxes = new RectangleF[Names.Length];
                    for (int i = 0; i < Names.Length; i++)
                    {
                        var r = new RectangleF(x + i * (bw + gap), y, bw, bh); boxes[i] = r; bool s = i == sel;
                        Gfx.Fill(g, r, 16 * S, s ? Color.FromArgb(236, 236, 236) : Color.FromArgb(255, 17, 17, 17));
                        Gfx.Stroke(g, r, 16 * S, s ? Color.FromArgb(236, 236, 236) : Color.FromArgb(40, 40, 40));
                        Color c = s ? Color.FromArgb(10, 10, 10) : Theme.Fg;
                        Gfx.Text(g, Theme.Glyph(Glyphs[i]), Theme.Mono(34 * S), c, new RectangleF(r.X, r.Y + 14 * S, r.Width, 58 * S));
                        Gfx.Text(g, Names[i], Theme.Ui(14 * S, s ? FontStyle.Bold : FontStyle.Regular), c, new RectangleF(r.X, r.Y + 74 * S, r.Width, 26 * S));
                    }
                    var up = TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue);
                    Gfx.Text(g, "up " + (up.Days > 0 ? up.Days + "d " : "") + up.Hours + "h " + up.Minutes + "m    ·    esc to close", Theme.Mono(12 * S), Color.FromArgb(110, 110, 110), new RectangleF(0, y + bh + 30 * S, w, 24 * S));
                }
                Present(bmp, area.Left, area.Top);
            }
        }
    }

    /// <summary>Brightness keys on any keyboard (HID consumer "brightness up/down") also work for external monitors,
    /// through DDC/CI, with a small on-screen display. Laptop panels keep Windows' own handling.</summary>
    public class Brightness : Form
    {
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmon, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hmon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint v);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PHYSICAL_MONITOR { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }
        [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint len, IntPtr pre, IntPtr report, uint reportLen);

        static int pending; static int level = -1; static int absTarget = -1; static readonly object gate = new object();
        public static Brightness Instance;
        /// <summary>Last known brightness 0-100, or -1 until a key press, Read() or SetTo() establishes it.</summary>
        public static int Level { get { return level; } }
        /// <summary>Set brightness to an absolute 0-100 (the Control Center slider).</summary>
        public static void SetTo(int pct) { lock (gate) { absTarget = Math.Max(0, Math.Min(100, pct)); pending = 0; } Jobs.Post(Apply); }
        /// <summary>Read the current brightness (first capable monitor) into Level without changing it.</summary>
        public static void Read()
        {
            Jobs.Post(delegate
            {
                try
                {
                    var mons = new List<IntPtr>();
                    W.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hm, IntPtr dc, ref RECT r, IntPtr p) { mons.Add(hm); return true; }, IntPtr.Zero);
                    foreach (var hm in mons)
                    {
                        uint n; if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out n) || n == 0) continue;
                        var arr = new PHYSICAL_MONITOR[n]; if (!GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
                        try { uint mn, cur, mx; if (GetMonitorBrightness(arr[0].h, out mn, out cur, out mx) && mx > mn) { level = (int)Math.Round(100.0 * (cur - mn) / (mx - mn)); BrightnessChanged(); return; } }
                        finally { DestroyPhysicalMonitors(n, arr); }
                    }
                }
                catch { }
            });
        }
        public static event Action Changed;
        static void BrightnessChanged() { var c = Changed; if (c != null) Program.UI(delegate { try { c(); } catch { } }); }
        public Brightness() { ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; CreateHandle(); }
        public void Register()
        {
            var d = new[] { new RAWINPUTDEVICE { usUsagePage = 0x0C, usUsage = 0x01, dwFlags = 0x100 /*INPUTSINK*/, hwndTarget = Handle } };
            bool ok = W.RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            Log.Write("brightness keys " + (ok ? "on" : "unavailable"));
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x00FF) { try { OnRaw(m.LParam); } catch { } }
            base.WndProc(ref m);
        }
        void OnRaw(IntPtr hraw)
        {
            uint size = 0, hdr = (uint)(IntPtr.Size == 8 ? 24 : 16);
            W.GetRawInputData(hraw, 0x10000003, IntPtr.Zero, ref size, hdr);
            if (size == 0) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (W.GetRawInputData(hraw, 0x10000003, buf, ref size, hdr) != size) return;
                if (Marshal.ReadInt32(buf) != 2) return;   // RIM_TYPEHID
                IntPtr dev = Marshal.ReadIntPtr(buf, 8);
                int sizeHid = Marshal.ReadInt32(buf, (int)hdr), count = Marshal.ReadInt32(buf, (int)hdr + 4);
                IntPtr data = buf + (int)hdr + 8;
                uint psz = 0; W.GetRawInputDeviceInfo(dev, 0x20000005, IntPtr.Zero, ref psz);
                if (psz == 0) return;
                IntPtr pre = Marshal.AllocHGlobal((int)psz);
                try
                {
                    W.GetRawInputDeviceInfo(dev, 0x20000005, pre, ref psz);
                    for (int i = 0; i < count; i++)
                    {
                        var list = new ushort[32]; uint len = 32;
                        if (HidP_GetUsages(0, 0x0C, 0, list, ref len, pre, data + i * sizeHid, (uint)sizeHid) != 0x00110000) continue;
                        for (int k = 0; k < len; k++)
                        {
                            if (list[k] == 0x6F) Step(+10);
                            else if (list[k] == 0x70) Step(-10);
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(pre); }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        public static void Step(int d)
        {
            lock (gate) pending += d;
            Jobs.Post(Apply);
        }
        static void Apply()
        {
            int d, abs; lock (gate) { d = pending; pending = 0; abs = absTarget; absTarget = -1; }
            if (d == 0 && abs < 0) return;
            var mons = new List<IntPtr>();
            W.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hm, IntPtr dc, ref RECT r, IntPtr p) { mons.Add(hm); return true; }, IntPtr.Zero);
            int shown = -1;
            foreach (var hm in mons)
            {
                uint n; if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out n) || n == 0) continue;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
                foreach (var pm in arr)
                {
                    uint mn, cur, mx;
                    if (!GetMonitorBrightness(pm.h, out mn, out cur, out mx) || mx <= mn) continue;
                    int span = (int)(mx - mn), now = (int)Math.Round(100.0 * (cur - mn) / span);
                    int next = abs >= 0 ? abs : Math.Max(0, Math.Min(100, (int)Math.Round((now + d) / 10.0) * 10));
                    SetMonitorBrightness(pm.h, (uint)(mn + span * next / 100));
                    if (shown < 0) shown = next;
                }
                DestroyPhysicalMonitors(n, arr);
            }
            if (shown >= 0) { level = shown; Program.UI(delegate { Osd.Show(Theme.Glyph(0xF00E0), "Brightness", shown); }); }
        }
    }

    /// <summary>Small level pop-up under the bar (brightness).</summary>
    public static class Osd
    {
        static LayerWindow win; static System.Windows.Forms.Timer hide;
        class OsdWindow : LayerWindow { public OsdWindow() { ClickThrough = true; Text = "Moonlight OSD"; CreateHandle(); } }
        public static void Show(string glyph, string label, int pct)
        {
            if (win == null) { win = new OsdWindow(); hide = new System.Windows.Forms.Timer(); hide.Interval = 1400; hide.Tick += delegate { hide.Stop(); W.ShowWindow(win.Hwnd, 0); }; }
            var bar = Program.PrimaryBar; float S = bar != null ? bar.S : 1;
            int w = (int)(260 * S), h = (int)(46 * S);
            using (var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    Gfx.Setup(g); var r = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, r, h / 2f, Color.FromArgb(255, 11, 11, 11)); Gfx.Stroke(g, r, h / 2f, Color.FromArgb(42, 42, 42));
                    Gfx.Text(g, glyph, Theme.Mono(18 * S), Theme.Bright, new RectangleF(10 * S, 0, 30 * S, h));
                    var track = new RectangleF(48 * S, h / 2f - 3 * S, w - 110 * S, 6 * S);
                    Gfx.Fill(g, track, 3 * S, Color.FromArgb(40, 40, 40));
                    Gfx.Fill(g, new RectangleF(track.X, track.Y, Math.Max(6 * S, track.Width * pct / 100f), track.Height), 3 * S, Theme.Bright);
                    Gfx.Text(g, pct + "%", Theme.Mono(13 * S, FontStyle.Bold), Theme.Bright, new RectangleF(w - 58 * S, 0, 48 * S, h));
                }
                var scr = bar != null ? bar.Scr.Bounds : Screen.PrimaryScreen.Bounds;
                int top = bar != null ? bar.PillBottom + (int)(6 * S) : scr.Top + 40;
                win.Present(b, scr.Left + (scr.Width - w) / 2, top);
            }
            W.ShowWindow(win.Hwnd, 4); W.SetWindowPos(win.Hwnd, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
            hide.Stop(); hide.Start();
        }
    }
}
