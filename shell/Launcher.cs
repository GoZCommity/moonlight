// Moonlight shell: the launcher (Super+Space). Pre-built and hidden, so it appears the instant you press the keys.
// Apps (Start menu + Store), quick math, Moonlight/power commands, web search, and "> command" to run anything.
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public class Result
    {
        public string Title = "", Sub = "", Glyph = ""; public Bitmap Icon; public AppEntry App; public Action Go, Admin; public int Score;
        public string PinKey; public bool Fav; public int FavIndex = -1;
    }

    public class Launcher : LayerWindow
    {
        string query = ""; int sel = 0, scroll = 0; List<Result> results = new List<Result>();
        const int Rows = 8;
        float S = 1f; int W_ = 660, RowH = 48, HeadH = 64, FootH = 30;
        Rectangle area;
        static readonly string HistFile = Path.Combine(Paths.Root, "launcher-history.json");
        Dictionary<string, int> hist = new Dictionary<string, int>();
        DateTime shownAt;

        public Launcher()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = 14; Text = "Moonlight Launcher"; KeyPreview = true;
            CreateHandle();
            try { foreach (var kv in (Json.Parse(File.ReadAllText(HistFile)) as IDictionary<string, object>) ?? new Dictionary<string, object>()) hist[kv.Key] = Convert.ToInt32(kv.Value); } catch { }
        }

        public bool Open { get { return Visible; } }
        public void Toggle() { if (IsOpen && (DateTime.Now - shownAt).TotalMilliseconds > 120) Close_(); else if (!IsOpen) Show_(); }

        public void Show_(string initial = "")
        {
            POINT p; W.GetCursorPos(out p);
            var scr = Screen.FromPoint(new Point(p.X, p.Y));
            S = Program.ScaleFor(scr);
            area = scr.Bounds;
            query = initial; sel = 0; scroll = 0;
            Catalog.Refresh();
            Search(); Draw();
            shownAt = DateTime.Now; lastMouse = new Point(-2, -2);
            Show(); W.ShowWindow(Handle, 5);
            W.Activate(Handle);
            Activate(); Focus();
        }
        public void Close_() { Hide(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) lastMouse = new Point(-2, -2); }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && (DateTime.Now - shownAt).TotalMilliseconds > 150) Hide(); }

        // ------------------------------------------------------------ search
        static int Score(string name, string q)
        {
            if (q.Length == 0) return 1;
            int i = name.IndexOf(q, StringComparison.Ordinal);
            if (i == 0) return 1000 - name.Length;
            if (i > 0 && !char.IsLetterOrDigit(name[i - 1])) return 800 - name.Length;
            // initials: "vsc" -> Visual Studio Code
            var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
            string init = new string(words.Where(x => x.Length > 0).Select(x => x[0]).ToArray());
            if (init.StartsWith(q)) return 700 - name.Length;
            if (i > 0) return 500 - name.Length;
            // in-order letters
            int pos = 0, gaps = 0;
            foreach (char c in q) { int f = name.IndexOf(c, pos); if (f < 0) return 0; gaps += f - pos; pos = f + 1; }
            return Math.Max(1, 300 - gaps * 8 - name.Length);
        }

        static bool IsFav(Pin f, AppEntry a)
        {
            if (!string.IsNullOrEmpty(f.Target) && string.Equals(f.Target, a.Target, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(f.AppId) && string.Equals(f.AppId, a.AppId, StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrEmpty(f.ExePath) && string.Equals(f.ExePath, a.ExePath, StringComparison.OrdinalIgnoreCase);
        }
        static string KeyOf(AppEntry a) { return Apps.KeyFor(a.AppId, a.ExePath); }
        static bool OnLauncher(AppEntry a) { return Apps.LauncherPins.Has(KeyOf(a), a.ExePath, a.Target); }
        static void ToggleLauncherPin(AppEntry a)
        {
            if (OnLauncher(a)) Apps.LauncherPins.Remove(KeyOf(a), a.ExePath, a.Target);
            else Apps.LauncherPins.Add(KeyOf(a), a.Name, a.Target, "", a.ExePath, a.AppId);
        }
        static void ToggleBarPin(AppEntry a)
        {
            string key = KeyOf(a);
            if (Apps.IsPinned(key, a.ExePath)) Apps.Unpin(key, a.ExePath);
            else Apps.PinApp(key, a.Name, a.Target, "", a.ExePath, a.AppId);
        }
        /// <summary>Redo the list in place (after pinning), keeping the same app selected.</summary>
        void Requery(AppEntry keep)
        {
            Search();
            if (keep != null) { int i = results.FindIndex(r => r.App != null && r.App.Target == keep.Target); if (i >= 0) { sel = i; if (sel >= scroll + Rows) scroll = sel - Rows + 1; } }
            Draw();
        }

        void Search()
        {
            var o = new List<Result>(); string q = query.Trim(); string ql = q.ToLowerInvariant();
            if (q.StartsWith(">"))
            {
                string cmd = q.Substring(1).Trim();
                o.Add(new Result { Title = cmd.Length == 0 ? "Run a command" : cmd, Sub = "Run in terminal", Glyph = Theme.Glyph(0xF489),
                    Go = () => { if (cmd.Length > 0) Run.Shell("wt.exe", "cmd /k " + cmd); } });
                results = o; return;
            }
            // smart answers: math, units, bases, colors, web search shortcuts, emoji, clipboard history, windows, timers...
            bool only; var smart = Smart.For(q, out only);
            o.AddRange(smart);
            if (only) { results = o; sel = 0; scroll = 0; return; }
            // apps: everything installed, plus launcher pins that are not in the Start menu (a game .exe, a script)
            var favs = Apps.LauncherPins.Items;
            var pool = Catalog.All.ToList();
            foreach (var f in favs)
                if (!pool.Any(a => IsFav(f, a)))
                    pool.Add(new AppEntry { Name = f.Name, Lower = f.Name.ToLowerInvariant(), Target = string.IsNullOrEmpty(f.Target) ? f.ExePath : f.Target, ExePath = f.ExePath, AppId = f.AppId });
            foreach (var a in pool)
            {
                int sc = Score(a.Lower, ql);
                if (sc <= 0) continue;
                int h; if (hist.TryGetValue(a.Target, out h)) sc += Math.Min(400, h * 40);
                int fi = favs.FindIndex(f => IsFav(f, a));
                if (fi >= 0) sc += 300;
                var app = a;
                o.Add(new Result { Title = a.Name, Sub = fi >= 0 ? "Pinned app" : "Application", App = a, Score = sc, PinKey = a.Target, Fav = fi >= 0, FavIndex = fi,
                    Go = () => Launch(app, false), Admin = () => Launch(app, true) });
            }
            // commands
            foreach (var c in Commands())
            {
                int sc = q.Length == 0 ? 0 : Math.Max(Score(c.Title.ToLowerInvariant(), ql), Score(c.Sub.ToLowerInvariant(), ql) / 2);
                if (sc > 0) { c.Score = sc - 50; o.Add(c); }
            }
            o = o.OrderByDescending(r => r.Score).ThenBy(r => r.Title).ToList();
            if (q.Length == 0) o = o.Where(r => r.App != null)
                .OrderBy(r => r.Fav ? r.FavIndex : int.MaxValue)
                .ThenByDescending(r => { int h; return hist.TryGetValue(r.App.Target, out h) ? h : 0; }).ThenBy(r => r.Title).ToList();
            if (q.Length > 0)
            {
                if (q.Contains("://") || (q.Contains(".") && !q.Contains(" ") && q.Length > 4 && !char.IsDigit(q[0])))
                    o.Insert(0, new Result { Title = q, Sub = "Open website", Glyph = Theme.Glyph(0xF059F), Go = () => Run.Shell(q.Contains("://") ? q : "https://" + q, "") });
                else if (q.Length > 2 && q[1] == ':' && (Directory.Exists(q) || File.Exists(q)))
                    o.Insert(0, new Result { Title = q, Sub = "Open", Glyph = Theme.Glyph(0xF024B), Go = () => Run.Shell(q, "") });
                o.Add(new Result { Title = "Search the web for \"" + q + "\"", Sub = "DuckDuckGo", Glyph = Theme.Glyph(0xF0349),
                    Go = () => Run.Shell("https://duckduckgo.com/?q=" + Uri.EscapeDataString(q), "") });
            }
            results = o; sel = 0; scroll = 0;
        }

        List<Result> Commands()
        {
            return new List<Result>
            {
                Cmd("Moonlight Settings", "Settings, keybinds, look, apps", 0xF0493, () => Program.Internal("settings")),
                Cmd("Keybinds", "Moonlight cheat sheet", 0xF030C, () => Program.Internal("keys")),
                Cmd("Check for updates", "Moonlight update", 0xF06B0, () => Program.Internal("settings --page update")),
                Cmd("Revert to Windows", "Remove Moonlight, keep your files", 0xF0450, () => Program.Internal("settings --page revert")),
                Cmd("Lock", "Power  ·  Super+Alt+L", 0xF033E, () => LockScreen.Lock()),
                Cmd("Sleep", "Power", 0xF04B2, () => W.SetSuspendState(false, false, false)),
                Cmd("Restart", "Power", 0xF0709, () => Run.Hidden("shutdown.exe", "/r /t 0")),
                Cmd("Shut down", "Power", 0xF0425, () => Run.Hidden("shutdown.exe", "/s /t 0")),
                Cmd("Sign out", "Power", 0xF0343, () => W.ExitWindowsEx(0, 0)),
                Cmd("Windows Settings", "ms-settings", 0xF08BB, () => Run.Shell("ms-settings:", "")),
                Cmd("Task Manager", "System", 0xF0128, () => Run.Shell("taskmgr.exe", "")),
                Cmd("Terminal", "Super+Enter", 0xF018D, () => Run.Shell("wt.exe", "")),
                Cmd("Files", "Arke  ·  Super+E (File Explorer: Super+Alt+E)", 0xF024B, () => Program.Internal("files")),
                Cmd("Tiling on / off", "Super+M", 0xF0BEA, () => Program.Internal("tiling toggle")),
                Cmd("Notifications", "Super+A", 0xF009A, () => Program.Internal("notifications")),
                Cmd("Clear notifications", "Notifications", 0xF045A, () => Notifications.ClearAll()),
                Cmd("Wallpapers", "Find a new wallpaper: anime, cars, night, anything  (Super+Shift+W)", 0xF02E9, () => Program.Internal("wallpapers")),
                Cmd(Flags.Dnd ? "Silent mode off" : "Silent mode on", "Do not disturb: hold notification pop-ups", 0xF009B, () => Program.Internal("dnd")),
                Cmd(Features.Caffeine ? "Caffeine off" : "Caffeine on", "Keep the PC and screen awake  ·  Super+Ctrl+C", 0xF0176, () => Program.Internal("caffeine")),
                Cmd(Features.NightOn ? "Night Shift off" : "Night Shift on", "Warmer screen colors  ·  Super+Shift+N", 0xF0594, () => Program.Internal("nightshift")),
                Cmd("Color picker", "Copy the color under the mouse  ·  Super+Shift+C", 0xF0266, () => Jobs.Post(delegate { System.Threading.Thread.Sleep(350); Features.PickColor(); })),
                Cmd("Next wallpaper", "A random one from Pictures\\Wallpapers  ·  Super+Ctrl+W", 0xF02E9, () => Program.Internal("next-wallpaper")),
                Cmd("Clipboard history", "What you copied lately  ·  Super+V  ·  type clip", 0xF014C, () => Program.Internal("ask clip ")),
                Cmd("Scratchpad", "Show or hide it  ·  Super+`", 0xF0614, () => Komorebi.Command("scratchpad toggle")),
                Cmd("Show desktop", "Tuck this workspace away and back  ·  Super+Ctrl+D", 0xF01C4, () => Komorebi.Command("show-desktop")),
                Cmd("Idle screen", "Show the Moonlight clock screen now", 0xF0594, () => Program.Internal("idle-preview")),
                Cmd("Timers", "Running timers  ·  type: timer 10m tea", 0xF13AB, () => Program.Internal("ask timers")),
                Cmd("Notes", "Quick notes  ·  type: note buy milk", 0xF09ED, () => Program.Internal("ask notes")),
                Cmd("Control Center", "Toggles, volume, brightness, media, power  ·  Super+Shift+A", 0xF0594, () => Program.Internal("control")),
                Cmd("Roblox", "Your pinned games, continue playing, search  ·  Super+B", 0xF0B39, () => Program.Internal("roblox")),
                Cmd("Sync across my PCs", "Keep your pins & settings on your other computers (encrypted)", 0xF06A9, () => Program.Internal("vault-sync")),
                Cmd("Export my data", "Save a password-locked copy of your Moonlight data", 0xF0DAD, () => Program.Internal("vault-export")),
                Cmd("Import my data", "Restore from a Moonlight vault file", 0xF0DAE, () => Program.Internal("vault-import")),
                Cmd("Workspace overview", "All workspaces at a glance  ·  Super+Tab", 0xF0BEA, () => Program.Internal("overview")),
                Cmd("Clipboard", "Everything you copied  ·  Super+V", 0xF014C, () => Program.Internal("clipboard")),
            };
        }
        static Result Cmd(string t, string s, int g, Action a) { return new Result { Title = t, Sub = s, Glyph = Theme.Glyph(g), Go = a }; }

        void Launch(AppEntry a, bool admin)
        {
            int h; hist.TryGetValue(a.Target, out h); hist[a.Target] = h + 1;
            try { File.WriteAllText(HistFile, Json.Write(hist.ToDictionary(k => k.Key, k => (object)k.Value))); } catch { }
            if (admin)
            {
                Jobs.Post(delegate
                {
                    try
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo(string.IsNullOrEmpty(a.ExePath) ? a.Target : a.ExePath) { UseShellExecute = true, Verb = "runas" };
                        System.Diagnostics.Process.Start(psi);
                    }
                    catch { }
                });
            }
            else Run.Shell(a.Target, "");
        }

        // ------------------------------------------------------------ keys
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys key = k & Keys.KeyCode; bool ctrl = (k & Keys.Control) != 0, shift = (k & Keys.Shift) != 0;
            switch (key)
            {
                case Keys.Escape: if (query.Length > 0 && false) { } Hide(); return true;
                case Keys.Down: MoveSel(1); return true;
                case Keys.Up: MoveSel(-1); return true;
                case Keys.Tab: MoveSel(shift ? -1 : 1); return true;
                case Keys.PageDown: MoveSel(Rows); return true;
                case Keys.PageUp: MoveSel(-Rows); return true;
                case Keys.Enter: Exec(sel, shift); return true;
                case Keys.Back:
                    if (query.Length > 0)
                    {
                        if (ctrl) { string t = query.TrimEnd(); int i = t.LastIndexOf(' '); query = i < 0 ? "" : t.Substring(0, i + 1); }
                        else query = query.Substring(0, query.Length - 1);
                        Search(); Draw();
                    }
                    return true;
            }
            if (ctrl && key == Keys.V) { try { string t = Clipboard.GetText(); if (!string.IsNullOrEmpty(t)) { query += t.Replace("\r", "").Replace("\n", " "); Search(); Draw(); } } catch { } return true; }
            if (ctrl && key == Keys.A) { query = ""; Search(); Draw(); return true; }
            if (ctrl && key == Keys.P) { PinSel(false); return true; }
            if (ctrl && key == Keys.L) { PinSel(true); return true; }
            if (ctrl && (key == Keys.J || key == Keys.N)) { MoveSel(1); return true; }
            if (ctrl && (key == Keys.K)) { MoveSel(-1); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (e.KeyChar >= ' ' && e.KeyChar != 127) { query += e.KeyChar; Search(); Draw(); e.Handled = true; }
        }
        void MoveSel(int d)
        {
            if (results.Count == 0) return;
            sel = Math.Max(0, Math.Min(results.Count - 1, sel + d));
            if (sel < scroll) scroll = sel; if (sel >= scroll + Rows) scroll = sel - Rows + 1;
            Draw();
        }
        void Exec(int i, bool admin)
        {
            if (i < 0 || i >= results.Count) return;
            var r = results[i]; Hide();
            try { if (admin && r.Admin != null) r.Admin(); else if (r.Go != null) r.Go(); } catch (Exception e) { Log.Write("launcher: " + e.Message); }
        }
        void PinSel(bool launcher)
        {
            if (sel < 0 || sel >= results.Count || results[sel].App == null) return;
            var a = results[sel].App;
            if (launcher) ToggleLauncherPin(a); else ToggleBarPin(a);
            Requery(a);
        }

        // ------------------------------------------------------------ mouse
        int RowAt(Point p)
        {
            int top = (int)((HeadH + 6) * S);
            if (p.Y < top) return -1;
            int i = (p.Y - top) / (int)(RowH * S) + scroll;
            return i < results.Count && i - scroll < Rows ? i : -1;
        }
        Point lastMouse = new Point(-1, -1);
        protected override void OnMouseMove(MouseEventArgs e)
        {
            // only a real mouse movement picks a row (not the launcher appearing under a resting cursor)
            var p = Cursor.Position; if (p == lastMouse) return; bool first = lastMouse.X == -2; lastMouse = p; if (first) return;
            int i = RowAt(e.Location); if (i >= 0 && i != sel) { sel = i; Draw(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int i = RowAt(e.Location); if (i < 0) return;
            if (e.Button == MouseButtons.Left) Exec(i, false);
            else if (e.Button == MouseButtons.Right && results[i].App != null)
            {
                sel = i; Draw(); var a = results[i].App; string key = Apps.KeyFor(a.AppId, a.ExePath);
                var m = Menus.Create(); Menus.Header(m, a.Name);
                Menus.Item(m, "Open", () => Exec(i, false));
                Menus.Item(m, "Run as administrator", () => { Hide(); Launch(a, true); });
                Menus.Sep(m);
                Menus.Item(m, Apps.IsPinned(key, a.ExePath) ? "Unpin from bar" : "Pin to bar", () => { ToggleBarPin(a); Requery(a); });
                bool fav = OnLauncher(a);
                Menus.Item(m, fav ? "Unpin from launcher" : "Pin to launcher", () => { ToggleLauncherPin(a); Requery(a); });
                if (fav && query.Trim().Length == 0)
                {
                    string fk = (Apps.LauncherPins.Items.FirstOrDefault(f => IsFav(f, a)) ?? new Pin()).Key;
                    Menus.Item(m, "Move up", () => { Apps.LauncherPins.Move(fk, -1); Requery(a); });
                    Menus.Item(m, "Move down", () => { Apps.LauncherPins.Move(fk, 1); Requery(a); });
                }
                if (!string.IsNullOrEmpty(a.ExePath)) Menus.Sep(m);
                if (!string.IsNullOrEmpty(a.ExePath)) Menus.Item(m, "Open file location", () => { Hide(); Run.Shell("explorer.exe", "/select,\"" + a.ExePath + "\""); });
                Menus.Show(m, Cursor.Position);
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e) { MoveSel(e.Delta > 0 ? -1 : 1); }

        // ------------------------------------------------------------ drawing
        void Draw()
        {
            int w = (int)(W_ * S), rowh = (int)(RowH * S), head = (int)(HeadH * S), foot = (int)(FootH * S);
            int shown = Math.Min(Rows, Math.Max(1, results.Count));
            int h = head + 6 + shown * rowh + foot + (int)(10 * S);
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 16 * S, Color.FromArgb(255, 11, 11, 11));
                    Gfx.Stroke(g, panel, 16 * S, Color.FromArgb(40, 40, 40));
                    // search field
                    var field = new RectangleF(12 * S, 12 * S, w - 24 * S, head - 18 * S);
                    Gfx.Fill(g, field, 12 * S, Color.FromArgb(22, 22, 22));
                    Gfx.Text(g, Theme.Glyph(0xF0349), Theme.Mono(18 * S), Theme.Dim, new RectangleF(field.X + 6 * S, field.Y, 34 * S, field.Height));
                    var tf = Theme.Ui(17 * S);
                    var tr = new RectangleF(field.X + 44 * S, field.Y, field.Width - 60 * S, field.Height);
                    if (query.Length == 0) Gfx.Text(g, "Search apps, run > commands, do math…", tf, Color.FromArgb(95, 95, 95), tr, Gfx.Left);
                    else
                    {
                        Gfx.Text(g, query, tf, Theme.Bright, tr, Gfx.Left);
                        float qw = Math.Min(tr.Width, Gfx.Measure(g, query, tf));
                        using (var b = new SolidBrush(Theme.Bright)) g.FillRectangle(b, tr.X + qw + 2 * S, tr.Y + tr.Height / 2 - 10 * S, 1.6f * S, 20 * S);
                    }
                    if (query.Length == 0) using (var b = new SolidBrush(Theme.Bright)) g.FillRectangle(b, tr.X, tr.Y + tr.Height / 2 - 10 * S, 1.6f * S, 20 * S);
                    // rows
                    int y = head + 6;
                    if (results.Count == 0) Gfx.Text(g, "Nothing found", Theme.Ui(14 * S), Theme.Dim, new RectangleF(0, y, w, rowh));
                    for (int i = scroll; i < results.Count && i < scroll + Rows; i++)
                    {
                        var r = results[i]; bool s = i == sel;
                        var row = new RectangleF(8 * S, y, w - 16 * S, rowh - 2 * S);
                        if (s) Gfx.Fill(g, row, 10 * S, Color.FromArgb(236, 236, 236));
                        var ir = new RectangleF(row.X + 12 * S, y + (rowh - 30 * S) / 2, 30 * S, 30 * S);
                        Bitmap icon = r.Icon;
                        if (icon == null && r.App != null) icon = r.Icon = Icons.Shell(r.App.Target, Catalog.IconSize);
                        if (icon != null) g.DrawImage(icon, ir);
                        else Gfx.Text(g, string.IsNullOrEmpty(r.Glyph) ? Theme.Glyph(0xF0B39) : r.Glyph, Theme.Mono(20 * S), s ? Color.FromArgb(15, 15, 15) : Theme.Fg, ir);
                        float tx = ir.Right + 14 * S;
                        Gfx.Text(g, r.Title, Theme.Ui(14.5f * S, s ? FontStyle.Bold : FontStyle.Regular), s ? Color.FromArgb(10, 10, 10) : Theme.Fg, new RectangleF(tx, y + 4 * S, w - tx - 150 * S, rowh / 2f), Gfx.Left);
                        Gfx.Text(g, r.Sub, Theme.Ui(11.5f * S), s ? Color.FromArgb(80, 80, 80) : Color.FromArgb(110, 110, 110), new RectangleF(tx, y + rowh / 2f - 2 * S, w - tx - 150 * S, rowh / 2f - 4 * S), Gfx.Left);
                        if (r.App != null)
                        {
                            // badges, right-aligned: pin = on the bar, star = pinned in the launcher
                            var bc = s ? Color.FromArgb(70, 70, 70) : Color.FromArgb(120, 120, 120);
                            float bx = w - 30 * S;
                            if (r.Fav) { Gfx.Text(g, Theme.Glyph(0xF04CE), Theme.Mono(14 * S), bc, new RectangleF(bx, y, 20 * S, rowh), Gfx.Center); bx -= 24 * S; }
                            if (Apps.IsPinned(KeyOf(r.App), r.App.ExePath)) Gfx.Text(g, Theme.Glyph(0xF0403), Theme.Mono(14 * S), bc, new RectangleF(bx, y, 20 * S, rowh), Gfx.Center);
                        }
                        y += rowh;
                    }
                    // footer
                    string hint = "enter open    shift+enter admin    ctrl+P pin to bar    ctrl+L pin here    > run";
                    Gfx.Text(g, hint, Theme.Ui(11 * S), Color.FromArgb(95, 95, 95), new RectangleF(0, h - foot - 6 * S, w, foot));
                    if (results.Count > Rows) Gfx.Text(g, (sel + 1) + "/" + results.Count, Theme.Mono(10.5f * S), Theme.Faint, new RectangleF(w - 80 * S, h - foot - 6 * S, 64 * S, foot), Gfx.Center);
                }
                int x = area.Left + (area.Width - w) / 2, top = area.Top + (int)(area.Height * 0.2);
                Present(bmp, x, top);
            }
        }
    }
}
