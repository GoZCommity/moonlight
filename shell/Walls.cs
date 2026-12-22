// Moonlight shell: the wallpaper finder. A panel slides in from the right edge of the screen; type anything ("anime
// car night") or tap tag chips and it fills a grid with matching wallpapers from Wallhaven's public library (safe for
// work only). Too few matches for the exact words? It widens the search by itself (each word alone, then popular
// picks), so a search never comes back empty. Click a picture: it opens big with "Apply wallpaper" on top, which saves
// it to Pictures\Wallpapers and puts it on the desktop. Everything is dropped from memory when the panel closes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public static class Desktop
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);
        /// <summary>Puts a picture on every monitor, scaled to fill (no bars), and saves it as the wallpaper.</summary>
        public static void SetWallpaper(string path)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop")) { k.SetValue("WallpaperStyle", "10"); k.SetValue("TileWallpaper", "0"); }
            SystemParametersInfo(20, 0, path, 3);   // SPI_SETDESKWALLPAPER, save + tell everyone
        }
    }

    /// <summary>The wallpaper finder's 18+ options, kept only on this PC (data\wallhaven.json, set in Settings).</summary>
    public static class WallPrefs
    {
        public static string Key = ""; public static bool Sketchy, Nsfw;
        public static void Load()
        {
            Key = ""; Sketchy = Nsfw = false;
            try
            {
                string f = Paths.Flag("wallhaven.json"); if (!File.Exists(f)) return;
                var o = Json.Parse(File.ReadAllText(f));
                Key = Json.Str(o, "key").Trim(); Sketchy = Json.Get(o, "sketchy") is bool && (bool)Json.Get(o, "sketchy"); Nsfw = Json.Get(o, "nsfw") is bool && (bool)Json.Get(o, "nsfw");
            }
            catch { }
        }
    }

    public class WallItem
    {
        public string Id, Thumb, Full, Res, Ext;
        public volatile Bitmap Pic;   // thumbnail, scaled to the grid cell
        public bool Loading;
    }

    public static class Wallhaven
    {
        static Wallhaven() { try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { } }
        public static volatile string Purity = "100";
        const string Exclude = "-loli -shota -child -children -kid -kids -underage -teen -schoolgirl -toddler";
        public static byte[] Get(string url, int timeoutMs = 15000)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = "Moonlight/2 (desktop wallpaper finder)"; rq.Timeout = timeoutMs; rq.ReadWriteTimeout = timeoutMs;
            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var rs = rq.GetResponse()) using (var s = rs.GetResponseStream()) using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
        }
        /// <summary>One page of results. Empty query = the month's most liked.</summary>
        public static List<WallItem> Search(string q, int page, out int lastPage)
        {
            lastPage = 1;
            // Purity "100" = SFW, "110" = + sketchy, "111" = + NSFW (needs the user's own API key). Beyond SFW the people
            // category comes in too, and anything tagged around minors is always excluded.
            string pur = Purity, words = (q ?? "").Trim();
            if (pur != "100") words = (words + " " + Exclude).Trim();
            string url = "https://wallhaven.cc/api/v1/search?categories=" + (pur == "100" ? "110" : "111") + "&purity=" + pur +
                "&atleast=1920x1080&ratios=landscape&page=" + page +
                (string.IsNullOrWhiteSpace(q) ? "&sorting=toplist&topRange=1M" : "&sorting=relevance") +
                (words.Length > 0 ? "&q=" + Uri.EscapeDataString(words) : "") +
                (pur.EndsWith("1") && WallPrefs.Key.Length > 0 ? "&apikey=" + Uri.EscapeDataString(WallPrefs.Key) : "");
            var o = Json.Parse(System.Text.Encoding.UTF8.GetString(Get(url)));
            lastPage = Math.Max(1, Json.Int(o, "meta", "last_page"));
            var list = new List<WallItem>();
            foreach (var d in Json.List(o, "data"))
            {
                string full = Json.Str(d, "path");
                if (full.Length == 0) continue;
                list.Add(new WallItem { Id = Json.Str(d, "id"), Thumb = Json.Str(d, "thumbs", "small"), Full = full, Res = Json.Str(d, "resolution"),
                    Ext = Path.GetExtension(full).ToLowerInvariant() });
            }
            return list;
        }
    }

    public class WallPanel : LayerWindow
    {
        static readonly string[] Tags = { "anime", "cars", "night", "city", "space", "nature", "mountains", "ocean", "minimal", "abstract", "neon", "dark", "rain", "forest", "games", "cyberpunk" };
        float S = 1f; int W_, H_, X_, Y_; string hover = ""; DateTime shownAt;
        string query = ""; string status = ""; bool widened; bool pSketchy, pNsfw;
        /// <summary>Which tiers to ask for. NSFW only with the user's own key. Returns true when it changed.</summary>
        bool SetPurity()
        {
            string p = "1" + (pSketchy ? "1" : "0") + (pNsfw && WallPrefs.Key.Length > 0 ? "1" : "0");
            bool ch = p != Wallhaven.Purity; Wallhaven.Purity = p; return ch;
        }
        void TogglePurity(bool nsfw)
        {
            if (nsfw) { if (WallPrefs.Key.Length == 0) { status = "NSFW needs your Wallhaven API key: Settings > Appearance"; Draw(); return; } pNsfw = !pNsfw; }
            else pSketchy = !pSketchy;
            SetPurity(); Search();
        }
        readonly List<WallItem> items = new List<WallItem>(); readonly HashSet<string> seen = new HashSet<string>();
        int page = 1, lastPage = 1; volatile int gen; volatile bool busy;
        float scroll, contentH, gridTop, cellW, cellH;
        readonly List<Tuple<RectangleF, string, Action>> hits = new List<Tuple<RectangleF, string, Action>>();
        public WallPreview Preview;
        System.Windows.Forms.Timer caret; bool caretOn = true; int pendingDraw;

        public WallPanel()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = 0; Text = "Moonlight Wallpapers"; KeyPreview = true;
            CreateHandle();
            Preview = new WallPreview(this);
            caret = new System.Windows.Forms.Timer { Interval = 530 }; caret.Tick += delegate { caretOn = !caretOn; if (Visible) Draw(); };
        }

        public void Toggle()
        {
            if (IsOpen) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Hide(); return; }
            var bar = Program.BarUnderMouse() ?? Program.PrimaryBar; if (bar == null) return;
            WallPrefs.Load(); bool was = pSketchy || pNsfw;
            if (!WallPrefs.Sketchy) pSketchy = false; if (!WallPrefs.Nsfw) pNsfw = false;
            bool purityChanged = SetPurity() | (was != (pSketchy || pNsfw));
            S = bar.S; AnimDx = (int)(70 * S);
            W_ = (int)(452 * S); X_ = (int)bar.RightEdge - W_; Y_ = bar.PillBottom + (int)(6 * S);
            H_ = bar.Scr.Bounds.Bottom - Y_ - (int)(10 * S);
            hover = ""; Draw(); shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate(); caret.Start();
            if (items.Count == 0 || purityChanged) Search();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) { caret.Stop(); Unload(); }
        }
        /// <summary>Closed: drop every picture (keeps the shell light), but remember the words for next time.</summary>
        void Unload()
        {
            gen++; foreach (var it in items) { var p = it.Pic; it.Pic = null; if (p != null) p.Dispose(); }
            items.Clear(); seen.Clear(); scroll = 0; page = 1; busy = false;
            if (!Visible) { Program.TrimSoon(); } if (!Visible) Jobs.Post(delegate { try { string d = Path.Combine(Path.GetTempPath(), "moonlight-walls"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { } });
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            BeginInvoke((Action)delegate
            {
                if (Preview.IsOpen || !Visible) return;
                if ((DateTime.Now - shownAt).TotalMilliseconds > 250 && W.GetForegroundWindow() != Handle) Hide();
            });
        }

        // ---------------------------------------------------------------- searching
        void Search()
        {
            Unload(); widened = false; status = "Searching..."; Draw();
            LoadPage(1);
        }
        void LoadPage(int p)
        {
            if (busy) return; busy = true; int g = gen; string q = query;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var got = new List<WallItem>(); bool wide = false; string err = null; int lp = 1;
                try
                {
                    got = Wallhaven.Search(q, p, out lp);
                    if (p == 1 && got.Count < 12 && !string.IsNullOrWhiteSpace(q))
                    {
                        // few exact matches: each word on its own, then the month's favourites. Never an empty grid.
                        var words = q.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length > 1) foreach (var wd in words) { int x; got.AddRange(Wallhaven.Search(wd, 1, out x)); if (got.Count >= 36) break; }
                        if (got.Count < 12) { int x; got.AddRange(Wallhaven.Search("", 1, out x)); }
                        wide = true; lp = 1;
                    }
                }
                catch (WebException e) { var hr = e.Response as HttpWebResponse; err = hr != null && (int)hr.StatusCode == 401 ? "key" : e.Message; }
                catch (Exception e) { err = e.Message; }
                Program.UI(delegate
                {
                    if (g != gen) return;
                    busy = false; page = p; lastPage = lp; widened |= wide;
                    if (err == "key") { status = "Wallhaven didn't accept the API key (Settings > Appearance)"; Draw(); return; }
                    if (err != null && items.Count == 0) { status = "Can't reach the wallpaper library. Check the internet and try again."; Draw(); return; }
                    foreach (var it in got) if (seen.Add(it.Id)) items.Add(it);
                    status = items.Count == 0 ? "Nothing found" : widened ? "Closest matches for \"" + q.Trim() + "\"" : "";
                    Draw(); LoadThumbs();
                });
            });
        }
        void LoadThumbs()
        {
            int g = gen;
            foreach (var it in items.Where(i => i.Pic == null && !i.Loading).Take(48).ToList())
            {
                var item = it; item.Loading = true; int cw = (int)cellW, ch = (int)cellH;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Bitmap pic = null;
                    try
                    {
                        using (var ms = new MemoryStream(Wallhaven.Get(item.Thumb))) using (var src = Image.FromStream(ms)) pic = Cover(src, Math.Max(cw, 1), Math.Max(ch, 1));
                    }
                    catch { }
                    Program.UI(delegate
                    {
                        if (g != gen) { if (pic != null) pic.Dispose(); return; }
                        item.Pic = pic; item.Loading = false;
                        if (pendingDraw++ == 0) BeginInvoke((Action)delegate { pendingDraw = 0; Draw(); });   // one redraw per burst
                    });
                });
            }
        }
        /// <summary>Crop-to-fill, like the desktop does with "Fill".</summary>
        public static Bitmap Cover(Image src, int w, int h)
        {
            var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            double k = Math.Max(w / (double)src.Width, h / (double)src.Height);
            int sw = (int)(w / k), sh = (int)(h / k);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h), new Rectangle((src.Width - sw) / 2, (src.Height - sh) / 2, sw, sh), GraphicsUnit.Pixel);
            }
            return b;
        }

        void ToggleTag(string t)
        {
            var words = query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (words.Any(w => w.Equals(t, StringComparison.OrdinalIgnoreCase))) words.RemoveAll(w => w.Equals(t, StringComparison.OrdinalIgnoreCase));
            else words.Add(t);
            query = string.Join(" ", words); Search();
        }

        // ---------------------------------------------------------------- input
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            switch (k & Keys.KeyCode)
            {
                case Keys.Escape: if (query.Length > 0) { query = ""; Search(); } else Hide(); return true;
                case Keys.Enter: Search(); return true;
                case Keys.Back:
                    if ((k & Keys.Control) != 0) { int i = query.TrimEnd().LastIndexOf(' '); query = i < 0 ? "" : query.Substring(0, i + 1); }
                    else if (query.Length > 0) query = query.Substring(0, query.Length - 1);
                    caretOn = true; Draw(); return true;
                case Keys.Down: case Keys.PageDown: ScrollBy(cellH); return true;
                case Keys.Up: case Keys.PageUp: ScrollBy(-cellH); return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (char.IsControl(e.KeyChar) || query.Length > 60) return;
            query += e.KeyChar; caretOn = true; Draw(); e.Handled = true;
        }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-e.Delta / 120f * cellH * 0.8f); }
        void ScrollBy(float d)
        {
            float max = Math.Max(0, contentH - (H_ - gridTop));
            scroll = Math.Max(0, Math.Min(max, scroll + d)); Draw();
            if (scroll >= max - cellH * 2 && !busy && page < lastPage && !widened) LoadPage(page + 1);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            string id = ""; foreach (var h in hits) if (h.Item1.Contains(e.Location)) id = h.Item2;
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "") { hover = ""; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Item1.Contains(e.Location) && hits[i].Item3 != null) { hits[i].Item3(); return; }
        }

        // ---------------------------------------------------------------- drawing
        public void Draw()
        {
            if (W_ <= 0 || H_ <= 0) return;
            hits.Clear();
            using (var bmp = new Bitmap(W_, H_, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var card = new RectangleF(0.5f, 0.5f, W_ - 1, H_ - 1); float rad = 14 * S, pad = 16 * S;
                    Gfx.Fill(g, card, rad, Color.FromArgb(250, 10, 10, 10)); Gfx.Stroke(g, card, rad, Color.FromArgb(40, 40, 40));
                    float y = 14 * S;
                    Gfx.Text(g, "Wallpapers", Theme.Ui(15 * S, FontStyle.Bold), Theme.Bright, new RectangleF(pad, y, 200 * S, 22 * S), Gfx.Left);
                    var cls = new RectangleF(W_ - pad - 22 * S, y, 22 * S, 22 * S);
                    if (hover == "close") Gfx.Fill(g, cls, 11 * S, Color.FromArgb(34, 34, 34));
                    Gfx.Text(g, Theme.Glyph(0xF0156), Theme.Mono(14 * S), Theme.Fg, cls);
                    hits.Add(Tuple.Create(cls, "close", (Action)Hide));
                    y += 32 * S;

                    // search box
                    var box = new RectangleF(pad, y, W_ - 2 * pad, 36 * S);
                    Gfx.Fill(g, box, 10 * S, Color.FromArgb(22, 22, 22)); Gfx.Stroke(g, box, 10 * S, Color.FromArgb(46, 46, 46));
                    Gfx.Text(g, Theme.Glyph(0xF0349), Theme.Mono(14 * S), Theme.Dim, new RectangleF(box.X + 6 * S, box.Y, 24 * S, box.Height));
                    var tr = new RectangleF(box.X + 32 * S, box.Y, box.Width - 40 * S, box.Height);
                    if (query.Length == 0) Gfx.Text(g, "Describe it: anime car night...", Theme.Ui(13 * S), Color.FromArgb(95, 95, 95), tr, Gfx.Left);
                    else Gfx.Text(g, query, Theme.Ui(13 * S), Theme.Bright, tr, Gfx.Left);
                    if (caretOn)
                    {
                        float tw = query.Length == 0 ? 0 : g.MeasureString(query, Theme.Ui(13 * S), PointF.Empty, StringFormat.GenericTypographic).Width;
                        using (var b = new SolidBrush(Theme.Bright)) g.FillRectangle(b, tr.X + tw + 2 * S, box.Y + 10 * S, 1.5f * S, box.Height - 20 * S);
                    }
                    y += box.Height + 10 * S;

                    // tag chips (wrap)
                    var words = new HashSet<string>(query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
                    float cx = pad, chipH = 24 * S; var cf = Theme.Ui(11.5f * S);
                    foreach (var t in Tags)
                    {
                        float cw = g.MeasureString(t, cf).Width + 14 * S;
                        if (cx + cw > W_ - pad) { cx = pad; y += chipH + 6 * S; }
                        var r = new RectangleF(cx, y, cw, chipH); bool on = words.Contains(t), hv = hover == "tag" + t;
                        Gfx.Fill(g, r, chipH / 2, on ? Theme.Bright : hv ? Color.FromArgb(40, 40, 40) : Color.FromArgb(24, 24, 24));
                        if (!on) Gfx.Stroke(g, r, chipH / 2, Color.FromArgb(48, 48, 48));
                        Gfx.Text(g, t, cf, on ? Color.FromArgb(10, 10, 10) : Theme.Fg, r);
                        string tt = t; hits.Add(Tuple.Create(r, "tag" + t, (Action)(() => ToggleTag(tt))));
                        cx += cw + 6 * S;
                    }
                    y += chipH + 10 * S;
                    if (WallPrefs.Sketchy || WallPrefs.Nsfw)
                    {
                        // 18+ tiers, only when switched on in Settings (this PC only)
                        float px = pad;
                        foreach (var pt in new[] { "sketchy", "nsfw" })
                        {
                            if (pt == "sketchy" ? !WallPrefs.Sketchy : !WallPrefs.Nsfw) continue;
                            string lab = pt == "sketchy" ? "Sketchy" : "NSFW 18+"; bool on = pt == "sketchy" ? pSketchy : pNsfw && WallPrefs.Key.Length > 0;
                            float cw = g.MeasureString(lab, cf).Width + 14 * S; var r = new RectangleF(px, y, cw, chipH); bool hv = hover == "p" + pt;
                            Gfx.Fill(g, r, 6 * S, on ? Theme.Bright : hv ? Color.FromArgb(40, 40, 40) : Color.FromArgb(18, 18, 18));
                            Gfx.Stroke(g, r, 6 * S, on ? Theme.Bright : Color.FromArgb(70, 70, 70));
                            Gfx.Text(g, lab, cf, on ? Color.FromArgb(10, 10, 10) : Theme.Fg, r);
                            bool isN = pt == "nsfw"; hits.Add(Tuple.Create(r, "p" + pt, (Action)(() => TogglePurity(isN))));
                            px += cw + 6 * S;
                        }
                        y += chipH + 10 * S;
                    }
                    if (status.Length > 0) { Gfx.Text(g, status, Theme.Ui(11.5f * S), Theme.Dim, new RectangleF(pad, y, W_ - 2 * pad, 18 * S), Gfx.Left); y += 22 * S; }

                    // grid, clipped below the header
                    gridTop = y; cellW = (W_ - 2 * pad - 10 * S) / 2; cellH = cellW * 9 / 16;
                    var area = new RectangleF(0, gridTop, W_, H_ - gridTop - 8 * S);
                    using (var clipPath = Gfx.Round(card, rad)) using (var reg = new Region(clipPath))
                    {
                        reg.Intersect(area); g.SetClip(reg, CombineMode.Replace);
                        for (int i = 0; i < items.Count; i++)
                        {
                            var it = items[i]; int col = i % 2, row = i / 2;
                            var r = new RectangleF(pad + col * (cellW + 10 * S), gridTop + row * (cellH + 10 * S) - scroll, cellW, cellH);
                            if (r.Bottom < gridTop || r.Top > H_) continue;
                            bool hv = hover == "w" + i;
                            using (var p = Gfx.Round(r, 9 * S))
                            {
                                if (it.Pic != null) { var old = g.Clip; g.SetClip(p, CombineMode.Intersect); g.DrawImage(it.Pic, r); g.Clip = old; }
                                else using (var b = new SolidBrush(Color.FromArgb(24, 24, 24))) g.FillPath(b, p);
                            }
                            if (hv)
                            {
                                Gfx.Stroke(g, r, 9 * S, Theme.Bright, 2 * S);
                                var lab = new RectangleF(r.X + 6 * S, r.Bottom - 24 * S, g.MeasureString(it.Res, Theme.Ui(10.5f * S)).Width + 10 * S, 18 * S);
                                Gfx.Fill(g, lab, 9 * S, Color.FromArgb(200, 0, 0, 0)); Gfx.Text(g, it.Res, Theme.Ui(10.5f * S), Theme.Bright, lab);
                            }
                            else Gfx.Stroke(g, r, 9 * S, Color.FromArgb(40, 40, 40));
                            var item = it; var vis = RectangleF.Intersect(r, area);
                            hits.Add(Tuple.Create(vis, "w" + i, (Action)(() => Preview.Open(item, S))));
                        }
                        int rows = (items.Count + 1) / 2; contentH = rows * (cellH + 10 * S);
                        if (busy && items.Count > 0) Gfx.Text(g, "Loading more...", Theme.Ui(11.5f * S), Theme.Dim, new RectangleF(0, gridTop + contentH - scroll, W_, 24 * S));
                        g.ResetClip();
                    }
                }
                Present(bmp, X_, Y_);
            }
        }
    }

    /// <summary>One wallpaper, big, with "Apply wallpaper" on top. The full picture is fetched to a temp file
    /// (shown with progress); Apply copies it into Pictures\Wallpapers and sets it.</summary>
    public class WallPreview : LayerWindow
    {
        readonly WallPanel owner; float S = 1f; WallItem item; Bitmap view, blur; string file, state = ""; volatile int pct; volatile int gen; int lastTick;
        int W_, H_, X_, Y_; string hover = ""; DateTime shownAt;
        readonly List<Tuple<RectangleF, string, Action>> hits = new List<Tuple<RectangleF, string, Action>>();
        static string Cache { get { return Path.Combine(Path.GetTempPath(), "moonlight-walls"); } }

        public WallPreview(WallPanel p)
        {
            owner = p; NoActivate = false; Topmost = true; Animated = true; AnimDy = 14; Text = "Moonlight Wallpaper Preview"; KeyPreview = true;
            CreateHandle();
        }
        public void Open(WallItem it, float s)
        {
            S = s; item = it; state = "loading"; pct = 0; file = null; DisposeView(); hover = "";
            var scr = Screen.FromHandle(owner.Handle).Bounds;
            W_ = (int)(scr.Width * 0.62); H_ = (int)(W_ * 9 / 16 + 58 * S);
            X_ = scr.Left + (scr.Width - W_) / 2 - (int)(150 * S); Y_ = scr.Top + (scr.Height - H_) / 2;
            if (X_ < scr.Left + 10) X_ = scr.Left + 10;
            // the thumbnail, stretched once, stands in while the real picture loads
            if (it.Pic != null) { blur = new Bitmap(W_ - (int)(24 * S), H_ - (int)(70 * S)); using (var g = Graphics.FromImage(blur)) { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(it.Pic, 0, 0, blur.Width, blur.Height); } }
            Draw(); shownAt = DateTime.Now;
            Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate();
            Fetch(it);
        }
        void DisposeView() { var v = view; view = null; if (v != null) v.Dispose(); var b = blur; blur = null; if (b != null) b.Dispose(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { gen++; DisposeView(); } }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            BeginInvoke((Action)delegate
            {
                if (!Visible || (DateTime.Now - shownAt).TotalMilliseconds < 250) return;
                IntPtr fg = W.GetForegroundWindow();
                if (fg == owner.Handle) { Hide(); return; }      // back to the grid
                if (fg != Handle) { Hide(); owner.Hide(); }       // clicked somewhere else: both go
            });
        }
        void Fetch(WallItem it)
        {
            int g = ++gen;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string path = Path.Combine(Cache, "wallhaven-" + it.Id + it.Ext); Bitmap v = null; string err = null;
                try
                {
                    Directory.CreateDirectory(Cache);
                    if (!File.Exists(path))
                    {
                        var rq = (HttpWebRequest)WebRequest.Create(it.Full); rq.UserAgent = "Moonlight/2 (desktop wallpaper finder)"; rq.Timeout = 30000;
                        using (var rs = rq.GetResponse())
                        using (var s = rs.GetResponseStream())
                        using (var fs = File.Create(path + ".part"))
                        {
                            long total = rs.ContentLength, done = 0; var buf = new byte[65536]; int n;
                            while ((n = s.Read(buf, 0, buf.Length)) > 0)
                            {
                                if (g != gen) break;
                                fs.Write(buf, 0, n); done += n;
                                if (total > 0) { int np = (int)(done * 100 / total); if (np != pct && (Environment.TickCount - lastTick > 120 || np == 100)) { pct = np; lastTick = Environment.TickCount; Program.UI(delegate { if (g == gen) Draw(); }); } }
                            }
                        }
                        if (g != gen) { try { File.Delete(path + ".part"); } catch { } return; }
                        if (File.Exists(path)) File.Delete(path); File.Move(path + ".part", path);
                    }
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var src = Image.FromStream(fs)) v = WallPanel.Cover(src, W_ - (int)(24 * S), H_ - (int)(70 * S));
                }
                catch (Exception e) { err = e.Message; }
                Program.UI(delegate
                {
                    if (g != gen) { if (v != null) v.Dispose(); return; }
                    if (err != null) { state = "error"; Draw(); return; }
                    DisposeView(); view = v; file = path; state = "ready"; Draw();
                });
            });
        }
        void Apply()
        {
            if (file == null || state != "ready") return;
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Wallpapers");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, Path.GetFileName(file));
                File.Copy(file, dst, true);
                Desktop.SetWallpaper(dst);
                state = "applied"; Draw();

            }
            catch (Exception e) { Log.Write("wallpaper apply: " + e.Message); state = "error"; Draw(); }
        }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            switch (k & Keys.KeyCode)
            {
                case Keys.Escape: case Keys.Back: Hide(); owner.Activate(); return true;
                case Keys.Enter: Apply(); return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            string id = ""; foreach (var h in hits) if (h.Item1.Contains(e.Location)) id = h.Item2;
            if (id != hover) { hover = id; Draw(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            foreach (var h in hits) if (h.Item1.Contains(e.Location) && h.Item3 != null) { h.Item3(); return; }
        }
        void Draw()
        {
            if (W_ <= 0) return; hits.Clear();
            using (var bmp = new Bitmap(W_, H_, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var card = new RectangleF(0.5f, 0.5f, W_ - 1, H_ - 1); float rad = 14 * S, pad = 12 * S;
                    Gfx.Fill(g, card, rad, Color.FromArgb(252, 10, 10, 10)); Gfx.Stroke(g, card, rad, Color.FromArgb(44, 44, 44));
                    // top row: back, resolution, Apply
                    var back = new RectangleF(pad, 12 * S, 34 * S, 34 * S);
                    if (hover == "back") Gfx.Fill(g, back, 17 * S, Color.FromArgb(34, 34, 34));
                    Gfx.Text(g, Theme.Glyph(0xF0141), Theme.Mono(18 * S), Theme.Fg, back);
                    hits.Add(Tuple.Create(back, "back", (Action)(() => { Hide(); owner.Activate(); })));
                    Gfx.Text(g, item == null ? "" : item.Res, Theme.Ui(12.5f * S), Theme.Dim, new RectangleF(back.Right + 8 * S, back.Y, 200 * S, back.Height), Gfx.Left);
                    string label = state == "applied" ? "Applied" : state == "ready" ? "Apply wallpaper" : state == "error" ? "Couldn't load" : "Loading " + pct + "%";
                    var lf = Theme.Ui(13 * S, FontStyle.Bold);
                    float bw = g.MeasureString(label, lf).Width + 34 * S;
                    var ap = new RectangleF((W_ - bw) / 2, 12 * S, bw, 34 * S);
                    bool on = state == "ready";
                    Gfx.Fill(g, ap, 17 * S, on ? (hover == "apply" ? Color.FromArgb(205, 205, 205) : Theme.Bright) : Color.FromArgb(30, 30, 30));
                    Gfx.Text(g, (state == "applied" ? Theme.Glyph(0xF012C) + "  " : "") + label, lf, on ? Color.FromArgb(10, 10, 10) : Theme.Fg, ap);
                    if (on) hits.Add(Tuple.Create(ap, "apply", (Action)Apply));
                    // the picture
                    var pic = new RectangleF(pad, 58 * S, W_ - 2 * pad, H_ - 58 * S - pad);
                    using (var p = Gfx.Round(pic, 10 * S))
                    {
                        if (view != null) { g.SetClip(p); g.DrawImageUnscaled(view, (int)pic.X, (int)pic.Y); g.ResetClip(); }
                        else
                        {
                            if (blur != null) { g.SetClip(p); g.DrawImageUnscaled(blur, (int)pic.X, (int)pic.Y); g.ResetClip(); }   // blurry thumb while the real one loads
                            else using (var b = new SolidBrush(Color.FromArgb(20, 20, 20))) g.FillPath(b, p);
                        }
                    }
                    if (state == "loading")
                    {
                        var bar = new RectangleF(pic.X + pic.Width * 0.3f, pic.Bottom - 22 * S, pic.Width * 0.4f, 4 * S);
                        Gfx.Fill(g, bar, 2 * S, Color.FromArgb(160, 30, 30, 30));
                        Gfx.Fill(g, new RectangleF(bar.X, bar.Y, Math.Max(4 * S, bar.Width * pct / 100f), bar.Height), 2 * S, Theme.Bright);
                    }
                }
                Present(bmp, X_, Y_);
            }
        }
    }
}
