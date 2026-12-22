// Moonlight shell: talks to komorebi (the tiling engine). Commands go straight down its socket (no process start),
// and komorebi pushes its state to us through a named pipe on every change (no polling).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Moonlight
{
    public class KWorkspace
    {
        public string Name; public int Index; public int Windows; public bool Monocle;
        public List<IntPtr> Hwnds = new List<IntPtr>();
        public Dictionary<IntPtr, RECT> Tiles = new Dictionary<IntPtr, RECT>();   // tiled hwnd -> its tile (screen coords)
        public List<IntPtr> Floating = new List<IntPtr>();
    }
    public class KMonitor
    {
        public int Index; public RECT Size, WorkArea; public string Device = "";
        public List<KWorkspace> Workspaces = new List<KWorkspace>(); public int Focused, Previous = -1;
        public KWorkspace Current { get { return Focused >= 0 && Focused < Workspaces.Count ? Workspaces[Focused] : null; } }
    }
    public class KState
    {
        public List<KMonitor> Monitors = new List<KMonitor>(); public int FocusedMonitor; public bool Paused;
        public HashSet<IntPtr> Tiled = new HashSet<IntPtr>();       // every tiled hwnd, any workspace
        public KMonitor MonitorAt(int x, int y) { foreach (var m in Monitors) if (m.Size.Contains(x, y)) return m; return null; }
    }

    public static class Komorebi
    {
        public static volatile KState State = new KState();
        public static volatile bool Online;
        public static event Action Changed;          // fired on the pipe thread
        public static string LastEvent = "";

        // ------------------------------------------------------------ commands over the socket
        [DllImport("ws2_32.dll")] static extern int WSAStartup(ushort ver, byte[] data);
        [DllImport("ws2_32.dll", SetLastError = true)] static extern IntPtr socket(int af, int type, int proto);
        [DllImport("ws2_32.dll", SetLastError = true)] static extern int connect(IntPtr s, byte[] addr, int len);
        [DllImport("ws2_32.dll", SetLastError = true)] static extern int send(IntPtr s, byte[] buf, int len, int flags);
        [DllImport("ws2_32.dll")] static extern int shutdown(IntPtr s, int how);
        [DllImport("ws2_32.dll")] static extern int closesocket(IntPtr s);
        static bool wsa;
        static readonly string SockPath = Path.Combine(Paths.Local, @"komorebi\komorebi.sock");

        public static bool Send(string json)
        {
            try
            {
                if (!wsa) { WSAStartup(0x0202, new byte[512]); wsa = true; }
                IntPtr s = socket(1, 1, 0);
                if (s == new IntPtr(-1)) return false;
                var addr = new byte[110]; addr[0] = 1;
                var p = Encoding.UTF8.GetBytes(SockPath); Array.Copy(p, 0, addr, 2, Math.Min(p.Length, 107));
                if (connect(s, addr, addr.Length) != 0) { closesocket(s); return false; }
                var b = Encoding.UTF8.GetBytes(json);
                send(s, b, b.Length, 0); shutdown(s, 1); closesocket(s);
                Log.Debug("sock " + json);
                return true;
            }
            catch (Exception e) { Log.Write("sock: " + e.Message); return false; }
        }
        static string Msg(string type, string contentJson) { return contentJson == null ? "{\"type\":\"" + type + "\"}" : "{\"type\":\"" + type + "\",\"content\":" + contentJson + "}"; }
        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1).ToLowerInvariant(); }
        static string Q(string s) { return "\"" + s + "\""; }

        /// <summary>A komorebic command line (without "komorebic"): fast path through the socket, else the CLI.</summary>
        public static void Command(string args)
        {
            if (!Flags.KomorebiEngine) { if (Tiler.Running) Tiler.Command(args); return; }
            string json = Translate(args);
            if (json != null && Send(json)) return;
            Cli(args);
        }
        public static void Cli(string args)
        {
            Run.Hidden(Paths.Komorebic, args);
        }
        public static string Translate(string args)
        {
            var a = Run.Split(args); if (a.Count == 0) return null;
            string c = a[0].ToLowerInvariant(); int n;
            switch (c)
            {
                case "focus": return a.Count == 2 ? Msg("FocusWindow", Q(Cap(a[1]))) : null;
                case "move": return a.Count == 2 ? Msg("MoveWindow", Q(Cap(a[1]))) : null;
                case "close": return Msg("Close", null);
                case "minimize": return Msg("Minimize", null);
                case "retile": return Msg("Retile", null);
                case "promote": return Msg("Promote", null);
                case "toggle-float": return Msg("ToggleFloat", null);
                case "toggle-monocle": return Msg("ToggleMonocle", null);
                case "toggle-maximize": return Msg("ToggleMaximize", null);
                case "toggle-pause": return Msg("TogglePause", null);
                case "toggle-tiling": return Msg("ToggleTiling", null);
                case "reload-configuration": return Msg("ReloadConfiguration", null);
                case "cycle-focus": return a.Count == 2 ? Msg("CycleFocusWindow", Q(Cap(a[1]))) : null;
                case "cycle-move": return a.Count == 2 ? Msg("CycleMoveWindow", Q(Cap(a[1]))) : null;
                case "cycle-layout": return a.Count == 2 ? Msg("CycleLayout", Q(Cap(a[1]))) : null;
                case "cycle-workspace": return a.Count == 2 ? Msg("CycleFocusWorkspace", Q(Cap(a[1]))) : null;
                case "focus-workspace": return a.Count == 2 && int.TryParse(a[1], out n) ? Msg("FocusWorkspaceNumber", n.ToString()) : null;
                case "focus-monitor": return a.Count == 2 && int.TryParse(a[1], out n) ? Msg("FocusMonitorNumber", n.ToString()) : null;
                case "move-to-workspace": return a.Count == 2 && int.TryParse(a[1], out n) ? Msg("MoveContainerToWorkspaceNumber", n.ToString()) : null;
                case "resize-edge": return a.Count == 3 ? Msg("ResizeWindowEdge", "[" + Q(Cap(a[1])) + "," + Q(Cap(a[2])) + "]") : null;
                case "resize-axis":
                    if (a.Count != 3) return null;
                    string ax = a[1].ToLowerInvariant() == "horizontal" ? "Horizontal" : a[1].ToLowerInvariant() == "vertical" ? "Vertical" : "HorizontalAndVertical";
                    return Msg("ResizeWindowAxis", "[" + Q(ax) + "," + Q(Cap(a[2])) + "]");
            }
            return null;
        }

        /// <summary>Moonlight's tiler hands its state over here, so the bar, dock and clip work with either engine.</summary>
        public static void Publish(KState s, bool online) { State = s; Online = online; Fire(); }

        public static void FocusMonitorWorkspace(int mon, int ws) { if (!Flags.KomorebiEngine) { Tiler.FocusMonitorWorkspace(mon, ws); return; } if (!Send(Msg("FocusMonitorWorkspaceNumber", "[" + mon + "," + ws + "]"))) Cli("focus-monitor-workspace " + mon + " " + ws); }
        public static void FocusMonitor(int mon) { if (!Flags.KomorebiEngine) { Tiler.FocusMonitor(mon); return; } if (!Send(Msg("FocusMonitorNumber", mon.ToString()))) Cli("focus-monitor " + mon); }

        // ------------------------------------------------------------ start / stop
        static Process watched;
        /// <summary>Cheap: keeps the komorebi process it found and only lists processes again once that one is gone.</summary>
        public static bool Running() { return Flags.KomorebiEngine ? KRunning() : Tiler.Running; }
        /// <summary>Is the komorebi process itself up (whatever engine is chosen)?</summary>
        public static bool KRunning()
        {
            var w = watched;
            try { if (w != null && !w.HasExited) return true; } catch { }
            var k = Process.GetProcessesByName("komorebi");
            watched = k.Length > 0 ? k[0] : null;
            return k.Length > 0;
        }
        public static string Exe { get { string p = Path.Combine(Paths.Bin, "komorebi.exe"); return File.Exists(p) ? p : "komorebi.exe"; } }

        /// <summary>Starts komorebi (hidden) with Moonlight's config, unless it is already up or tiling was switched off.</summary>
        static readonly object startGate = new object();
        public static DateTime StartedAt = DateTime.MinValue;
        /// <summary>Starts komorebi (hidden) with Moonlight's config, unless it is already up. Waits for Explorer's
        /// taskbar to exist and settle first: komorebi started while Explorer is still coming up can quit on its own.
        /// Its warnings and errors go to %LOCALAPPDATA%\Moonlight\komorebi.log.</summary>
        public static void Start()
        {
            lock (startGate)
            {
                if (!Flags.KomorebiEngine) { StartTiler(); return; }
                if (KRunning()) return;
                for (int i = 0; i < 60 && W.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero; i++) Thread.Sleep(500);
                var sinceShell = DateTime.Now - Program.ExplorerSeenAt;
                if (sinceShell.TotalSeconds < 6) Thread.Sleep(6000 - (int)sinceShell.TotalMilliseconds);
                if (KRunning()) return;
                try
                {
                    // komorebi writes its log straight into a file, never into a pipe owned by this shell: when the shell
                    // restarts (update, reload) such a pipe breaks, and komorebi aborts the next time it prints a warning.
                    string cfg = Path.Combine(Paths.Config, @"komorebi\komorebi.json");
                    string logf = Paths.Flag("komorebi.log");
                    try { if (File.Exists(logf) && new FileInfo(logf).Length > 512 * 1024) { File.Copy(logf, logf + ".old", true); File.Delete(logf); } } catch { }
                    var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                        "/d /s /c \"\"" + Exe + "\" --config \"" + cfg + "\" >> \"" + logf + "\" 2>&1\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = Paths.Home;
                    psi.EnvironmentVariables["KOMOREBI_CONFIG_HOME"] = Path.Combine(Paths.Config, "komorebi");
                    psi.EnvironmentVariables["RUST_LOG"] = "warn";
                    var p = Process.Start(psi);
                    p.EnableRaisingEvents = true;
                    var started = DateTime.Now; StartedAt = started;
                    p.Exited += delegate { Log.Write("komorebi exited (code " + SafeExit(p) + ") after " + (int)(DateTime.Now - started).TotalSeconds + " s"); };
                    for (int i = 0; i < 40 && !KRunning(); i++) Thread.Sleep(50);
                    var k = Process.GetProcessesByName("komorebi");
                    if (k.Length > 0) try { File.WriteAllText(Paths.Flag("komorebi.pid"), k[0].Id.ToString()); } catch { }
                    Log.Write("komorebi started");
                }
                catch (Exception e) { Log.Write("komorebi start: " + e.Message); }
            }
        }
        static string SafeExit(Process p) { try { return p.ExitCode.ToString(); } catch { return "?"; } }

        /// <summary>Moonlight's own tiler. A komorebi still running (older Moonlight, or the engine was just switched) is
        /// asked for its workspaces first, so every window stays where it was, then stopped (it shows all its windows again).</summary>
        static void StartTiler()
        {
            if (Tiler.Running) return;
            for (int i = 0; i < 60 && W.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero; i++) Thread.Sleep(500);
            KState seed = null;
            if (KRunning())
            {
                try
                {
                    string exe = Path.Combine(Paths.Bin, "komorebic.exe"); if (!File.Exists(exe)) exe = Paths.Komorebic;
                    var psi = new ProcessStartInfo(exe, "state");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.StandardOutputEncoding = Encoding.UTF8;
                    var p = Process.Start(psi); var outTask = p.StandardOutput.ReadToEndAsync();
                    if (p.WaitForExit(4000) && outTask.Wait(1000) && outTask.Result.TrimStart().StartsWith("{")) seed = ParseState(Json.Parse(outTask.Result));
                }
                catch (Exception e) { Log.Write("komorebi state: " + e.Message); }
                if (!Send(Msg("Stop", null))) Cli("stop");
                for (int i = 0; i < 50 && KRunning(); i++) Thread.Sleep(100);
                foreach (var k in Process.GetProcessesByName("komorebi")) try { k.Kill(); } catch { }
                Thread.Sleep(400);   // komorebi un-hides its windows on the way out
                Log.Write("komorebi handed over to the Moonlight tiler" + (seed != null ? " (with its workspaces)" : ""));
            }
            Tiler.Start(seed);
        }
        /// <summary>A komorebi left over from an older shell (pre-2.1.1) still writes into that shell's dead pipe and
        /// will abort at its next warning. True when the running one was not started the safe way.</summary>
        public static bool Orphaned()
        {
            if (!Flags.KomorebiEngine) return false;
            var k = Process.GetProcessesByName("komorebi"); if (k.Length == 0) return false;
            string mine = ""; try { mine = File.ReadAllText(Paths.Flag("komorebi.pid")).Trim(); } catch { }
            foreach (var p in k) if (p.Id.ToString() == mine) return false;
            return true;
        }
        public static void Stop()
        {
            if (!Flags.KomorebiEngine) { Tiler.Stop(true); return; }
            if (!Send(Msg("Stop", null))) Cli("stop");
        }

        /// <summary>Window rules made in Moonlight Settings (~/.config/moonlight/rules.json), applied every time tiling starts.</summary>
        static void ApplyUserRules()
        {
            try
            {
                string f = Path.Combine(Paths.Config, @"moonlight\rules.json");
                if (!File.Exists(f)) return;
                foreach (var r in Json.List(Json.Parse(File.ReadAllText(f))))
                {
                    string kind = Json.Str(r, "kind"), id = Json.Str(r, "id"), rule = Json.Str(r, "rule");
                    if (kind == "" || id == "") continue;
                    var psi = new ProcessStartInfo(Paths.Komorebic, (rule == "ignore" ? "ignore-rule " : "float-rule ") + kind + " \"" + id.Replace("\"", "") + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    var p = Process.Start(psi); p.WaitForExit(3000);
                }
            }
            catch (Exception e) { Log.Write("rules: " + e.Message); }
        }
        [DllImport("user32.dll")] static extern void NotifyWinEvent(uint ev, IntPtr hwnd, int obj, int child);
        /// <summary>komorebi only picks up windows it sees appear. After it (re)starts, point it at every normal,
        /// resizable app window it is not tiling yet (no focus change, games and fullscreen apps left alone).</summary>
        public static void Adopt()
        {
            var st = State; var known = new HashSet<IntPtr>();
            foreach (var m in st.Monitors) foreach (var w in m.Workspaces) foreach (var h in w.Hwnds) known.Add(h);
            int n = 0;
            W.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (known.Contains(h) || !Apps.IsAppWindow(h) || W.IsIconic(h) || W.Cloaked(h) != 0 || Program.IsGame(h)) return true;
                uint style = W.Style(h);
                if ((style & 0x00040000) == 0 || (style & 0x00C00000) == 0) return true;   // not resizable / no title bar
                RECT r; W.GetWindowRect(h, out r);
                var mr = W.MonitorRectOf(W.MonitorFromWindow(h, 2));
                if (r.Left <= mr.Left && r.Top <= mr.Top && r.Right >= mr.Right && r.Bottom >= mr.Bottom) return true;   // fullscreen
                NotifyWinEvent(0x8002, h, 0, 0); n++;   // EVENT_OBJECT_SHOW: "a window appeared"
                return true;
            }, IntPtr.Zero);
            if (n > 0) Log.Write("tiling: adopted " + n + " open window(s)");
        }

        // ------------------------------------------------------------ state stream
        const string PipeName = "moonlight-shell";
        public static void Listen()
        {
            var t = new Thread(PipeLoop); t.IsBackground = true; t.Name = "komorebi-pipe"; t.Start();
        }
        static void PipeLoop()
        {
            while (true)
            {
                try
                {
                    if (!Flags.KomorebiEngine) { Thread.Sleep(1500); continue; }   // Moonlight's tiler publishes its own state
                    if (!KRunning()) { if (Online) { Online = false; State = new KState(); Fire(); } Thread.Sleep(1500); continue; }
                    using (var srv = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous, 1 << 20, 1 << 20))
                    {
                        var ar = srv.BeginWaitForConnection(null, null);
                        // ask komorebi to connect to us (retry until it has finished starting)
                        for (int i = 0; i < 20 && !ar.IsCompleted; i++)
                        {
                            Subscribe();
                            ar.AsyncWaitHandle.WaitOne(1000);
                        }
                        if (!ar.IsCompleted) continue;
                        srv.EndWaitForConnection(ar);
                        Online = true; Log.Write("komorebi pipe connected");
                        Jobs.Post(delegate { ApplyUserRules(); Thread.Sleep(1500); Adopt(); });
                        ReadLoop(srv);
                    }
                }
                catch (Exception e) { Log.Write("pipe: " + e.Message); }
                Online = false;
                Thread.Sleep(800);
            }
        }
        static void Subscribe()
        {
            try
            {
                var psi = new ProcessStartInfo(Paths.Komorebic, "subscribe-pipe " + PipeName);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                var p = Process.Start(psi); p.WaitForExit(3000);
            }
            catch { }
        }
        static void ReadLoop(NamedPipeServerStream srv)
        {
            var buf = new byte[1 << 16]; var ms = new MemoryStream();
            while (srv.IsConnected)
            {
                int n = srv.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                if (!srv.IsMessageComplete) continue;
                string s = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length); ms.SetLength(0);
                foreach (string doc in SplitDocs(s)) Handle(doc);
            }
        }
        // komorebi writes one JSON document per message, but be tolerant of several glued together
        static IEnumerable<string> SplitDocs(string s)
        {
            int depth = 0, start = -1; bool str = false, esc = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (str) { if (esc) esc = false; else if (c == '\\') esc = true; else if (c == '"') str = false; continue; }
                if (c == '"') str = true;
                else if (c == '{') { if (depth++ == 0) start = i; }
                else if (c == '}') { if (--depth == 0 && start >= 0) { yield return s.Substring(start, i - start + 1); start = -1; } }
            }
        }
        static void Handle(string doc)
        {
            try
            {
                var o = Json.Parse(doc);
                LastEvent = Json.Str(o, "event", "type");
                var st = Json.Get(o, "state");
                if (st != null) { State = ParseState(st); Fire(); }
            }
            catch (Exception e) { Log.Write("state parse: " + e.Message); }
        }
        static void Fire() { var c = Changed; if (c != null) try { c(); } catch (Exception e) { Log.Write("changed: " + e); } }

        static RECT R(object o)
        {
            int l = Json.Int(o, "left"), t = Json.Int(o, "top");
            return new RECT(l, t, l + Json.Int(o, "right"), t + Json.Int(o, "bottom"));  // komorebi: right/bottom are width/height
        }
        static IList Elements(object ring) { var e = Json.Get(ring, "elements") as IList; return e ?? (ring as IList) ?? new object[0]; }

        public static KState ParseState(object st)
        {
            var s = new KState();
            s.Paused = Json.Get(st, "is_paused") is bool && (bool)Json.Get(st, "is_paused");
            var mons = Json.Get(st, "monitors");
            s.FocusedMonitor = Json.Int(mons, "focused");
            int mi = 0;
            foreach (var m in Elements(mons))
            {
                var km = new KMonitor { Index = mi++, Size = R(Json.Get(m, "size")), Device = Json.Str(m, "device") };
                var wa = Json.Get(m, "work_area_size"); km.WorkArea = wa != null ? R(wa) : km.Size;
                var wss = Json.Get(m, "workspaces"); km.Focused = Json.Int(wss, "focused");
                int wi = 0;
                foreach (var w in Elements(wss))
                {
                    var kw = new KWorkspace { Index = wi, Name = Json.Str(w, "name") };
                    if (kw.Name == "") kw.Name = (wi + 1).ToString();
                    wi++;
                    kw.Monocle = Json.Get(w, "monocle_container") != null || Json.Get(w, "maximized_window") != null;
                    var layout = Json.List(w, "latest_layout");
                    int ci = 0;
                    foreach (var c in Elements(Json.Get(w, "containers")))
                    {
                        var wins = Json.Get(c, "windows"); var list = Elements(wins); int foc = Json.Int(wins, "focused");
                        for (int k = 0; k < list.Count; k++)
                        {
                            var h = new IntPtr(Json.Long(list[k], "hwnd"));
                            kw.Hwnds.Add(h); s.Tiled.Add(h);
                            if (k == (foc < list.Count ? foc : 0) && ci < layout.Count) kw.Tiles[h] = R(layout[ci]);
                        }
                        ci++;
                    }
                    var mc = Json.Get(w, "monocle_container");
                    if (mc != null) foreach (var x in Elements(Json.Get(mc, "windows"))) kw.Hwnds.Add(new IntPtr(Json.Long(x, "hwnd")));
                    var mw = Json.Get(w, "maximized_window");
                    if (mw != null) kw.Hwnds.Add(new IntPtr(Json.Long(mw, "hwnd")));
                    foreach (var x in Elements(Json.Get(w, "floating_windows")))
                    {
                        var h = new IntPtr(Json.Long(x, "hwnd")); kw.Floating.Add(h); kw.Hwnds.Add(h);
                    }
                    kw.Windows = kw.Hwnds.Count;
                    km.Workspaces.Add(kw);
                }
                s.Monitors.Add(km);
            }
            return s;
        }
    }
}
