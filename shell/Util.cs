// Moonlight shell: paths, settings flags, logging, JSON, icons, command runner, layered-window base.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Moonlight
{
    public static class Paths
    {
        public static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static readonly string Root = Path.Combine(Local, "Moonlight");                 // state + flags
        public static readonly string App = Path.GetDirectoryName(Path.GetDirectoryName(Application.ExecutablePath.Replace('/', '\\')) ?? "") ?? "";  // ...\Moonlight (shell\..)
        public static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static readonly string Config = Path.Combine(Home, ".config");
        public static readonly string Bin = Path.Combine(Root, "bin");                          // komorebi lives here
        public static string Flag(string name) { return Path.Combine(Root, name); }
        public static string Pythonw
        {
            get
            {
                string p = Path.Combine(Local, @"Programs\Python\Python313\pythonw.exe");
                return File.Exists(p) ? p : "pythonw.exe";
            }
        }
        public static string Komorebic
        {
            get
            {
                string p = Path.Combine(Bin, "komorebic-no-console.exe");
                if (File.Exists(p)) return p;
                p = Path.Combine(Bin, "komorebic.exe");
                return File.Exists(p) ? p : "komorebic";
            }
        }
    }

    /// <summary>On/off switches shared with Moonlight Settings (a file in %LOCALAPPDATA%\Moonlight = on). Re-read when the folder changes, never inside input hooks.</summary>
    public static class Flags
    {
        public static volatile bool ShowTaskbar, NoDrag, NoSlide, SuperLauncher, AllowStart, NoClip, NoToasts, TilingOff, Clock24, Dnd, NoSeconds = true;
        /// <summary>"tiler-komorebi" flag: tile with komorebi (the old engine) instead of Moonlight's own tiler.</summary>
        public static volatile bool KomorebiEngine;
        /// <summary>2.5: "smart-gaps" (no gaps around a window that is alone), "no-hot-corner".</summary>
        public static volatile bool SmartGaps, NoHotCorner;
        /// <summary>"drag-trace" flag: log every Super+click decision to shell.log (debugging the drag).</summary>
        public static volatile bool DragTrace;
        static FileSystemWatcher watcher;
        public static event Action Changed;
        public static void Load()
        {
            ShowTaskbar = File.Exists(Paths.Flag("show-taskbar"));
            NoDrag = File.Exists(Paths.Flag("no-superdrag"));
            NoSlide = File.Exists(Paths.Flag("no-slide"));
            SuperLauncher = File.Exists(Paths.Flag("super-launcher"));
            AllowStart = File.Exists(Paths.Flag("allow-start"));
            NoClip = File.Exists(Paths.Flag("no-clip"));
            NoToasts = File.Exists(Paths.Flag("no-toasts"));
            TilingOff = File.Exists(Paths.Flag("tiling-off"));
            KomorebiEngine = File.Exists(Paths.Flag("tiler-komorebi"));
            SmartGaps = File.Exists(Paths.Flag("smart-gaps")); NoHotCorner = File.Exists(Paths.Flag("no-hot-corner"));
            DragTrace = File.Exists(Paths.Flag("drag-trace"));
            Clock24 = File.Exists(Paths.Flag("clock-24h"));
            Dnd = File.Exists(Paths.Flag("dnd"));
            var hide = new HashSet<string>();
            try { foreach (var o in Json.List(Json.Parse(File.ReadAllText(Paths.Flag("bar.json"))), "hide")) hide.Add(o.ToString()); } catch { }
            BarHidden = hide;
        }
        /// <summary>Bar pieces switched off in Moonlight Settings > Top Bar (dock, media, tray, cpu, mem, net, vol, bell, gear).</summary>
        public static volatile HashSet<string> BarHidden = new HashSet<string>();
        public static bool BarShows(string id) { return !BarHidden.Contains(id); }
        public static void Watch()
        {
            Directory.CreateDirectory(Paths.Root);
            Load();
            watcher = new FileSystemWatcher(Paths.Root);
            watcher.IncludeSubdirectories = false;
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite;
            // flags are extension-less files (plus bar.json); logs, caches and pin lists change all the time and are not flags
            FileSystemEventHandler h = delegate (object o, FileSystemEventArgs e) { if (IsFlagFile(e.Name)) { Load(); var c = Changed; if (c != null) c(); } };
            watcher.Created += h; watcher.Deleted += h; watcher.Changed += h;
            watcher.Renamed += delegate (object o, RenamedEventArgs e) { if (IsFlagFile(e.Name) || IsFlagFile(e.OldName)) { Load(); var c = Changed; if (c != null) c(); } };
            watcher.EnableRaisingEvents = true;
        }
        static bool IsFlagFile(string name) { return !string.IsNullOrEmpty(name) && (name == "bar.json" || Path.GetExtension(name).Length == 0); }
        public static void Set(string name, bool on)
        {
            try { if (on) File.WriteAllText(Paths.Flag(name), ""); else File.Delete(Paths.Flag(name)); } catch { }
            Load();
        }
    }

    public static class Log
    {
        static readonly object gate = new object();
        public static bool Verbose = Environment.GetEnvironmentVariable("MOONLIGHT_DEBUG") == "1";
        public static void Write(string s)
        {
            try
            {
                lock (gate)
                {
                    string f = Path.Combine(Paths.Root, "shell.log");
                    if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n");
                }
            }
            catch { }
        }
        public static void Debug(string s) { if (Verbose) Write(s); }
    }

    public static class Json
    {
        static JavaScriptSerializer Ser() { var s = new JavaScriptSerializer(); s.MaxJsonLength = int.MaxValue; s.RecursionLimit = 256; return s; }
        public static object Parse(string s) { return Ser().DeserializeObject(s); }
        public static string Write(object o) { return Ser().Serialize(o); }
        public static object Get(object o, params object[] path)
        {
            foreach (object k in path)
            {
                if (o == null) return null;
                if (k is string) { var d = o as IDictionary<string, object>; object v; if (d == null || !d.TryGetValue((string)k, out v)) return null; o = v; }
                else { var l = o as IList; int i = (int)k; if (l == null || i < 0 || i >= l.Count) return null; o = l[i]; }
            }
            return o;
        }
        public static IList List(object o, params object[] path) { return (Get(o, path) as IList) ?? new object[0]; }
        public static int Int(object o, params object[] path) { object v = Get(o, path); try { return v == null ? 0 : Convert.ToInt32(v); } catch { return 0; } }
        public static long Long(object o, params object[] path) { object v = Get(o, path); try { return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; } }
        public static string Str(object o, params object[] path) { object v = Get(o, path); return v == null ? "" : v.ToString(); }
    }

    /// <summary>One background thread for anything slow (process starts, komorebi calls) so input and drawing never wait.</summary>
    public static class Jobs
    {
        static readonly Queue<Action> q = new Queue<Action>();
        static readonly object gate = new object();
        public static void Start()
        {
            for (int i = 0; i < 2; i++)
            {
                var t = new Thread(Loop); t.IsBackground = true; t.Name = "jobs" + i; t.Start();
            }
        }
        public static void Post(Action a) { lock (gate) { q.Enqueue(a); Monitor.Pulse(gate); } }
        static void Loop()
        {
            while (true)
            {
                Action a;
                lock (gate) { while (q.Count == 0) Monitor.Wait(gate); a = q.Dequeue(); }
                try { a(); } catch (Exception e) { Log.Write("job: " + e.Message); }
            }
        }
    }

    /// <summary>Run something after a delay without holding one of the two job workers while waiting (a sleeping
    /// job would delay every other job behind it). One-shot timer, kept alive until it fires.</summary>
    public static class Later
    {
        static readonly HashSet<System.Threading.Timer> live = new HashSet<System.Threading.Timer>();
        public static void Run(int ms, Action a)
        {
            System.Threading.Timer t = null;
            t = new System.Threading.Timer(delegate
            {
                try { a(); } catch (Exception e) { Log.Write("later: " + e.Message); }
                finally { lock (live) live.Remove(t); t.Dispose(); }
            }, null, Timeout.Infinite, Timeout.Infinite);
            lock (live) live.Add(t);
            t.Change(Math.Max(0, ms), Timeout.Infinite);
        }
    }

    public static class Run
    {
        /// <summary>Runs a keybind/menu command: komorebic ..., start "" target args, moonlight action, or anything for cmd.</summary>
        public static void Command(string cmd)
        {
            cmd = (cmd ?? "").Trim();
            if (cmd.Length == 0 || cmd == "rem") return;
            string lower = cmd.ToLowerInvariant();
            if (lower.StartsWith("moonlight ")) { Program.Internal(cmd.Substring(10).Trim()); return; }
            if (lower.StartsWith("komorebic ") && cmd.IndexOf('&') < 0 && cmd.IndexOf('|') < 0) { Komorebi.Command(cmd.Substring(10).Trim()); return; }
            if (lower.StartsWith("start ") && cmd.IndexOf('&') < 0 && cmd.IndexOf('|') < 0)
            {
                var parts = Split(Environment.ExpandEnvironmentVariables(cmd.Substring(6)));
                if (parts.Count > 0 && parts[0] == "") parts.RemoveAt(0); // start "" title
                if (parts.Count > 0) { Shell(parts[0], Join(parts, 1)); return; }
            }
            Jobs.Post(delegate
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd);
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WorkingDirectory = Paths.Home;
                Process.Start(psi);
            });
        }

        public static void Shell(string target, string args)
        {
            Jobs.Post(delegate
            {
                try
                {
                    var psi = new ProcessStartInfo(target, args ?? "");
                    psi.UseShellExecute = true; psi.WorkingDirectory = Paths.Home;
                    Process.Start(psi);
                }
                catch (Exception e) { Log.Write("start " + target + ": " + e.Message); }
            });
        }

        public static void Hidden(string exe, string args)
        {
            Jobs.Post(delegate
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, args ?? "");
                    psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WorkingDirectory = Paths.Home;
                    Process.Start(psi);
                }
                catch (Exception e) { Log.Write("run " + exe + ": " + e.Message); }
            });
        }

        public static void Python(string script, string args)
        {
            string p = Path.Combine(Paths.App, script);
            Shell(Paths.Pythonw, "\"" + p + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args));
        }

        public static List<string> Split(string s)
        {
            var o = new List<string>(); var cur = new StringBuilder(); bool q = false, any = false;
            foreach (char c in s)
            {
                if (c == '"') { q = !q; any = true; continue; }
                if (char.IsWhiteSpace(c) && !q) { if (any || cur.Length > 0) o.Add(cur.ToString()); cur.Clear(); any = false; continue; }
                cur.Append(c);
            }
            if (any || cur.Length > 0) o.Add(cur.ToString());
            return o;
        }
        static string Join(List<string> p, int from)
        {
            var sb = new StringBuilder();
            for (int i = from; i < p.Count; i++) { if (sb.Length > 0) sb.Append(' '); sb.Append(p[i].IndexOf(' ') >= 0 ? "\"" + p[i] + "\"" : p[i]); }
            return sb.ToString();
        }
    }

    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(255, 10, 10, 10), Border = Color.FromArgb(255, 35, 35, 35),
            Fg = Color.FromArgb(212, 212, 212), Bright = Color.White, Dim = Color.FromArgb(138, 138, 138), Faint = Color.FromArgb(70, 70, 70),
            Hover = Color.FromArgb(30, 30, 30), Active = Color.FromArgb(40, 40, 40);
        public static string MonoFamily = "JetBrainsMono Nerd Font";
        public static string UiFamily = "Segoe UI";
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font Mono(float px, FontStyle st = FontStyle.Regular) { return Get(MonoFamily, px, st); }
        public static Font Ui(float px, FontStyle st = FontStyle.Regular) { return Get(UiFamily, px, st); }
        static PrivateFontCollection pfc;
        static FontFamily monoFam;
        static Font Get(string fam, float px, FontStyle st)
        {
            string k = fam + px + st;
            lock (fonts)
            {
                Font f;
                if (!fonts.TryGetValue(k, out f))
                {
                    try
                    {
                        if (fam == MonoFamily && monoFam != null)
                            f = new Font(monoFam, px, monoFam.IsStyleAvailable(st) ? st : FontStyle.Regular, GraphicsUnit.Pixel);
                        else f = new Font(fam, px, st, GraphicsUnit.Pixel);
                    }
                    catch { f = new Font("Segoe UI", px, st, GraphicsUnit.Pixel); }
                    fonts[k] = f;
                }
                return f;
            }
        }
        public static string Glyph(int cp) { return char.ConvertFromUtf32(cp); }
        /// <summary>The Nerd Font is usually installed for the current user only, which GDI+ cannot see by name:
        /// load its files directly (regular + bold) so every icon glyph draws.</summary>
        public static void Init()
        {
            pfc = new PrivateFontCollection();
            var dirs = new[] { Path.Combine(Paths.Local, @"Microsoft\Windows\Fonts"), Environment.GetFolderPath(Environment.SpecialFolder.Fonts), Path.Combine(Paths.App, "fonts") };
            foreach (string d in dirs)
            {
                foreach (string name in new[] { "JetBrainsMonoNerdFont-Regular.ttf", "JetBrainsMonoNerdFont-Bold.ttf" })
                {
                    string f = Path.Combine(d, name);
                    if (File.Exists(f)) try { pfc.AddFontFile(f); } catch { }
                }
                if (pfc.Families.Length > 0) break;
            }
            if (pfc.Families.Length > 0) { monoFam = pfc.Families[0]; MonoFamily = monoFam.Name; }
            else MonoFamily = "Cascadia Mono";
            Log.Write("mono font: " + MonoFamily + (monoFam != null ? " (file)" : ""));
        }
    }

    public static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w = 1f)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }
        public static readonly StringFormat Center = MakeFmt(StringAlignment.Center), Left = MakeFmt(StringAlignment.Near), Right = MakeFmt(StringAlignment.Far);
        /// <summary>Wrapped text that stops at the last whole line that fits, with an ellipsis.</summary>
        public static readonly StringFormat Wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit };
        static StringFormat MakeFmt(StringAlignment a)
        {
            var f = new StringFormat(StringFormat.GenericTypographic);
            f.Alignment = a; f.LineAlignment = StringAlignment.Center; f.Trimming = StringTrimming.EllipsisCharacter;
            f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return f;
        }
        public static float Measure(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return g.MeasureString(s, f, 10000, Left).Width;
        }
        public static void Text(Graphics g, string s, Font f, Color c, RectangleF r, StringFormat fmt = null)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, r, fmt ?? Center);
        }
        public static void Setup(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
        }
    }

    /// <summary>A borderless per-pixel-alpha window: draw into a bitmap, then Present().</summary>
    public class LayerWindow : Form
    {
        protected bool NoActivate = true, Topmost = true, ClickThrough = false;
        public LayerWindow()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
        }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= (int)(W.WS_EX_LAYERED | W.WS_EX_TOOLWINDOW);
                if (NoActivate) cp.ExStyle |= (int)W.WS_EX_NOACTIVATE;
                if (Topmost) cp.ExStyle |= (int)W.WS_EX_TOPMOST;
                if (ClickThrough) cp.ExStyle |= (int)W.WS_EX_TRANSPARENT;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return NoActivate; } }
        IntPtr hwnd;   // cached so other threads (animations) never touch the Form's Handle property
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); hwnd = Handle; }
        public IntPtr Hwnd { get { return hwnd; } }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        public int PX, PY, PW, PH;
        // ---- open / close animation (fade + short slide). Only moves and fades the finished picture, no redraws.
        // "away" runs from 0 (in place, opaque) to 1000 (fully slid out by AnimDx/AnimDy and transparent).
        protected bool Animated = false; protected int AnimDy = -10, AnimDx = 0;
        volatile int away; volatile int animGen; volatile bool closing;
        int OffX { get { return AnimDx * away / 1000; } }
        int OffY { get { return AnimDy * away / 1000; } }
        int Alpha { get { return 255 * (1000 - away) / 1000; } }
        /// <summary>Open and not on its way out: use this instead of Visible to decide toggles.</summary>
        public bool IsOpen { get { return Visible && !closing; } }
        protected override void SetVisibleCore(bool value)
        {
            if (!Animated || !IsHandleCreated || Program.NoAnim) { closing = false; away = 0; base.SetVisibleCore(value); return; }
            if (value)
            {
                int g = ++animGen; bool wasClosing = closing; closing = false; SetClickThrough(false);
                if (!Visible || !wasClosing) { away = 1000; Raw(); }
                base.SetVisibleCore(true);
                int a0 = away;
                Anim.Run(AnimDx != 0 ? 200 : 160, p => { if (g != animGen) return; away = (int)(a0 * (1 - Anim.OutCubic(p))); Raw(); }, null);
            }
            else
            {
                if (!Visible || closing) return;
                int g = ++animGen; closing = true; SetClickThrough(true);
                int a0 = away;
                Anim.Run(AnimDx != 0 ? 150 : 110, p => { if (g != animGen) return; away = (int)(a0 + (1000 - a0) * p * p); Raw(); },
                    delegate { if (g != animGen) return; closing = false; SetClickThrough(false); base.SetVisibleCore(false); away = 0; Raw(); });
            }
        }
        void Raw()
        {
            var pt = new POINT(PX + OffX, PY + OffY); var bf = new BLENDFUNCTION { Op = 0, Flags = 0, Alpha = (byte)Math.Max(0, Math.Min(255, Alpha)), Format = 1 };
            W.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref pt, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref bf, 2);
        }
        void SetClickThrough(bool on)
        {
            if (hwnd == IntPtr.Zero) return;
            long ex = W.GetWindowLongPtr(hwnd, -20).ToInt64();
            long want = on || ClickThrough ? (ex | (long)W.WS_EX_TRANSPARENT) : (ex & ~(long)W.WS_EX_TRANSPARENT);
            if (want != ex) W.SetWindowLongPtr(hwnd, -20, new IntPtr(want));
        }
        public void Present(Bitmap bmp, int x, int y, int alpha = -1)
        {
            PX = x; PY = y; PW = bmp.Width; PH = bmp.Height;
            if (alpha < 0) alpha = Alpha; x += OffX; y += OffY;
            IntPtr screen = W.GetDC(IntPtr.Zero), mem = W.CreateCompatibleDC(screen);
            IntPtr hb = bmp.GetHbitmap(Color.FromArgb(0)), old = W.SelectObject(mem, hb);
            var sz = new SIZE(bmp.Width, bmp.Height); var pt = new POINT(x, y); var src = new POINT(0, 0);
            var bf = new BLENDFUNCTION { Op = 0, Flags = 0, Alpha = (byte)Math.Max(0, Math.Min(255, alpha)), Format = 1 };
            W.UpdateLayeredWindow(hwnd, screen, ref pt, ref sz, mem, ref src, 0, ref bf, 2);
            W.SelectObject(mem, old); W.DeleteObject(hb); W.DeleteDC(mem); W.ReleaseDC(IntPtr.Zero, screen);
            // keep WinForms' idea of where we are in step, or it puts the window back there the next time it is shown
            if (!InvokeRequired) { var nb = new Rectangle(x, y, bmp.Width, bmp.Height); if (Bounds != nb) Bounds = nb; }
        }
        /// <summary>Move/fade without redrawing.</summary>
        public void MoveTo(int x, int y, byte alpha = 255)
        {
            PX = x; PY = y;
            var pt = new POINT(x, y); var bf = new BLENDFUNCTION { Op = 0, Flags = 0, Alpha = alpha, Format = 1 };
            W.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref pt, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref bf, 2);
        }
    }

    /// <summary>Tiny frame-paced animation runner: one short-lived thread, a frame per monitor refresh (DwmFlush).</summary>
    public static class Anim
    {
        public static void Run(int ms, Action<double> frame, Action done)
        {
            var t = new System.Threading.Thread(delegate ()
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    double p = Math.Min(1.0, sw.ElapsedMilliseconds / (double)ms);
                    try { frame(p); } catch { }
                    if (p >= 1) break;
                    if (W.DwmFlush() != 0) System.Threading.Thread.Sleep(8);
                }
                if (done != null) Program.UI(done);
            }, 64 * 1024);
            t.IsBackground = true; t.Name = "anim"; t.Start();
        }
        public static double OutCubic(double t) { t = 1 - t; return 1 - t * t * t; }
        public static double InOutCubic(double t) { return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; }
    }

    public static class Icons
    {
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAPDATA b);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [StructLayout(LayoutKind.Sequential)] struct BITMAPDATA { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Drops every cached icon (they are read again when next needed). The bitmaps are shared: not disposed.</summary>
        public static void Forget() { lock (cache) cache.Clear(); }

        /// <summary>A shell icon (exe, lnk, file, or shell:AppsFolder\AUMID) as a 32-bit bitmap with alpha.</summary>
        public static Bitmap Shell(string parsingName, int size)
        {
            if (string.IsNullOrEmpty(parsingName)) return null;
            string key = parsingName + "|" + size;
            lock (cache) { Bitmap b; if (cache.TryGetValue(key, out b)) return b; }
            Bitmap result = null;
            try
            {
                Guid iid = typeof(IShellItemImageFactory).GUID; IShellItemImageFactory f;
                W.SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out f);
                IntPtr hb;
                // ask for at least twice the size: a crisp big icon shrunk smoothly beats Windows' small one stretched
                int fetch = Math.Max(32, size * 2);
                if (f != null && f.GetImage(new SIZE(fetch, fetch), 0x1 /*BIGGERSIZEOK*/ | 0x4 /*ICONONLY*/, out hb) == 0)
                {
                    result = FromHBitmap(hb, size); W.DeleteObject(hb);
                }
                if (f != null) Marshal.ReleaseComObject(f);
            }
            catch { }
            lock (cache) cache[key] = result;
            return result;
        }

        static Bitmap FromHBitmap(IntPtr hb, int size)
        {
            var bd = new BITMAPDATA(); GetObject(hb, Marshal.SizeOf(bd), ref bd);
            int w = bd.bmWidth, h = Math.Abs(bd.bmHeight);
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var bits = new byte[w * h * 4];
            IntPtr dc = W.GetDC(IntPtr.Zero); GetDIBits(dc, hb, 0, (uint)h, bits, ref bi, 0); W.ReleaseDC(IntPtr.Zero, dc);
            bool anyAlpha = false;
            for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
            if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
            // The shell's icon bitmaps carry straight alpha (an edge pixel's colour can be brighter than its alpha), so
            // they must be read as plain ARGB: read as premultiplied they drew with a light halo around every icon.
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(bits, 0, data.Scan0, bits.Length); bmp.UnlockBits(data);
            if (w == size && h == size)
            {
                var same = new Bitmap(w, h, PixelFormat.Format32bppPArgb);   // premultiplied once here: fast to draw later
                using (var g = Graphics.FromImage(same)) g.DrawImageUnscaled(bmp, 0, 0);
                bmp.Dispose(); return same;
            }
            var outp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(outp)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(bmp, 0, 0, size, size); }
            bmp.Dispose(); return outp;
        }

        static PROPERTYKEY AUMID_KEY = new PROPERTYKEY(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        public static string AppId(IntPtr hwnd)
        {
            try
            {
                Guid iid = typeof(IPropertyStore).GUID; IPropertyStore st;
                if (W.SHGetPropertyStoreForWindow(hwnd, ref iid, out st) != 0 || st == null) return null;
                PROPVARIANT v; string s = null;
                if (st.GetValue(ref AUMID_KEY, out v) == 0 && v.vt == 31 && v.p != IntPtr.Zero) s = Marshal.PtrToStringUni(v.p);
                Marshal.ReleaseComObject(st);
                return s;
            }
            catch { return null; }
        }

        /// <summary>Best icon for a window: its app identity (UWP / pinned apps), else its program file.</summary>
        public static Bitmap ForWindow(IntPtr hwnd, string exePath, int size)
        {
            string id = AppId(hwnd);
            Bitmap b = null;
            if (!string.IsNullOrEmpty(id)) b = Shell("shell:AppsFolder\\" + id, size);
            if (b == null && W.ClassOf(hwnd) == "ApplicationFrameWindow")
            {
                // UWP frame: the real app is the CoreWindow inside
                IntPtr core = W.FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                if (core != IntPtr.Zero) { id = AppId(core); if (!string.IsNullOrEmpty(id)) b = Shell("shell:AppsFolder\\" + id, size); }
            }
            if (b == null && !string.IsNullOrEmpty(exePath)) b = Shell(exePath, size);
            return b;
        }
    }
}
