// Moonlight shell: the calendar that drops down from the clock. Month grid with today marked; scroll, arrow keys or
// the < > buttons change month, Home / a click on the title jumps back to today.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Moonlight
{
    public class CalendarPanel : LayerWindow
    {
        float S = 1f; DateTime month; DateTime shownAt; string hover = ""; int cx, top;
        List<Tuple<RectangleF, string, Action>> hits = new List<Tuple<RectangleF, string, Action>>();
        Timer tick;

        public CalendarPanel()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = -10; Text = "Moonlight Calendar"; KeyPreview = true;
            CreateHandle();
            tick = new Timer { Interval = 1000 }; tick.Tick += delegate { if (Visible) Draw(); };
        }

        public void Toggle(Bar bar, int centerX)
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Hide(); return; }
            S = bar.S; cx = centerX; top = bar.PillBottom + (int)(6 * S);
            month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); hover = "";
            Draw(); shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
            tick.Start();
        }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) tick.Stop(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && (DateTime.Now - shownAt).TotalMilliseconds > 200) Hide(); }
        void Step(int d) { month = month.AddMonths(d); Draw(); }
        void Today() { month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Draw(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            switch (k & Keys.KeyCode)
            {
                case Keys.Escape: Hide(); return true;
                case Keys.Left: case Keys.Up: case Keys.PageUp: Step(-1); return true;
                case Keys.Right: case Keys.Down: case Keys.PageDown: Step(1); return true;
                case Keys.Home: case Keys.T: Today(); return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { Step(e.Delta > 0 ? -1 : 1); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            string id = ""; foreach (var h in hits) if (h.Item1.Contains(e.Location)) id = h.Item2;
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "") { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            foreach (var h in hits) if (h.Item1.Contains(e.Location) && h.Item3 != null) { h.Item3(); return; }
        }

        void Draw()
        {
            var ci = CultureInfo.CurrentCulture; var now = DateTime.Now;
            int firstDay = (int)ci.DateTimeFormat.FirstDayOfWeek;
            float cell = 38 * S, pad = 14 * S;
            int w = (int)(7 * cell + 2 * pad);
            float headH = 86 * S, navH = 34 * S, dowH = 24 * S;
            int lead = ((int)month.DayOfWeek - firstDay + 7) % 7;
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            int rows = (lead + days + 6) / 7;
            int h = (int)(headH + navH + dowH + rows * cell + pad);
            var nh = new List<Tuple<RectangleF, string, Action>>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 14 * S, Color.FromArgb(255, 11, 11, 11));
                    Gfx.Stroke(g, panel, 14 * S, Color.FromArgb(42, 42, 42));
                    // big time + full date
                    string time = now.ToString(Flags.Clock24 ? "HH:mm:ss" : "h:mm:ss tt");
                    Gfx.Text(g, time, Theme.Mono(26 * S, FontStyle.Bold), Theme.Bright, new RectangleF(0, 12 * S, w, 40 * S));
                    Gfx.Text(g, now.ToString("dddd, MMMM d, yyyy"), Theme.Ui(12.5f * S), Theme.Dim, new RectangleF(0, 52 * S, w, 22 * S));
                    using (var p = new Pen(Color.FromArgb(32, 32, 32), 1)) g.DrawLine(p, pad, headH - 4 * S, w - pad, headH - 4 * S);
                    // month title and arrows
                    float ny = headH;
                    var prev = new RectangleF(pad, ny + 2 * S, 30 * S, 28 * S);
                    var next = new RectangleF(w - pad - 30 * S, ny + 2 * S, 30 * S, 28 * S);
                    var title = new RectangleF(prev.Right, ny, next.X - prev.Right, navH);
                    foreach (var b in new[] { Tuple.Create(prev, "prev", 0xF0141), Tuple.Create(next, "next", 0xF0142) })
                    {
                        if (hover == b.Item2) Gfx.Fill(g, b.Item1, 8 * S, Color.FromArgb(30, 30, 30));
                        Gfx.Text(g, Theme.Glyph(b.Item3), Theme.Mono(16 * S), hover == b.Item2 ? Theme.Bright : Theme.Fg, b.Item1);
                    }
                    nh.Add(Tuple.Create(prev, "prev", (Action)(() => Step(-1))));
                    nh.Add(Tuple.Create(next, "next", (Action)(() => Step(1))));
                    bool thisMonth = month.Year == now.Year && month.Month == now.Month;
                    Gfx.Text(g, month.ToString("MMMM yyyy"), Theme.Ui(14 * S, FontStyle.Bold), hover == "title" && !thisMonth ? Theme.Dim : Theme.Bright, title);
                    nh.Add(Tuple.Create(title, "title", (Action)Today));
                    // weekday names
                    float gy = ny + navH;
                    for (int i = 0; i < 7; i++)
                    {
                        string dn = ci.DateTimeFormat.GetShortestDayName((DayOfWeek)((firstDay + i) % 7));
                        Gfx.Text(g, dn.Substring(0, Math.Min(2, dn.Length)), Theme.Ui(10.5f * S, FontStyle.Bold), Color.FromArgb(100, 100, 100), new RectangleF(pad + i * cell, gy, cell, dowH));
                    }
                    gy += dowH;
                    // days (with the tail of last month / head of next one, dimmed)
                    var start = month.AddDays(-lead);
                    for (int i = 0; i < rows * 7; i++)
                    {
                        var d = start.AddDays(i);
                        var r = new RectangleF(pad + (i % 7) * cell + 2 * S, gy + (i / 7) * cell + 2 * S, cell - 4 * S, cell - 4 * S);
                        bool inMonth = d.Month == month.Month, today = d == DateTime.Today;
                        if (today) Gfx.Fill(g, r, r.Height / 2, Theme.Bright);
                        Color c = today ? Color.FromArgb(10, 10, 10) : !inMonth ? Color.FromArgb(60, 60, 60)
                                : (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday) ? Color.FromArgb(140, 140, 140) : Theme.Fg;
                        Gfx.Text(g, d.Day.ToString(), Theme.Mono(12.5f * S, today ? FontStyle.Bold : FontStyle.Regular), c, r);
                    }
                }
                hits = nh;
                var scr = Screen.FromPoint(new Point(cx, top));
                int x = Math.Max(scr.Bounds.Left + 8, Math.Min(scr.Bounds.Right - w - 8, cx - w / 2));
                Present(bmp, x, top);
            }
        }
    }
}
