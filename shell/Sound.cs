// Moonlight shell: microphone level (0-150 %: above 100 % uses the mic's own boost stage when it has one), the
// per-app volume mixer (Core Audio sessions), and the 25 % snap points every volume control uses (Shift = no snap).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    // ---- Core Audio interfaces (PreserveSig: the int is the HRESULT)
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator2 { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice2 dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice2 { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int a, out IntPtr s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume2
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n); [PreserveSig] int UnregisterControlChangeNotify(IntPtr n); [PreserveSig] int GetChannelCount(out uint c);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx); [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db); [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx); [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float v, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db); [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology { [PreserveSig] int GetConnectorCount(out uint n); [PreserveSig] int GetConnector(uint i, out IConnector c); }
    [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector { [PreserveSig] int GetType_(out int t); [PreserveSig] int GetDataFlow(out int f); [PreserveSig] int ConnectTo(IntPtr c); [PreserveSig] int Disconnect(); [PreserveSig] int IsConnected(out bool b); [PreserveSig] int GetConnectedTo(out IConnector c); }
    [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPart
    {
        [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string n); [PreserveSig] int GetLocalId(out uint id); [PreserveSig] int GetGlobalId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetPartType(out int t); [PreserveSig] int GetSubType(out Guid g); [PreserveSig] int GetControlInterfaceCount(out uint n); [PreserveSig] int GetControlInterface(uint i, out IntPtr c);
        [PreserveSig] int EnumPartsIncoming(out IPartsList l); [PreserveSig] int EnumPartsOutgoing(out IPartsList l); [PreserveSig] int GetTopologyObject(out IntPtr t);
        [PreserveSig] int Activate(int ctx, ref Guid iid, out IntPtr o);
    }
    [ComImport, Guid("6DAA848C-5EB0-45CC-AEA5-998A2CDA1FFB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPartsList { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetPart(uint i, out IPart p); }
    [ComImport, Guid("7FB7B48F-531D-44A2-BCB3-5AD5A134B3DC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioVolumeLevel
    {
        [PreserveSig] int GetChannelCount(out uint n); [PreserveSig] int GetLevelRange(uint ch, out float min, out float max, out float step);
        [PreserveSig] int GetLevel(uint ch, out float db); [PreserveSig] int SetLevel(uint ch, float db, ref Guid ctx); [PreserveSig] int SetLevelUniform(float db, ref Guid ctx);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { [PreserveSig] int GetAudioSessionControl(IntPtr g, int f, out IntPtr c); [PreserveSig] int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr v); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out IAudioSessionControl2 s); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int s); [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string n); [PreserveSig] int SetDisplayName(string n, ref Guid g);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string p); [PreserveSig] int SetIconPath(string p, ref Guid g);
        [PreserveSig] int GetGroupingParam(out Guid g); [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid c);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n); [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s); [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s);
        [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume { [PreserveSig] int SetMasterVolume(float v, ref Guid g); [PreserveSig] int GetMasterVolume(out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }

    /// <summary>One app in the mixer (all of its audio sessions together).</summary>
    public class AppSound { public string Key = "", Name = "", Exe = ""; public int Level; public bool Muted, Active, System; public uint Pid; }

    public static class Snap
    {
        public const int Step = 25;
        /// <summary>Shift held (in the bar, the mixer or anywhere): no snapping.</summary>
        public static bool Fine { get { return (Control.ModifierKeys & Keys.Shift) != 0; } }
        /// <summary>Scroll one notch: to the next 25 % point (Shift: 1 %).</summary>
        public static int Next(int cur, int dir, int max)
        {
            int n = Fine ? cur + dir : dir > 0 ? (cur / Step + 1) * Step : ((cur + Step - 1) / Step - 1) * Step;
            return Math.Max(0, Math.Min(max, n));
        }
        /// <summary>A dragged slider value: the nearest 25 % point (Shift: exact).</summary>
        public static int Drag(double v, int max)
        {
            int n = Fine ? (int)Math.Round(v) : (int)Math.Round(v / Step) * Step;
            return Math.Max(0, Math.Min(max, n));
        }
    }

    public static class Sound
    {
        // microphone
        public static volatile int MicLevel = -1; public static volatile bool MicMuted; public static volatile int MicMax = 100;
        public static volatile string MicName = "";
        public static event Action Changed;
        // apps (filled while the mixer is open)
        public static volatile List<AppSound> Apps = new List<AppSound>();
        public static volatile bool WantApps;

        static Thread th; static readonly AutoResetEvent poke = new AutoResetEvent(false);
        static readonly Queue<Action> todo = new Queue<Action>();
        static IAudioEndpointVolume2 mic; static IAudioVolumeLevel boost; static float bMin, bMax, bStep; static string micId = "";

        public static void Start()
        {
            th = new Thread(Loop); th.SetApartmentState(ApartmentState.MTA); th.IsBackground = true; th.Name = "sound"; th.Start();
        }
        static void Do(Action a) { lock (todo) todo.Enqueue(a); poke.Set(); }
        static void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }
        static IMMDeviceEnumerator2 En() { return (IMMDeviceEnumerator2)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))); }

        static void Loop()
        {
            int n = 0;
            while (true)
            {
                try
                {
                    if (mic == null || n % 6 == 0) { OpenMic(); CheckApo(); }
                    lock (todo) while (todo.Count > 0) { var a = todo.Dequeue(); try { a(); } catch (Exception e) { Log.Write("sound: " + e.Message); } }
                    ReadMic();
                    if (WantApps) ReadApps();
                }
                catch (Exception e) { Log.Write("sound loop: " + e.Message); mic = null; }
                n++;
                poke.WaitOne(WantApps ? 400 : 800);
            }
        }

        // ------------------------------------------------------------ microphone
        static void OpenMic()
        {
            IMMDevice2 dev; if (En().GetDefaultAudioEndpoint(1, 0, out dev) != 0 || dev == null) { mic = null; boost = null; MicLevel = -1; return; }
            string id; dev.GetId(out id);
            if (id == micId && mic != null) return;
            micId = id ?? ""; micGuid = GuidOf(micId); MicBoost = 0;
            Guid iid = typeof(IAudioEndpointVolume2).GUID; object o;
            mic = dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 ? o as IAudioEndpointVolume2 : null;
            boost = FindBoost(dev);
            // the boost may only add 50 % (1.5x = +3.5 dB): a stage that only moves in big steps (often +10 dB) can't
            // do that without being far too loud, so it isn't used
            if (boost != null && bStep > BoostDb + 0.5f) { Log.Write("microphone: boost stage moves in " + bStep + " dB steps, too coarse for +50 %"); boost = null; }
            MicMax = MicApo || boost != null ? 150 : 100;
            MicName = "";
            Log.Write("microphone: " + (boost != null ? "boost stage " + bMin + ".." + bMax + " dB (step " + bStep + "), 0-150 %" : "no boost stage, 0-100 %"));
        }
        /// <summary>Walks the mic's hardware path for a "Microphone Boost" volume stage (many built-in / jack mics have
        /// one, most USB mics don't).</summary>
        static IAudioVolumeLevel FindBoost(IMMDevice2 dev)
        {
            try
            {
                Guid tid = typeof(IDeviceTopology).GUID; object o;
                if (dev.Activate(ref tid, 23, IntPtr.Zero, out o) != 0) return null;
                var topo = (IDeviceTopology)o; IConnector c, other;
                if (topo.GetConnector(0, out c) != 0 || c.GetConnectedTo(out other) != 0 || other == null) return null;
                var seen = new HashSet<string>(); var q = new Queue<IPart>(); q.Enqueue((IPart)other);
                while (q.Count > 0 && seen.Count < 64)
                {
                    var p = q.Dequeue(); string gid; p.GetGlobalId(out gid); if (!seen.Add(gid ?? "")) continue;
                    string name; p.GetName(out name);
                    if ((name ?? "").IndexOf("boost", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Guid vi = typeof(IAudioVolumeLevel).GUID; IntPtr pv;
                        if (p.Activate(23, ref vi, out pv) == 0 && pv != IntPtr.Zero)
                        {
                            var v = (IAudioVolumeLevel)Marshal.GetObjectForIUnknown(pv); Marshal.Release(pv);
                            if (v.GetLevelRange(0, out bMin, out bMax, out bStep) == 0 && bMax > bMin) return v;
                        }
                    }
                    IPartsList l; if (p.EnumPartsIncoming(out l) == 0 && l != null) { uint k; l.GetCount(out k); for (uint i = 0; i < k; i++) { IPart x; if (l.GetPart(i, out x) == 0) q.Enqueue(x); } }
                }
            }
            catch (Exception e) { Log.Write("mic boost: " + e.Message); }
            return null;
        }
        static void ReadMic()
        {
            if (mic == null) { if (MicLevel != -1) { MicLevel = -1; Fire(); } return; }
            float v; bool m;
            // the sound service restarted (driver update, Equalizer APO setup...): this handle is dead, open the mic again
            if (mic.GetMasterVolumeLevelScalar(out v) != 0 || mic.GetMute(out m) != 0) { Log.Write("microphone: connection lost, reconnecting"); mic = null; micId = ""; OpenMic(); if (mic == null) return; if (mic.GetMasterVolumeLevelScalar(out v) != 0 || mic.GetMute(out m) != 0) { mic = null; return; } }
            int lv = (int)Math.Round(v * 100);
            if (MicApo && lv >= 100) { if (MicBoost > 0) lv = 100 + MicBoost; }
            else if (MicApo && MicBoost > 0) { MicBoost = 0; WriteApo(); }   // turned down elsewhere: the boost goes
            else if (boost != null)
            {
                float db; boost.GetLevel(0, out db);
                if (db > bMin + 0.01f) lv = Math.Min(150, 100 + (int)Math.Round((Math.Pow(10, (db - bMin) / 20.0) - 1) * 100));
            }
            if (lv != MicLevel || m != MicMuted) { MicLevel = lv; MicMuted = m; Fire(); }
        }
        static readonly float BoostDb = (float)(20 * Math.Log10(1.5));   // +50 % louder at most
        /// <summary>0-100 % is the mic level; 100-150 % keeps the level at full and raises the boost stage, so that
        /// 150 % is exactly 1.5x as loud (never more).</summary>
        public static void SetMic(int pct)
        {
            Do(delegate
            {
                ReadMic();   // makes sure the connection to the mic is alive first
                if (mic == null) return;
                pct = Math.Max(0, Math.Min(MicMax, pct)); Guid g = Guid.Empty;
                mic.SetMasterVolumeLevelScalar(Math.Min(100, pct) / 100f, ref g);
                if (MicApo) { int extra = Math.Max(0, pct - 100); if (extra != MicBoost) { MicBoost = extra; WriteApo(); } }   // Equalizer APO: exact
                else if (boost != null)
                {
                    float db = pct <= 100 ? bMin : bMin + (float)(20 * Math.Log10(pct / 100.0));
                    if (bStep > 0) db = bMin + (float)Math.Floor((db - bMin) / bStep + 0.001) * bStep;   // round down: never louder than asked
                    boost.SetLevelUniform(Math.Max(bMin, Math.Min(Math.Min(bMax, bMin + BoostDb + 0.01f), db)), ref g);
                }
                if (pct > 0) mic.SetMute(false, ref g);
                ReadMic();
            });
        }
        public static void ToggleMicMute() { Do(delegate { ReadMic(); if (mic == null) return; bool m; mic.GetMute(out m); Guid g = Guid.Empty; mic.SetMute(!m, ref g); ReadMic(); }); }
        public static void StepMic(int dir) { int cur = MicLevel; if (cur < 0) return; SetMic(Snap.Next(cur, dir, MicMax)); }

        // ------------------------------------------------------------ output (master) via the existing Audio class
        /// <summary>The output level as Moonlight shows it: 0-100 % is Windows' volume, 100-150 % adds the boost.</summary>
        public static int MasterPct { get { int l = Audio.Level; return l >= 100 && OutApo ? 100 + OutBoost : l; } }
        public static int MasterMax { get { return OutApo ? 150 : 100; } }
        public static void SetMaster(int pct)
        {
            pct = Math.Max(0, Math.Min(MasterMax, pct));
            int extra = OutApo ? Math.Max(0, pct - 100) : 0;
            Audio.Do(v => { Guid g = Guid.Empty; v.SetMasterVolumeLevelScalar(Math.Min(100, pct) / 100f, ref g); if (pct > 0) v.SetMute(false, ref g); });
            if (extra != OutBoost) { OutBoost = extra; Do(WriteApo); Program.RedrawBars(); }
        }
        public static void StepMaster(int dir) { int cur = MasterPct; if (cur < 0) return; SetMaster(Snap.Next(cur, dir, MasterMax)); }

        // ------------------------------------------------------------ boost above 100 % (Equalizer APO)
        // Windows can't make a device louder than 100 %. With Equalizer APO installed on a device (eapo-setup.ps1, one
        // "Yes"), Moonlight writes a pre-amp of up to +3.52 dB (= 1.5x, 150 %) for it into Equalizer APO's
        // config\moonlight.txt (writable for users, read live by Equalizer APO). Never more than +50 %.
        const string ApoClsid = "EACD2258-FCAC-4FF4-B36D-419E924A6D79";
        public static volatile int OutBoost, MicBoost;    // extra percent above 100, 0-50
        public static volatile bool OutApo, MicApo;       // Equalizer APO is on the default output / mic, and usable
        static string outGuid = "", micGuid = "", lastApo = null;
        static string ApoFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"EqualizerAPO\config\moonlight.txt"); } }
        static string BoostSave { get { return Paths.Flag("boost.txt"); } }
        static string GuidOf(string endpointId) { if (string.IsNullOrEmpty(endpointId)) return ""; int i = endpointId.LastIndexOf('{'); return i >= 0 ? endpointId.Substring(i) : ""; }
        static bool ApoOn(string flow, string guid)
        {
            if (guid == "") return false;
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + flow + @"\" + guid + @"\FxProperties"))
                {
                    if (k == null) return false;
                    foreach (var n in k.GetValueNames())
                    {
                        var v = k.GetValue(n);
                        string s = v as string; if (s == null && v is string[]) s = string.Join(";", (string[])v);
                        if (s != null && s.IndexOf(ApoClsid, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
                }
            }
            catch { }
            return false;
        }
        static bool ApoWritable() { try { if (!File.Exists(ApoFile)) return false; using (new FileStream(ApoFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { } return true; } catch { return false; } }
        static bool boostLoaded;
        static void CheckApo()
        {
            if (!boostLoaded)
            {
                boostLoaded = true;
                try { var p = File.Exists(BoostSave) ? File.ReadAllText(BoostSave).Split(' ') : new string[0]; int a, b; if (p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out b)) { OutBoost = Math.Max(0, Math.Min(50, a)); MicBoost = Math.Max(0, Math.Min(50, b)); } } catch { }
            }
            bool can = ApoWritable();
            string og = ""; try { IMMDevice2 dev; if (En().GetDefaultAudioEndpoint(0, 1, out dev) == 0 && dev != null) { string id; dev.GetId(out id); og = GuidOf(id); } } catch { }
            if (og != outGuid) { if (outGuid != "") OutBoost = 0; outGuid = og; }   // another output: it starts without boost
            bool o = can && ApoOn("Render", outGuid), m = can && ApoOn("Capture", micGuid);
            if (o != OutApo || m != MicApo) { OutApo = o; MicApo = m; MicMax = MicApo || boost != null ? 150 : 100; Log.Write("volume boost (Equalizer APO): output " + (o ? "on" : "off") + ", mic " + (m ? "on" : "off")); Fire(); Program.RedrawBars(); }
            if (!OutApo) OutBoost = 0; if (!MicApo && boost == null) MicBoost = 0;
            if (Audio.Level >= 0 && Audio.Level < 100) OutBoost = 0;   // turned down (keys, another app): the boost goes
            WriteApo();
        }
        static void WriteApo()
        {
            var sb = new StringBuilder("# Moonlight volume boost (100-150 %). Written by Moonlight, read live by Equalizer APO.\r\n");
            Func<int, string> db = extra => (20 * Math.Log10((100 + extra) / 100.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            // Equalizer APO matches every word of a Device pattern inside "name connection GUID": the bare GUID (no braces)
            // matches however it writes it; a Device line that doesn't match switches the lines after it off
            if (OutApo && OutBoost > 0) sb.Append("Device: " + outGuid.Trim('{', '}') + "\r\nPreamp: " + db(OutBoost) + " dB\r\n");
            if (MicApo && MicBoost > 0) sb.Append("Device: " + micGuid.Trim('{', '}') + "\r\nPreamp: " + db(MicBoost) + " dB\r\n");
            string text = sb.ToString();
            if (text == lastApo) return;
            try
            {
                if (OutApo || MicApo || File.Exists(ApoFile)) { if (ApoWritable()) File.WriteAllText(ApoFile, text, Encoding.ASCII); }
                File.WriteAllText(BoostSave, OutBoost + " " + MicBoost);
                lastApo = text;
            }
            catch (Exception e) { Log.Write("volume boost: " + e.Message); }
        }

        // ------------------------------------------------------------ apps
        static IEnumerable<KeyValuePair<IAudioSessionControl2, ISimpleAudioVolume>> Sessions()
        {
            var list = new List<KeyValuePair<IAudioSessionControl2, ISimpleAudioVolume>>();
            IMMDevice2 dev; if (En().GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return list;
            Guid iid = typeof(IAudioSessionManager2).GUID; object o;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return list;
            var mgr = (IAudioSessionManager2)o; IAudioSessionEnumerator en;
            if (mgr.GetSessionEnumerator(out en) != 0 || en == null) return list;
            int n; en.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IAudioSessionControl2 s; if (en.GetSession(i, out s) != 0 || s == null) continue;
                var v = s as ISimpleAudioVolume; if (v != null) list.Add(new KeyValuePair<IAudioSessionControl2, ISimpleAudioVolume>(s, v));
            }
            return list;
        }
        static readonly Dictionary<uint, string[]> procInfo = new Dictionary<uint, string[]>();
        static string KeyOf(IAudioSessionControl2 s, out string name, out string exe, out bool sys, out uint pid)
        {
            s.GetProcessId(out pid); sys = s.IsSystemSoundsSession() == 0; name = ""; exe = "";
            if (sys) { name = "System sounds"; return "system"; }
            string[] info;
            if (!procInfo.TryGetValue(pid, out info))
            {
                string path = W.PathOfPid(pid), nm = "";
                try { if (File.Exists(path)) { var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(path); nm = vi.FileDescription; } } catch { }
                if (string.IsNullOrEmpty(nm) || nm.Length > 40) nm = Path.GetFileNameWithoutExtension(path);
                string dn; s.GetDisplayName(out dn); if (!string.IsNullOrEmpty(dn) && !dn.StartsWith("@")) nm = dn;
                info = new[] { path, string.IsNullOrEmpty(nm) ? "App " + pid : nm }; procInfo[pid] = info;
            }
            exe = info[0]; name = info[1];
            return string.IsNullOrEmpty(exe) ? "pid:" + pid : "exe:" + exe.ToLowerInvariant();
        }
        static void ReadApps()
        {
            var by = new Dictionary<string, AppSound>();
            foreach (var kv in Sessions())
            {
                int state; kv.Key.GetState(out state); if (state == 2) continue;   // expired
                string name, exe; bool sys; uint pid;
                string key = KeyOf(kv.Key, out name, out exe, out sys, out pid);
                if (pid == Program.Pid) continue;
                float v; bool m; kv.Value.GetMasterVolume(out v); kv.Value.GetMute(out m);
                AppSound a;
                if (!by.TryGetValue(key, out a)) { a = new AppSound { Key = key, Name = name, Exe = exe, Level = (int)Math.Round(v * 100), Muted = m, System = sys, Pid = pid }; by[key] = a; }
                if (state == 1) a.Active = true;
            }
            var list = by.Values.OrderBy(x => x.System ? 1 : 0).ThenByDescending(x => x.Active).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            bool changed = list.Count != Apps.Count;
            if (!changed) for (int i = 0; i < list.Count; i++) { var a = list[i]; var b = Apps[i]; if (a.Key != b.Key || a.Level != b.Level || a.Muted != b.Muted || a.Active != b.Active) { changed = true; break; } }
            Apps = list;
            if (changed) Fire();
        }
        public static void Refresh() { poke.Set(); }
        /// <summary>Sets every session of the app (Chrome, Discord... have several) at once.</summary>
        public static void SetApp(string key, int pct, bool? mute)
        {
            Do(delegate
            {
                foreach (var kv in Sessions())
                {
                    string name, exe; bool sys; uint pid;
                    if (KeyOf(kv.Key, out name, out exe, out sys, out pid) != key) continue;
                    Guid g = Guid.Empty;
                    if (pct >= 0) kv.Value.SetMasterVolume(Math.Max(0, Math.Min(100, pct)) / 100f, ref g);
                    if (mute.HasValue) kv.Value.SetMute(mute.Value, ref g);
                    else if (pct > 0) kv.Value.SetMute(false, ref g);
                }
                ReadApps();
            });
        }
    }
}
