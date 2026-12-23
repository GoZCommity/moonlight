// Moonlight shell: small always-ready utilities. None of them runs anything until used (no polling threads):
//   clipboard history (memory only), timers, Caffeine (keep awake), Night Shift (warm screen, optional schedule),
//   color picker, hot corner, quiet hours, low-memory warning, wallpaper shuffle / slideshow.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    /// <summary>Live numbers for the bar's hover texts. Network speed is two counters per tick; the top-apps lists
    /// are only worked out while you hover the cpu / mem pill (then for ~10 s), never in the background.</summary>
    public static class Live
    {
        public static volatile string Down = "", Up = "", TopCpu = "", TopMem = "", Disk = "";
        static long rx, tx; static DateTime at = DateTime.MinValue, wantUntil = DateTime.MinValue;
        static Dictionary<int, TimeSpan> cpuPrev = new Dictionary<int, TimeSpan>(); static DateTime cpuAt;
        public static void Want() { bool first = DateTime.Now > wantUntil; wantUntil = DateTime.Now.AddSeconds(10); if (first) Jobs.Post(Detail); }
        static string Rate(double b) { return b >= 1048576 ? (b / 1048576).ToString("0.0") + " MB/s" : b >= 1024 ? (b / 1024).ToString("0") + " KB/s" : (int)b + " B/s"; }
        public static void Tick()
        {
            long r = 0, t = 0;
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                try { var st = ni.GetIPStatistics(); r += st.BytesReceived; t += st.BytesSent; } catch { }
            }
            var now = DateTime.Now; double s = (now - at).TotalSeconds;
            if (at != DateTime.MinValue && s > 0 && r >= rx && t >= tx) { Down = Rate((r - rx) / s); Up = Rate((t - tx) / s); }
            rx = r; tx = t; at = now;
            if (now < wantUntil) Detail();
        }
        static void Detail()
        {
            try
            {
                var ps = Process.GetProcesses(); var now = DateTime.Now; double el = (now - cpuAt).TotalMilliseconds;
                var cur = new Dictionary<int, TimeSpan>(); var cpu = new List<KeyValuePair<string, double>>(); var mem = new Dictionary<string, long>();
                foreach (var p in ps)
                {
                    try { long ws = p.WorkingSet64; long m; mem.TryGetValue(p.ProcessName, out m); mem[p.ProcessName] = m + ws; } catch { }
                    try { var tt = p.TotalProcessorTime; cur[p.Id] = tt; TimeSpan pr; if (cpuPrev.TryGetValue(p.Id, out pr) && el > 0) cpu.Add(new KeyValuePair<string, double>(p.ProcessName, (tt - pr).TotalMilliseconds / el / Environment.ProcessorCount * 100)); } catch { }
                    p.Dispose();
                }
                cpuPrev = cur; cpuAt = now;
                if (cpu.Count > 0) TopCpu = string.Join("\n", cpu.GroupBy(c => c.Key).Select(g => new { g.Key, V = g.Sum(x => x.Value) }).Where(x => x.Key != "Idle").OrderByDescending(x => x.V).Take(3).Select(x => "  " + x.Key + "  " + x.V.ToString("0.0") + " %"));
                TopMem = string.Join("\n", mem.OrderByDescending(x => x.Value).Take(3).Select(x => "  " + x.Key + "  " + (x.Value >> 20) + " MB"));
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                Disk = d.Name.TrimEnd('\\') + " " + (d.AvailableFreeSpace / 1073741824.0).ToString("0") + " of " + (d.TotalSize / 1073741824.0).ToString("0") + " GB free";
                Program.RedrawBars();
            }
            catch (Exception e) { Log.Write("live: " + e.Message); }
        }
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        public static string Uptime { get { var u = TimeSpan.FromMilliseconds(GetTickCount64()); return "Up " + (u.Days > 0 ? u.Days + "d " : "") + u.Hours + "h " + u.Minutes + "m"; } }
        public static string WorldClocks()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in new[] { new[] { "London", "GMT Standard Time" }, new[] { "New York", "Eastern Standard Time" }, new[] { "Los Angeles", "Pacific Standard Time" }, new[] { "Tokyo", "Tokyo Standard Time" } })
                try { var t = TimeZoneInfo.ConvertTime(DateTime.Now, TimeZoneInfo.FindSystemTimeZoneById(c[1])); sb.Append("\n" + c[0] + "  " + t.ToString(Flags.Clock24 ? "HH:mm" : "h:mm tt") + (t.Date != DateTime.Today ? (t.Date > DateTime.Today ? "  (tomorrow)" : "  (yesterday)") : "")); } catch { }
            return sb.ToString();
        }
    }

    public static class Features
    {
        public static event Action Changed;
        static void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }
        static void Toast(string t, string b) { Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = t, Body = b }); }); }

        /// <summary>Started once with the shell: one 30 s timer for the scheduled things (Night Shift schedule,
        /// slideshow, memory check). Everything else is event driven.</summary>
        public static void Start()
        {
            if (!NightOn) SetGamma(1, 1, 1);   // a warm screen left over from a crash goes back to normal
            var t = new System.Threading.Timer(delegate { try { Tick(); } catch (Exception e) { Log.Write("features: " + e.Message); } }, null, 10000, 30000);
            keep.Add(t);
        }
        static readonly List<object> keep = new List<object>();
        static int memHigh; static DateTime memWarned = DateTime.MinValue, wallAt = DateTime.Now;
        static void Tick()
        {
            // Night Shift schedule: warm from 20:00 to 07:00 when "nightshift-auto" is on
            if (File.Exists(Paths.Flag("nightshift-auto")))
            {
                int h = DateTime.Now.Hour; bool want = h >= 20 || h < 7;
                if (want != NightOn && !nightManual) SetNight(want, false);
            }
            lock (nightGate) if (NightOn && !fading) ApplyNight(warm);   // games and drivers reset the screen's colors: put the warmth back
            LockScreen.CheckWallpaper();     // lock screen picture follows the wallpaper
            // low memory: three checks in a row above 92 % -> one note naming the biggest app (at most every 30 min)
            if (!File.Exists(Paths.Flag("no-lowmem")))
            {
                memHigh = Stats.Mem >= 92 ? memHigh + 1 : 0;
                if (memHigh >= 3 && (DateTime.Now - memWarned).TotalMinutes > 30 && !Program.Playing())
                {
                    memWarned = DateTime.Now; string top = "";
                    try { var p = Process.GetProcesses().OrderByDescending(x => { try { return x.PrivateMemorySize64; } catch { return 0; } }).First(); top = p.ProcessName + " uses " + (p.PrivateMemorySize64 >> 20) + " MB"; } catch { }
                    Toast("Memory is almost full (" + Stats.Mem + " %)", top + (top != "" ? ". " : "") + "Closing something you don't need keeps the PC fast.");
                }
            }
            // wallpaper slideshow every 30 minutes
            if (File.Exists(Paths.Flag("wall-shuffle")) && (DateTime.Now - wallAt).TotalMinutes >= 30 && !Program.Playing()) { wallAt = DateTime.Now; NextWallpaper(false); }
        }

        // ------------------------------------------------------------ clipboard history (never written to disk)
        static readonly List<string> clips = new List<string>();
        [DllImport("user32.dll")] static extern uint RegisterClipboardFormat(string f);
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint f);
        static readonly uint fmtExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), fmtNoHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        /// <summary>Called on the UI thread when the clipboard changes. Password managers mark what they copy as
        /// "keep out of clipboard history": that is respected, it never lands here.</summary>
        public static void ClipboardChanged() { ClipboardChanged(0); }
        static void ClipboardChanged(int tries)
        {
            if (File.Exists(Paths.Flag("no-clip-history"))) return;
            try
            {
                if (tries == 0) { Later.Run(60, delegate { Program.UI(delegate { ClipboardChanged(1); }); }); return; }   // let the app that copied finish and let go of the clipboard
                if (tries < 4 && !OpenProbe()) { Later.Run(120, delegate { Program.UI(delegate { ClipboardChanged(tries + 1); }); }); return; }
                ClipStore.Capture();   // 2.6: the full clipboard history (ClipBoard.cs)
            }
            catch { }
        }
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        /// <summary>Is the clipboard free to read right now (another app may still hold it open)?</summary>
        static bool OpenProbe() { if (!OpenClipboard(IntPtr.Zero)) return false; CloseClipboard(); return true; }
        public static List<string> ClipItems() { return ClipStore.Texts(30); }
        public static void ClearClips() { ClipStore.Clear(); Toast("Clipboard history cleared", ""); }

        // ------------------------------------------------------------ timers
        public class TimerItem { public string Label; public DateTime Due; public System.Threading.Timer T; }
        static readonly List<TimerItem> timers = new List<TimerItem>();
        public static List<TimerItem> Timers() { lock (timers) return timers.ToList(); }
        public static string Dur(int s) { return s >= 3600 ? (s / 3600) + "h " + (s % 3600 / 60) + "m" : s >= 60 ? (s / 60) + "m" + (s % 60 > 0 ? " " + (s % 60) + "s" : "") : s + "s"; }
        public static void StartTimer(int secs, string label)
        {
            var it = new TimerItem { Label = label, Due = DateTime.Now.AddSeconds(secs) };
            it.T = new System.Threading.Timer(delegate
            {
                lock (timers) timers.Remove(it);
                Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "⏰  " + label + " is done", Body = Dur(secs) + " timer" }); });
                Fire();
            }, null, secs * 1000, Timeout.Infinite);
            lock (timers) timers.Add(it);
            Toast("Timer started: " + Dur(secs), label == "Timer" ? "Type \"timers\" in the launcher to see or cancel it" : label);
            Fire();
        }
        public static void CancelTimer(TimerItem it) { lock (timers) timers.Remove(it); it.T.Dispose(); Toast(it.Label + " cancelled", ""); Fire(); }

        // ------------------------------------------------------------ Caffeine: keep the PC and screen awake
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        public static volatile bool Caffeine; static Thread cafThread; static readonly ManualResetEvent cafStop = new ManualResetEvent(false);
        public static void ToggleCaffeine()
        {
            Caffeine = !Caffeine;
            if (Caffeine)
            {
                cafStop.Reset();
                cafThread = new Thread(delegate () { SetThreadExecutionState(0x80000000 | 0x1 | 0x2); cafStop.WaitOne(); SetThreadExecutionState(0x80000000); }) { IsBackground = true, Name = "caffeine" };
                cafThread.Start();
            }
            else cafStop.Set();
            Toast(Caffeine ? "Caffeine on" : "Caffeine off", Caffeine ? "The PC and screen stay awake until you turn it off" : "Sleep and screen-off work as usual again");
            Fire();
        }

        // ------------------------------------------------------------ Night Shift: warm screen colors (gamma, per user)
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr hdc, ref RAMP ramp);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDC(string drv, string dev, string o, IntPtr dm);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct RAMP { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] R; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] G; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] B; }
        public static volatile bool NightOn; static volatile bool nightManual; static double warm = 0;
        static void SetGamma(double r, double g, double b)
        {
            var ramp = new RAMP { R = new ushort[256], G = new ushort[256], B = new ushort[256] };
            for (int i = 0; i < 256; i++) { ramp.R[i] = (ushort)Math.Min(65535, i * 256 * r); ramp.G[i] = (ushort)Math.Min(65535, i * 256 * g); ramp.B[i] = (ushort)Math.Min(65535, i * 256 * b); }
            foreach (var s in Screen.AllScreens) { IntPtr dc = CreateDC(s.DeviceName, null, null, IntPtr.Zero); if (dc != IntPtr.Zero) { SetDeviceGammaRamp(dc, ref ramp); DeleteDC(dc); } }
        }
        static void ApplyNight(double k) { SetGamma(1.0, 1.0 - 0.13 * k, 1.0 - 0.30 * k); }   // ~3400 K at full
        // One fader owns the screen's colors. A press only changes where it is heading, so pressing the button over and
        // over turns the fade around smoothly. (Each press used to start its own 2-second fade; several of them then
        // wrote different colors in turn and the screen flickered.)
        static readonly object nightGate = new object();
        static bool fading; static double nightGoal; static int nightPress;
        public static void ToggleNight() { lock (nightGate) SetNight(!NightOn, true); }
        static void SetNight(bool on, bool manual)
        {
            lock (nightGate)
            {
                NightOn = on; nightManual = manual && on; nightGoal = on ? 1 : 0;
                if (!fading)
                {
                    fading = true;
                    new Thread(Fade) { IsBackground = true, Name = "night" }.Start();
                }
            }
            // one note once the pressing stops, not one per press
            if (manual)
            {
                int me = Interlocked.Increment(ref nightPress);
                Later.Run(450, delegate
                {
                    if (me != nightPress) return;
                    bool n = NightOn;
                    Toast(n ? "Night Shift on" : "Night Shift off", n ? "Warmer colors, easier on the eyes at night  \u00b7  Super+Shift+N" : "Normal screen colors");
                });
            }
            Fire();
        }
        /// <summary>Walks the warmth to its goal at a steady speed (2 seconds end to end, like a real sunset; at once with
        /// no-animations), about 30 small steps a second, then ends.</summary>
        static void Fade()
        {
            var sw = Stopwatch.StartNew(); double last = 0; bool instant = Program.NoAnim;
            while (true)
            {
                double now = sw.Elapsed.TotalSeconds, step = instant ? 1 : Math.Min(0.1, now - last) / 2.0; last = now;
                lock (nightGate)
                {
                    warm = warm < nightGoal ? Math.Min(nightGoal, warm + step) : Math.Max(nightGoal, warm - step);
                    try { ApplyNight(warm); } catch (Exception e) { Log.Write("night: " + e.Message); }
                    if (warm == nightGoal) { fading = false; return; }
                }
                Thread.Sleep(30);
            }
        }

        // ------------------------------------------------------------ color picker (Super+Shift+C)
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr hdc, int x, int y);
        public static void PickColor()
        {
            POINT p; if (!W.GetCursorPos(out p)) return;
            IntPtr dc = W.GetDC(IntPtr.Zero); uint c = GetPixel(dc, p.X, p.Y); W.ReleaseDC(IntPtr.Zero, dc);
            int r = (int)(c & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)((c >> 16) & 0xFF);
            string hex = "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");
            var sw = new Bitmap(640, 120); using (var gr = Graphics.FromImage(sw)) gr.Clear(Color.FromArgb(r, g, b));
            Program.UI(delegate
            {
                try { Clipboard.SetText(hex); } catch { }
                Toasts.Show(new Note { App = "Moonlight", Title = "Copied " + hex, Body = "rgb(" + r + ", " + g + ", " + b + ")  ·  the color under the mouse", Image = sw });
            });
        }

        // ------------------------------------------------------------ hot corner: mouse rests in the top-left corner -> launcher
        static volatile bool armed, inCorner;
        /// <summary>From the mouse hook on every move (must stay tiny): only notes that the corner was reached.</summary>
        public static void MouseAt(POINT pt)
        {
            bool at = false;
            // the hook reports a push past the screen edge as a point outside every screen (-35,-35): clamp it in first
            var bs = bounds; bool inside = false; for (int i = 0; i < bs.Length; i++) if (bs[i].Contains(pt.X, pt.Y)) inside = true;
            if (!inside && bs.Length > 0) { int best = 0; long bd = long.MaxValue; for (int i = 0; i < bs.Length; i++) { long dx = Math.Max(Math.Max(bs[i].Left - pt.X, 0), pt.X - bs[i].Right + 1), dy = Math.Max(Math.Max(bs[i].Top - pt.Y, 0), pt.Y - bs[i].Bottom + 1); if (dx * dx + dy * dy < bd) { bd = dx * dx + dy * dy; best = i; } } pt = new POINT(Math.Max(bs[best].Left, Math.Min(bs[best].Right - 1, pt.X)), Math.Max(bs[best].Top, Math.Min(bs[best].Bottom - 1, pt.Y))); }
            var sc = corners; for (int i = 0; i < sc.Length; i++) if (pt.X <= sc[i].X + 1 && pt.Y <= sc[i].Y + 1 && pt.X >= sc[i].X - 1 && pt.Y >= sc[i].Y - 1) at = true;
            if (at && !inCorner && !armed && !Flags.NoHotCorner)
            {
                armed = true;
                Later.Run(260, delegate
                {
                    POINT q; armed = false;
                    if (inCorner && W.GetCursorPos(out q) && !Program.Playing() && (W.GetAsyncKeyState(1) & 0x8000) == 0) Program.Internal("launcher");
                });
            }
            inCorner = at;
        }
        static volatile POINT[] corners = Corners();
        static volatile Rectangle[] bounds = Screen.AllScreens.Select(s => s.Bounds).ToArray();
        public static void ScreensChanged() { corners = Corners(); bounds = Screen.AllScreens.Select(s => s.Bounds).ToArray(); }
        static POINT[] Corners() { return Screen.AllScreens.Select(s => new POINT(s.Bounds.Left, s.Bounds.Top)).ToArray(); }

        // ------------------------------------------------------------ quiet hours (23:00-08:00 when switched on)
        public static bool QuietNow
        {
            get { if (!File.Exists(Paths.Flag("quiet-hours"))) return false; int h = DateTime.Now.Hour; return h >= 23 || h < 8; }
        }

        // ------------------------------------------------------------ wallpapers: next one now (Super+Ctrl+W) / slideshow
        public static void NextWallpaper(bool tell)
        {
            Jobs.Post(delegate
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Wallpapers");
                    if (!Directory.Exists(dir)) return;
                    var files = Directory.GetFiles(dir).Where(f => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" }.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
                    string cur = "";
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) if (k != null) cur = k.GetValue("WallPaper", "") as string ?? "";
                    files.RemoveAll(f => string.Equals(f, cur, StringComparison.OrdinalIgnoreCase));
                    if (files.Count == 0) { if (tell) Toast("No other wallpaper yet", "Save some with the wallpaper finder (Super+Shift+W)"); return; }
                    string pick = files[new Random().Next(files.Count)];
                    Desktop.SetWallpaper(pick);
                    if (tell) Toast("Wallpaper: " + Path.GetFileNameWithoutExtension(pick), "Super+Ctrl+W for another one");
                }
                catch (Exception e) { Log.Write("wallpaper shuffle: " + e.Message); }
            });
        }
    }
}
