// Moonlight shell: CPU / memory / network, volume (Core Audio), now playing (media controls), notifications (WinRT).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;

namespace Moonlight
{
    public static class WinRT
    {
        public static T Wait<T>(IAsyncOperation<T> op, int ms = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (op.Status == AsyncStatus.Started) { if (sw.ElapsedMilliseconds > ms) return default(T); Thread.Sleep(3); }
            return op.Status == AsyncStatus.Completed ? op.GetResults() : default(T);
        }
    }

    public static class Stats
    {
        public static volatile int Cpu, Mem; public static volatile string Net = "ethernet"; // ethernet | wifi | none
        public static event Action Changed;
        public static void Start()
        {
            var t = new Thread(delegate ()
            {
                long pi = 0, pk = 0, pu = 0; int n = 0;
                while (true)
                {
                    try
                    {
                        long i, k, u; W.GetSystemTimes(out i, out k, out u);
                        long di = i - pi, dt = (k - pk) + (u - pu);
                        if (pk != 0 && dt > 0) Cpu = (int)Math.Round(100.0 * (dt - di) / dt);
                        pi = i; pk = k; pu = u;
                        var m = new MEMORYSTATUSEX(); m.dwLength = (uint)Marshal.SizeOf(m); W.GlobalMemoryStatusEx(ref m); Mem = (int)m.dwMemoryLoad;
                        if (n++ % 5 == 0) Net = NetKind();
                        Live.Tick();   // network speed (+ top apps while the bar's cpu/mem pill is hovered)
                        var c = Changed; if (c != null) c();
                    }
                    catch { }
                    Thread.Sleep(2000);
                }
            });
            t.IsBackground = true; t.Name = "stats"; t.Priority = ThreadPriority.BelowNormal; t.Start();
        }
        static string NetKind()
        {
            try
            {
                string best = "none";
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string d = (ni.Description + ni.Name).ToLowerInvariant();
                    if (d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vpn") || d.Contains("bluetooth") || d.Contains("wsl")) continue;
                    if (ni.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) best = "wifi"; else if (best == "none") best = "ethernet";
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) return "ethernet";
                }
                return best;
            }
            catch { return "ethernet"; }
        }
    }

    // ---------------------------------------------------------------- volume
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice { int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr n); int UnregisterControlChangeNotify(IntPtr n); int GetChannelCount(out uint c);
        int SetMasterVolumeLevel(float db, ref Guid ctx); int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        int GetMasterVolumeLevel(out float db); int GetMasterVolumeLevelScalar(out float v);
        int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx); int SetChannelVolumeLevelScalar(uint ch, float v, ref Guid ctx);
        int GetChannelVolumeLevel(uint ch, out float db); int GetChannelVolumeLevelScalar(uint ch, out float v);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx); int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    public static class Audio
    {
        public static volatile int Level = -1; public static volatile bool Muted;
        public static event Action Changed;
        static IAudioEndpointVolume vol; static Thread th;
        static readonly AutoResetEvent poke = new AutoResetEvent(false);
        static readonly Queue<Action<IAudioEndpointVolume>> todo = new Queue<Action<IAudioEndpointVolume>>();

        public static void Start()
        {
            th = new Thread(Loop); th.SetApartmentState(ApartmentState.MTA); th.IsBackground = true; th.Name = "audio"; th.Start();
        }
        static IAudioEndpointVolume Get()
        {
            var en = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            IMMDevice dev; if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return null;
            Guid iid = typeof(IAudioEndpointVolume).GUID; object o;
            dev.Activate(ref iid, 23, IntPtr.Zero, out o);
            return o as IAudioEndpointVolume;
        }
        static void Loop()
        {
            int n = 0;
            while (true)
            {
                try
                {
                    if (vol == null || n++ % 4 == 0) vol = Get();   // follows a new default device (headphones...)
                    lock (todo) while (todo.Count > 0) { var a = todo.Dequeue(); if (vol != null) a(vol); }
                    if (vol != null)
                    {
                        float v; bool m; vol.GetMasterVolumeLevelScalar(out v); vol.GetMute(out m);
                        int lv = (int)Math.Round(v * 100);
                        if (lv != Level || m != Muted) { Level = lv; Muted = m; var c = Changed; if (c != null) c(); }
                    }
                }
                catch { vol = null; }
                poke.WaitOne(700);
            }
        }
        public static void Do(Action<IAudioEndpointVolume> a) { lock (todo) todo.Enqueue(a); poke.Set(); }
        public static void Nudge(int delta)
        {
            Do(v => { float cur; v.GetMasterVolumeLevelScalar(out cur); Guid g = Guid.Empty; v.SetMasterVolumeLevelScalar(Math.Max(0f, Math.Min(1f, cur + delta / 100f)), ref g); if (delta > 0) v.SetMute(false, ref g); });
        }
        public static void ToggleMute() { Do(v => { bool m; v.GetMute(out m); Guid g = Guid.Empty; v.SetMute(!m, ref g); }); }
    }

    // ---------------------------------------------------------------- now playing
    public static class Media
    {
        public static volatile string Title = "", Artist = ""; public static volatile bool Playing, HasSession;
        public static event Action Changed;
        static Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager mgr;
        public static void Start()
        {
            var t = new Thread(delegate ()
            {
                while (true)
                {
                    try { Poll(); } catch { mgr = null; }
                    Thread.Sleep(1500);
                }
            });
            t.IsBackground = true; t.Name = "media"; t.Priority = ThreadPriority.BelowNormal; t.Start();
        }
        static void Poll()
        {
            if (mgr == null) mgr = WinRT.Wait(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            if (mgr == null) return;
            var s = mgr.GetCurrentSession();
            string title = "", artist = ""; bool playing = false;
            if (s != null)
            {
                var p = WinRT.Wait(s.TryGetMediaPropertiesAsync(), 1500);
                if (p != null) { title = p.Title ?? ""; artist = p.Artist ?? ""; }
                var info = s.GetPlaybackInfo();
                playing = info != null && info.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            bool has = s != null && title.Length > 0;
            if (title != Title || artist != Artist || playing != Playing || has != HasSession)
            {
                Title = title; Artist = artist; Playing = playing; HasSession = has;
                var c = Changed; if (c != null) c();
            }
        }
        public static void Control(string what)
        {
            Jobs.Post(delegate
            {
                try
                {
                    var s = mgr == null ? null : mgr.GetCurrentSession(); if (s == null) return;
                    if (what == "toggle") WinRT.Wait(s.TryTogglePlayPauseAsync());
                    else if (what == "next") WinRT.Wait(s.TrySkipNextAsync());
                    else if (what == "prev") WinRT.Wait(s.TrySkipPreviousAsync());
                    Thread.Sleep(150); Poll();
                }
                catch { }
            });
        }
    }

    // ---------------------------------------------------------------- notifications
    public class Note { public uint Id; public string App = "", Title = "", Body = "", Aumid = ""; public DateTime Time = DateTime.Now; public Action Click; public bool Muted; public System.Drawing.Bitmap Image; }

    public static class Notifications
    {
        public static volatile int Count;
        public static event Action<Note> Arrived;
        public static event Action Changed;
        static readonly string[] Muted = { "snipping", "screensketch" };

        public static void Start()
        {
            var t = new Thread(Loop); t.IsBackground = true; t.Name = "notifications"; t.Start();
        }
        static void Loop()
        {
            Windows.UI.Notifications.Management.UserNotificationListener lis = null;
            try
            {
                lis = Windows.UI.Notifications.Management.UserNotificationListener.Current;
                var acc = WinRT.Wait(lis.RequestAccessAsync(), 10000);
                if (acc != Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed) { Log.Write("notification access: " + acc); return; }
            }
            catch (Exception e) { Log.Write("notifications: " + e.Message); return; }
            var cache = new Dictionary<uint, Note>(); bool first = true; DateTime sweep = DateTime.MinValue; string sig = null;
            while (true)
            {
                try
                {
                    if (!Flags.NoToasts && (DateTime.Now - sweep).TotalSeconds > 20) { Banners.Silence(); sweep = DateTime.Now; }
                    if (Flags.NoToasts && sweep != DateTime.MinValue) { Banners.Restore(); sweep = DateTime.MinValue; }
                    var ns = WinRT.Wait(lis.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast));
                    if (ns != null)
                    {
                        var ids = new HashSet<uint>();
                        foreach (var n in ns)
                        {
                            ids.Add(n.Id);
                            if (cache.ContainsKey(n.Id)) continue;
                            var note = Build(n);
                            cache[n.Id] = note;
                            if (first || note == null) continue;
                            if (note.Muted) { if (note.App.ToLowerInvariant().Contains("snip")) { var sn = note; Jobs.Post(delegate { Screenshot(sn); }); } continue; }
                            sweep = DateTime.MinValue;   // a new app may have appeared: silence its Windows banner right away
                            if (!Flags.NoToasts) { var a = Arrived; if (a != null) a(note); }
                        }
                        foreach (var gone in cache.Keys.Where(k => !ids.Contains(k)).ToList()) cache.Remove(gone);
                        first = false;
                        string now = string.Join(",", ids.OrderBy(i => i));
                        if (now != sig)
                        {
                            sig = now;
                            Current = cache.Values.Where(v => v != null).OrderByDescending(v => v.Time).ToList();
                            Count = Current.Count;
                            var c = Changed; if (c != null) c();
                        }
                    }
                }
                catch { }
                Thread.Sleep(600);
            }
        }
        /// <summary>Everything in the notification center right now, newest first.</summary>
        public static volatile List<Note> Current = new List<Note>();

        static Note Build(Windows.UI.Notifications.UserNotification n)
        {
            string app = "", aumid = "";
            try { app = n.AppInfo.DisplayInfo.DisplayName; } catch { }
            try { aumid = n.AppInfo.AppUserModelId; } catch { }
            var texts = new List<string>();
            try
            {
                var b = n.Notification.Visual.GetBinding(Windows.UI.Notifications.KnownNotificationBindings.ToastGeneric);
                if (b != null) foreach (var x in b.GetTextElements()) { string t0 = Clean(x.Text); if (t0.Length > 0) texts.Add(t0); }
            }
            catch { }
            if (texts.Count == 0) return null;
            DateTime t = DateTime.Now; try { t = n.CreationTime.LocalDateTime; } catch { }
            string la = (app ?? "").Replace(" ", "").ToLowerInvariant();
            return new Note { Id = n.Id, App = string.IsNullOrEmpty(app) ? "Notification" : app, Aumid = aumid ?? "", Time = t,
                Title = texts[0], Body = string.Join("\n", texts.Skip(1)), Muted = Muted.Any(m => la.Contains(m)) };
        }
        /// <summary>Notification text as people read it: no invisible direction marks or control codes, no emoji
        /// (the UI font has none, they draw as boxes), no chat markdown like **bold**.</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
                if (char.IsSurrogate(c)) continue;
                if (c == '\n') { sb.Append(c); continue; }
                if (char.IsControl(c)) { sb.Append(' '); continue; }
                var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == System.Globalization.UnicodeCategory.Format || c == '\uFE0F' || c == '\uFE0E' || (c >= '\u2600' && c <= '\u27BF')) continue;
                sb.Append(c);
            }
            string r = sb.ToString().Replace("**", "").Replace("__", "").Replace("~~", "").Replace("`", "");
            while (r.Contains("  ")) r = r.Replace("  ", " ");
            return r.Trim();
        }
        /// <summary>The Snipping Tool took a screenshot: show it as a Moonlight toast with a preview. Click opens the
        /// saved file (Pictures\Screenshots), or the snip itself when auto-save is off.</summary>
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint f);
        static DateTime lastShot = DateTime.MinValue;
        /// <summary>Clipboard changed (event, no polling): a picture put there by the Snipping Tool / screen clip
        /// overlay, or by Print Screen (no owner), is a screenshot.</summary>
        public static void ClipboardChanged()
        {
            try
            {
                if (ClipStore.OwnChange) return;   // Moonlight's clipboard pasting a picture back is not a screenshot
                if (!IsClipboardFormatAvailable(2) && !IsClipboardFormatAvailable(8)) return;   // CF_BITMAP / CF_DIB
                IntPtr o = GetClipboardOwner(); string exe = o == IntPtr.Zero ? "" : W.Exe(o);
                bool shot = exe == "" || exe.Contains("snipping") || exe.Contains("screenclipping") || exe.Contains("screensketch");
                if (!shot || (DateTime.Now - lastShot).TotalSeconds < 2) return;
                lastShot = DateTime.Now;
                Jobs.Post(delegate { Screenshot(null); });
            }
            catch { }
        }
        static void Screenshot(Note snip)
        {
            if (snip != null) { if ((DateTime.Now - lastShot).TotalSeconds < 3) return; lastShot = DateTime.Now; }
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"), file = null;
            for (int i = 0; i < 15 && file == null; i++)
            {
                try
                {
                    if (Directory.Exists(dir))
                        file = new DirectoryInfo(dir).GetFiles("*.png").Where(f => (DateTime.Now - f.LastWriteTime).TotalSeconds < 10)
                            .OrderByDescending(f => f.LastWriteTime).Select(f => f.FullName).FirstOrDefault();
                }
                catch { }
                if (file == null) System.Threading.Thread.Sleep(100);
            }
            System.Drawing.Bitmap thumb = null;
            try
            {
                System.Drawing.Image src = null;
                if (file != null) { using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) src = System.Drawing.Image.FromStream(fs); }
                else Program.UIWait(delegate { try { if (System.Windows.Forms.Clipboard.ContainsImage()) src = System.Windows.Forms.Clipboard.GetImage(); } catch { } });
                if (src != null) { thumb = Thumb(src, 640, 360); src.Dispose(); }
            }
            catch { }
            string f0 = file;
            var n = new Note { App = "Screenshot", Title = "Screenshot taken", Body = f0 != null ? "Copied to the clipboard and saved to Pictures\\Screenshots" : "Copied to the clipboard", Image = thumb,
                Click = delegate { if (f0 != null) Run.Shell(f0, ""); else Run.Shell("ms-screenclip:edit", ""); } };
            var a = Arrived; if (a != null) a(n);
        }
        static System.Drawing.Bitmap Thumb(System.Drawing.Image src, int maxW, int maxH)
        {
            double k = Math.Min(1.0, Math.Min(maxW / (double)src.Width, maxH / (double)src.Height));
            int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
            var b = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = System.Drawing.Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(src, 0, 0, w, h); }
            return b;
        }
        public static void Remove(uint id)
        {
            Jobs.Post(delegate { try { Windows.UI.Notifications.Management.UserNotificationListener.Current.RemoveNotification(id); } catch { } });
        }
        /// <summary>Open the app a notification came from.</summary>
        public static void Open(Note n)
        {
            if (n.Click != null) { try { n.Click(); } catch { } return; }
            if (!string.IsNullOrEmpty(n.Aumid)) Run.Shell("shell:AppsFolder\\" + n.Aumid, "");
        }
        public static void ClearAll()
        {
            // ClearNotifications() is a silent no-op for a non-packaged app: remove them one by one instead
            var gone = Current; Current = new List<Note>(); Count = 0; var c = Changed; if (c != null) c();
            Jobs.Post(delegate
            {
                var lis = Windows.UI.Notifications.Management.UserNotificationListener.Current;
                try { lis.ClearNotifications(); } catch { }
                foreach (var n in gone) try { lis.RemoveNotification(n.Id); } catch { }
                try
                {
                    var ns = WinRT.Wait(lis.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast));
                    if (ns != null) foreach (var n in ns) try { lis.RemoveNotification(n.Id); } catch { }
                }
                catch { }
            });
        }
    }

    /// <summary>Windows' own pop-up banners are switched off per app (they still land in the notification center)
    /// while Moonlight shows its own toasts, and put back exactly as they were otherwise.</summary>
    public static class Banners
    {
        const string NSET = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
        static readonly string File_ = System.IO.Path.Combine(Paths.Root, "banners.json");
        public static void Silence()
        {
            var done = new HashSet<string>();
            try { if (System.IO.File.Exists(File_)) foreach (var o in Json.List(Json.Parse(System.IO.File.ReadAllText(File_)))) done.Add(o.ToString()); } catch { }
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(NSET))
            {
                if (k == null) return;
                foreach (string app in k.GetSubKeyNames())
                {
                    using (var a = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(NSET + "\\" + app))
                    {
                        object cur = a.GetValue("ShowBanner");
                        if (cur == null || Convert.ToInt32(cur) != 0) { a.SetValue("ShowBanner", 0, Microsoft.Win32.RegistryValueKind.DWord); done.Add(app); }
                    }
                }
            }
            try { System.IO.File.WriteAllText(File_, Json.Write(done.ToList())); } catch { }
        }
        public static void Restore()
        {
            try
            {
                if (!System.IO.File.Exists(File_)) return;
                foreach (var o in Json.List(Json.Parse(System.IO.File.ReadAllText(File_))))
                    using (var a = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(NSET + "\\" + o, true))
                        if (a != null) a.DeleteValue("ShowBanner", false);
                System.IO.File.Delete(File_);
            }
            catch { }
        }
    }
}
