// Moonlight Net helper: moonlight-net.exe apply | off
// Runs elevated through the "\Moonlight\Net" scheduled task (registered once by net-setup.ps1), so the bar's
// Moonlight Ad Block / Moonlight VPN buttons never show a "Yes" prompt. It lives in Program Files with its tools,
// reads what the user wants from %LOCALAPPDATA%\Moonlight\net.json (only fixed choices: on/off, two-letter
// country codes, .exe names) and writes what it did to net-state.json.
//   Ad Block : encrypted DNS through AdGuard (blocks ads + trackers in every app)
//   VPN      : GoodbyeDPI (gets past DPI blocking of sites) + optional country exits through Tor, per app,
//              routed by sing-box. Roblox is always left on the normal connection.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyFileVersion("1.2.0")]   // bump when this file changes: Moonlight then re-runs the one-time setup

static class NetHelper
{
    static readonly string Bin = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Moonlight Net");
    static readonly string User = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moonlight");
    static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
    static readonly StringBuilder log = new StringBuilder();
    static readonly string[] AlwaysDirect = { "RobloxPlayerBeta.exe", "RobloxStudioBeta.exe", "RobloxPlayerLauncher.exe", "RobloxCrashHandler.exe", "tor.exe", "sing-box.exe", "goodbyedpi.exe" };

    static int Main(string[] args)
    {
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "apply";
        var state = new Dictionary<string, object>();
        try
        {
            Directory.CreateDirectory(Data);
            var want = Load();
            bool adblock = Bool(want, "adblock"), vpn = Bool(want, "vpn");
            if (cmd == "off") { adblock = false; vpn = false; }
            string country = Code(Str(want, "country"));
            var apps = new List<KeyValuePair<string, string>>();
            object al; if (want.TryGetValue("apps", out al) && al is System.Collections.IList)
                foreach (var o in (System.Collections.IList)al)
                {
                    var d = o as Dictionary<string, object>; if (d == null) continue;
                    string exe = Exe(Str(d, "exe")), c = Str(d, "country").ToLowerInvariant();
                    if (exe == null) continue;
                    if (c != "direct") c = Code(c); if (c == "") continue;
                    apps.Add(new KeyValuePair<string, string>(exe, c));
                }

            // ---- DNS
            string dns = adblock ? "adblock" : vpn ? "cloudflare" : "auto";
            Dns(dns);
            Hosts(adblock);   // the few ad / tracker names the DNS filter lets through
            state["dns"] = dns;

            // ---- anti-DPI
            if (vpn) Ensure("goodbyedpi", Path.Combine(Bin, @"goodbyedpi\goodbyedpi.exe"), "-9", null);
            else Kill("goodbyedpi");
            state["dpi"] = Running("goodbyedpi");

            // ---- country exits (Tor) + per-app routing (sing-box)
            var countries = new List<string>();
            if (vpn) { if (country != "") countries.Add(country); foreach (var a in apps) if (a.Value != "direct" && !countries.Contains(a.Value)) countries.Add(a.Value); }
            var ports = new Dictionary<string, object>();
            for (int i = 0; i < countries.Count; i++) ports[countries[i]] = 9161 + i;
            StopTorsExcept(countries);
            foreach (var c in countries) Tor(c, (int)ports[c]);
            // the virtual adapter's mode and packet size (tunable from net.json, only these values are accepted)
            string stack = Str(want, "tun_stack"); if (stack != "gvisor" && stack != "mixed") stack = "system";
            int mtu; if (!int.TryParse(Str(want, "tun_mtu"), out mtu) || mtu < 1280 || mtu > 9000) mtu = 1500;
            if (countries.Count > 0) Tunnel(country, apps, ports, adblock, stack, mtu);
            else Kill("sing-box");
            state["countries"] = countries; state["ports"] = ports;
            state["tunnel"] = Running("sing-box");
            state["adblock"] = adblock; state["vpn"] = vpn; state["ok"] = true;
        }
        catch (Exception e) { state["ok"] = false; state["error"] = e.Message; log.AppendLine("ERROR " + e); }
        state["time"] = DateTime.Now.ToString("s");
        state["log"] = log.ToString();
        try { Directory.CreateDirectory(User); File.WriteAllText(Path.Combine(User, "net-state.json"), Js.Serialize(state)); } catch { }
        return state.ContainsKey("ok") && (bool)state["ok"] ? 0 : 1;
    }

