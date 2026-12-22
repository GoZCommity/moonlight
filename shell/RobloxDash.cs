// Moonlight shell: the Roblox dashboard (Super+B). Pinned games, "continue playing" (read from Roblox's own log files
// on disk: the places you joined), and search (Roblox's public search). Click a game to launch it through Roblox's
// official roblox:// link. No sign-in, nothing touches the Roblox client while it runs (anticheat-safe): it only reads
// logs and public web pages. Cache: %LOCALAPPDATA%\Moonlight\roblox (names, icons, pins).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Moonlight
{
    public class RbxGame { public long Universe, Place; public string Name = "", Creator = ""; public int Players; public DateTime Played; public Bitmap Icon; public bool IconAsked; }

    public class RobloxDash : LayerWindow
    {
        static string Dir { get { return Paths.Flag("roblox"); } }
        static readonly Dictionary<long, RbxGame> games = new Dictionary<long, RbxGame>();     // by universe
        static readonly Dictionary<long, long> placeToUni = new Dictionary<long, long>();
        static List<long> pins = new List<long>();
        static bool loaded;
        /// <summary>Another PC synced new data in: drop what we have and re-read the vault.</summary>
        public static void Reload() { lock (games) games.Clear(); lock (placeToUni) placeToUni.Clear(); pins = new List<long>(); loaded = false; Load(); loaded = true; }
        public static string AccountName = "", AccountId = "";

        static readonly string[] Tabs = { "Pinned", "Continue", "Search" };
        int tab = 0, sel = 0, scroll = 0; string query = ""; List<RbxGame> shown = new List<RbxGame>(), results = new List<RbxGame>();
        float S = 1f; Rectangle area; DateTime shownAt; string status = ""; bool menuOpen; int searchGen;
        const int Cols = 4, RowsVis = 2;
        int Wd { get { return (int)(840 * S); } } int Head { get { return (int)(104 * S); } } int CardW { get { return (int)(196 * S); } } int CardH { get { return (int)(236 * S); } }

        public RobloxDash()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = 14; Text = "Moonlight Roblox"; KeyPreview = true; CreateHandle();
        }
        public void Toggle() { if (IsOpen && (DateTime.Now - shownAt).TotalMilliseconds > 120) Hide(); else if (!IsOpen) Open(); }
        void Open()
        {
            POINT p; W.GetCursorPos(out p); var scr = Screen.FromPoint(new Point(p.X, p.Y));
            S = Program.ScaleFor(scr); area = scr.Bounds; query = ""; sel = 0; scroll = 0;
            if (!loaded) { loaded = true; Load(); }
            tab = pins.Count > 0 ? 0 : 1;
            Jobs.Post(ReadLogs); Jobs.Post(ReadAccount);
            Fill(); Draw();
            shownAt = DateTime.Now; Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate(); Focus();
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && !menuOpen && (DateTime.Now - shownAt).TotalMilliseconds > 150) Hide(); }

        // ------------------------------------------------------------ data
        static void Load()
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(Dir, "icons"));
                string acc = Vault.ReadText("roblox-account");
                if (acc != null) { var ao = Json.Parse(acc); AccountName = Json.Str(ao, "name"); AccountId = Json.Str(ao, "id"); }
                string gtext = Vault.ReadText("roblox-games");
                string gf = Path.Combine(Dir, "games.json");
                if (gtext == null && File.Exists(gf)) gtext = File.ReadAllText(gf);
                if (gtext != null)
                    foreach (var o in Json.List(Json.Parse(gtext)))
                    {
                        var g = new RbxGame { Universe = Json.Long(o, "u"), Place = Json.Long(o, "p"), Name = Json.Str(o, "n"), Creator = Json.Str(o, "c"), Players = Json.Int(o, "pl") };
                        try { g.Played = new DateTime(Json.Long(o, "t")); } catch { }
                        if (g.Universe > 0) games[g.Universe] = g;
                    }
                string ptext = Vault.ReadText("roblox-places"); if (ptext == null && File.Exists(Path.Combine(Dir, "places.json"))) ptext = File.ReadAllText(Path.Combine(Dir, "places.json"));
                if (ptext != null) { var d = Json.Parse(ptext) as IDictionary<string, object>; if (d != null) foreach (var kv in d) placeToUni[long.Parse(kv.Key)] = Convert.ToInt64(kv.Value); }
                string pintext = Vault.ReadText("roblox-pins"); if (pintext == null && File.Exists(Path.Combine(Dir, "pins.json"))) pintext = File.ReadAllText(Path.Combine(Dir, "pins.json"));
                if (pintext != null) pins = Json.List(Json.Parse(pintext)).Cast<object>().Select(x => Convert.ToInt64(x)).ToList();
                foreach (var old in new[] { "games.json", "places.json", "pins.json" }) try { if (File.Exists(Path.Combine(Dir, old))) File.Delete(Path.Combine(Dir, old)); } catch { }
            }
            catch (Exception e) { Log.Write("roblox load: " + e.Message); }
        }
        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<RbxGame> l; lock (games) l = games.Values.ToList();
                Vault.WriteText("roblox-games", Json.Write(l.Select(g => (object)new Dictionary<string, object> { { "u", g.Universe }, { "p", g.Place }, { "n", g.Name }, { "c", g.Creator }, { "pl", g.Players }, { "t", g.Played.Ticks } }).ToList()));
                string places; lock (placeToUni) places = Json.Write(placeToUni.ToDictionary(k => k.Key.ToString(), k => (object)k.Value));
                Vault.WriteText("roblox-places", places);
                Vault.WriteText("roblox-pins", Json.Write(pins.Cast<object>().ToList()));
                if (AccountId.Length > 0) Vault.WriteText("roblox-account", Json.Write(new Dictionary<string, object> { { "name", AccountName }, { "id", AccountId } }));
            }
            catch (Exception e) { Log.Write("roblox save: " + e.Message); }
        }
        static string Get(string url)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var c = new WebClient()) { c.Encoding = Encoding.UTF8; c.Headers["User-Agent"] = "Moonlight"; return c.DownloadString(url); }
        }
        /// <summary>Jobs thread: the places you joined, newest first, from Roblox's log files (just files on disk).</summary>
        void ReadLogs()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\logs");
                if (!Directory.Exists(dir)) return;
                var seen = new Dictionary<long, DateTime>();
                foreach (var f in new DirectoryInfo(dir).GetFiles("*Player*.log").OrderByDescending(x => x.LastWriteTime).Take(60))
                {
                    string txt; try { using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs)) txt = r.ReadToEnd(); } catch { continue; }
                    foreach (Match m in Regex.Matches(txt, @"Joining game '[^']*' place (\d+)"))
                    { long pl = long.Parse(m.Groups[1].Value); if (!seen.ContainsKey(pl)) seen[pl] = f.LastWriteTime; }
                }
                foreach (var kv in seen)
                {
                    long uni; bool known; lock (placeToUni) known = placeToUni.TryGetValue(kv.Key, out uni);
                    if (!known) { try { uni = Json.Long(Json.Parse(Get("https://apis.roblox.com/universes/v1/places/" + kv.Key + "/universe")), "universeId"); lock (placeToUni) placeToUni[kv.Key] = uni; } catch { continue; } }
                    if (uni <= 0) continue;
                    RbxGame g; lock (games) { if (!games.TryGetValue(uni, out g)) { g = new RbxGame { Universe = uni, Place = kv.Key }; games[uni] = g; } }
                    if (kv.Value > g.Played) g.Played = kv.Value;
                }
                Details(games.Values.Where(g => g.Name.Length == 0 || g.Played > DateTime.MinValue).Select(g => g.Universe).ToList());
                Save();
                Program.UI(delegate { if (Visible) { Fill(); Draw(); } });
            }
            catch (Exception e) { Log.Write("roblox logs: " + e.Message); }
        }
        /// <summary>Names, root places and player counts (public games API), 50 at a time.</summary>
        void ReadAccount()
        {
            try
            {
                var d = Json.Parse(Get("https://users.roblox.com/v1/users/authenticated"));
                long uid = Json.Long(d, "id"); if (uid <= 0) return;
                string name = Json.Str(d, "name");
                if (uid.ToString() != AccountId || name != AccountName) { AccountId = uid.ToString(); AccountName = name; Jobs.Post(Save); Program.UI(delegate { if (Visible) Draw(); }); }
            }
            catch (Exception e) { Log.Write("roblox account: " + e.Message); }
        }
        static void Details(List<long> unis)
        {
            for (int i = 0; i < unis.Count; i += 50)
            {
                try
                {
                    var d = Json.Parse(Get("https://games.roblox.com/v1/games?universeIds=" + string.Join(",", unis.Skip(i).Take(50))));
                    foreach (var o in Json.List(d, "data"))
                    {
                        RbxGame g; lock (games) if (!games.TryGetValue(Json.Long(o, "id"), out g)) continue;
                        g.Name = Json.Str(o, "name"); g.Place = Json.Long(o, "rootPlaceId"); g.Players = Json.Int(o, "playing"); g.Creator = Json.Str(o, "creator", "name");
                    }
                }
                catch (Exception e) { Log.Write("roblox details: " + e.Message); }
            }
        }
        void AskIcon(RbxGame g)
        {
            if (g.IconAsked) return; g.IconAsked = true;
            Jobs.Post(delegate
            {
                try
                {
                    string f = Path.Combine(Dir, "icons", g.Universe + ".png");
                    if (!File.Exists(f))
                    {
                        string url = Json.Str(Json.List(Json.Parse(Get("https://thumbnails.roblox.com/v1/games/icons?universeIds=" + g.Universe + "&size=256x256&format=Png")), "data")[0], "imageUrl");
                        if (url.Length == 0) return;
                        Directory.CreateDirectory(Path.GetDirectoryName(f));
                        using (var c = new WebClient()) c.DownloadFile(url, f);
                    }
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read)) g.Icon = new Bitmap(Image.FromStream(fs));
                    Program.UI(delegate { if (Visible) Draw(); });
                }
                catch { }
            });
        }
        void Search(string q)
        {
            int gen = ++searchGen; status = "Searching…"; Draw();
            Jobs.Post(delegate
            {
                var l = new List<RbxGame>(); string err = "";
                try
                {
                    var d = Json.Parse(Get("https://apis.roblox.com/search-api/omni-search?searchQuery=" + Uri.EscapeDataString(q) + "&sessionId=" + Guid.NewGuid() + "&pageType=all"));
                    foreach (var grp in Json.List(d, "searchResults"))
                        foreach (var o in Json.List(grp, "contents"))
                        {
                            if (Json.Str(o, "contentType") != "Game") continue;
                            long u = Json.Long(o, "universeId"); if (u <= 0) continue;
                            RbxGame g; lock (games) { if (!games.TryGetValue(u, out g)) { g = new RbxGame { Universe = u }; games[u] = g; } }
                            g.Name = Json.Str(o, "name"); g.Place = Json.Long(o, "rootPlaceId"); g.Players = Json.Int(o, "playerCount"); g.Creator = Json.Str(o, "creatorName");
                            if (!l.Contains(g)) l.Add(g);
                        }
                }
                catch (Exception e) { err = "Search failed (offline?)"; Log.Write("roblox search: " + e.Message); }
                Program.UI(delegate { if (gen != searchGen) return; results = l; status = err.Length > 0 ? err : l.Count == 0 ? "Nothing found" : ""; if (tab == 2) { sel = 0; scroll = 0; Fill(); } Draw(); });
            });
        }

        void Fill()
        {
            List<RbxGame> all; lock (games) all = games.Values.ToList();
            if (tab == 0) shown = pins.Select(p => all.FirstOrDefault(g => g.Universe == p)).Where(g => g != null).ToList();
            else if (tab == 1) shown = all.Where(g => g.Played > DateTime.MinValue).OrderByDescending(g => g.Played).Take(40).ToList();
            else shown = results.ToList();
            if (tab != 2 && query.Length > 0) shown = shown.Where(g => g.Name.ToLowerInvariant().Contains(query.ToLowerInvariant())).ToList();
            if (sel >= shown.Count) sel = Math.Max(0, shown.Count - 1);
        }
        static bool Pinned(RbxGame g) { return pins.Contains(g.Universe); }
        void TogglePin(RbxGame g) { if (Pinned(g)) pins.Remove(g.Universe); else pins.Add(g.Universe); Jobs.Post(Save); Fill(); Draw(); }
        void Launch(RbxGame g)
        {
            if (g == null || g.Place <= 0) return;
            Hide(); g.Played = DateTime.Now; Jobs.Post(Save);
            Run.Shell("roblox://experiences/start?placeId=" + g.Place, "");   // Roblox's own deep link: the official client starts
        }

        // ------------------------------------------------------------ input
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys key = k & Keys.KeyCode; bool ctrl = (k & Keys.Control) != 0, shift = (k & Keys.Shift) != 0;
            switch (key)
            {
                case Keys.Escape: if (query.Length > 0) { query = ""; Fill(); Draw(); } else Hide(); return true;
                case Keys.Tab: tab = (tab + (shift ? 2 : 1)) % 3; sel = 0; scroll = 0; Fill(); Draw(); return true;
                case Keys.Left: MoveSel(-1); return true;
                case Keys.Right: MoveSel(1); return true;
                case Keys.Up: MoveSel(-Cols); return true;
                case Keys.Down: MoveSel(Cols); return true;
                case Keys.Enter:
                    if (tab == 2 && query.Trim().Length > 0 && (results.Count == 0 || shift)) { Search(query.Trim()); return true; }
                    if (sel < shown.Count) Launch(shown[sel]); return true;
                case Keys.Back: if (query.Length > 0) { query = ctrl ? "" : query.Substring(0, query.Length - 1); Fill(); Draw(); } return true;
            }
            if (ctrl && key == Keys.P) { if (sel < shown.Count) TogglePin(shown[sel]); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (e.KeyChar < ' ' || e.KeyChar == 127) return;
            query += e.KeyChar; e.Handled = true;
            if (tab == 2) { int g = ++searchGen; string q = query; Later.Run(450, delegate { Program.UI(delegate { if (g == searchGen && q == query && q.Trim().Length > 1) Search(q.Trim()); }); }); }
            else Fill();
            Draw();
        }
        void MoveSel(int d) { if (shown.Count == 0) return; sel = Math.Max(0, Math.Min(shown.Count - 1, sel + d)); int row = sel / Cols; if (row < scroll) scroll = row; if (row >= scroll + RowsVis) scroll = row - RowsVis + 1; Draw(); }
        protected override void OnMouseWheel(MouseEventArgs e) { int rows = (shown.Count + Cols - 1) / Cols; scroll = Math.Max(0, Math.Min(Math.Max(0, rows - RowsVis), scroll + (e.Delta > 0 ? -1 : 1))); Draw(); }
        int TabAt(Point p) { if (p.Y < 62 * S || p.Y > 92 * S) return -1; for (int i = 0; i < 3; i++) { float x = 14 * S + i * 112 * S; if (p.X >= x && p.X < x + 104 * S) return i; } return -1; }
        int CardAt(Point p)
        {
            if (p.Y < Head) return -1;
            float gx = (Wd - (Cols * CardW + (Cols - 1) * 12 * S)) / 2f;
            int c = (int)((p.X - gx) / (CardW + 12 * S)), r = (int)((p.Y - Head) / (CardH + 12 * S));
            if (c < 0 || c >= Cols || r >= RowsVis) return -1;
            int i = (r + scroll) * Cols + c; return i < shown.Count ? i : -1;
        }
        protected override void OnMouseMove(MouseEventArgs e) { int i = CardAt(e.Location); if (i >= 0 && i != sel) { sel = i; Draw(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int t = TabAt(e.Location); if (t >= 0) { tab = t; sel = 0; scroll = 0; Fill(); Draw(); return; }
            int i = CardAt(e.Location); if (i < 0) return; var g = shown[i];
            if (e.Button == MouseButtons.Left) { Launch(g); return; }
            if (e.Button != MouseButtons.Right) return;
            var m = Menus.Create(); Menus.Header(m, g.Name.Length > 40 ? g.Name.Substring(0, 40) + "…" : g.Name);
            Menus.Item(m, "Play", () => Launch(g));
            Menus.Item(m, Pinned(g) ? "Unpin" : "Pin", () => TogglePin(g));
            if (Pinned(g)) { Menus.Item(m, "Move left", () => { int k = pins.IndexOf(g.Universe); if (k > 0) { pins.RemoveAt(k); pins.Insert(k - 1, g.Universe); Jobs.Post(Save); Fill(); Draw(); } }); Menus.Item(m, "Move right", () => { int k = pins.IndexOf(g.Universe); if (k >= 0 && k < pins.Count - 1) { pins.RemoveAt(k); pins.Insert(k + 1, g.Universe); Jobs.Post(Save); Fill(); Draw(); } }); }
            Menus.Item(m, "Open game page", () => { Hide(); Run.Shell("https://www.roblox.com/games/" + g.Place, ""); });
            Menus.Item(m, "Copy link", () => { try { Clipboard.SetText("https://www.roblox.com/games/" + g.Place); } catch { } });
            menuOpen = true; m.Closed += delegate { menuOpen = false; Program.UI(delegate { if (Visible) { W.Activate(Handle); Activate(); } }); };
            Menus.Show(m, Cursor.Position);
        }

        // ------------------------------------------------------------ drawing
        void Draw()
        {
            int w = Wd, head = Head, cw = CardW, ch = CardH; float gap = 12 * S;
            int h = (int)(head + RowsVis * (ch + gap) + 34 * S);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 16 * S, Color.FromArgb(255, 11, 11, 11)); Gfx.Stroke(g, panel, 16 * S, Color.FromArgb(40, 40, 40));
                    var field = new RectangleF(12 * S, 12 * S, w - 24 * S, 42 * S);
                    Gfx.Fill(g, field, 12 * S, Color.FromArgb(22, 22, 22));
                    Gfx.Text(g, Theme.Glyph(0xF0349), Theme.Mono(17 * S), Theme.Dim, new RectangleF(field.X + 6 * S, field.Y, 34 * S, field.Height));
                    string ph = tab == 2 ? "Search Roblox games…" : "Filter, or Tab to Search";
                    Gfx.Text(g, query.Length == 0 ? ph : query, Theme.Ui(16 * S), query.Length == 0 ? Color.FromArgb(95, 95, 95) : Theme.Bright, new RectangleF(field.X + 44 * S, field.Y, field.Width - 220 * S, field.Height), Gfx.Left);
                    Gfx.Text(g, status.Length > 0 && tab == 2 ? status : AccountName.Length > 0 ? "signed in: " + AccountName : "Roblox", Theme.Ui(11.5f * S), Theme.Dim, new RectangleF(field.Right - 210 * S, field.Y, 200 * S, field.Height), Gfx.Right);
                    for (int i = 0; i < 3; i++)
                    {
                        var chip = new RectangleF(14 * S + i * 112 * S, 64 * S, 104 * S, 26 * S);
                        if (i == tab) Gfx.Fill(g, chip, 13 * S, Color.FromArgb(236, 236, 236)); else Gfx.Stroke(g, chip, 13 * S, Color.FromArgb(50, 50, 50));
                        string lab = Tabs[i] + (i == 0 && pins.Count > 0 ? "  " + pins.Count : "");
                        Gfx.Text(g, lab, Theme.Ui(12 * S), i == tab ? Color.FromArgb(12, 12, 12) : Theme.Fg, chip);
                    }
                    float gx = (w - (Cols * cw + (Cols - 1) * gap)) / 2f;
                    if (shown.Count == 0)
                    {
                        string empty = tab == 0 ? "No pinned games yet. Right-click a game > Pin" : tab == 1 ? "Play something and it shows up here" : (status.Length > 0 ? status : "Type a game name");
                        Gfx.Text(g, empty, Theme.Ui(14 * S), Theme.Dim, new RectangleF(0, head, w, ch));
                    }
                    for (int i = scroll * Cols; i < shown.Count && i < (scroll + RowsVis) * Cols; i++)
                    {
                        var gm = shown[i]; int c = i % Cols, r = i / Cols - scroll; bool s = i == sel;
                        var card = new RectangleF(gx + c * (cw + gap), head + r * (ch + gap), cw, ch);
                        Gfx.Fill(g, card, 14 * S, s ? Color.FromArgb(236, 236, 236) : Color.FromArgb(20, 20, 20));
                        var ir = new RectangleF(card.X + 10 * S, card.Y + 10 * S, cw - 20 * S, cw - 20 * S);
                        if (gm.Icon != null) { using (var path = Gfx.Round(ir, 10 * S)) { g.SetClip(path); g.DrawImage(gm.Icon, ir); g.ResetClip(); } }
                        else { Gfx.Fill(g, ir, 10 * S, Color.FromArgb(34, 34, 34)); AskIcon(gm); }
                        var tc = s ? Color.FromArgb(10, 10, 10) : Theme.Fg;
                        string nm = gm.Name.Length == 0 ? "Place " + gm.Place : gm.Name;
                        Gfx.Text(g, nm, Theme.Ui(13 * S, FontStyle.Bold), tc, new RectangleF(card.X + 10 * S, ir.Bottom + 4 * S, cw - 20 * S, 22 * S), Gfx.Left);
                        string sub = (gm.Players > 0 ? gm.Players.ToString("N0") + " playing" : gm.Creator) + (tab == 1 && gm.Played > DateTime.MinValue ? "  ·  " + Ago(gm.Played) : "");
                        Gfx.Text(g, sub, Theme.Ui(11 * S), s ? Color.FromArgb(80, 80, 80) : Color.FromArgb(120, 120, 120), new RectangleF(card.X + 10 * S, ir.Bottom + 24 * S, cw - 20 * S, 18 * S), Gfx.Left);
                        if (Pinned(gm)) Gfx.Text(g, Theme.Glyph(0xF0403), Theme.Mono(14 * S), Color.White, new RectangleF(ir.Right - 26 * S, ir.Y + 4 * S, 22 * S, 22 * S));
                    }
                    Gfx.Text(g, "click or enter: play   ·   ctrl+P / right-click: pin   ·   tab: pinned / continue / search", Theme.Ui(11 * S), Color.FromArgb(95, 95, 95), new RectangleF(0, h - 30 * S, w, 24 * S));
                }
                int x = area.Left + (area.Width - w) / 2, top = area.Top + (int)(area.Height * 0.14);
                Present(bmp, x, top);
            }
        }
        static string Ago(DateTime t) { var d = DateTime.Now - t; return d.TotalHours < 1 ? (int)Math.Max(1, d.TotalMinutes) + "m ago" : d.TotalHours < 24 ? (int)d.TotalHours + "h ago" : (int)d.TotalDays + "d ago"; }
    }
}
