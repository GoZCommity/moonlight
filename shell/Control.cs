// Moonlight shell: the Control Center (Super+Shift+A, or the bar's control button). One dark panel, Noctalia-style:
// quick toggles (Night Shift, Caffeine, Do Not Disturb, Ad Block, VPN, Tiling), volume + brightness sliders, what's
// playing with transport buttons, and a power row. Everything here just drives features Moonlight already owns.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Moonlight
{
    public class ControlCenter : LayerWindow
    {
        class Tile { public string Id, Name, Sub; public int Glyph; public bool On; public Action Do; public RectangleF R; }
        class Slider { public string Id, Name; public int Value, Max, Glyph; public bool Muted; public Action<int> Set; public Action Icon; public RectangleF Track, Area, IconR; }
        class Btn { public string Id; public RectangleF R; public Action Do; public int Glyph; public string Label; public bool Danger, On; }

        public static string Dump;
        float S = 1f; Bar bar; int anchorX; DateTime shownAt; string hover = "", dragId;
        List<Tile> tiles = new List<Tile>(); List<Slider> sliders = new List<Slider>(); List<Btn> btns = new List<Btn>();
        readonly Dictionary<string, int> pend = new Dictionary<string, int>(); readonly Dictionary<string, DateTime> pendAt = new Dictionary<string, DateTime>();

        public ControlCenter()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = -12; Text = "Moonlight Control"; KeyPreview = true; CreateHandle();
            Action redraw = delegate { Program.UI(delegate { if (Visible && dragId == null) Draw(); }); };
            Sound.Changed += redraw; Audio.Changed += redraw; Features.Changed += redraw; Net.Changed += redraw; Media.Changed += redraw; Brightness.Changed += redraw; Weather.Changed += redraw;
        }

        public void Toggle(Bar b, int screenX)
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Close2(); return; }
            bar = b ?? Program.PrimaryBar; if (bar == null) return;
            anchorX = screenX; hover = ""; dragId = null;
            Brightness.Read(); Weather.Refresh();
            Draw(); shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
        }
        DateTime hiddenAt = DateTime.MinValue;
        public bool JustClosed { get { return (DateTime.Now - hiddenAt).TotalMilliseconds < 250; } }
        void Close2() { hiddenAt = DateTime.Now; Hide(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && dragId == null && (DateTime.Now - shownAt).TotalMilliseconds > 200) Close2(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { if ((k & Keys.KeyCode) == Keys.Escape) { Close2(); return true; } return base.ProcessCmdKey(ref m, k); }

        int ValOf(string id, int real)
        {
            int v; DateTime t;
            if (pend.TryGetValue(id, out v) && pendAt.TryGetValue(id, out t) && (DateTime.Now - t).TotalMilliseconds < 1200 && v != real) return v;
            pend.Remove(id); return real;
        }
        void SetSlider(string id, int v)
        {
            pend[id] = v; pendAt[id] = DateTime.Now;
            var s = sliders.FirstOrDefault(x => x.Id == id); if (s != null) s.Set(v);
            Draw(); Program.RedrawBars();
        }

        // ------------------------------------------------------------ mouse
        Slider SliderAt(Point p) { foreach (var s in sliders) if (s.Area.Contains(p)) return s; return null; }
        void DragTo(Slider s, int x)
        {
            double k = (x - s.Track.X) / Math.Max(1, s.Track.Width);
            int v = Snap.Drag(Math.Max(0, Math.Min(1, k)) * s.Max, s.Max);
            if (v != ValOf(s.Id, s.Value)) SetSlider(s.Id, v);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var s = SliderAt(e.Location);
            if (s != null) { var hit = new RectangleF(s.Track.X - 8 * S, s.Track.Y - 12 * S, s.Track.Width + 16 * S, s.Track.Height + 24 * S); if (hit.Contains(e.Location)) { dragId = s.Id; DragTo(s, e.X); } }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragId != null) { var s = sliders.FirstOrDefault(x => x.Id == dragId); if (s != null) DragTo(s, e.X); return; }
            string id = "";
            foreach (var t in tiles) if (t.R.Contains(e.Location)) id = "tile:" + t.Id;
            foreach (var b in btns) if (b.R.Contains(e.Location)) id = "btn:" + b.Id;
            foreach (var s in sliders) if (s.IconR.Contains(e.Location)) id = "sic:" + s.Id;
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "" && dragId == null) { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragId != null) { dragId = null; Draw(); return; }
            if (e.Button != MouseButtons.Left) return;
            foreach (var s in sliders) if (s.IconR.Contains(e.Location) && s.Icon != null) { s.Icon(); Draw(); Program.RedrawBars(); return; }
            foreach (var t in tiles) if (t.R.Contains(e.Location)) { try { t.Do(); } catch { } Later.Run(120, delegate { Program.UI(delegate { if (Visible) Draw(); }); }); return; }
            foreach (var b in btns) if (b.R.Contains(e.Location)) { var a = b.Do; Close2(); try { a(); } catch { } return; }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var s = SliderAt(e.Location); if (s == null) return;
            int v = Snap.Next(ValOf(s.Id, s.Value), e.Delta > 0 ? 1 : -1, s.Max);
            if (v != ValOf(s.Id, s.Value)) SetSlider(s.Id, v);
        }

        // ------------------------------------------------------------ build + draw
        void Build()
        {
            tiles = new List<Tile>
            {
                new Tile { Id="night", Name="Night Shift", Sub=Features.NightOn?"On":"Off", Glyph=0xF0594, On=Features.NightOn, Do=Features.ToggleNight },
                new Tile { Id="caf", Name="Caffeine", Sub=Features.Caffeine?"Awake":"Off", Glyph=0xF0176, On=Features.Caffeine, Do=Features.ToggleCaffeine },
                new Tile { Id="dnd", Name="Do Not Disturb", Sub=Flags.Dnd?"Silent":"Off", Glyph=Flags.Dnd?0xF009B:0xF009A, On=Flags.Dnd, Do=delegate { Program.Internal("dnd"); } },
                new Tile { Id="ad", Name="Ad Block", Sub=Net.AdblockOn?"On":(Net.AdblockWanted?"Starting…":"Off"), Glyph=0xF0498, On=Net.AdblockWanted, Do=Net.ToggleAdblock },
                new Tile { Id="vpn", Name="VPN", Sub=Net.VpnOn?"On":(Net.VpnWanted?"Starting…":"Off"), Glyph=0xF0582, On=Net.VpnWanted, Do=Net.ToggleVpn },
                new Tile { Id="tile", Name="Tiling", Sub=Flags.TilingOff?"Off":"On", Glyph=0xF0BEA, On=!Flags.TilingOff, Do=delegate { Program.Internal("tiling toggle"); } },
            };
            sliders = new List<Slider>();
            sliders.Add(new Slider { Id="vol", Name="Volume", Value=ValOf("vol", Math.Max(0, Sound.MasterPct)), Max=Sound.MasterMax, Muted=Audio.Muted,
                Glyph=Audio.Muted?0xF075F:0xF057E, Set=delegate(int v){ Sound.SetMaster(v); }, Icon=delegate { Audio.ToggleMute(); } });
            int bl = Brightness.Level;
            sliders.Add(new Slider { Id="bri", Name="Brightness", Value=ValOf("bri", bl < 0 ? 50 : bl), Max=100, Glyph=0xF00E0,
                Set=delegate(int v){ Brightness.SetTo(v); }, Icon=null });
        }
        public void Draw()
        {
            if (bar == null) return; S = bar.S; Build();
            int w = (int)(360 * S), pad = (int)(14 * S); float gap = 9 * S;
            float head = 48 * S, tileH = 58 * S, sliderH = 46 * S, mediaH = Media.HasSession ? 64 * S : 0, powerH = 52 * S, foot = 26 * S;
            float tileW = (w - 2 * pad - gap) / 2f; int tileRows = (tiles.Count + 1) / 2;
            int h = (int)(head + tileRows * (tileH + gap) + 8 * S + 52 * S + sliders.Count * sliderH + mediaH + 10 * S + powerH + foot);
            var nb = new List<Btn>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 16 * S, Color.FromArgb(252, 12, 12, 12));
                    Gfx.Stroke(g, panel, 16 * S, Color.FromArgb(46, 46, 46));
                    Gfx.Text(g, Theme.Glyph(0xF0594) + "  Control Center", Theme.Ui(14.5f * S, FontStyle.Bold), Theme.Bright, new RectangleF(pad + 2 * S, 0, 220 * S, head), Gfx.Left);
                    // weather (wttr.in, cached) just left of the gear — text only, no font-dependent glyphs
                    if (Weather.Have)
                    {
                        string cond = Weather.Cond.Length > 12 ? Weather.Cond.Substring(0, 12) : Weather.Cond;
                        Gfx.Text(g, cond + "   " + Weather.Temp, Theme.Ui(11.5f * S, FontStyle.Bold), Color.FromArgb(200, 200, 200), new RectangleF(w - pad - 190 * S, 0, 152 * S, head), Gfx.Right);
                    }
                    // gear -> settings
                    var gear = new RectangleF(w - pad - 30 * S, 10 * S, 28 * S, 28 * S);
                    if (hover == "btn:settings") Gfx.Fill(g, gear, 9 * S, Color.FromArgb(34, 34, 34));
                    Gfx.Text(g, Theme.Glyph(0xF0493), Theme.Mono(16 * S), hover == "btn:settings" ? Theme.Bright : Theme.Fg, gear);
                    nb.Add(new Btn { Id = "settings", R = gear, Do = delegate { Program.Internal("settings"); } });

                    float y = head;
                    // toggle tiles
                    for (int i = 0; i < tiles.Count; i++)
                    {
                        var t = tiles[i]; int col = i % 2, row = i / 2;
                        var r = new RectangleF(pad + col * (tileW + gap), y + row * (tileH + gap), tileW, tileH); t.R = r;
                        bool hv = hover == "tile:" + t.Id;
                        Gfx.Fill(g, r, 12 * S, t.On ? Color.FromArgb(236, 236, 236) : Color.FromArgb(hv ? 30 : 22, 255, 255, 255));
                        if (!t.On && hv) Gfx.Stroke(g, r, 12 * S, Color.FromArgb(70, 70, 70));
                        Color fg = t.On ? Color.FromArgb(14, 14, 14) : Theme.Bright, sub = t.On ? Color.FromArgb(90, 90, 90) : Color.FromArgb(120, 120, 120);
                        Gfx.Text(g, Theme.Glyph(t.Glyph), Theme.Mono(21 * S), fg, new RectangleF(r.X + 12 * S, r.Y + 9 * S, 30 * S, 30 * S), Gfx.Left);
                        Gfx.Text(g, t.Name, Theme.Ui(12 * S, FontStyle.Bold), fg, new RectangleF(r.X + 12 * S, r.Y + r.Height - 26 * S, r.Width - 16 * S, 16 * S), Gfx.Left);
                        Gfx.Text(g, t.Sub, Theme.Ui(10 * S), sub, new RectangleF(r.X + r.Width - 74 * S, r.Y + 11 * S, 66 * S, 14 * S), Gfx.Right);
                    }
                    y += tileRows * (tileH + gap) + 8 * S;
                    // quick actions row (expose existing tools from one place)
                    var qa = new[] {
                        Tuple.Create("snip", 0xF0A0E, "Snip", (Action)(() => Run.Shell("ms-screenclip:", ""))),
                        Tuple.Create("color", 0xF0266, "Color", (Action)(() => Jobs.Post(delegate { System.Threading.Thread.Sleep(250); Features.PickColor(); }))),
                        Tuple.Create("clip", 0xF014C, "Clipboard", (Action)(() => Program.Internal("clipboard"))),
                        Tuple.Create("over", 0xF0E70, "Overview", (Action)(() => Program.Internal("overview"))),
                        Tuple.Create("wall", 0xF02E9, "Wallpaper", (Action)(() => Program.Internal("wallpapers"))),
                    };
                    float qw = (w - 2 * pad - 4 * gap) / 5f;
                    for (int i = 0; i < qa.Length; i++)
                    {
                        var a = qa[i]; var r = new RectangleF(pad + i * (qw + gap), y, qw, 42 * S);
                        bool hv = hover == "btn:qa" + a.Item1;
                        Gfx.Fill(g, r, 11 * S, hv ? Color.FromArgb(36, 36, 36) : Color.FromArgb(20, 20, 20));
                        Gfx.Text(g, Theme.Glyph(a.Item2), Theme.Mono(16 * S), hv ? Theme.Bright : Theme.Fg, new RectangleF(r.X, r.Y + 5 * S, r.Width, 20 * S));
                        Gfx.Text(g, a.Item4 == null ? "" : a.Item3, Theme.Ui(8.5f * S), Color.FromArgb(140, 140, 140), new RectangleF(r.X, r.Y + r.Height - 14 * S, r.Width, 12 * S));
                        var act = a.Item4; nb.Add(new Btn { Id = "qa" + a.Item1, R = r, Do = act });
                    }
                    y += 42 * S + 10 * S;
                    // sliders
                    foreach (var s in sliders) { DrawSlider(g, s, new RectangleF(pad, y, w - 2 * pad, sliderH - 4 * S)); y += sliderH; }
                    // media
                    if (Media.HasSession)
                    {
                        var mr = new RectangleF(pad, y + 4 * S, w - 2 * pad, mediaH - 10 * S);
                        Gfx.Fill(g, mr, 12 * S, Color.FromArgb(20, 20, 20));
                        string t1 = Media.Title.Length > 34 ? Media.Title.Substring(0, 33) + "…" : Media.Title;
                        Gfx.Text(g, t1, Theme.Ui(12.5f * S, FontStyle.Bold), Theme.Bright, new RectangleF(mr.X + 14 * S, mr.Y + 10 * S, mr.Width - 150 * S, 18 * S), Gfx.Left);
                        Gfx.Text(g, Media.Artist, Theme.Ui(10.5f * S), Theme.Dim, new RectangleF(mr.X + 14 * S, mr.Y + 30 * S, mr.Width - 150 * S, 16 * S), Gfx.Left);
                        float bx = mr.Right - 128 * S, by = mr.Y + mr.Height / 2 - 15 * S;
                        AddMedia(g, nb, "prev", 0xF04AE, bx, by);
                        AddMedia(g, nb, "toggle", Media.Playing ? 0xF03E4 : 0xF040A, bx + 44 * S, by, true);
                        AddMedia(g, nb, "next", 0xF04AD, bx + 90 * S, by);
                        y += mediaH;
                    }
                    y += 10 * S;
                    // power row
                    var power = new[] { Tuple.Create("lock", 0xF033E, "Lock"), Tuple.Create("sleep", 0xF04B2, "Sleep"), Tuple.Create("restart", 0xF0709, "Restart"), Tuple.Create("shutdown", 0xF0425, "Power") };
                    float pw = (w - 2 * pad - 3 * gap) / 4f;
                    for (int i = 0; i < power.Length; i++)
                    {
                        var p = power[i]; var r = new RectangleF(pad + i * (pw + gap), y, pw, powerH - 6 * S);
                        bool hv = hover == "btn:" + p.Item1; bool danger = p.Item1 == "shutdown" || p.Item1 == "restart";
                        Gfx.Fill(g, r, 11 * S, hv ? (danger ? Color.FromArgb(70, 40, 40) : Color.FromArgb(34, 34, 34)) : Color.FromArgb(20, 20, 20));
                        Color fg = hv && danger ? Color.FromArgb(240, 150, 150) : Theme.Fg;
                        Gfx.Text(g, Theme.Glyph(p.Item2), Theme.Mono(17 * S), fg, new RectangleF(r.X, r.Y + 6 * S, r.Width, 22 * S));
                        Gfx.Text(g, p.Item3, Theme.Ui(9.5f * S), Color.FromArgb(150, 150, 150), new RectangleF(r.X, r.Y + r.Height - 16 * S, r.Width, 14 * S));
                        string id = p.Item1;
                        nb.Add(new Btn { Id = id, R = r, Do = delegate { Power(id); } });
                    }
                    y += powerH;
                    Gfx.Text(g, "Super+Shift+A", Theme.Ui(10 * S), Theme.Faint, new RectangleF(0, h - foot + 2 * S, w, 18 * S));
                }
                btns = nb;
                if (Dump != null) { try { bmp.Save(Dump); } catch { } Dump = null; }
                var scr = bar.Scr.Bounds;
                int x = Math.Max(scr.Left + (int)(6 * S), Math.Min(scr.Right - w - (int)(6 * S), anchorX - w / 2));
                Present(bmp, x, bar.PillBottom + (int)(6 * S));
            }
        }
        void AddMedia(Graphics g, List<Btn> nb, string id, int glyph, float x, float y, bool big = false)
        {
            float sz = big ? 32 * S : 30 * S; var r = new RectangleF(x, y - (big ? 1 * S : 0), sz, sz);
            bool hv = hover == "btn:" + id;
            Gfx.Fill(g, r, sz / 2, big ? Color.FromArgb(236, 236, 236) : (hv ? Color.FromArgb(44, 44, 44) : Color.FromArgb(28, 28, 28)));
            Gfx.Text(g, Theme.Glyph(glyph), Theme.Mono((big ? 15 : 14) * S), big ? Color.FromArgb(14, 14, 14) : Theme.Bright, r);
            nb.Add(new Btn { Id = id, R = r, Do = delegate { Media.Control(id); } });
        }
        void DrawSlider(Graphics g, Slider s, RectangleF area)
        {
            s.Area = area;
            var ir = new RectangleF(area.X + 2 * S, area.Y + 8 * S, 26 * S, 26 * S); s.IconR = ir;
            bool sic = hover == "sic:" + s.Id;
            if (sic && s.Icon != null) Gfx.Fill(g, ir, 13 * S, Color.FromArgb(40, 40, 40));
            Gfx.Text(g, Theme.Glyph(s.Glyph), Theme.Mono(16 * S), s.Muted ? Theme.Faint : Theme.Fg, ir);
            Gfx.Text(g, s.Name, Theme.Ui(11.5f * S, FontStyle.Bold), Theme.Bright, new RectangleF(ir.Right + 8 * S, area.Y + 2 * S, 160 * S, 16 * S), Gfx.Left);
            string val = s.Muted ? "muted" : s.Value + " %";
            Gfx.Text(g, val, Theme.Mono(11 * S), s.Muted ? Theme.Faint : Theme.Fg, new RectangleF(area.Right - 66 * S, area.Y + 2 * S, 60 * S, 16 * S), Gfx.Right);
            var tr = new RectangleF(ir.Right + 8 * S, area.Y + 26 * S, area.Right - ir.Right - 14 * S, 4 * S); s.Track = tr;
            Gfx.Fill(g, tr, 2 * S, Color.FromArgb(44, 44, 44));
            float k = s.Max > 0 ? Math.Min(1f, s.Value / (float)s.Max) : 0;
            if (k > 0.01f) Gfx.Fill(g, new RectangleF(tr.X, tr.Y, tr.Width * k, tr.Height), 2 * S, s.Muted ? Color.FromArgb(90, 90, 90) : Theme.Bright);
            float kr = (dragId == s.Id ? 8f : 6.5f) * S;
            Gfx.Fill(g, new RectangleF(tr.X + tr.Width * k - kr, tr.Y + tr.Height / 2 - kr, kr * 2, kr * 2), kr, s.Muted ? Color.FromArgb(120, 120, 120) : Color.White);
        }
        void Power(string id)
        {
            switch (id)
            {
                case "lock": LockScreen.Lock(); break;
                case "sleep": Jobs.Post(delegate { W.SetSuspendState(false, false, false); }); break;
                case "restart": Run.Hidden("shutdown.exe", "/r /t 0"); break;
                case "shutdown": Run.Hidden("shutdown.exe", "/s /t 0"); break;
            }
        }
    }
}
