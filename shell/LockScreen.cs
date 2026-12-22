// Moonlight shell: the lock screen experience (all per user, no admin).
//  * Lock (power menu, launcher, Super+Alt+L): a Moonlight screen fades in on every monitor (your wallpaper blurred
//    and dimmed, a big clock, the date, what's playing), then Windows locks behind it.
//  * Unlock (also after Win+L): the desktop is revealed with a soft fade.
//  * Idle screen: after N minutes without input (never while a game, a fullscreen video or Caffeine is on) the same
//    screen appears like a screensaver; any input brings the desktop back. Optionally it locks after a while.
//  * Windows' own lock screen picture is kept as a blurred copy of your wallpaper (re-made when the wallpaper changes).
// Pictures only exist while the screen shows (8 MB per monitor) and are freed right after.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Moonlight
{
    public static class LockScreen
    {
        class Win : LayerWindow
        {
            public Rectangle B { get; set; }
            public Win() { NoActivate = true; Topmost = true; Text = "Moonlight Lock"; CreateHandle(); }
            protected override void OnMouseDown(MouseEventArgs e) { if (mode != "lock") HideAll(220); }   // a click always gets you out (except mid-lock)
        }
        static readonly List<Win> wins = new List<Win>();
        static volatile string mode = "";          // "" | "lock" | "locked" | "idle"
        static volatile int gen; static string drawnMinute = "";
        static System.Windows.Forms.Timer clock;
        static DateTime idleShownAt, lockSeen, unlockSeen;

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        [DllImport("kernel32.dll")] static extern uint GetTickCount();
        static uint IdleMs() { var i = new LASTINPUTINFO { cbSize = 8 }; return GetLastInputInfo(ref i) ? unchecked(GetTickCount() - i.dwTime) : 0; }

        public static void Start()
        {
            SystemEvents.SessionSwitch += (s, e) =>
            {
                if (e.Reason == SessionSwitchReason.SessionUnlock) { unlockSeen = DateTime.Now; Program.UI(Unlocked); }
                else if (e.Reason == SessionSwitchReason.SessionLock) { lockSeen = DateTime.Now; Program.UI(Locked); }
            };
            SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == UserPreferenceCategory.Desktop) SyncSoon(); };
            clock = new System.Windows.Forms.Timer { Interval = 1000 };
            clock.Tick += delegate { if (mode != "" && DateTime.Now.ToString("HH:mm") != drawnMinute) DrawAll(255); };
            new Thread(IdleLoop) { IsBackground = true, Name = "idle", Priority = ThreadPriority.BelowNormal }.Start();
            SyncSoon(45000);
        }

        // ------------------------------------------------------------ settings (data\idle.json: {"minutes":10,"lock":false})
        static int IdleMinutes { get { var o = Cfg(); var v = Json.Get(o, "minutes"); return v == null ? 10 : Json.Int(o, "minutes"); } }
        static bool IdleLocks { get { var v = Json.Get(Cfg(), "lock"); return v is bool && (bool)v; } }
        static object cfg; static DateTime cfgAt;
        static object Cfg()
        {
            if ((DateTime.Now - cfgAt).TotalSeconds > 10) { cfgAt = DateTime.Now; try { cfg = File.Exists(Paths.Flag("idle.json")) ? Json.Parse(File.ReadAllText(Paths.Flag("idle.json"))) : null; } catch { cfg = null; } }
            return cfg;
        }

        // ------------------------------------------------------------ lock / unlock
        /// <summary>Moonlight's lock: the screen fades in, then Windows locks.</summary>
        public static void Lock()
        {
            Program.UI(delegate
            {
                if (Program.NoAnim) { W.LockWorkStation(); return; }
                mode = "lock"; int g = ++gen;
                Build(); DrawAll(0);
                foreach (var w in wins) W.ShowWindow(w.Hwnd, 4);
                Fade(0, 255, 280, g, delegate { Later.Run(90, delegate { W.LockWorkStation(); }); });
                // safety: if Windows did not lock (policy, an error), the screen goes away again on its own
                Later.Run(8000, delegate { if (gen == g && mode == "lock") Program.UI(delegate { HideAll(300); }); });
            });
        }
        static void Locked()
        {
            if (mode == "lock" || mode == "locked") { mode = "locked"; return; }
            // locked some other way (Win+L, idle policy): be ready to fade the desktop in on unlock
            mode = "locked"; ++gen; Build(); DrawAll(255); foreach (var w in wins) W.ShowWindow(w.Hwnd, 4);
        }
        static void Unlocked()
        {
            if (wins.Count == 0 || mode == "") return;
            mode = "unlocking"; int g = ++gen; DrawAll(255);
            Later.Run(220, delegate { Program.UI(delegate { if (gen == g) HideAll(520); }); });
        }

        // ------------------------------------------------------------ idle screen
        static void IdleLoop()
        {
            uint last = 0;
            while (true)
            {
                try
                {
                    if (mode == "idle")
                    {
                        Thread.Sleep(120);
                        uint idle = IdleMs();
                        if (idle < last) { Program.UI(delegate { if (mode == "idle") HideAll(240); }); last = 0; continue; }   // input: back to the desktop
                        last = idle;
                        if (IdleLocks && (DateTime.Now - idleShownAt).TotalMinutes >= 5) { mode = "lock"; W.LockWorkStation(); }
                        continue;
                    }
                    Thread.Sleep(2000);
                    // watchdog: the screen must never stay up over an unlocked desktop (a missed unlock event, an error)
                    if ((mode == "locked" || mode == "unlocking") && unlockSeen > lockSeen && (DateTime.Now - unlockSeen).TotalSeconds > 10) Program.UI(delegate { HideAll(300); });
                    int min = IdleMinutes;
                    if (mode != "" || min <= 0 || Features.Caffeine) continue;
                    uint id = IdleMs();
                    if (id < min * 60000u || Program.Playing()) continue;
                    last = id; idleShownAt = DateTime.Now;
                    Program.UI(ShowIdle);
                }
                catch (Exception e) { Log.Write("idle: " + e.Message); Thread.Sleep(5000); }
            }
        }
        static void ShowIdle()
        {
            if (mode != "") return;
            mode = "idle"; int g = ++gen;
            Build(); DrawAll(0);
            foreach (var w in wins) W.ShowWindow(w.Hwnd, 4);
            Fade(0, 255, 900, g, null);
        }

        // ------------------------------------------------------------ windows, fades
        static void Build()
        {
            var scr = Screen.AllScreens;
            if (wins.Count != scr.Length || wins.Select(w => w.B).Except(scr.Select(s => s.Bounds)).Any())
            {
                foreach (var w in wins) { w.Close(); w.Dispose(); } wins.Clear();
                foreach (var s in scr) wins.Add(new Win { B = s.Bounds });
            }
            clock.Start();
        }
        static void Fade(int from, int to, int ms, int g, Action done)
        {
            Anim.Run(ms, p =>
            {
                if (g != gen) return;
                byte a = (byte)(from + (to - from) * (to > from ? Anim.OutCubic(p) : p * p));
                foreach (var w in wins.ToArray()) w.MoveTo(w.B.Left, w.B.Top, a);
            }, delegate { if (g == gen && done != null) done(); });
        }
        static void HideAll(int ms)
        {
            if (wins.Count == 0) { mode = ""; return; }
            int g = ++gen; mode = "fading";
            Fade(255, 0, ms, g, delegate
            {
                Program.UI(delegate
                {
                    if (g != gen) return;
                    foreach (var w in wins) { W.ShowWindow(w.Hwnd, 0); w.Close(); w.Dispose(); }
                    wins.Clear(); mode = ""; clock.Stop();
                    if (bg != null) { foreach (var b in bg.Values) b.Dispose(); bg = null; }
                    Program.TrimSoon();
                });
            });
        }

        // ------------------------------------------------------------ drawing
        static Dictionary<Size, Bitmap> bg;   // blurred wallpaper per monitor size, only while shown
        static string WallpaperPath()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) return k == null ? "" : (k.GetValue("WallPaper", "") as string ?? "");
        }
        /// <summary>The wallpaper, cover-scaled to the size, blurred (down to 1/14 and back up, smooth) and dimmed.</summary>
        public static Bitmap Backdrop(Size size, int dim)
        {
            var o = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(o))
            {
                g.Clear(Color.FromArgb(255, 8, 8, 8));
                try
                {
                    string p = WallpaperPath();
                    if (File.Exists(p))
                        using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var src = Image.FromStream(fs, false, false))
                        {
                            int sw = Math.Max(16, size.Width / 14), sh = Math.Max(9, size.Height / 14);
                            using (var small = new Bitmap(sw, sh))
                            {
                                using (var gs = Graphics.FromImage(small))
                                {
                                    gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                    double k = Math.Max(sw / (double)src.Width, sh / (double)src.Height);
                                    int dw = (int)(src.Width * k), dh = (int)(src.Height * k);
                                    gs.DrawImage(src, (sw - dw) / 2, (sh - dh) / 2, dw, dh);
                                }
                                g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(small, new Rectangle(0, 0, size.Width, size.Height), 0, 0, sw, sh, GraphicsUnit.Pixel, ia); }
                            }
                        }
                }
                catch (Exception e) { Log.Write("lock backdrop: " + e.Message); }
                using (var b = new SolidBrush(Color.FromArgb(dim, 0, 0, 0))) g.FillRectangle(b, 0, 0, size.Width, size.Height);
                using (var lg = new LinearGradientBrush(new Rectangle(0, 0, size.Width, size.Height), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(120, 0, 0, 0), 90f)) g.FillRectangle(lg, 0, 0, size.Width, size.Height);
            }
            return o;
        }
        static void DrawAll(int alpha)
        {
            if (bg == null) bg = new Dictionary<Size, Bitmap>();
            var now = DateTime.Now; drawnMinute = now.ToString("HH:mm");
            foreach (var w in wins)
            {
                Bitmap back;
                if (!bg.TryGetValue(w.B.Size, out back)) { back = Backdrop(w.B.Size, 115); bg[w.B.Size] = back; }
                using (var frame = new Bitmap(back))
                {
                    using (var g = Graphics.FromImage(frame)) Paint(g, w.B, now);
                    w.Present(frame, w.B.Left, w.B.Top, alpha);
                }
            }
        }
        static void Paint(Graphics g, Rectangle b, DateTime now)
        {
            Gfx.Setup(g);
            float S = Math.Max(0.7f, b.Height / 1080f);
            float cx = b.Width / 2f, cy = b.Height * 0.42f;
            string time = now.ToString(Flags.Clock24 ? "HH:mm" : "h:mm");
            using (var f = new Font("Segoe UI Variable Display", 132 * S, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var f2 = new Font("Segoe UI Variable Display", 25 * S, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var f3 = new Font("Segoe UI Variable Text", 15 * S, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                Gfx.Text(g, Theme.Glyph(0xF0594), Theme.Mono(30 * S), Color.FromArgb(220, 235, 235, 235), new RectangleF(0, cy - 150 * S, b.Width, 44 * S));
                // the clock with a faint shadow, then the date
                Gfx.Text(g, time, f, Color.FromArgb(70, 0, 0, 0), new RectangleF(2 * S, cy - 92 * S + 3 * S, b.Width, 180 * S));
                Gfx.Text(g, time, f, Color.FromArgb(250, 250, 250), new RectangleF(0, cy - 92 * S, b.Width, 180 * S));
                Gfx.Text(g, now.ToString("dddd, MMMM d"), f2, Color.FromArgb(215, 215, 215), new RectangleF(0, cy + 88 * S, b.Width, 40 * S));
                if (!Flags.Clock24) Gfx.Text(g, now.ToString("tt").ToLowerInvariant(), f3, Color.FromArgb(150, 150, 150), new RectangleF(0, cy + 128 * S, b.Width, 26 * S));
                // bottom: what's playing, notifications, a hint
                float by = b.Height - 120 * S;
                if (Media.HasSession && !string.IsNullOrEmpty(Media.Title))
                {
                    string m = (string.IsNullOrEmpty(Media.Artist) ? "" : Media.Artist + "  ·  ") + Media.Title;
                    if (m.Length > 76) m = m.Substring(0, 75) + "…";
                    var mr = new RectangleF(cx - 300 * S, by - 8 * S, 600 * S, 44 * S);
                    Gfx.Fill(g, mr, 22 * S, Color.FromArgb(110, 20, 20, 20)); Gfx.Stroke(g, mr, 22 * S, Color.FromArgb(60, 255, 255, 255), 1f);
                    // the play / pause icon comes from the icon font, the words from the text font
                    Gfx.Text(g, Theme.Glyph(Media.Playing ? 0xF04B : 0xF04C), Theme.Mono(14 * S), Color.FromArgb(230, 230, 230), new RectangleF(mr.X + 16 * S, mr.Y, 26 * S, mr.Height));
                    Gfx.Text(g, m, f3, Color.FromArgb(230, 230, 230), new RectangleF(mr.X + 46 * S, mr.Y, mr.Width - 62 * S, mr.Height));
                    by += 52 * S;
                }
                int nc = Notifications.Count;
                string hint = mode == "idle" ? "Move the mouse or press a key to come back" : nc > 0 ? Theme.Glyph(0xF0F3) + "  " + nc + " notification" + (nc == 1 ? "" : "s") : "Moonlight";
                Gfx.Text(g, hint, f3, Color.FromArgb(140, 140, 140), new RectangleF(0, by, b.Width, 30 * S));
            }
        }

        // ------------------------------------------------------------ Windows' lock screen picture
        static int syncQueued;
        static void SyncSoon(int delay = 3000)
        {
            if (Interlocked.Exchange(ref syncQueued, 1) == 1) return;
            Later.Run(delay, delegate { Jobs.Post(delegate { try { SyncLockImage(); } finally { syncQueued = 0; } }); });
        }
        /// <summary>Re-makes the lock screen picture when the wallpaper changed (once per wallpaper, ~0.3 s).</summary>
        static void SyncLockImage()
        {
            try
            {
                if (File.Exists(Paths.Flag("no-lock-sync"))) return;
                string wp = WallpaperPath(); if (!File.Exists(wp)) return;
                string key = wp + "|" + File.GetLastWriteTimeUtc(wp).Ticks, mark = Paths.Flag("lock-sync.txt");
                if (File.Exists(mark) && File.ReadAllText(mark) == key) return;
                string outp = Paths.Flag("lockscreen.jpg"), script = Path.Combine(Paths.App, "lockscreen.ps1");
                if (!File.Exists(script)) return;
                using (var b = SignInPicture())
                {
                    var enc = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                    using (var ep = new EncoderParameters(1)) { ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L); b.Save(outp, enc, ep); }
                }
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Path \"" + outp + "\"")
                { UseShellExecute = false, CreateNoWindow = true };
                var p = Process.Start(psi); p.WaitForExit(30000);
                if (p.ExitCode == 0) { File.WriteAllText(mark, key); Log.Write("lock screen picture synced to the wallpaper"); }
            }
            catch (Exception e) { Log.Write("lock sync: " + e.Message); }
        }
        /// <summary>From the shell's 30 s tick: Windows doesn't always tell running apps that the wallpaper changed, so
        /// this compares it with the last synced one (a registry read and a file date) and re-syncs when it moved.</summary>
        public static void CheckWallpaper()
        {
            try
            {
                if (File.Exists(Paths.Flag("no-lock-sync"))) return;
                string wp = WallpaperPath(); if (!File.Exists(wp)) return;
                string key = wp + "|" + File.GetLastWriteTimeUtc(wp).Ticks, mark = Paths.Flag("lock-sync.txt");
                if (!File.Exists(mark) || File.ReadAllText(mark) != key) SyncSoon(500);
            }
            catch { }
        }
        /// <summary>2.6: the picture Windows shows on its own lock + sign-in screen (also at power-on): your wallpaper
        /// blurred, a few faint sparkles and the Moonlight mark bottom-left, where Windows draws nothing of its own.</summary>
        static Bitmap SignInPicture()
        {
            var b = Backdrop(new Size(2560, 1440), 80);
            using (var g = Graphics.FromImage(b))
            {
                Gfx.Setup(g);
                var rnd = new Random(7);
                for (int i = 0; i < 26; i++)
                {
                    float x = (float)rnd.NextDouble() * 2560, y = (float)rnd.NextDouble() * 1440 * 0.75f, r = 2 + (float)rnd.NextDouble() * 7; int a = 40 + rnd.Next(90);
                    Sparkle(g, x, y, r, Color.FromArgb(a, 255, 255, 255));
                }
                string logo = Path.Combine(Paths.App, @"brand\moonlight-256.png");
                float bx = 96, by = 1440 - 190;
                if (File.Exists(logo)) using (var im = Image.FromFile(logo)) g.DrawImage(im, bx, by, 92, 92);
                else Gfx.Text(g, Theme.Glyph(0xF0594), Theme.Mono(64), Color.FromArgb(235, 235, 235), new RectangleF(bx, by, 92, 92));
                using (var f = new Font("Segoe UI Variable Display", 46, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var f2 = new Font("Segoe UI Variable Text", 20, FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    Gfx.Text(g, "moonlight", f, Color.FromArgb(240, 240, 240), new RectangleF(bx + 112, by + 6, 600, 56), Gfx.Left);
                    Gfx.Text(g, "welcome back, " + Environment.UserName, f2, Color.FromArgb(170, 170, 170), new RectangleF(bx + 116, by + 58, 600, 30), Gfx.Left);
                }
            }
            return b;
        }
        static void Sparkle(Graphics g, float x, float y, float r, Color c)
        {
            using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            {
                float k = r * 0.22f;
                p.AddPolygon(new[] { new PointF(x, y - r), new PointF(x + k, y - k), new PointF(x + r, y), new PointF(x + k, y + k), new PointF(x, y + r), new PointF(x - k, y + k), new PointF(x - r, y), new PointF(x - k, y - k) });
                using (var br = new SolidBrush(c)) g.FillPath(br, p);
            }
        }
        /// <summary>`moonlight-shell signin on|off|preview|avatar`. off = Windows' own lock screen back (Spotlight).</summary>
        public static void SignIn(string what)
        {
            Jobs.Post(delegate
            {
                try
                {
                    string script = Path.Combine(Paths.App, "lockscreen.ps1"), ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                    if (what == "off")
                    {
                        File.WriteAllText(Paths.Flag("no-lock-sync"), ""); try { File.Delete(Paths.Flag("lock-sync.txt")); } catch { }
                        var p = Process.Start(new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Revert") { UseShellExecute = false, CreateNoWindow = true });
                        p.WaitForExit(30000); Log.Write("sign-in screen: Windows' own look back (exit " + p.ExitCode + ")");
                    }
                    else if (what == "preview")
                    {
                        string f = Paths.Flag("signin-preview.jpg"); using (var b = SignInPicture()) b.Save(f, ImageFormat.Jpeg); Run.Shell(f, "");
                    }
                    else if (what == "avatar")
                    {
                        string f = Paths.Flag("moonlight-avatar.png");
                        using (var b = new Bitmap(448, 448)) { using (var g = Graphics.FromImage(b)) { Gfx.Setup(g); g.Clear(Color.FromArgb(12, 12, 12)); string logo = Path.Combine(Paths.App, @"brand\moonlight-256.png"); if (File.Exists(logo)) using (var im = Image.FromFile(logo)) g.DrawImage(im, 64, 64, 320, 320); } b.Save(f, ImageFormat.Png); }
                        Run.Shell("ms-settings:yourinfo", ""); Run.Shell("explorer.exe", "/select,\"" + f + "\"");
                    }
                    else { try { File.Delete(Paths.Flag("no-lock-sync")); } catch { } SyncNow(); }
                }
                catch (Exception e) { Log.Write("signin: " + e.Message); }
            });
        }
        public static void SyncNow() { try { File.Delete(Paths.Flag("lock-sync.txt")); } catch { } SyncSoon(100); }
        public static void PreviewIdle() { Program.UI(delegate { idleShownAt = DateTime.Now; ShowIdle(); }); }
    }
}
