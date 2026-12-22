// Moonlight shell: Moonlight Ad Block and Moonlight VPN. The shell only writes what you want into net.json and asks
// the elevated Moonlight Net helper (scheduled task \Moonlight\Net, set up once with one "Yes") to apply it; the
// helper reports back in net-state.json. The first time, without the task, the one-time setup is offered.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Moonlight
{
    public static class Net
    {
        static readonly string WantFile = Paths.Flag("net.json"), StateFile = Paths.Flag("net-state.json");
        static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Moonlight Net");
        public static event Action Changed;
        public static volatile bool Busy;              // the helper is applying a change
        public static volatile string Error = "";
        public static volatile bool Connecting;          // a country exit (Tor) is still connecting
        static object want;                            // parsed net.json
        static readonly object gate = new object();

        public static void Start()
        {
            Load();
            // after a restart: bring the VPN back if it was on (DNS settings survive reboots by themselves)
            if (VpnWanted && Ready) Later.Run(8000, Apply);
            var t = new Thread(Watch) { IsBackground = true, Name = "net" }; t.Start();
        }
        static void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }

        // ------------------------------------------------------------ what you want
        static void Load() { lock (gate) { try { want = File.Exists(WantFile) ? Json.Parse(File.ReadAllText(WantFile)) : null; } catch { want = null; } } }
        static bool B(string k) { lock (gate) { var v = Json.Get(want, k); return v is bool && (bool)v; } }
        public static bool AdblockWanted { get { return B("adblock"); } }
        public static bool VpnWanted { get { return B("vpn"); } }
        public static string Country { get { lock (gate) return Json.Str(want, "country"); } }
        public static List<KeyValuePair<string, string>> AppRules
        {
            get
            {
                var o = new List<KeyValuePair<string, string>>();
                lock (gate) foreach (var a in Json.List(want, "apps")) o.Add(new KeyValuePair<string, string>(Json.Str(a, "exe"), Json.Str(a, "country")));
                return o;
            }
        }
        static void Save(Action<Dictionary<string, object>> change)
        {
            lock (gate)
            {
                var d = new Dictionary<string, object>();
                var cur = want as IDictionary<string, object>; if (cur != null) foreach (var kv in cur) d[kv.Key] = kv.Value;
                change(d);
                File.WriteAllText(WantFile, Json.Write(d)); want = Json.Parse(File.ReadAllText(WantFile));
            }
        }

        // ------------------------------------------------------------ what is really on (from the helper)
        public static bool AdblockOn { get { return StateBool("adblock"); } }
        public static bool VpnOn { get { return StateBool("vpn") && StateBool("dpi"); } }
        static object state; static DateTime stateTime;
        static bool StateBool(string k) { var v = Json.Get(state, k); return v is bool && (bool)v; }
        public static List<string> Countries { get { return Json.List(state, "countries").Cast<object>().Select(x => x.ToString()).ToList(); } }
        static void ReadState()
        {
            try
            {
                if (!File.Exists(StateFile)) return;
                var t = File.GetLastWriteTime(StateFile); if (t == stateTime) return;
                stateTime = t; state = Json.Parse(File.ReadAllText(StateFile));
                Error = Json.Get(state, "ok") is bool && !(bool)Json.Get(state, "ok") ? Json.Str(state, "error") : "";
                Fire();
            }
            catch { }
        }
        /// <summary>How far Tor got connecting to the network for a country ("Bootstrapped 45%" in its log), -1 unknown.</summary>
        public static int TorProgress(string cc)
        {
            try
            {
                string f = Path.Combine(Data, "tor-" + cc + ".log"); if (!File.Exists(f)) return -1;
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s))
                {
                    var m = Regex.Matches(r.ReadToEnd(), @"Bootstrapped (\d+)%");
                    return m.Count == 0 ? 0 : int.Parse(m[m.Count - 1].Groups[1].Value);
                }
            }
            catch { return -1; }
        }
        static void Watch()
        {
            while (true)
            {
                ReadState();
                // while a country exit is starting, keep the bar's "connecting" up to date
                bool conn = VpnOn && Countries.Any(c => { int p = TorProgress(c); return p >= 0 && p < 100; });
                if (conn || conn != Connecting) { Connecting = conn; Fire(); }
                Thread.Sleep(Busy || VpnOn ? 700 : 3000);
            }
        }

        // ------------------------------------------------------------ actions
        static string PF { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Moonlight Net"); } }
        /// <summary>Set up, and the copy in Program Files is the same as this Moonlight's (a Moonlight update with a newer
        /// helper or newer tools runs the one-time setup again: one more "Yes").</summary>
        public static bool Ready
        {
            get
            {
                string pf = Path.Combine(PF, "moonlight-net.exe"), mine = Path.Combine(Paths.App, @"bin\moonlight-net.exe");
                if (!File.Exists(pf) || !TaskExists()) return false;
                if (File.Exists(mine) && (FileVersionInfo.GetVersionInfo(mine).FileVersion ?? "") != (FileVersionInfo.GetVersionInfo(pf).FileVersion ?? "")) return false;   // helper's own version number
                string tools = Path.Combine(Paths.Root, @"bin\net");
                if (Directory.Exists(tools))
                    foreach (var v in Directory.GetFiles(tools, "*.version"))
                    {
                        string o = Path.Combine(PF, Path.GetFileName(v));
                        if (File.Exists(o) && File.ReadAllText(o).Trim() != File.ReadAllText(v).Trim()) return false;   // only a version it knows can be "older"
                    }
                return true;
            }
        }
        static bool? taskCache;
        static bool TaskExists()
        {
            if (taskCache == true) return true;
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", "/query /tn \"\\Moonlight\\Net\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                var p = Process.Start(psi); p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
                taskCache = p.ExitCode == 0; return taskCache.Value;
            }
            catch { return false; }
        }
        /// <summary>Settings wrote net.json: take it and apply it.</summary>
        public static void Reload() { Load(); Fire(); Apply(); }
        public static void ToggleAdblock() { Save(d => d["adblock"] = !AdblockWanted); Apply(); }
        public static void ToggleVpn() { Save(d => d["vpn"] = !VpnWanted); Apply(); }
        public static void SetCountry(string cc) { Save(d => d["country"] = cc ?? ""); if (VpnWanted) Apply(); }
        public static void SetAppRules(List<KeyValuePair<string, string>> rules)
        {
            Save(d => d["apps"] = rules.Select(r => (object)new Dictionary<string, object> { { "exe", r.Key }, { "country", r.Value } }).ToList());
            if (VpnWanted) Apply();
        }
        /// <summary>Hands the change to the helper (no prompt). Without the helper yet: its one-time setup (one "Yes").</summary>
        public static void Apply()
        {
            Jobs.Post(delegate
            {
                Busy = true; Error = ""; Fire();
                try
                {
                    var before = File.Exists(StateFile) ? File.GetLastWriteTime(StateFile) : DateTime.MinValue;
                    if (!Ready)
                    {
                        string setup = Path.Combine(Paths.App, "net-setup.ps1");
                        Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "One-time setup for Ad Block + VPN", Body = "Windows asks once for permission (DNS and the network driver need it). After that the buttons switch instantly." }); });
                        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + setup + "\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                        try { Process.Start(psi).WaitForExit(120000); } catch (System.ComponentModel.Win32Exception) { Error = "Setup was cancelled. Click the button again to retry."; return; }
                        taskCache = null;
                        if (!Ready) { Error = "Setup didn't finish (see net-setup.log)."; return; }
                    }
                    else
                    {
                        var psi = new ProcessStartInfo("schtasks.exe", "/run /tn \"\\Moonlight\\Net\"") { UseShellExecute = false, CreateNoWindow = true };
                        Process.Start(psi).WaitForExit(10000);
                    }
                    for (int i = 0; i < 60; i++) { Thread.Sleep(250); if (File.Exists(StateFile) && File.GetLastWriteTime(StateFile) > before) break; }
                    ReadState();
                    string what = "";
                    if (AdblockWanted != AdblockOn || VpnWanted != VpnOn) what = Error != "" ? Error : "didn't take effect";
                    if (what != "") Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "Moonlight Net: " + what, Body = "Details: %LOCALAPPDATA%\\Moonlight\\net-state.json" }); });
                }
                catch (Exception e) { Error = e.Message; Log.Write("net: " + e.Message); }
                finally { Busy = false; Fire(); }
            });
        }

        // ------------------------------------------------------------ for the bar's hover text
        public static string VpnTip()
        {
            if (Busy) return "Moonlight VPN: switching ...";
            if (!VpnOn) return "Moonlight VPN: off\nClick: on (gets past blocked sites)  ·  right-click: countries & apps";
            var cs = Countries; string s = "Moonlight VPN: on\nGetting past blocking for every app";
            if (Country != "") s += "\nEverything goes out from " + CountryName(Country) + Progress(Country);
            foreach (var r in AppRules) if (r.Value != "" && r.Value != "direct") s += "\n" + r.Key + ": " + CountryName(r.Value) + Progress(r.Value);
            return s + "\nRoblox always stays on your own connection\nClick: off  ·  right-click: countries & apps";
        }
        static string Progress(string cc) { int p = TorProgress(cc); return p >= 0 && p < 100 ? "  (connecting " + p + " %)" : ""; }
        public static string AdblockTip()
        {
            if (Busy) return "Moonlight Ad Block: switching ...";
            return AdblockOn ? "Moonlight Ad Block: on\nAds and trackers blocked in every app (encrypted DNS)\nClick: off (for sites that need ads)"
                             : "Moonlight Ad Block: off\nClick: block ads and trackers everywhere";
        }
        public static readonly string[][] CountryList =
        {
            new[] { "us", "United States" }, new[] { "ca", "Canada" }, new[] { "gb", "United Kingdom" }, new[] { "de", "Germany" }, new[] { "nl", "Netherlands" },
            new[] { "fr", "France" }, new[] { "ch", "Switzerland" }, new[] { "se", "Sweden" }, new[] { "no", "Norway" }, new[] { "fi", "Finland" },
            new[] { "at", "Austria" }, new[] { "pl", "Poland" }, new[] { "ro", "Romania" }, new[] { "lu", "Luxembourg" }, new[] { "is", "Iceland" },
            new[] { "jp", "Japan" }, new[] { "sg", "Singapore" }, new[] { "au", "Australia" }, new[] { "br", "Brazil" }, new[] { "in", "India" },
        };
        public static string CountryName(string cc) { foreach (var c in CountryList) if (c[0] == cc) return c[1]; return cc.ToUpperInvariant(); }
    }
}
