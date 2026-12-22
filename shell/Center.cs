// Moonlight shell: the notification center. Drops down under the bell (top right, right under the bar):
// every notification newest first, click one to open its app, x to dismiss, Clear all, and Do not disturb.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Moonlight
{
    public class NotifCenter : LayerWindow
    {
        float S = 1f; int scroll = 0; DateTime shownAt; string hover = "";
        List<Tuple<RectangleF, string, Action>> hits = new List<Tuple<RectangleF, string, Action>>();
        const int MaxCards = 6;

        public NotifCenter()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = -10; Text = "Moonlight Notifications"; KeyPreview = true;
            CreateHandle();
            Notifications.Changed += () => Program.UI(delegate { if (Visible) Draw(); });
            Flags.Changed += () => Program.UI(delegate { if (Visible) Draw(); });
        }

        volatile int knobGen; double knob = -1;
        /// <summary>Silent switch: flips the flag at once, the knob slides over ~180 ms.</summary>
        void ToggleDnd()
        {
            bool to = !Flags.Dnd; Flags.Set("dnd", to); Program.RedrawBars();
            double from = knob >= 0 ? knob : (to ? 0 : 1), end = to ? 1 : 0; int g = ++knobGen;
            if (Program.NoAnim) { knob = -1; Draw(); return; }
            Anim.Run(180, p => { if (g != knobGen) return; knob = from + (end - from) * Anim.OutCubic(p); Program.UI(Draw); }, delegate { if (g == knobGen) { knob = -1; Draw(); } });
        }
        static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        public void Toggle()
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Hide(); return; }
            scroll = 0; hover = ""; Draw();
            shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && (DateTime.Now - shownAt).TotalMilliseconds > 200) Hide(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            Keys key = k & Keys.KeyCode;
            if (key == Keys.Escape) { Hide(); return true; }
            if (key == Keys.Delete) { Notifications.ClearAll(); return true; }
            if (key == Keys.D) { ToggleDnd(); return true; }
            if (key == Keys.Down) { ScrollBy(1); return true; }
            if (key == Keys.Up) { ScrollBy(-1); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        void ScrollBy(int d)
        {
            int n = Notifications.Current.Count;
            int ns = Math.Max(0, Math.Min(Math.Max(0, n - MaxCards), scroll + d));
            if (ns != scroll) { scroll = ns; Draw(); }
        }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(e.Delta > 0 ? -1 : 1); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            string id = ""; foreach (var h in hits) if (h.Item1.Contains(e.Location)) id = h.Item2;
            // hovering a card also shows its x button
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "") { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Tuple<RectangleF, string, Action> hit = null;
            foreach (var h in hits) if (h.Item1.Contains(e.Location)) hit = h;   // last match wins: buttons sit on top of cards
            if (hit != null && hit.Item3 != null) { try { hit.Item3(); } catch (Exception ex) { Log.Write("center: " + ex.Message); } }
        }

        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + "m";
            if (d.TotalDays < 1) return (int)d.TotalHours + "h";
            return (int)d.TotalDays + "d";
        }

        public void Draw()
        {
            var bar = Program.PrimaryBar; if (bar == null) return;
            S = bar.S;
            var notes = Notifications.Current;
            int w = (int)(380 * S), pad = (int)(12 * S), head = (int)(48 * S);
            var cardFont = Theme.Ui(13.5f * S, FontStyle.Bold); var bodyFont = Theme.Ui(12.5f * S);
            float tw = w - 2 * pad - 32 * S;
            var shown = notes.Skip(scroll).Take(MaxCards).ToList();
            var heights = new List<float>();
            using (var mb = new Bitmap(1, 1)) using (var mg = Graphics.FromImage(mb))
                foreach (var n in shown)
                {
                    float th = Math.Min(mg.MeasureString(n.Title, cardFont, (int)tw).Height, 2 * 19 * S);
                    float bh = string.IsNullOrEmpty(n.Body) ? 0 : Math.Min(mg.MeasureString(n.Body, bodyFont, (int)tw).Height, 2 * 18 * S);
                    heights.Add(12 * S + 16 * S + th + (bh > 0 ? 2 * S + bh : 0) + 12 * S);
                }
            float listH = notes.Count == 0 ? 110 * S : heights.Sum() + (shown.Count - 1) * 8 * S;
            float footH = notes.Count > MaxCards ? 26 * S : 6 * S;
            int h = (int)(head + listH + footH + pad);
            var nh = new List<Tuple<RectangleF, string, Action>>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 14 * S, Color.FromArgb(255, 11, 11, 11));
                    Gfx.Stroke(g, panel, 14 * S, Color.FromArgb(42, 42, 42));

                    // header: title, Do not disturb switch, Clear all
                    Gfx.Text(g, "Notifications", Theme.Ui(15 * S, FontStyle.Bold), Theme.Bright, new RectangleF(pad + 4 * S, 0, 160 * S, head), Gfx.Left);
                    var clr = new RectangleF(w - pad - 62 * S, 12 * S, 62 * S, 24 * S);
                    bool clrOn = notes.Count > 0;
                    if (hover == "clear" && clrOn) Gfx.Fill(g, clr, 12 * S, Color.FromArgb(30, 30, 30));
                    Gfx.Text(g, "Clear all", Theme.Ui(11.5f * S), clrOn ? (hover == "clear" ? Theme.Bright : Theme.Fg) : Theme.Faint, clr);
                    if (clrOn) nh.Add(Tuple.Create(clr, "clear", (Action)(() => Notifications.ClearAll())));
                    var dnd = new RectangleF(clr.X - 104 * S, 12 * S, 98 * S, 24 * S);
                    if (hover == "dnd") Gfx.Fill(g, dnd, 12 * S, Color.FromArgb(30, 30, 30));
                    var sw = new RectangleF(dnd.X + 8 * S, dnd.Y + 6 * S, 22 * S, 12 * S);
                    double k = knob >= 0 ? knob : (Flags.Dnd ? 1 : 0);
                    Gfx.Fill(g, sw, 6 * S, Mix(Color.FromArgb(50, 50, 50), Theme.Bright, k));
                    Gfx.Fill(g, new RectangleF((float)(sw.X + 1 * S + k * (sw.Width - 12 * S)), sw.Y + 1 * S, 10 * S, 10 * S), 5 * S, Mix(Color.FromArgb(150, 150, 150), Color.FromArgb(10, 10, 10), k));
                    Gfx.Text(g, "Silent", Theme.Ui(11.5f * S), Flags.Dnd || hover == "dnd" ? Theme.Bright : Theme.Fg, new RectangleF(sw.Right + 6 * S, dnd.Y, dnd.Width - 36 * S, dnd.Height), Gfx.Left);
                    nh.Add(Tuple.Create(dnd, "dnd", (Action)ToggleDnd));

                    float y = head;
                    if (notes.Count == 0)
                    {
                        Gfx.Text(g, Theme.Glyph(0xF009C), Theme.Mono(28 * S), Color.FromArgb(70, 70, 70), new RectangleF(0, y + 14 * S, w, 40 * S));
                        Gfx.Text(g, Flags.Dnd ? "All quiet. Silent mode is on." : "All caught up", Theme.Ui(12.5f * S), Theme.Dim, new RectangleF(0, y + 58 * S, w, 24 * S));
                    }
                    for (int i = 0; i < shown.Count; i++)
                    {
                        var n = shown[i]; string id = "n" + n.Id; bool hv = hover == id || hover == "x" + n.Id;
                        var card = new RectangleF(pad, y, w - 2 * pad, heights[i]);
                        Gfx.Fill(g, card, 10 * S, hv ? Color.FromArgb(28, 28, 28) : Color.FromArgb(19, 19, 19));
                        float cx = card.X + 12 * S, cy = card.Y + 11 * S;
                        Gfx.Text(g, n.App.ToUpperInvariant() + "   ·   " + Ago(n.Time), Theme.Ui(9.5f * S, FontStyle.Bold), Color.FromArgb(130, 130, 130), new RectangleF(cx, cy, tw, 15 * S), Gfx.Left);
                        cy += 16 * S;
                        float th = Math.Min(g.MeasureString(n.Title, cardFont, (int)tw).Height, 2 * 19 * S);
                        using (var b = new SolidBrush(Theme.Bright)) g.DrawString(n.Title, cardFont, b, new RectangleF(cx, cy, tw, th + 1), Gfx.Wrap);
                        cy += th + 2 * S;
                        if (!string.IsNullOrEmpty(n.Body))
                            using (var b = new SolidBrush(Color.FromArgb(160, 160, 160))) g.DrawString(n.Body, bodyFont, b, new RectangleF(cx, cy, tw, card.Bottom - cy - 10 * S), Gfx.Wrap);
                        var note = n;
                        nh.Add(Tuple.Create(card, id, (Action)(() => { Hide(); Notifications.Remove(note.Id); Notifications.Open(note); })));
                        if (hv)
                        {
                            var x = new RectangleF(card.Right - 30 * S, card.Y + 6 * S, 24 * S, 24 * S);
                            if (hover == "x" + n.Id) Gfx.Fill(g, x, 12 * S, Color.FromArgb(50, 50, 50));
                            Gfx.Text(g, Theme.Glyph(0xF0156), Theme.Mono(13 * S), Theme.Bright, x);
                            nh.Add(Tuple.Create(x, "x" + n.Id, (Action)(() => { Notifications.Remove(note.Id); })));
                        }
                        y += heights[i] + 8 * S;
                    }
                    if (notes.Count > MaxCards)
                        Gfx.Text(g, (scroll + 1) + "–" + (scroll + shown.Count) + " of " + notes.Count + "   ·   scroll for more", Theme.Ui(10.5f * S), Theme.Faint, new RectangleF(0, h - pad - 22 * S, w, 22 * S));
                }
                hits = nh;
                Present(bmp, (int)bar.RightEdge - w, bar.PillBottom + (int)(6 * S));
            }
        }
    }
}