    // ------------------------------------------------------------ input (validated: nothing free-form reaches a command line)
    static Dictionary<string, object> Load()
    {
        try { return Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(User, "net.json"))) ?? new Dictionary<string, object>(); }
        catch { return new Dictionary<string, object>(); }
    }
    static bool Bool(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
    static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
    static string Code(string c) { c = (c ?? "").Trim().ToLowerInvariant(); return Regex.IsMatch(c, "^[a-z]{2}$") ? c : ""; }
    static string Exe(string e) { e = (e ?? "").Trim(); return Regex.IsMatch(e, @"^[\w .()+-]{1,80}\.exe$", RegexOptions.IgnoreCase) ? e : null; }

    // ------------------------------------------------------------ processes
    static string Run(string exe, string args, int ms = 15000)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(ms);
            log.AppendLine("> " + Path.GetFileName(exe) + " " + args + (o.Trim().Length > 0 ? "  : " + o.Trim().Replace("\r\n", " | ") : ""));
            return o;
        }
    }
    static IEnumerable<Process> Ours(string name)
    {
        foreach (var p in Process.GetProcessesByName(name))
        {
            string f = ""; try { f = p.MainModule.FileName; } catch { }
            if (f.StartsWith(Bin, StringComparison.OrdinalIgnoreCase)) yield return p;
        }
    }
    static bool Running(string name) { return Ours(name).Any(); }
    static void Kill(string name) { foreach (var p in Ours(name)) try { p.Kill(); p.WaitForExit(3000); log.AppendLine("stopped " + name + " " + p.Id); } catch { } }
    static void Ensure(string name, string exe, string args, string workDir)
    {
        if (Running(name)) return;
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir ?? Path.GetDirectoryName(exe) };
        var p = Process.Start(psi);
        log.AppendLine("started " + name + " " + p.Id);
        Thread.Sleep(600);
        if (p.HasExited) throw new Exception(name + " quit right away (code " + p.ExitCode + ")");
    }

    // ------------------------------------------------------------ DNS
    // Ad Block: ControlD's free "ads & trackers" filter (no account). Measured on the d3ward ad block test: 98 % blocked
    // (AdGuard DNS: 82 %), and nothing everyday broken (Roblox, Discord, YouTube, Steam, sign-ins...).
    static readonly string[] AdGuard = { "76.76.2.2", "76.76.10.2" }, AdGuard6 = { "2606:1a40::2", "2606:1a40:1::2" };
    const string BlockDoh = "https://freedns.controld.com/p2";
    static readonly string[] Cloud = { "1.1.1.1", "1.0.0.1" }, Cloud6 = { "2606:4700:4700::1111", "2606:4700:4700::1001" };
    /// <summary>A small, clearly marked section of the hosts file for ad / tracker names the DNS filter misses. Only the
    /// lines between the markers are ever touched; Ad Block off removes the section again.</summary>
    static readonly string[] HostsExtra = { "ad.doubleclick.net", "browser.sentry-cdn.com" };
    static void Hosts(bool on)
    {
        string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        const string begin = "# >>> Moonlight Ad Block (added and removed by Moonlight) >>>", end = "# <<< Moonlight Ad Block <<<";
        try
        {
            string text = File.Exists(f) ? File.ReadAllText(f) : "";
            int a = text.IndexOf(begin), b = text.IndexOf(end);
            string rest = a >= 0 && b > a ? text.Remove(a, b + end.Length - a).TrimEnd('\r', '\n') : text.TrimEnd('\r', '\n');
            string next = rest;
            if (on)
            {
                var sb = new StringBuilder(); sb.Append("\r\n\r\n" + begin + "\r\n");
                foreach (var h in HostsExtra) sb.Append("0.0.0.0 " + h + "\r\n");
                sb.Append(end + "\r\n"); next = rest + sb;
            }
            else next = rest + "\r\n";
            if (next != text) { File.WriteAllText(f, next, Encoding.ASCII); log.AppendLine("hosts: Moonlight section " + (on ? "set" : "removed")); }
        }
        catch (Exception e) { log.AppendLine("hosts: " + e.Message); }
    }
    static void Dns(string mode)
    {
        string mark = Path.Combine(Data, "dns-mode.txt"), was = File.Exists(mark) ? File.ReadAllText(mark).Trim() : "";
        // every real network card, plugged in or not (so plugging in the cable or joining Wi-Fi later is covered too)
        var real = new[] { NetworkInterfaceType.Ethernet, NetworkInterfaceType.Wireless80211, NetworkInterfaceType.GigabitEthernet, NetworkInterfaceType.FastEthernetT, NetworkInterfaceType.FastEthernetFx, NetworkInterfaceType.Ethernet3Megabit };
        string[] virt = { "Moonlight", "sing-box", "Wintun", "vEthernet", "Hyper-V", "VirtualBox", "VMware", "Bluetooth", "TAP-", "WireGuard", "Loopback" };
        var nics = NetworkInterface.GetAllNetworkInterfaces().Where(n => real.Contains(n.NetworkInterfaceType)
            && !virt.Any(v => n.Name.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0 || n.Description.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0)).Select(n => n.Name).ToList();
        string[] v4 = mode == "adblock" ? AdGuard : Cloud, v6 = mode == "adblock" ? AdGuard6 : Cloud6;
        string tpl = mode == "adblock" ? BlockDoh : "https://cloudflare-dns.com/dns-query";
        if (mode != "auto")
            foreach (var ip in v4.Concat(v6))
            {
                // Windows encrypts lookups to these servers (DNS over HTTPS), so the network can't read or rewrite them
                string o = Run("netsh", "dns add encryption server=" + ip + " dohtemplate=" + tpl + " autoupgrade=yes udpfallback=no");
                if (o.IndexOf("already", StringComparison.OrdinalIgnoreCase) >= 0 || o.IndexOf("exists", StringComparison.OrdinalIgnoreCase) >= 0)
                    Run("netsh", "dns set encryption server=" + ip + " dohtemplate=" + tpl + " autoupgrade=yes udpfallback=no");
            }
        foreach (var n in nics)
        {
            string q = "\"" + n + "\"";
            if (mode == "auto")
            {
                Run("netsh", "interface ipv4 set dnsservers name=" + q + " source=dhcp");
                Run("netsh", "interface ipv6 set dnsservers name=" + q + " source=dhcp");
                continue;
            }
            Run("netsh", "interface ipv4 set dnsservers name=" + q + " source=static address=" + v4[0] + " register=primary validate=no");
            Run("netsh", "interface ipv4 add dnsservers name=" + q + " address=" + v4[1] + " index=2 validate=no");
            Run("netsh", "interface ipv6 set dnsservers name=" + q + " source=static address=" + v6[0] + " register=primary validate=no");
            Run("netsh", "interface ipv6 add dnsservers name=" + q + " address=" + v6[1] + " index=2 validate=no");
        }
        Run("ipconfig", "/flushdns");
        File.WriteAllText(mark, mode);
        log.AppendLine("dns: " + was + " -> " + mode + " on " + string.Join(", ", nics));
    }

    // ------------------------------------------------------------ Tor (one small instance per country in use)
    static void StopTorsExcept(List<string> keep)
    {
        foreach (var p in Ours("tor"))
        {
            string cc = ""; try { foreach (var f in Directory.GetFiles(Data, "tor-*.pid")) if (File.ReadAllText(f).Trim() == p.Id.ToString()) cc = Path.GetFileNameWithoutExtension(f).Substring(4); } catch { }
            if (cc == "" || !keep.Contains(cc)) { try { p.Kill(); log.AppendLine("stopped tor " + cc); } catch { } }
        }
    }
    static void Tor(string cc, int port)
    {
        string dir = Path.Combine(Data, "tor-" + cc), rc = Path.Combine(Data, "torrc-" + cc), pidf = Path.Combine(Data, "tor-" + cc + ".pid");
        Directory.CreateDirectory(dir);
        string geo = Path.Combine(Bin, @"tor-data\tor\geoip"), geo6 = Path.Combine(Bin, @"tor-data\tor\geoip6");
        string conf = "SocksPort 127.0.0.1:" + port + "\nDataDirectory " + dir + "\nExitNodes {" + cc + "}\nStrictNodes 1\nClientOnly 1\nAvoidDiskWrites 1\n"
            + (File.Exists(geo) ? "GeoIPFile " + geo + "\nGeoIPv6File " + geo6 + "\n" : "") + "Log notice file " + Path.Combine(Data, "tor-" + cc + ".log") + "\n";
        bool same = File.Exists(rc) && File.ReadAllText(rc) == conf;
        int pid; bool alive = File.Exists(pidf) && int.TryParse(File.ReadAllText(pidf).Trim(), out pid) && Ours("tor").Any(p => p.Id == pid);
        if (same && alive) return;
        if (alive) foreach (var p in Ours("tor")) if (p.Id.ToString() == File.ReadAllText(pidf).Trim()) try { p.Kill(); p.WaitForExit(3000); } catch { }
        File.WriteAllText(rc, conf);
        try { File.Delete(Path.Combine(Data, "tor-" + cc + ".log")); } catch { }
        var psi = new ProcessStartInfo(Path.Combine(Bin, @"tor\tor.exe"), "-f \"" + rc + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.Combine(Bin, "tor") };
        var t = Process.Start(psi); File.WriteAllText(pidf, t.Id.ToString());
        log.AppendLine("started tor " + cc + " on " + port + " (pid " + t.Id + ")");
    }

    // ------------------------------------------------------------ sing-box: which app goes where
    static void Tunnel(string country, List<KeyValuePair<string, string>> apps, Dictionary<string, object> ports, bool adblock, string stack, int mtu)
    {
        var outbounds = new List<object> { new Dictionary<string, object> { { "type", "direct" }, { "tag", "direct" } } };
        foreach (var kv in ports)
            outbounds.Add(new Dictionary<string, object> { { "type", "socks" }, { "tag", "tor-" + kv.Key }, { "server", "127.0.0.1" }, { "server_port", kv.Value }, { "version", "5" } });
        var rules = new List<object>
        {
            new Dictionary<string, object> { { "action", "sniff" } },
            new Dictionary<string, object> { { "protocol", "dns" }, { "action", "hijack-dns" } },
            new Dictionary<string, object> { { "process_name", AlwaysDirect }, { "outbound", "direct" } },
            new Dictionary<string, object> { { "ip_is_private", true }, { "outbound", "direct" } },
        };
        var torApps = new List<string>();
        foreach (var g in apps.GroupBy(a => a.Value))
        {
            var names = g.Select(a => a.Key).ToArray();
            if (g.Key != "direct") torApps.AddRange(names);
            rules.Add(new Dictionary<string, object> { { "process_name", names }, { "outbound", g.Key == "direct" ? "direct" : "tor-" + g.Key } });
        }
        // Tor carries TCP only: refuse UDP (QUIC) for apps that go through it, so they switch to TCP right away
        if (torApps.Count > 0) rules.Insert(4, new Dictionary<string, object> { { "process_name", torApps.ToArray() }, { "network", "udp" }, { "action", "reject" } });
        // whole PC through a country: QUIC (UDP 443) is refused so browsers use TCP through Tor at once; every other UDP
        // (games, Discord voice, calls) goes straight out, because Tor cannot carry it and it would simply fail
        if (country != "") { rules.Add(new Dictionary<string, object> { { "network", "udp" }, { "port", 443 }, { "action", "reject" } }); rules.Add(new Dictionary<string, object> { { "network", "udp" }, { "outbound", "direct" } }); }
        var cfg = new Dictionary<string, object>
        {
            { "log", new Dictionary<string, object> { { "level", "warn" }, { "output", Path.Combine(Data, "sing-box.log") } } },
            { "dns", new Dictionary<string, object> {
                { "servers", new List<object> { new Dictionary<string, object> { { "type", "https" }, { "tag", "doh" }, { "server", adblock ? AdGuard[0] : Cloud[0] }, { "path", adblock ? "/p2" : "/dns-query" }, { "tls", new Dictionary<string, object> { { "enabled", true }, { "server_name", adblock ? "freedns.controld.com" : "cloudflare-dns.com" } } }, { "detour", "direct" } } } },   // DNS itself goes straight out (through Tor every page waited on it)
                { "final", "doh" } } },
            { "inbounds", new List<object> { new Dictionary<string, object> {
                { "type", "tun" }, { "tag", "tun-in" }, { "interface_name", "Moonlight VPN" }, { "address", new[] { "172.19.0.1/30" } },
                { "auto_route", true }, { "strict_route", false }, { "stack", stack }, { "mtu", mtu } } } },
            { "outbounds", outbounds },
            { "route", new Dictionary<string, object> { { "rules", rules }, { "final", country != "" ? "tor-" + country : "direct" },
                { "auto_detect_interface", true }, { "find_process", true }, { "default_domain_resolver", "doh" } } },
        };
        string path = Path.Combine(Data, "sing-box.json"), json = Js.Serialize(cfg);
        string sb = Path.Combine(Bin, @"sing-box\sing-box.exe");
        bool same = File.Exists(path) && File.ReadAllText(path) == json;
        if (same && Running("sing-box")) return;
        File.WriteAllText(path + ".new", json);
        string chk = Run(sb, "check -c \"" + path + ".new\"");
        if (chk.IndexOf("FATAL", StringComparison.OrdinalIgnoreCase) >= 0 || chk.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0) throw new Exception("routing config rejected: " + chk.Trim());
        if (File.Exists(path)) File.Delete(path); File.Move(path + ".new", path);
        Kill("sing-box");
        Ensure("sing-box", sb, "run -c \"" + path + "\"", Data);
    }
}
