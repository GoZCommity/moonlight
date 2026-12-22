// Moonlight shell: the tray dropdown. The bar shows one small button; clicking it drops the background apps' icons
// down under it (left / right / middle click go to the app, like the tray). Closes when you click anywhere else.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Moonlight
{
    public class TrayPanel : LayerWindow
    {
        float S = 1f; Bar bar; int anchorX; DateTime shownAt; string hover = "";
        List<Tuple<RectangleF, TrayItem>> cells = new List<Tuple<RectangleF, TrayItem>>();
        List<TrayItem> items = new List<TrayItem>();

        public TrayPanel()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = -10; Text = "Moonlight Tray"; KeyPreview = true;
            CreateHandle();
        }
        DateTime hiddenAt = DateTime.MinValue;
        /// <summary>Is the dropdown open (the bar flips its arrow)?</summary>
        public static bool Opened;
        /// <summary>The bar arrow's turn in degrees: 0 = pointing down, 180 = up. It spins between them.</summary>
        public static float Arrow;
        static int arrowGen;
        static void Spin(bool up)
        {
            float from = Arrow, to = up ? 180f : 0f; int gen = ++arrowGen;
            if (Program.NoAnim) { Arrow = to; Program.RedrawBars(); return; }
            Anim.Run(220, p => { if (gen != arrowGen) return; Arrow = from + (to - from) * (float)Anim.OutCubic(p); Program.RedrawBars(); },
                delegate { if (gen != arrowGen) return; Arrow = to; Program.RedrawBars(); });
        }
        IntPtr before;   // the window that had the keyboard before the dropdown opened: it gets it back
        void Close2() { Close2(true); }
        void Close2(bool giveBack)
        {
            Opened = false; hiddenAt = DateTime.Now; Hide(); Spin(false);
            IntPtr fg = W.GetForegroundWindow();
            if (giveBack && before != IntPtr.Zero && W.IsWindow(before) && (fg == Handle || fg == IntPtr.Zero || W.PidOf(fg) == Program.Pid)) W.Activate(before);
        }
        public void Toggle(Bar b, int screenX)
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Close2(); return; }
            // clicking the arrow while open: the click itself already closed it (focus left it) - don't open it again
            if ((DateTime.Now - hiddenAt).TotalMilliseconds < 350) return;
            bar = b ?? Program.PrimaryBar; anchorX = screenX; hover = "";
            items = Tray.Snapshot(); if (items.Count == 0) return;
            Draw(); shownAt = DateTime.Now;
            before = W.GetForegroundWindow(); if (W.PidOf(before) == Program.Pid) before = IntPtr.Zero;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
            Opened = true; Spin(true);
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && (DateTime.Now - shownAt).TotalMilliseconds > 200) Close2(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if ((k & Keys.KeyCode) == Keys.Escape) { Close2(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        TrayItem At(Point p) { foreach (var c in cells) if (c.Item1.Contains(p)) return c.Item2; return null; }
        protected override void OnMouseMove(MouseEventArgs e) { var t = At(e.Location); string id = t == null ? "" : t.Key; if (id != hover) { hover = id; Draw(); } }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "") { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            var t = At(e.Location); if (t == null) return;
            string btn = e.Button == MouseButtons.Right ? "right" : e.Button == MouseButtons.Middle ? "middle" : "left";
            Close2(false);   // out of the way first (the app takes the keyboard for its menu): the app's own menu / window opens next
            Tray.Click(t, btn);
        }

        public void Draw()
        {
            if (bar == null) return;
            S = bar.S;
            int n = items.Count, cols = Math.Min(n, 6), rowsN = (n + cols - 1) / Math.Max(1, cols);
            float cell = 36 * S, pad = 10 * S, foot = 26 * S;
            int w = (int)(pad * 2 + cols * cell), h = (int)(pad * 2 + rowsN * cell + foot);
            w = Math.Max(w, (int)(170 * S));
            var nc = new List<Tuple<RectangleF, TrayItem>>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var r = new RectangleF(0.5f, 0.5f, w - 1, h - 1); float rad = 12 * S;
                    Gfx.Fill(g, r, rad, Theme.Bg); Gfx.Stroke(g, r, rad, Theme.Border, 1f);
                    float gridW = cols * cell, x0 = (w - gridW) / 2;
                    for (int i = 0; i < n; i++)
                    {
                        var t = items[i];
                        var cr = new RectangleF(x0 + (i % cols) * cell, pad + (i / cols) * cell, cell, cell);
                        var inner = new RectangleF(cr.X + 3 * S, cr.Y + 3 * S, cell - 6 * S, cell - 6 * S);
                        if (hover == t.Key) Gfx.Fill(g, inner, 8 * S, Color.FromArgb(34, 34, 34));
                        float isz = 18 * S;
                        if (t.Icon != null) g.DrawImage(t.Icon, new RectangleF(cr.X + (cell - isz) / 2, cr.Y + (cell - isz) / 2, isz, isz));
                        nc.Add(Tuple.Create(cr, t));
                    }
                    // what the hovered icon is (its tooltip), else a hint
                    var ht = items.FirstOrDefault(x => x.Key == hover);
                    string label = ht != null ? (ht.Tip ?? "").Split('\n')[0] : "Background apps";
                    if (label.Length == 0 && ht != null) label = ht.Exe;
                    if (label.Length > 40) label = label.Substring(0, 39) + "…";
                    Gfx.Text(g, label, Theme.Ui(11.5f * S), ht != null ? Theme.Bright : Theme.Dim, new RectangleF(pad, h - foot - 4 * S, w - 2 * pad, foot), Gfx.Center);
                }
                cells = nc;
                var scr = bar.Scr.Bounds;
                int px = Math.Max(scr.Left + (int)(6 * S), Math.Min(scr.Right - w - (int)(6 * S), anchorX - w / 2));
                Present(bmp, px, bar.PillBottom + (int)(6 * S));
            }
        }
    }
}
