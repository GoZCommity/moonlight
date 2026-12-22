// Moonlight shell: the clipboard (Super+V). History of text, links, colors, images and files, saved encrypted for
// this Windows account only (DPAPI) so it survives restarts; password managers' copies are never kept.
// Panel: type to search, Tab = filter, Enter = paste, Shift+Enter = paste as plain text, Ctrl+Enter = copy only,
// Ctrl+P = pin, Del = remove, Ctrl+1..9 = paste that row, right-click = more (transforms, open, clear, pause).
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Moonlight
{
    public class ClipItem
    {
        public long Id; public string Kind = "text", Text = "", Html, App = "", Hash = ""; public string[] Files;
        public int ImgW, ImgH; public DateTime Time = DateTime.Now; public bool Pinned; public Bitmap Thumb; public bool ThumbAsked;
        public string Preview(int n)
        {
            string s = Kind == "image" ? "Image " + ImgW + " × " + ImgH : Kind == "files" ? (Files.Length == 1 ? Path.GetFileName(Files[0]) : Files.Length + " files") : Text;
            s = s.Replace("\r", "").Replace('\n', ' ').Replace('\t', ' ').Trim();
            return s.Length > n ? s.Substring(0, n - 1) + "…" : s;
        }
    }

    public static class ClipStore
    {
        public static readonly List<ClipItem> Items = new List<ClipItem>();
        public static bool Paused;
        static uint ownSeq; static long nextId = 1;
        static string Dir { get { return Paths.Flag("clipboard"); } }
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint RegisterClipboardFormat(string f);
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint f);
        static readonly uint fmtExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), fmtNoHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        public static bool OwnChange { get { return GetClipboardSequenceNumber() == ownSeq; } }

        // ---- DPAPI (only this Windows account can read the saved history)
        [StructLayout(LayoutKind.Sequential)] struct BLOB { public int cb; public IntPtr pb; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string d, IntPtr e, IntPtr r, IntPtr p, int f, ref BLOB o);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref BLOB i, IntPtr d, IntPtr e, IntPtr r, IntPtr p, int f, ref BLOB o);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static byte[] Dp(byte[] data, bool protect)
        {
            var i = new BLOB { cb = data.Length, pb = Marshal.AllocHGlobal(Math.Max(1, data.Length)) }; var o = new BLOB();
            try
            {
                Marshal.Copy(data, 0, i.pb, data.Length);
                bool ok = protect ? CryptProtectData(ref i, "Moonlight clipboard", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref o) : CryptUnprotectData(ref i, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref o);
                if (!ok) return null;
                var r = new byte[o.cb]; Marshal.Copy(o.pb, r, 0, o.cb); return r;
            }
            finally { Marshal.FreeHGlobal(i.pb); if (o.pb != IntPtr.Zero) LocalFree(o.pb); }
        }
        static bool SaveAll { get { return !File.Exists(Paths.Flag("clip-no-save")); } }

        public static void Load()
        {
            try
            {
                string f = Path.Combine(Dir, "history.dat"); if (!File.Exists(f)) return;
                var raw = Dp(File.ReadAllBytes(f), false); if (raw == null) return;
                var list = Json.Parse(Encoding.UTF8.GetString(raw)) as System.Collections.IList; if (list == null) return;
                lock (Items)
                {
                    foreach (var o in list)
                    {
                        var it = new ClipItem { Id = Json.Long(o, "id"), Kind = Json.Str(o, "k"), Text = Json.Str(o, "t"), App = Json.Str(o, "a"), Hash = Json.Str(o, "h"),
                            ImgW = Json.Int(o, "w"), ImgH = Json.Int(o, "hh"), Pinned = Json.Get(o, "p") is bool && (bool)Json.Get(o, "p") };
                        string html = Json.Str(o, "html"); if (html.Length > 0) it.Html = html;
                        try { it.Time = new DateTime(Json.Long(o, "time")); } catch { }
                        if (it.Kind == "files") it.Files = it.Text.Split('\n');
                        if (it.Kind == "image" && !File.Exists(ImgFile(it))) continue;
                        Items.Add(it); nextId = Math.Max(nextId, it.Id + 1);
                    }
                }
                Log.Write("clipboard: " + Items.Count + " items loaded");
            }
            catch (Exception e) { Log.Write("clipboard load: " + e.Message); }
        }
        static int saveQueued;
        public static void SaveSoon()
        {
            if (System.Threading.Interlocked.Exchange(ref saveQueued, 1) == 1) return;
            Later.Run(1500, delegate { Jobs.Post(delegate { saveQueued = 0; Save(); }); });
        }
        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<ClipItem> l; lock (Items) l = Items.Where(x => SaveAll || x.Pinned).ToList();
                var arr = l.Select(it => (object)new Dictionary<string, object> { { "id", it.Id }, { "k", it.Kind }, { "t", it.Text }, { "a", it.App }, { "h", it.Hash }, { "w", it.ImgW }, { "hh", it.ImgH },
                    { "p", it.Pinned }, { "time", it.Time.Ticks }, { "html", it.Html ?? "" } }).ToList();
                var enc = Dp(Encoding.UTF8.GetBytes(Json.Write(arr)), true); if (enc == null) return;
                string f = Path.Combine(Dir, "history.dat"), tmp = f + ".tmp";
                File.WriteAllBytes(tmp, enc); if (File.Exists(f)) File.Delete(f); File.Move(tmp, f);
                // pictures no longer in the history go
                var keep = new HashSet<string>(l.Where(x => x.Kind == "image").Select(x => Path.GetFileName(ImgFile(x))), StringComparer.OrdinalIgnoreCase);
                lock (Items) foreach (var x in Items.Where(x => x.Kind == "image")) keep.Add(Path.GetFileName(ImgFile(x)));
                string idir = Path.Combine(Dir, "img");
                if (Directory.Exists(idir)) foreach (var p in Directory.GetFiles(idir)) if (!keep.Contains(Path.GetFileName(p))) try { File.Delete(p); } catch { }
            }
            catch (Exception e) { Log.Write("clipboard save: " + e.Message); }
        }
        static string ImgFile(ClipItem it) { return Path.Combine(Dir, "img", it.Id + ".bin"); }
        public static Bitmap LoadImage(ClipItem it)
        {
            try { var raw = Dp(File.ReadAllBytes(ImgFile(it)), false); if (raw == null) return null; using (var ms = new MemoryStream(raw)) return new Bitmap(Image.FromStream(ms)); }
            catch { return null; }
        }
        static Bitmap MakeThumb(Image src, int max)
        {
            double k = Math.Min(1.0, Math.Min(max / (double)src.Width, max / (double)src.Height));
            var b = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)));
            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(src, 0, 0, b.Width, b.Height); }
            return b;
        }
        public static void AskThumb(ClipItem it, Action ready)
        {
            if (it.ThumbAsked || it.Kind != "image") return; it.ThumbAsked = true;
            Jobs.Post(delegate { using (var b = LoadImage(it)) if (b != null) { it.Thumb = MakeThumb(b, 260); Program.UI(ready); } });
        }

        /// <summary>UI thread, a moment after the clipboard changed.</summary>
        public static void Capture()
        {
            try
            {
                if (Paused || File.Exists(Paths.Flag("no-clip-history")) || OwnChange) return;
                if (IsClipboardFormatAvailable(fmtExclude)) return;
                if (IsClipboardFormatAvailable(fmtNoHistory)) { var d0 = Clipboard.GetData("CanIncludeInClipboardHistory") as MemoryStream; if (d0 != null && d0.Length >= 4 && d0.ToArray()[0] == 0) return; }
                IntPtr o = GetClipboardOwner(); string app = o == IntPtr.Zero ? "" : W.Exe(o).Replace(".exe", "");
                var d = Clipboard.GetDataObject(); if (d == null) return;
                ClipItem it = null;
                if (d.GetDataPresent(DataFormats.FileDrop))
                {
                    var f = d.GetData(DataFormats.FileDrop) as string[]; if (f == null || f.Length == 0) return;
                    it = new ClipItem { Kind = "files", Files = f, Text = string.Join("\n", f) };
                }
                else if (d.GetDataPresent("PNG") || Clipboard.ContainsImage())
                {
                    Image img = null;
                    try { var ms = d.GetData("PNG") as MemoryStream; if (ms != null) img = Image.FromStream(ms); } catch { }
                    if (img == null) img = Clipboard.GetImage();
                    if (img == null || (long)img.Width * img.Height > 40000000L) return;
                    var bmp = new Bitmap(img); img.Dispose();
                    string hash;
                    using (var t = MakeThumb(bmp, 16)) { var sb = new StringBuilder(bmp.Width + "x" + bmp.Height); for (int y = 0; y < t.Height; y++) for (int x = 0; x < t.Width; x++) sb.Append(t.GetPixel(x, y).ToArgb().ToString("x")); hash = sb.ToString().GetHashCode().ToString("x"); }
                    var dup = Find(x => x.Kind == "image" && x.Hash == hash); if (dup != null) { bmp.Dispose(); Top(dup); return; }
                    it = new ClipItem { Kind = "image", ImgW = bmp.Width, ImgH = bmp.Height, Hash = hash, App = app, Thumb = MakeThumb(bmp, 260), ThumbAsked = true };
                    lock (Items) it.Id = nextId++;
                    var keepIt = it;
                    Jobs.Post(delegate
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.Combine(Dir, "img"));
                            using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); var enc = Dp(ms.ToArray(), true); if (enc != null) File.WriteAllBytes(ImgFile(keepIt), enc); }
                        }
                        catch (Exception e) { Log.Write("clipboard image: " + e.Message); }
                        finally { bmp.Dispose(); }
                        SaveSoon();
                    });
                    Add(it); return;
                }
                else if (d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Text))
                {
                    string s = Clipboard.GetText(); if (string.IsNullOrWhiteSpace(s) || s.Length > 1000000) return;
                    it = new ClipItem { Text = s, Kind = Kind(s) };
                    try { var h = d.GetData(DataFormats.Html) as string; if (h != null && h.Length < 2000000) it.Html = h; } catch { }
                }
                if (it == null) return;
                it.App = app;
                var same = Find(x => x.Kind == it.Kind && x.Text == it.Text);
                if (same != null) { if (it.Html != null) same.Html = it.Html; Top(same); return; }
                lock (Items) it.Id = nextId++;
                Add(it);
            }
            catch (Exception e) { Log.Write("clipboard: " + e.Message); }
        }
        static string Kind(string s)
        {
            string t = s.Trim();
            if (!t.Contains(" ") && !t.Contains("\n") && (t.StartsWith("http://") || t.StartsWith("https://") || t.StartsWith("www."))) return "link";
            if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^(#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})|rgba?\(\s*\d+\s*,\s*\d+\s*,\s*\d+.*\))$")) return "color";
            return "text";
        }
        static ClipItem Find(Func<ClipItem, bool> f) { lock (Items) return Items.FirstOrDefault(f); }
        static void Add(ClipItem it)
        {
            lock (Items)
            {
                Items.Insert(0, it);
                // limits: 300 items, 40 pictures (pinned ones always stay)
                var unp = Items.Where(x => !x.Pinned).ToList();
                foreach (var x in unp.Where(x => x.Kind == "image").Skip(40).Concat(unp.Skip(300)).Distinct().ToList()) Items.Remove(x);
            }
            SaveSoon(); Changed();
        }
        static void Top(ClipItem it) { lock (Items) { Items.Remove(it); Items.Insert(0, it); } it.Time = DateTime.Now; SaveSoon(); Changed(); }
        public static event Action OnChange;
        static void Changed() { var c = OnChange; if (c != null) c(); }
        public static void Remove(ClipItem it) { lock (Items) Items.Remove(it); SaveSoon(); Changed(); }
        public static void Pin(ClipItem it) { it.Pinned = !it.Pinned; SaveSoon(); Changed(); }
        public static void Clear() { lock (Items) Items.RemoveAll(x => !x.Pinned); SaveSoon(); Changed(); }
        public static List<string> Texts(int n) { lock (Items) return Items.Where(x => x.Kind != "image" && x.Kind != "files").Select(x => x.Text).Take(n).ToList(); }

        /// <summary>UI thread: put an item back on the clipboard (rich text, picture, files, or plain text).</summary>
        public static bool Put(ClipItem it, bool plain)
        {
            try
            {
                var d = new DataObject();
                if (it.Kind == "image")
                {
                    var b = LoadImage(it); if (b == null) return false;
                    d.SetImage(b); var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); d.SetData("PNG", false, ms);
                }
                else if (it.Kind == "files" && !plain) { var sc = new StringCollection(); sc.AddRange(it.Files); d.SetFileDropList(sc); d.SetText(it.Text); }
                else { d.SetText(it.Text, TextDataFormat.UnicodeText); if (!plain && it.Html != null) d.SetData(DataFormats.Html, it.Html); }
                Clipboard.SetDataObject(d, true, 6, 60);
                ownSeq = GetClipboardSequenceNumber();
                Top(it); return true;
            }
            catch (Exception e) { Log.Write("clipboard put: " + e.Message); return false; }
        }
        /// <summary>Puts it on the clipboard and pastes it into `target` with Ctrl+V. Never into a game (it's only copied).</summary>
        public static void Paste(ClipItem it, bool plain, IntPtr target)
        {
            if (!Put(it, plain)) return;
            Later.Run(30, delegate
            {
                if (target != IntPtr.Zero && W.IsWindow(target) && !Program.IsGame(target)) W.Activate(target);
                Later.Run(110, delegate
                {
                    IntPtr fg = W.GetForegroundWindow();
                    if (fg == IntPtr.Zero || Program.IsGame(fg) || W.PidOf(fg) == Program.Pid || W.ClassOf(fg) == "Progman" || W.ClassOf(fg) == "WorkerW")
                    { Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "Copied", Body = "Press Ctrl+V to paste it." }); }); return; }
                    var a = new List<INPUT>();
                    foreach (int vk in new[] { 0x10, 0x12, 0x5B, 0x5C }) if (W.KeyDown(vk)) a.Add(Key((ushort)vk, true));   // let go of Shift / Alt / Super first
                    a.Add(Key(0x11, false)); a.Add(Key(0x56, false)); a.Add(Key(0x56, true)); a.Add(Key(0x11, true));
                    W.SendInput((uint)a.Count, a.ToArray(), Marshal.SizeOf(typeof(INPUT)));
                });
            });
        }
        static INPUT Key(ushort vk, bool up) { var i = new INPUT(); i.type = 1; i.ki.wVk = vk; i.ki.dwFlags = up ? 2u : 0u; if (vk == 0x5B || vk == 0x5C) i.ki.dwFlags |= 1; return i; }

        // ---- transforms (right-click > Transform): the result is copied and lands on top of the history
        public static readonly string[] Transforms = { "UPPERCASE", "lowercase", "Title Case", "Trim spaces", "Join lines", "Sort lines", "Remove duplicate lines", "Pretty JSON", "URL encode", "URL decode", "Base64 encode", "Base64 decode" };
        public static string Transform(string name, string s)
        {
            switch (name)
            {
                case "UPPERCASE": return s.ToUpperInvariant();
                case "lowercase": return s.ToLowerInvariant();
                case "Title Case": return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());
                case "Trim spaces": return string.Join("\n", s.Replace("\r", "").Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l.Trim(), @"\s+", " "))).Trim();
                case "Join lines": return System.Text.RegularExpressions.Regex.Replace(s.Replace("\r", ""), @"\s*\n\s*", " ").Trim();
                case "Sort lines": return string.Join("\n", s.Replace("\r", "").Split('\n').OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase));
                case "Remove duplicate lines": return string.Join("\n", s.Replace("\r", "").Split('\n').Distinct());
                case "Pretty JSON": return Pretty(Json.Write(Json.Parse(s)));
                case "URL encode": return Uri.EscapeDataString(s);
                case "URL decode": return Uri.UnescapeDataString(s.Replace("+", " "));
                case "Base64 encode": return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
                case "Base64 decode": return Encoding.UTF8.GetString(Convert.FromBase64String(s.Trim()));
            }
            return s;
        }
        static string Pretty(string j)
        {
            var sb = new StringBuilder(); int ind = 0; bool q = false;
            for (int i = 0; i < j.Length; i++)
            {
                char c = j[i];
                if (c == '"' && (i == 0 || j[i - 1] != '\\')) q = !q;
                if (q) { sb.Append(c); continue; }
                if (c == '{' || c == '[') { sb.Append(c).Append('\n').Append(new string(' ', ++ind * 2)); }
                else if (c == '}' || c == ']') { sb.Append('\n').Append(new string(' ', --ind * 2)).Append(c); }
                else if (c == ',') { sb.Append(c).Append('\n').Append(new string(' ', ind * 2)); }
                else if (c == ':') sb.Append(": ");
                else sb.Append(c);
            }
            return sb.ToString();
        }
        public static void CopyText(string s)
        {
            try { Clipboard.SetText(s); } catch { }   // the listener picks it up as a new item
        }
    }

    public class ClipPanel : LayerWindow
    {
        string query = ""; int sel, scroll, filter; List<ClipItem> shown = new List<ClipItem>();
        static readonly string[] Filters = { "All", "Text", "Images", "Links", "Files", "Pinned" };
        const int Rows = 8; float S = 1f; Rectangle area; IntPtr before; DateTime shownAt;
        int Wd { get { return (int)(780 * S); } } int ListW { get { return (int)(440 * S); } } int RowH { get { return (int)(54 * S); } } int Head { get { return (int)(98 * S); } } int Foot { get { return (int)(32 * S); } }

        public ClipPanel()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = 14; Text = "Moonlight Clipboard"; KeyPreview = true; CreateHandle();
            ClipStore.OnChange += delegate { Program.UI(delegate { if (Visible) { Filter(); Draw(); } }); };
        }
        public void Toggle() { if (IsOpen && (DateTime.Now - shownAt).TotalMilliseconds > 120) Hide(); else if (!IsOpen) Open(); }
        void Open()
        {
            before = W.GetForegroundWindow();
            POINT p; W.GetCursorPos(out p); var scr = Screen.FromPoint(new Point(p.X, p.Y));
            S = Program.ScaleFor(scr); area = scr.Bounds;
            query = ""; sel = 0; scroll = 0; filter = 0; Filter(); Draw();
            shownAt = DateTime.Now; Show(); W.ShowWindow(Handle, 5); W.Activate(Handle); Activate(); Focus();
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && (DateTime.Now - shownAt).TotalMilliseconds > 150 && !menuOpen) Hide(); }
        bool menuOpen;

        void Filter()
        {
            List<ClipItem> l; lock (ClipStore.Items) l = ClipStore.Items.ToList();
            string f = Filters[filter];
            if (f == "Text") l = l.Where(x => x.Kind == "text" || x.Kind == "color").ToList();
            else if (f == "Images") l = l.Where(x => x.Kind == "image").ToList();
            else if (f == "Links") l = l.Where(x => x.Kind == "link").ToList();
            else if (f == "Files") l = l.Where(x => x.Kind == "files").ToList();
            else if (f == "Pinned") l = l.Where(x => x.Pinned).ToList();
            var words = query.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0) l = l.Where(x => { string hay = (x.Text + " " + x.App + " " + x.Kind).ToLowerInvariant(); return words.All(w => hay.Contains(w)); }).ToList();
            shown = l.OrderBy(x => x.Pinned && query.Length == 0 && filter == 0 ? 0 : 1).ToList();
            if (sel >= shown.Count) sel = Math.Max(0, shown.Count - 1);
            if (sel < scroll) scroll = sel; if (sel >= scroll + Rows) scroll = sel - Rows + 1;
        }
        ClipItem Cur { get { return sel >= 0 && sel < shown.Count ? shown[sel] : null; } }
        void Go(ClipItem it, bool plain, bool copyOnly)
        {
            if (it == null) return; Hide();
            if (copyOnly) ClipStore.Put(it, plain); else ClipStore.Paste(it, plain, before);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys key = k & Keys.KeyCode; bool ctrl = (k & Keys.Control) != 0, shift = (k & Keys.Shift) != 0;
            if (ctrl && key >= Keys.D1 && key <= Keys.D9) { int i = scroll + (key - Keys.D1); if (i < shown.Count) Go(shown[i], shift, false); return true; }
            switch (key)
            {
                case Keys.Escape: if (query.Length > 0) { query = ""; Filter(); Draw(); } else Hide(); return true;
                case Keys.Down: Move(1); return true;
                case Keys.Up: Move(-1); return true;
                case Keys.PageDown: Move(Rows); return true;
                case Keys.PageUp: Move(-Rows); return true;
                case Keys.Tab: filter = (filter + (shift ? Filters.Length - 1 : 1)) % Filters.Length; sel = 0; scroll = 0; Filter(); Draw(); return true;
                case Keys.Enter: Go(Cur, shift, ctrl); return true;
                case Keys.Delete: if (Cur != null) { ClipStore.Remove(Cur); } return true;
                case Keys.Back: if (query.Length > 0) { query = ctrl ? "" : query.Substring(0, query.Length - 1); sel = 0; scroll = 0; Filter(); Draw(); } return true;
            }
            if (ctrl && key == Keys.P) { if (Cur != null) ClipStore.Pin(Cur); return true; }
            if (ctrl && key == Keys.O) { Open_(Cur); return true; }
            if (ctrl && (key == Keys.J || key == Keys.N)) { Move(1); return true; }
            if (ctrl && key == Keys.K) { Move(-1); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (e.KeyChar >= ' ' && e.KeyChar != 127) { query += e.KeyChar; sel = 0; scroll = 0; Filter(); Draw(); e.Handled = true; }
        }
        void Move(int d) { if (shown.Count == 0) return; sel = Math.Max(0, Math.Min(shown.Count - 1, sel + d)); if (sel < scroll) scroll = sel; if (sel >= scroll + Rows) scroll = sel - Rows + 1; Draw(); }
        void Open_(ClipItem it)
        {
            if (it == null) return;
            if (it.Kind == "link") { Hide(); Run.Shell(it.Text.Trim().StartsWith("www.") ? "https://" + it.Text.Trim() : it.Text.Trim(), ""); }
            else if (it.Kind == "files") { Hide(); Run.Shell("explorer.exe", "/select,\"" + it.Files[0] + "\""); }
            else if (it.Kind == "image") { Hide(); Jobs.Post(delegate { using (var b = ClipStore.LoadImage(it)) if (b != null) { string f = Path.Combine(Path.GetTempPath(), "moonlight-clip-" + it.Id + ".png"); b.Save(f, ImageFormat.Png); Run.Shell(f, ""); } }); }
        }

        int RowAt(Point p) { if (p.X > ListW || p.Y < Head) return -1; int i = (p.Y - Head) / RowH + scroll; return i < shown.Count && i - scroll < Rows ? i : -1; }
        int ChipAt(Point p)
        {
            float x = 14 * S; if (p.Y < 62 * S || p.Y > 92 * S) return -1;
            using (var b = new Bitmap(1, 1)) using (var g = Graphics.FromImage(b))
                for (int i = 0; i < Filters.Length; i++) { float w = Gfx.Measure(g, Filters[i], Theme.Ui(12 * S)) + 22 * S; if (p.X >= x && p.X < x + w) return i; x += w + 6 * S; }
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e) { int i = RowAt(e.Location); if (i >= 0 && i != sel) { sel = i; Draw(); } }
        protected override void OnMouseWheel(MouseEventArgs e) { Move(e.Delta > 0 ? -1 : 1); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int c = ChipAt(e.Location); if (c >= 0 && e.Button == MouseButtons.Left) { filter = c; sel = 0; scroll = 0; Filter(); Draw(); return; }
            int i = RowAt(e.Location); if (i < 0) return;
            var it = shown[i];
            if (e.Button == MouseButtons.Left) { Go(it, false, false); return; }
            if (e.Button != MouseButtons.Right) return;
            sel = i; Draw();
            var m = Menus.Create(); Menus.Header(m, it.Preview(40));
            Menus.Item(m, "Paste", () => Go(it, false, false));
            if (it.Kind != "image") Menus.Item(m, "Paste as plain text", () => Go(it, true, false));
            Menus.Item(m, "Copy (don't paste)", () => Go(it, false, true));
            Menus.Item(m, it.Pinned ? "Unpin" : "Pin", () => ClipStore.Pin(it));
            if (it.Kind == "link") Menus.Item(m, "Open link", () => Open_(it));
            if (it.Kind == "files") Menus.Item(m, "Show in folder", () => Open_(it));
            if (it.Kind == "image") Menus.Item(m, "Open picture", () => Open_(it));
            if (it.Kind == "text" || it.Kind == "link" || it.Kind == "color")
            {
                var sub = Menus.Sub(m, "Transform");
                foreach (var t in ClipStore.Transforms)
                {
                    string tn = t;
                    Menus.Item(sub, tn, () => { try { ClipStore.CopyText(ClipStore.Transform(tn, it.Text)); sel = 0; scroll = 0; } catch { Toasts.Show(new Note { App = "Moonlight", Title = "Can't do that", Body = tn + " doesn't fit this text." }); } });
                }
            }
            Menus.Sep(m);
            Menus.Item(m, "Delete", () => ClipStore.Remove(it));
            Menus.Item(m, "Clear history (keeps pinned)", () => ClipStore.Clear());
            Menus.Item(m, ClipStore.Paused ? "Resume history" : "Pause history", () => { ClipStore.Paused = !ClipStore.Paused; Draw(); });
            menuOpen = true; m.Closed += delegate { menuOpen = false; Program.UI(delegate { if (Visible) { W.Activate(Handle); Activate(); } }); };
            Menus.Show(m, Cursor.Position);
        }

        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalSeconds < 60 ? "now" : d.TotalMinutes < 60 ? (int)d.TotalMinutes + "m ago" : d.TotalHours < 24 ? (int)d.TotalHours + "h ago" : (int)d.TotalDays + "d ago";
        }
        static Color ParseColor(string s)
        {
            try
            {
                s = s.Trim();
                if (s.StartsWith("#")) { string h = s.Substring(1); if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2]; int v = Convert.ToInt32(h.Substring(0, 6), 16); return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255); }
                var n = System.Text.RegularExpressions.Regex.Matches(s, @"\d+"); return Color.FromArgb(255, int.Parse(n[0].Value), int.Parse(n[1].Value), int.Parse(n[2].Value));
            }
            catch { return Color.Gray; }
        }
        void Draw()
        {
            int w = Wd, rowh = RowH, head = Head, foot = Foot, lw = ListW;
            int h = head + Rows * rowh + foot + (int)(12 * S);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    var panel = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, panel, 16 * S, Color.FromArgb(255, 11, 11, 11)); Gfx.Stroke(g, panel, 16 * S, Color.FromArgb(40, 40, 40));
                    // search
                    var field = new RectangleF(12 * S, 12 * S, w - 24 * S, 42 * S);
                    Gfx.Fill(g, field, 12 * S, Color.FromArgb(22, 22, 22));
                    Gfx.Text(g, Theme.Glyph(0xF014C), Theme.Mono(17 * S), Theme.Dim, new RectangleF(field.X + 6 * S, field.Y, 34 * S, field.Height));
                    var tr = new RectangleF(field.X + 44 * S, field.Y, field.Width - 200 * S, field.Height);
                    Gfx.Text(g, query.Length == 0 ? "Search your clipboard…" : query, Theme.Ui(16 * S), query.Length == 0 ? Color.FromArgb(95, 95, 95) : Theme.Bright, tr, Gfx.Left);
                    float qw = query.Length == 0 ? 0 : Math.Min(tr.Width, Gfx.Measure(g, query, Theme.Ui(16 * S)) + 2 * S);
                    using (var b = new SolidBrush(Theme.Bright)) g.FillRectangle(b, tr.X + qw, tr.Y + tr.Height / 2 - 9 * S, 1.6f * S, 18 * S);
                    int count; lock (ClipStore.Items) count = ClipStore.Items.Count;
                    Gfx.Text(g, ClipStore.Paused ? "paused" : count + " items", Theme.Ui(11.5f * S), ClipStore.Paused ? Color.FromArgb(238, 92, 92) : Theme.Dim, new RectangleF(field.Right - 150 * S, field.Y, 140 * S, field.Height), Gfx.Right);
                    // filter chips
                    float cx = 14 * S;
                    for (int i = 0; i < Filters.Length; i++)
                    {
                        float cw = Gfx.Measure(g, Filters[i], Theme.Ui(12 * S)) + 22 * S; var chip = new RectangleF(cx, 64 * S, cw, 26 * S);
                        if (i == filter) Gfx.Fill(g, chip, 13 * S, Color.FromArgb(236, 236, 236)); else Gfx.Stroke(g, chip, 13 * S, Color.FromArgb(50, 50, 50));
                        Gfx.Text(g, Filters[i], Theme.Ui(12 * S), i == filter ? Color.FromArgb(12, 12, 12) : Theme.Fg, chip);
                        cx += cw + 6 * S;
                    }
                    // rows
                    int y = head;
                    if (shown.Count == 0) Gfx.Text(g, count == 0 ? "Copy something and it shows up here" : "Nothing matches", Theme.Ui(14 * S), Theme.Dim, new RectangleF(0, y, lw, rowh * 2));
                    for (int i = scroll; i < shown.Count && i < scroll + Rows; i++)
                    {
                        var it = shown[i]; bool s = i == sel;
                        var row = new RectangleF(8 * S, y, lw - 12 * S, rowh - 3 * S);
                        if (s) Gfx.Fill(g, row, 10 * S, Color.FromArgb(236, 236, 236));
                        var ir = new RectangleF(row.X + 10 * S, y + (rowh - 34 * S) / 2, 34 * S, 34 * S);
                        if (it.Kind == "image") { if (it.Thumb != null) g.DrawImage(it.Thumb, ir); else ClipStore.AskThumb(it, Draw); }
                        else if (it.Kind == "color") Gfx.Fill(g, ir, 8 * S, ParseColor(it.Text));
                        else Gfx.Text(g, Theme.Glyph(it.Kind == "link" ? 0xF0337 : it.Kind == "files" ? 0xF0214 : 0xF0219), Theme.Mono(18 * S), s ? Color.FromArgb(15, 15, 15) : Theme.Fg, ir);
                        float tx = ir.Right + 12 * S;
                        Gfx.Text(g, it.Preview(60), Theme.Ui(13.5f * S, s ? FontStyle.Bold : FontStyle.Regular), s ? Color.FromArgb(10, 10, 10) : Theme.Fg, new RectangleF(tx, y + 5 * S, row.Right - tx - 34 * S, rowh / 2f), Gfx.Left);
                        string sub = (it.App.Length > 0 ? it.App + "  ·  " : "") + Ago(it.Time) + (it.Kind == "text" ? "  ·  " + it.Text.Length + " chars" : "");
                        Gfx.Text(g, sub, Theme.Ui(11 * S), s ? Color.FromArgb(80, 80, 80) : Color.FromArgb(110, 110, 110), new RectangleF(tx, y + rowh / 2f - 2 * S, row.Right - tx - 34 * S, rowh / 2f - 4 * S), Gfx.Left);
                        var bc = s ? Color.FromArgb(70, 70, 70) : Color.FromArgb(120, 120, 120);
                        if (it.Pinned) Gfx.Text(g, Theme.Glyph(0xF0403), Theme.Mono(13 * S), bc, new RectangleF(row.Right - 28 * S, y, 20 * S, rowh / 2f + 4 * S));
                        if (i - scroll < 9) Gfx.Text(g, "^" + (i - scroll + 1), Theme.Mono(10 * S), bc, new RectangleF(row.Right - 30 * S, y + rowh / 2f, 26 * S, rowh / 2f - 4 * S));
                        y += rowh;
                    }
                    // preview
                    var pv = new RectangleF(lw + 4 * S, head, w - lw - 16 * S, Rows * rowh - 4 * S);
                    Gfx.Fill(g, pv, 12 * S, Color.FromArgb(17, 17, 17));
                    var c = Cur;
                    if (c != null)
                    {
                        var inner = RectangleF.Inflate(pv, -14 * S, -14 * S);
                        if (c.Kind == "image")
                        {
                            if (c.Thumb != null)
                            {
                                double k = Math.Min(inner.Width / c.Thumb.Width, (inner.Height - 30 * S) / c.Thumb.Height); k = Math.Min(k, 2.5);
                                float iw = (float)(c.Thumb.Width * k), ih = (float)(c.Thumb.Height * k);
                                g.DrawImage(c.Thumb, inner.X + (inner.Width - iw) / 2, inner.Y + (inner.Height - 30 * S - ih) / 2, iw, ih);
                            }
                            Gfx.Text(g, c.ImgW + " × " + c.ImgH, Theme.Ui(12 * S), Theme.Dim, new RectangleF(inner.X, inner.Bottom - 24 * S, inner.Width, 24 * S));
                        }
                        else if (c.Kind == "color")
                        {
                            var sw = new RectangleF(inner.X, inner.Y, inner.Width, inner.Height * 0.6f); var col = ParseColor(c.Text);
                            Gfx.Fill(g, sw, 12 * S, col);
                            Gfx.Text(g, c.Text.Trim() + "\nrgb(" + col.R + ", " + col.G + ", " + col.B + ")", Theme.Mono(14 * S), Theme.Fg, new RectangleF(inner.X, sw.Bottom + 10 * S, inner.Width, 60 * S));
                        }
                        else
                        {
                            string body = c.Kind == "files" ? string.Join("\n", c.Files.Take(14).Select(f => Path.GetFileName(f) + "   " + Path.GetDirectoryName(f))) : c.Text;
                            if (body.Length > 3000) body = body.Substring(0, 3000) + "…";
                            bool code = c.Text.Contains("{") || c.Text.Contains(";") || c.Text.Contains("\n    ");
                            Gfx.Text(g, body.Replace("\t", "    "), code ? Theme.Mono(11.5f * S) : Theme.Ui(13 * S), Theme.Fg, new RectangleF(inner.X, inner.Y, inner.Width, inner.Height - 26 * S), new StringFormat { Trimming = StringTrimming.EllipsisCharacter });
                            int lines = c.Text.Split('\n').Length, words = c.Text.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
                            string st = c.Kind == "files" ? c.Files.Length + (c.Files.Length == 1 ? " file" : " files") : c.Text.Length + " chars  ·  " + words + " words  ·  " + lines + " lines";
                            Gfx.Text(g, st, Theme.Ui(11 * S), Theme.Dim, new RectangleF(inner.X, inner.Bottom - 22 * S, inner.Width, 22 * S), Gfx.Left);
                        }
                    }
                    Gfx.Text(g, "enter paste   shift+enter plain   ctrl+enter copy   ctrl+P pin   del remove   tab filter   right-click more", Theme.Ui(11 * S), Color.FromArgb(95, 95, 95), new RectangleF(0, h - foot - 6 * S, w, foot));
                }
                int x = area.Left + (area.Width - w) / 2, top = area.Top + (int)(area.Height * 0.16);
                Present(bmp, x, top);
            }
        }
    }
}
