// Moonlight shell: the drop indicator. While you Super-drag a tiled window, a soft accent-coloured region glides to
// show exactly where the window will land (the half of the tile under the cursor), like Hyprland's drag highlight.
// It is a click-through, topmost layered window; it eases to each new target at the monitor's refresh rate.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;

namespace Moonlight
{
    public static class DropHint
    {
        class Win : LayerWindow { public Win() { NoActivate = true; Topmost = true; ClickThrough = true; Text = "Moonlight Drop"; CreateHandle(); } }
        static Win win;
        static readonly object gate = new object();
        static RECT target, cur; static bool showing, haveCur, onScreen;
        static Thread thread;
        static readonly AutoResetEvent wake = new AutoResetEvent(false);

        static volatile int lastShowTick;   // guards against a stray Show landing after Hide (would spin forever)
        public static void Show(RECT region)
        {
            lock (gate) { target = region; showing = true; }
            lastShowTick = Environment.TickCount;
            Ensure(); wake.Set();
        }
        public static void Hide()
        {
            lock (gate) { showing = false; }
            wake.Set();
        }
        static void Ensure()
        {
            if (thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "drophint", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }
        static void Loop()
        {
            while (true)
            {
                bool sh; RECT tg;
                lock (gate) { sh = showing && unchecked(Environment.TickCount - lastShowTick) < 600; tg = target; }
                if (!sh)
                {
                    if (win != null && onScreen) { onScreen = false; Program.UIWait(delegate { if (win != null) win.Hide(); }); }
                    lock (gate) showing = false;
                    haveCur = false;
                    wake.WaitOne(1000); continue;   // capped wait: a missed Set() can never strand it
                }
                if (win == null) Program.UIWait(delegate { if (win == null) win = new Win(); });
                if (!onScreen) { onScreen = true; Program.UIWait(delegate { if (win != null) W.ShowWindow(win.Hwnd, 8 /*SW_SHOWNA*/); }); }
                RECT c;
                if (!haveCur) { c = tg; haveCur = true; }
                else
                {
                    lock (gate) c = cur;
                    c = new RECT(L(c.Left, tg.Left), L(c.Top, tg.Top), L(c.Right, tg.Right), L(c.Bottom, tg.Bottom));
                }
                lock (gate) cur = c;
                Paint(c);
                int t0 = Environment.TickCount;
                if (W.DwmFlush() != 0 || unchecked(Environment.TickCount - t0) < 3) Thread.Sleep(10);
            }
        }
        static int L(int a, int b) { int d = b - a; if (Math.Abs(d) <= 1) return b; return a + (int)Math.Round(d * 0.35); }

        static void Paint(RECT r)
        {
            int w = Math.Max(1, r.Width), h = Math.Max(1, r.Height);
            try
            {
                using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                        float rad = Math.Min(16, Math.Min(w, h) / 2f);
                        var rect = new RectangleF(2, 2, w - 4, h - 4);
                        using (var path = Round(rect, rad))
                        {
                            using (var fill = new SolidBrush(Color.FromArgb(46, 216, 216, 216))) g.FillPath(fill, path);
                            using (var pen = new Pen(Color.FromArgb(200, 236, 236, 236), 2f)) g.DrawPath(pen, path);
                        }
                    }
                    if (win != null) win.Present(bmp, r.Left, r.Top, 255);
                }
            }
            catch { }
        }
        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }
}
