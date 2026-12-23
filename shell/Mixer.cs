// Moonlight shell: the volume mixer. Drops down under the sound pill: output, microphone (0-150 %) and every app
// that plays sound, each with its own slider. Sliders and the wheel snap to 0/25/50/.. %, hold Shift for exact.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Moonlight
{
    public class MixerPanel : LayerWindow
    {
        class Row { public string Id, Name; public int Value, Max; public bool Muted, Dim; public Bitmap Icon; public int Glyph; public RectangleF Track, Area, IconR; }
        float S = 1f; Bar bar; int anchorX; DateTime shownAt; string hover = "", dragId;
        readonly Dictionary<string, int> pendingVal = new Dictionary<string, int>();
        readonly Dictionary<string, DateTime> pendingAt = new Dictionary<string, DateTime>();
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
        List<Row> rows = new List<Row>(); List<Tuple<RectangleF, string, Action>> buttons = new List<Tuple<RectangleF, string, Action>>();

        public MixerPanel()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = -10; Text = "Moonlight Mixer"; KeyPreview = true;
            CreateHandle();
            Sound.Changed += () => Program.UI(delegate { if (Visible && dragId == null) Draw(); });
            Audio.Changed += () => Program.UI(delegate { if (Visible && dragId == null) Draw(); });
        }

        public void Toggle(Bar b, int screenX)
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Close2(); return; }
            bar = b ?? Program.PrimaryBar; anchorX = screenX; hover = ""; dragId = null;
            Sound.WantApps = true; Sound.Refresh();
            Draw(); shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
        }
        // the icons come from Moonlight's shared icon cache (the dock uses the same ones): only forget them here, never dispose
        DateTime hiddenAt = DateTime.MinValue;
        void Close2() { hiddenAt = DateTime.Now; Hide(); Sound.WantApps = false; icons.Clear(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && dragId == null && (DateTime.Now - shownAt).TotalMilliseconds > 200) Close2(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if ((k & Keys.KeyCode) == Keys.Escape) { Close2(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        // ------------------------------------------------------------ values
        int ValOf(string id, int real)
        {
            int v; DateTime t;
            if (pendingVal.TryGetValue(id, out v) && pendingAt.TryGetValue(id, out t) && (DateTime.Now - t).TotalMilliseconds < 1200 && v != real) return v;
            pendingVal.Remove(id); return real;
        }
        void Set(string id, int v)
        {
            pendingVal[id] = v; pendingAt[id] = DateTime.Now;
            if (id == "master") Sound.SetMaster(v);
            else if (id == "mic") Sound.SetMic(v);
            else if (id.StartsWith("app:")) Sound.SetApp(id.Substring(4), v, null);
            Draw(); Program.RedrawBars();
        }
        void Mute(Row r)
        {
            if (r.Id == "master") Audio.ToggleMute();
            else if (r.Id == "mic") Sound.ToggleMicMute();
            else Sound.SetApp(r.Id.Substring(4), -1, !r.Muted);
        }

        // ------------------------------------------------------------ mouse
        Row RowAt(Point p) { foreach (var r in rows) if (r.Area.Contains(p)) return r; return null; }
        void DragTo(Row r, int x)
        {
            double k = (x - r.Track.X) / Math.Max(1, r.Track.Width);
            int v = Snap.Drag(Math.Max(0, Math.Min(1, k)) * r.Max, r.Max);
            if (v != ValOf(r.Id, r.Value)) Set(r.Id, v);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var r = RowAt(e.Location);
            if (r == null) return;
            var hitTrack = new RectangleF(r.Track.X - 8 * S, r.Track.Y - 10 * S, r.Track.Width + 16 * S, r.Track.Height + 20 * S);
            if (hitTrack.Contains(e.Location)) { dragId = r.Id; DragTo(r, e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragId != null) { var r = rows.FirstOrDefault(x => x.Id == dragId); if (r != null) DragTo(r, e.X); return; }
            string id = "";
            foreach (var b in buttons) if (b.Item1.Contains(e.Location)) id = b.Item2;
            if (id == "") { var r = RowAt(e.Location); if (r != null) id = r.IconR.Contains(e.Location) ? "icon:" + r.Id : "row:" + r.Id; }
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "" && dragId == null) { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragId != null) { dragId = null; Draw(); return; }
            if (e.Button != MouseButtons.Left) return;
            foreach (var b in buttons) if (b.Item1.Contains(e.Location)) { b.Item3(); return; }
            var r = RowAt(e.Location); if (r != null && r.IconR.Contains(e.Location)) Mute(r);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var r = RowAt(e.Location); if (r == null) return;
            int v = Snap.Next(ValOf(r.Id, r.Value), e.Delta > 0 ? 1 : -1, r.Max);
            if (v != ValOf(r.Id, r.Value)) Set(r.Id, v);
        }

        // ------------------------------------------------------------ drawing
        Bitmap IconFor(AppSound a, int size)
        {
            Bitmap b;
            if (icons.TryGetValue(a.Key, out b)) return b;
            b = null;
            try { if (!string.IsNullOrEmpty(a.Exe)) b = Icons.Shell(a.Exe, size); } catch { }
            icons[a.Key] = b; return b;
        }
        public void Draw()
        {
            if (bar == null) return;
            S = bar.S;
            int w = (int)(380 * S), pad = (int)(14 * S), head = (int)(46 * S); float rh = 54 * S;
            var newRows = new List<Row>();
            int ml = Sound.MasterPct;
            newRows.Add(new Row { Id = "master", Name = "Output", Value = ValOf("master", Math.Max(0, ml)), Max = Sound.MasterMax, Muted = Audio.Muted, Glyph = Audio.Muted ? 0xF075F : 0xF057E });
            if (Sound.MicLevel >= 0)
                newRows.Add(new Row { Id = "mic", Name = "Microphone" + (Sound.MicMax > 100 ? "   (up to 150 %)" : ""), Value = ValOf("mic", Sound.MicLevel), Max = Sound.MicMax, Muted = Sound.MicMuted, Glyph = Sound.MicMuted ? 0xF036D : 0xF036C });
            var apps = Sound.Apps;
            foreach (var a in apps.Take(10))
                newRows.Add(new Row { Id = "app:" + a.Key, Name = a.Name, Value = ValOf("app:" + a.Key, a.Level), Max = 100, Muted = a.Muted, Dim = !a.Active, Icon = IconFor(a, (int)(20 * S)), Glyph = 0xF057E });
            float appsHead = 28 * S;
            int h = (int)(head + rh * 2 + appsHead + Math.Max(1, apps.Count == 0 ? 1 : Math.Min(10, apps.Count)) * rh + 34 * S);
            var nb = new List<Tuple<RectangleF, string, Action>>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 14 * S, Color.FromArgb(255, 11, 11, 11));
                    Gfx.Stroke(g, panel, 14 * S, Color.FromArgb(42, 42, 42));
                    Gfx.Text(g, "Sound", Theme.Ui(15 * S, FontStyle.Bold), Theme.Bright, new RectangleF(pad + 4 * S, 0, 160 * S, head), Gfx.Left);
                    var set = new RectangleF(w - pad - 96 * S, 11 * S, 96 * S, 24 * S);
                    if (hover == "settings") Gfx.Fill(g, set, 12 * S, Color.FromArgb(30, 30, 30));
                    Gfx.Text(g, "Sound settings", Theme.Ui(11.5f * S), hover == "settings" ? Theme.Bright : Theme.Fg, set);
                    nb.Add(Tuple.Create(set, "settings", (Action)(() => { Close2(); Program.Internal("settings --page sound"); })));

                    float y = head;
                    for (int i = 0; i < newRows.Count; i++)
                    {
                        if (i == (Sound.MicLevel >= 0 ? 2 : 1))
                        {
                            Gfx.Text(g, "APPS", Theme.Ui(9.5f * S, FontStyle.Bold), Color.FromArgb(110, 110, 110), new RectangleF(pad + 4 * S, y + 4 * S, 200 * S, appsHead - 4 * S), Gfx.Left);
                            y += appsHead;
                        }
                        DrawRow(g, newRows[i], new RectangleF(pad, y, w - 2 * pad, rh - 6 * S));
                        y += rh;
                    }
                    if (newRows.Count == (Sound.MicLevel >= 0 ? 2 : 1))
                    {
                        Gfx.Text(g, "APPS", Theme.Ui(9.5f * S, FontStyle.Bold), Color.FromArgb(110, 110, 110), new RectangleF(pad + 4 * S, y + 4 * S, 200 * S, appsHead - 4 * S), Gfx.Left);
                        y += appsHead;
                        Gfx.Text(g, "Nothing is playing sound right now", Theme.Ui(12 * S), Theme.Dim, new RectangleF(0, y, w, rh - 10 * S));
                        y += rh;
                    }
                    Gfx.Text(g, "Snaps to 25 %   ·   hold Shift for exact   ·   click an icon to mute", Theme.Ui(10 * S), Theme.Faint, new RectangleF(0, h - 30 * S, w, 22 * S));
                }
                rows = newRows; buttons = nb;
                var scr = bar.Scr.Bounds;
                int x = Math.Max(scr.Left + (int)(6 * S), Math.Min(scr.Right - w - (int)(6 * S), anchorX - w / 2));
                Present(bmp, x, bar.PillBottom + (int)(6 * S));
            }
        }
        void DrawRow(Graphics g, Row r, RectangleF area)
        {
            r.Area = area;
            bool hv = hover == "row:" + r.Id || hover == "icon:" + r.Id || dragId == r.Id;
            if (hv) Gfx.Fill(g, area, 10 * S, Color.FromArgb(19, 19, 19));
            var ir = new RectangleF(area.X + 6 * S, area.Y + 6 * S, 26 * S, 26 * S); r.IconR = ir;
            if (hover == "icon:" + r.Id) Gfx.Fill(g, ir, 13 * S, Color.FromArgb(40, 40, 40));
            if (r.Icon != null)
            {
                float isz = 20 * S; var dst = new RectangleF(ir.X + (ir.Width - isz) / 2, ir.Y + (ir.Height - isz) / 2, isz, isz);
                if (r.Muted) using (var ia = new System.Drawing.Imaging.ImageAttributes()) { var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.35f }; ia.SetColorMatrix(cm); g.DrawImage(r.Icon, Rectangle.Round(dst), 0, 0, r.Icon.Width, r.Icon.Height, GraphicsUnit.Pixel, ia); }
                else g.DrawImage(r.Icon, dst);
            }
            else Gfx.Text(g, Theme.Glyph(r.Glyph != 0 ? r.Glyph : 0xF057E), Theme.Mono(15 * S), r.Muted ? Theme.Faint : Theme.Fg, ir);
            Color name = r.Muted || r.Dim ? Color.FromArgb(120, 120, 120) : Theme.Bright;
            Gfx.Text(g, r.Name, Theme.Ui(12.5f * S, FontStyle.Bold), name, new RectangleF(ir.Right + 8 * S, area.Y + 6 * S, area.Width - 110 * S, 26 * S), Gfx.Left);
            string val = r.Muted ? "muted" : r.Value + " %";
            Gfx.Text(g, val, Theme.Mono(12 * S), r.Muted ? Theme.Faint : Theme.Fg, new RectangleF(area.Right - 70 * S, area.Y + 6 * S, 62 * S, 26 * S), Gfx.Right);

            // track, fill, knob, and the snap points ("dabs") under it
            var tr = new RectangleF(ir.Right + 8 * S, area.Y + 36 * S, area.Right - ir.Right - 22 * S, 4 * S); r.Track = tr;
            Gfx.Fill(g, tr, 2 * S, Color.FromArgb(44, 44, 44));
            float k = r.Max > 0 ? Math.Min(1f, r.Value / (float)r.Max) : 0;
            var fill = new RectangleF(tr.X, tr.Y, tr.Width * k, tr.Height);
            if (fill.Width > 0.5f) Gfx.Fill(g, fill, 2 * S, r.Muted ? Color.FromArgb(90, 90, 90) : Theme.Bright);
            for (int t = 0; t <= r.Max; t += Snap.Step)
            {
                float tx = tr.X + tr.Width * t / r.Max; bool hundred = t == 100 && r.Max > 100;
                float ds = (hundred ? 4f : 2.6f) * S;
                Gfx.Fill(g, new RectangleF(tx - ds / 2, tr.Bottom + 4 * S, ds, ds), ds / 2, t <= r.Value && !r.Muted ? Color.FromArgb(200, 200, 200) : Color.FromArgb(70, 70, 70));
            }
            float kr = (dragId == r.Id ? 8f : 6.5f) * S;
            Gfx.Fill(g, new RectangleF(tr.X + tr.Width * k - kr, tr.Y + tr.Height / 2 - kr, kr * 2, kr * 2), kr, r.Muted ? Color.FromArgb(120, 120, 120) : Color.White);
        }
    }
}
