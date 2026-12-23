// Moonlight shell: one small native process for the whole desktop (bar, dock, tray, launcher, toasts, hotkeys,
// Super+drag, workspace slides, Start-menu blocking, taskbar hiding) on top of komorebi's tiling.
//   moonlight-shell.exe              start (single instance)
//   moonlight-shell.exe <action>     tell the running shell: launcher | power | settings [..] | keys | tiling on|off|toggle
//                                    | reload | toast <title> | stop | restart
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public static class Program
    {
        public static readonly uint Pid = (uint)Process.GetCurrentProcess().Id;
        static Mutex mutex;
        static Hub hub;
        public static List<Bar> Bars = new List<Bar>();
        public static Bar PrimaryBar { get { return Bars.FirstOrDefault(b => b.Scr.Primary) ?? Bars.FirstOrDefault(); } }
        public static Bar BarUnderMouse() { POINT p; if (!W.GetCursorPos(out p)) return null; return Bars.FirstOrDefault(b => b.Scr.Bounds.Contains(p.X, p.Y)); }
        static Launcher launcher; static PowerMenu power; static NotifCenter center; static CalendarPanel calendar; static WallPanel walls;
        public static void ShowCalendar(Bar b, int cx) { if (calendar != null) calendar.Toggle(b, cx); }
        static MixerPanel mixer; static Overview overview; static ClipPanel clipPanel; static RobloxDash roblox; static ControlCenter control; static KeySheet keysheet;
        public static void ShowMixer(Bar b, int cx) { if (mixer != null) mixer.Toggle(b, cx); }
        public static void ShowControl(Bar b, int cx) { if (control != null) control.Toggle(b, cx); }
        static TrayPanel trayPanel;
        public static void ShowTray(Bar b, int cx) { if (trayPanel == null) trayPanel = new TrayPanel(); trayPanel.Toggle(b, cx); }
        const string HubTitle = "Moonlight Shell Hub";
        public static readonly string Version = ReadVersion();
        public static DateTime ExplorerSeenAt = DateTime.MinValue;   // when Explorer's taskbar (re)appeared

        static string ReadVersion()
        {
            try { return File.ReadAllText(Path.Combine(Paths.App, "VERSION")).Trim(); } catch { return "dev"; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            W.SetProcessDpiAwarenessContext(new IntPtr(-4));
            string action = string.Join(" ", args).Trim();
            bool created;
            mutex = new Mutex(true, "MoonlightShell", out created);
            if (!created)
            {
                if (W.FindWindow(null, HubTitle) != IntPtr.Zero || action.Length > 0 && action != "start")
                {
                    Send(action.Length > 0 ? action : "noop"); return 0;
                }
                // a Moonlight that is just shutting down (restart, update): wait for it, then take over
                try { if (!mutex.WaitOne(8000)) return 0; } catch (AbandonedMutexException) { }
            }
            else if (action.Length > 0 && action != "start") { mutex.ReleaseMutex(); return 0; }

            Directory.CreateDirectory(Paths.Root);
            Log.Write("---- Moonlight shell " + Version + " starting (pid " + Pid + ")");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("CRASH " + e.ExceptionObject);
            Application.ThreadException += (s, e) => Log.Write("UI error " + e.Exception);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.EnableVisualStyles();
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;

            hub = new Hub();
            Theme.Init(); Flags.Watch(); Jobs.Start();
            Komorebi.Listen();
            Taskbar.Guard();
            Workspaces.InitSlide();
            Tray.Start();
            BuildBars();
            EnsureBarGap();
            if (!Flags.TilingOff) Jobs.Post(Komorebi.Start);
            Input.Start();
            Apps.Start(); Stats.Start(); Audio.Start(); Media.Start(); Notifications.Start(); Toasts.Start();
            Clip.Start();
            launcher = new Launcher(); power = new PowerMenu(); center = new NotifCenter(); calendar = new CalendarPanel(); walls = new WallPanel(); mixer = new MixerPanel(); overview = new Overview(); clipPanel = new ClipPanel(); roblox = new RobloxDash(); control = new ControlCenter(); keysheet = new KeySheet();
            Sound.Start(); Sound.Changed += RedrawBars;
            Net.Start(); Net.Changed += RedrawBars;
            Features.Start(); Features.Changed += RedrawBars; LockScreen.Start(); Jobs.Post(ClipStore.Load); VaultSync.Start();
            new Thread(Prewarm) { IsBackground = true, Name = "prewarm", Priority = ThreadPriority.BelowNormal }.Start();
            Catalog.Init(); Shortcuts.Watch();
            Brightness.Instance = new Brightness(); Brightness.Instance.Register();
            new Thread(KeepAlive) { IsBackground = true, Name = "keepalive" }.Start();

            Komorebi.Changed += RedrawBars; Apps.Changed += RedrawBars; Stats.Changed += RedrawBars; Audio.Changed += RedrawBars;
            Media.Changed += RedrawBars; Notifications.Changed += RedrawBars; Tray.Changed += RedrawBars; Flags.Changed += RedrawBars;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { UI(delegate { Thread.Sleep(500); BuildBars(); Features.ScreensChanged(); if (Tiler.Running) Tiler.MonitorsChanged(); }); };
            engineWasKomorebi = Flags.KomorebiEngine;
            Flags.Changed += delegate
            {
                // Settings switched the tiling engine: hand the windows from one to the other
                bool k = Flags.KomorebiEngine; if (k == engineWasKomorebi) return; engineWasKomorebi = k;
                Jobs.Post(delegate
                {
                    Log.Write("tiling engine: " + (k ? "komorebi" : "Moonlight"));
                    if (k) Tiler.Stop(true);
                    if (!Flags.TilingOff) Komorebi.Start();
                });
            };
            var clock = new System.Windows.Forms.Timer { Interval = 1000 }; string lastMin = "";
            clock.Tick += delegate { string m = DateTime.Now.ToString("HH:mm"); if (m != lastMin) { lastMin = m; RedrawBars(); } };
            clock.Start();
            var fsTimer = new System.Windows.Forms.Timer { Interval = 400 };
            fsTimer.Tick += delegate { Bar.FullscreenCheckAll(Bars); };
            fsTimer.Start();
            // the first minute is busy (catalog, icons): then give memory back
            var trim = new System.Windows.Forms.Timer { Interval = 60000 };
            trim.Tick += delegate { trim.Interval = 15 * 60000; GC.Collect(); W.SetProcessWorkingSetSize(W.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); };
            trim.Start();
            var upd = new System.Windows.Forms.Timer { Interval = 3 * 60000 };
            upd.Tick += delegate { upd.Interval = 6 * 3600000; Jobs.Post(UpdateCheck); };
            upd.Start();
            Log.Write("shell up");
            Application.Run(hub);
            Shutdown();
            // done: leave without running the runtime's own teardown (nothing left to save, and no late callbacks)
            try { mutex.ReleaseMutex(); } catch { }
            Process.GetCurrentProcess().Kill();
            return 0;
        }

        static bool engineWasKomorebi;
        /// <summary>True when the shell is stopping for good ("stop": uninstall, sign-out): hidden workspaces come back.
        /// A restart (update, reload) keeps them hidden and the next shell takes them over.</summary>
        static volatile bool stoppingForGood;
        static void Shutdown()
        {
            Log.Write("shell stopping");
            try { if (Tiler.Running) Tiler.Stop(stoppingForGood); } catch { }
            try { Input.Unhook(); } catch { }
            try { Clip.ReleaseAll(); } catch { }
            try { foreach (var b in Bars) b.Unregister(); } catch { }
            try { Tray.Stop(); } catch { }
            try { Taskbar.Restore(); } catch { }
        }

        // ---------------------------------------------------------------- bars
        static void BuildBars()
        {
            foreach (var b in Bars) { b.Unregister(); b.Close(); b.Dispose(); }
            Bars = Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => new Bar(s)).ToList();
        }
        /// <summary>komorebi tiles below the bar: its global work-area offset is kept equal to the bar's height (which
        /// depends on display scaling), and Windows' work area is put back to the whole screen if an older Moonlight
        /// reserved it.</summary>
        static void EnsureBarGap()
        {
            int h = Bars.Count == 0 ? 0 : Bars.Max(b => b.H);
            foreach (var b in Bars)
            {
                var wa = W.WorkAreaOf(W.MonitorFromPoint(new POINT(b.Scr.Bounds.Left + 1, b.Scr.Bounds.Top + 1), 2));
                if (wa.Top == b.Scr.Bounds.Top + b.H) { var full = new RECT(b.Scr.Bounds.Left, b.Scr.Bounds.Top, b.Scr.Bounds.Right, b.Scr.Bounds.Bottom); W.SystemParametersInfo(0x002F, 0, ref full, 0x2); }
            }
            try
            {
                string f = Path.Combine(Paths.Config, @"komorebi\komorebi.json");
                if (!File.Exists(f)) return;
                string txt = File.ReadAllText(f);
                string want = "\"global_work_area_offset\": { \"left\": 0, \"top\": " + h + ", \"right\": 0, \"bottom\": " + h + " }";
                var rx = new System.Text.RegularExpressions.Regex("\"global_work_area_offset\"\\s*:\\s*\\{[^}]*\\}");
                string next = rx.IsMatch(txt) ? rx.Replace(txt, want) : txt.Replace("\"window_hiding_behaviour\"", want + ",\n  \"window_hiding_behaviour\"");
                if (next != txt) { File.WriteAllText(f, next); Log.Write("komorebi bar gap set to " + h + "px"); if (Komorebi.Running()) Komorebi.Command("reload-configuration"); }
            }
            catch (Exception e) { Log.Write("bar gap: " + e.Message); }
        }

        static int redrawQueued;
        public static void RedrawBars()
        {
            if (Interlocked.Exchange(ref redrawQueued, 1) == 1) return;
            UI(delegate
            {
                redrawQueued = 0;
                foreach (var b in Bars) try { b.Redraw(); } catch (Exception e) { Log.Write("bar: " + e.Message); }
            });
        }
        public static RECT? TrayRect(uint h, uint id, Guid g) { var b = PrimaryBar; if (b == null) return null; return new RECT((int)b.RightEdge - 300, b.Scr.Bounds.Top, (int)b.RightEdge - 200, b.PillBottom); }
        public static float ScaleFor(Screen s)
        {
            var b = Bars.FirstOrDefault(x => x.Scr.DeviceName == s.DeviceName); return b != null ? b.S : 1f;
        }

        // ---------------------------------------------------------------- threads
        public static void UI(Action a) { if (hub != null && hub.IsHandleCreated) try { hub.BeginInvoke(a); } catch { } }
        public static void UIWait(Action a) { if (hub != null && hub.IsHandleCreated) try { hub.Invoke(a); } catch { } }

        // ---------------------------------------------------------------- games: never move, focus or cover them
        static HashSet<string> gameExes;
        public static bool IsGame(IntPtr h)
        {
            if (gameExes == null)
            {
                gameExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "robloxplayerbeta.exe", "robloxstudiobeta.exe" };
                try
                {
                    var cfg = Json.Parse(File.ReadAllText(Path.Combine(Paths.Config, @"komorebi\komorebi.json")));
                    foreach (var r in Json.List(cfg, "ignore_rules")) if (Json.Str(r, "kind") == "Exe") gameExes.Add(Json.Str(r, "id"));
                }
                catch { }
            }
            return gameExes.Contains(W.Exe(h));
        }
        public static bool Playing()
        {
            IntPtr fg = W.GetForegroundWindow(); if (fg == IntPtr.Zero) return false;
            if (IsGame(fg)) return true;
            string cls = W.ClassOf(fg); if (cls == "Progman" || cls == "WorkerW") return false;
            RECT r; W.GetWindowRect(fg, out r);
            var m = W.MonitorRectOf(W.MonitorFromWindow(fg, 2));
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom && (W.Style(fg) & 0x00C00000) == 0;
        }

        /// <summary>Once a day: is there a newer Moonlight release? If so, one toast (click it to update).</summary>
        /// <summary>Test action: encrypt a sample, decrypt with the right/wrong password, check it round-trips.</summary>
        static void VaultSelfTest()
        {
            try
            {
                string sample = "hello \u00e9\u00f1 123 {\"a\":1}";
                Vault.WriteText("selftest", sample);
                string f = Paths.Flag("selftest.mlv");
                bool exported = Vault.ExportTo(f, "correct horse");
                Vault.Delete("selftest");                       // wipe it, then restore only from the encrypted file
                int n = Vault.ImportFrom(f, "correct horse");
                string back = Vault.ReadText("selftest");
                int bad = Vault.ImportFrom(f, "wrong password");
                Vault.Delete("selftest"); try { System.IO.File.Delete(f); } catch { }
                Log.Write("vault selftest: exported=" + exported + " restored=" + (n >= 1) + " match=" + (back == sample) + " wrongPwRejected=" + (bad == -1));
            }
            catch (Exception e) { Log.Write("vault selftest FAILED: " + e.Message); }
        }
        static void UpdateCheck()
        {
            try
            {
                if (File.Exists(Paths.Flag("no-update-check"))) return;
                string cache = Paths.Flag("update.json"), script = Path.Combine(Paths.App, "update.ps1");
                if (!File.Exists(script)) return;
                object c = null;
                try { c = Json.Parse(File.ReadAllText(cache)); } catch { }
                DateTime last; bool fresh = c != null && DateTime.TryParse(Json.Str(c, "checked"), out last) && (DateTime.Now - last).TotalHours < 20;
                if (!fresh)
                {
                    var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Check");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                    var p = Process.Start(psi); p.StandardOutput.ReadToEnd(); p.WaitForExit(60000);
                    try { c = Json.Parse(File.ReadAllText(cache)); } catch { return; }
                }
                if (!(Json.Get(c, "newer") is bool) || !(bool)Json.Get(c, "newer")) return;
                string ver = Json.Str(c, "latest"), seen = Paths.Flag("update-notified");
                if (File.Exists(seen) && File.ReadAllText(seen).Trim() == ver) return;
                File.WriteAllText(seen, ver);
                UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "Moonlight " + ver + " is available", Body = "Click to see what's new and update.", Click = () => Internal("settings --page update") }); });
            }
            catch (Exception e) { Log.Write("update check: " + e.Message); }
        }

        static int restartQueued;
        /// <summary>komorebi loses track of windows when Explorer restarts: give it a clean start a moment later
        /// (it re-tiles every open window). Never in the middle of a game.</summary>
        public static void RestartTilingSoon(string why)
        {
            if (Flags.TilingOff) return;
            if (!Flags.KomorebiEngine) { if (Tiler.Running) Later.Run(2500, Tiler.Resync); return; }
            if (Interlocked.Exchange(ref restartQueued, 1) == 1) return;
            Jobs.Post(delegate
            {
                try
                {
                    Thread.Sleep(3500);
                    for (int i = 0; i < 600 && Playing(); i++) Thread.Sleep(1000);
                    if (!Komorebi.Running()) return;
                    Log.Write("restarting tiling: " + why);
                    Komorebi.Stop();
                    for (int i = 0; i < 30 && Komorebi.Running(); i++) Thread.Sleep(100);
                    foreach (var p in Process.GetProcessesByName("komorebi")) try { p.Kill(); } catch { }
                    Thread.Sleep(300);
                    Komorebi.Start();
                }
                finally { restartQueued = 0; }
            });
        }

        /// <summary>Tiling crashed? Bring it back, but never in the middle of a game (a restart re-arranges windows).</summary>
        static void KeepAlive()
        {
            Thread.Sleep(15000);
            try { if (!Flags.TilingOff && Komorebi.Orphaned()) RestartTilingSoon("left over from the previous shell"); } catch { }
            DateTime? missing = null;
            while (true)
            {
                Thread.Sleep(1000);
                try
                {
                    if (Flags.TilingOff) { missing = null; continue; }
                    if (Komorebi.Running()) { missing = null; continue; }
                    if (missing == null) missing = DateTime.Now;
                    if ((DateTime.Now - missing.Value).TotalSeconds >= 1.5 && !Playing()) { Log.Write("tiling is not running: starting it again"); Komorebi.Start(); missing = null; Thread.Sleep(5000); }
                }
                catch { }
            }
        }

        // ---------------------------------------------------------------- actions (keybinds, bar, other processes)
        public static void Internal(string action)
        {
            var parts = action.Split(new[] { ' ' }, 2); string a = parts[0].ToLowerInvariant(), rest = parts.Length > 1 ? parts[1] : "";
            switch (a)
            {
                case "launcher": UI(delegate { launcher.Toggle(); }); break;
                case "power": UI(delegate { power.Toggle(); }); break;
                case "notifications": UI(delegate { center.Toggle(); }); break;
                case "dnd": Flags.Set("dnd", rest == "on" || (rest != "off" && !Flags.Dnd)); RedrawBars(); break;
                case "settings": Settings(rest); break;
                case "keys": UI(delegate { keysheet.Toggle(); }); break;
                case "keys-dump": UI(delegate { KeySheet.Dump = rest; keysheet.Toggle(); Later.Run(400, delegate { Program.UI(delegate { if (keysheet.IsOpen) keysheet.Toggle(); }); }); }); break;
                case "tiling":
                    if (rest == "restart") { Flags.Set("tiling-off", false); if (Komorebi.Running()) RestartTilingSoon("asked"); else Jobs.Post(Komorebi.Start); break; }
                    bool on = rest == "on" || (rest == "toggle" && (Flags.TilingOff || !Komorebi.Running()));
                    if (on) { Flags.Set("tiling-off", false); Jobs.Post(Komorebi.Start); }
                    else { Flags.Set("tiling-off", true); Clip.ReleaseAll(); Komorebi.Stop(); }
                    break;
                case "reload": Input.LoadBinds(); Komorebi.Command("reload-configuration"); Apps.LoadPins(); RedrawBars(); break;
                case "toast": Notifications_Test(rest); break;
                case "brightness": int d; if (int.TryParse(rest, out d)) Brightness.Step(d); break;
                case "stop": stoppingForGood = true; UI(delegate { Application.Exit(); }); break;
                case "stop-keep": UI(delegate { Application.Exit(); }); break;   // update / dev deploy: workspaces stay as they are
                case "tile": Komorebi.Command(rest); break;
                case "restart":
                    UI(delegate { Shutdown(); try { mutex.ReleaseMutex(); } catch { } Process.Start(Application.ExecutablePath); Process.GetCurrentProcess().Kill(); }); break;
                case "update-check": try { File.Delete(Paths.Flag("update.json")); File.Delete(Paths.Flag("update-notified")); } catch { } Jobs.Post(UpdateCheck); break;
                case "close": UI(CloseHovered); break;
                case "wallpapers": UI(delegate { walls.Toggle(); }); break;
                case "mixer": UI(delegate { var b = BarUnderMouse() ?? PrimaryBar; if (b != null) mixer.Toggle(b, (int)b.RightEdge - 260); }); break;
                case "net":   // net adblock|vpn [toggle] | net apply (Settings changed net.json)
                    if (rest.StartsWith("adblock")) Net.ToggleAdblock();
                    else if (rest.StartsWith("vpn")) Net.ToggleVpn();
                    else Net.Reload();
                    break;
                case "mic": if (rest == "mute") Sound.ToggleMicMute(); else { int mv; if (int.TryParse(rest, out mv)) Sound.SetMic(mv); } break;
                case "vol": if (rest == "mute") Audio.ToggleMute(); else { int vv; if (int.TryParse(rest, out vv)) Sound.SetMaster(vv); } break;   // 0-150
                case "browser": Jobs.Post(Browser); break;
                case "files": Files(rest); break;
                // ---- 2.5 extras
                case "lock": LockScreen.Lock(); break;
                case "idle-preview": LockScreen.PreviewIdle(); break;
                case "lock-sync": LockScreen.SyncNow(); break;
                case "caffeine": Features.ToggleCaffeine(); break;
                case "nightshift": Features.ToggleNight(); break;
                case "heal-shortcuts": Shortcuts.Soon(0); break;
                case "pick-color": Jobs.Post(Features.PickColor); break;
                case "next-wallpaper": Features.NextWallpaper(true); break;
                case "ask": UI(delegate { launcher.Show_(rest); }); break;
                // ---- 2.6
                case "overview": UI(delegate { overview.Toggle(); }); break;
                case "clipboard": UI(delegate { clipPanel.Toggle(); }); break;
                case "roblox": UI(delegate { roblox.Toggle(); }); break;
                case "control": UI(delegate { var b = BarUnderMouse() ?? PrimaryBar; if (b != null) control.Toggle(b, (int)b.RightEdge - 180); }); break;
                case "bar-dump": UI(delegate { Bar.Dump = rest; RedrawBars(); }); break;
                case "control-dump": UI(delegate { ControlCenter.Dump = rest; var b = PrimaryBar; if (b != null) { control.Toggle(b, (int)b.RightEdge - 180); Later.Run(400, delegate { Program.UI(delegate { control.Toggle(b, 0); }); }); } }); break;
                case "clip-dump": foreach (var ci in ClipStore.Items.Take(12)) Log.Write("clip " + ci.Kind + (ci.Pinned ? " pinned" : "") + "  " + ci.App + "  " + ci.Preview(60)); Log.Write("clip items: " + ClipStore.Items.Count); break;
                case "signin": LockScreen.SignIn(rest); break;   // signin on | off | preview | avatar
                case "vault-sync": VaultUi.SetupSync(); break;
                case "vault-export": VaultUi.Export(); break;
                case "vault-import": VaultUi.Import(); break;
                case "vault-status": Log.Write("vault sync: " + VaultSync.Status()); break;
                case "vault-selftest": VaultSelfTest(); break;
                case "vault-sync-off": VaultSync.Disable(); Toasts.Show(new Note { App = "Moonlight", Title = "Vault sync off", Body = "Your data stays on this PC only." }); break;
                case "scroll-test":   // tests: the Super+scroll logic with a fake slide, nothing on screen changes
                    { var sp = rest.Split(' '); int nn, dd, gg; if (sp.Length == 3 && int.TryParse(sp[0], out nn) && int.TryParse(sp[1], out dd) && int.TryParse(sp[2], out gg)) Workspaces.ScrollDryRun(nn, dd, gg); }
                    break;
                case "layout-test": Tiler.LayoutTest(); break;   // tests: minimum-size layout with made-up apps (shell.log)
                case "grab-dump":   // tests: the gap grab zones between tiles (into shell.log)
                    foreach (var z in Tiler.Zones) Log.Write("grab zone " + (z.Vert ? "|" : "-") + " " + z.R.Left + "," + z.R.Top + " " + z.R.Width + "x" + z.R.Height + "  " + W.Title(z.A) + "  <>  " + W.Title(z.B));
                    Log.Write("grab zones: " + Tiler.Zones.Length);
                    break;
                case "smart-dump":   // tests: what the launcher answers for a query (titles + subtitles into shell.log)
                    UI(delegate { bool ex; foreach (var r in Smart.For(rest, out ex).Take(6)) Log.Write("smart [" + rest + "] " + r.Title + "  |  " + r.Sub + (ex ? "  (only)" : "")); });
                    break;   // the launcher, already typed: "ask clip", "ask timer "
                case "noop": break;
                default: Log.Write("unknown action " + action); break;
            }
        }
        /// <summary>Super+Q: close the window under the mouse (like clicking its X). Over the bar or the desktop it
        /// closes the active window instead; it never closes the desktop, the bar or the taskbar.</summary>
        /// <summary>Super+W: the browser Windows has as default for web links, opened on its own start page.</summary>
        static void Browser()
        {
            string exe = null;
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
                {
                    string prog = k == null ? null : k.GetValue("ProgId") as string;
                    if (!string.IsNullOrEmpty(prog))
                        using (var c = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(prog + @"\shell\open\command"))
                        {
                            string cmd = c == null ? null : c.GetValue("") as string;
                            if (!string.IsNullOrEmpty(cmd))
                            {
                                cmd = cmd.Trim();
                                exe = cmd.StartsWith("\"") ? cmd.Substring(1, Math.Max(0, cmd.IndexOf('"', 1) - 1)) : cmd.Split(' ')[0];
                            }
                        }
                }
            }
            catch { }
            // Windows keeps putting Edge back as the default: Super+W skips Edge whenever a real browser is installed.
            // data\browser.txt (a full path to an exe) picks one by hand.
            try { string pick = Paths.Flag("browser.txt"); if (File.Exists(pick)) { string p = File.ReadAllText(pick).Trim().Trim('"'); if (File.Exists(p)) exe = p; } } catch { }
            if (string.IsNullOrEmpty(exe) || exe.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0 || !File.Exists(exe))
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                       local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (var c in new[] {
                    Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"), Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"), Path.Combine(local, @"Google\Chrome\Application\chrome.exe"),
                    Path.Combine(pf, @"BraveSoftware\Brave-Browser\Application\brave.exe"), Path.Combine(local, @"BraveSoftware\Brave-Browser\Application\brave.exe"),
                    Path.Combine(pf, @"Mozilla Firefox\firefox.exe"), Path.Combine(pf86, @"Mozilla Firefox\firefox.exe"),
                    Path.Combine(local, @"Programs\Opera GX\launcher.exe"), Path.Combine(local, @"Programs\Opera\launcher.exe"), Path.Combine(local, @"Vivaldi\Application\vivaldi.exe") })
                    if (File.Exists(c)) { exe = c; break; }
            }
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe)) Run.Shell(exe, "");
            else Run.Shell("https://", "");   // last resort: whatever handles web links
        }
        /// <summary>The first terminal after sign-in is slow only because Windows has to read PowerShell, its profile
        /// scripts and fastfetch from disk (and scan them) the first time. Doing that once, quietly, ~25 s after
        /// sign-in makes the first Super+Enter as fast as every later one. Skipped while a game is in front.</summary>
        static void Prewarm()
        {
            try
            {
                Thread.Sleep(25000);
                for (int i = 0; i < 60 && Playing(); i++) Thread.Sleep(5000);
                foreach (var cmd in new[] { new[] { "pwsh.exe", "-NoLogo -NoProfile -NonInteractive -Command \"$env:MOONLIGHT_QUIET=1; . $PROFILE; exit\"" }, new[] { "fastfetch.exe", "--version" } })
                {
                    var psi = new ProcessStartInfo(cmd[0], cmd[1]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    try { var p = Process.Start(psi); p.PriorityClass = ProcessPriorityClass.BelowNormal; p.StandardOutput.ReadToEnd(); p.WaitForExit(20000); } catch { }
                }
                Log.Write("terminal pre-warmed");
            }
            catch (Exception e) { Log.Write("prewarm: " + e.Message); }
        }
        /// <summary>Super+E: the file manager. Arke (fast Rust explorer, fetched by the installer) when it is there,
        /// else File Explorer. `moonlight files <folder>` opens that folder.</summary>
        static void Files(string folder)
        {
            string arke = Path.Combine(Paths.Root, @"bin\arke\arke.exe");
            folder = (folder ?? "").Trim().Trim('"');
            string arg = folder.Length > 0 ? "\"" + folder + "\"" : "";
            if (File.Exists(arke) && !File.Exists(Paths.Flag("files-explorer"))) Jobs.Post(delegate { ArkeLook(); Run.Shell(arke, arg); });
            else Run.Shell("explorer.exe", arg);
        }
        /// <summary>Arke reads its settings only when it starts, so right before it starts it gets Moonlight's look for the
        /// theme in use now: monochrome, solid, light-gray accent on dark / dark-gray on light ("theme": "system" also
        /// follows Windows live). It doesn't stay in the background (memory back the moment it closes, and every start
        /// picks up a theme change). Only these keys are touched, with plain text replacement (nothing else rewritten).</summary>
        static void ArkeLook()
        {
            try
            {
                if (Process.GetProcessesByName("arke").Length > 0) return;   // running: it would overwrite the file on exit
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Arke\settings.json");
                if (!File.Exists(f)) return;
                bool light = false;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    if (k != null) light = Convert.ToInt32(k.GetValue("AppsUseLightTheme", 0)) == 1;
                var want = new Dictionary<string, string> { { "theme", "\"system\"" }, { "accent", light ? "\"#3a3a3a\"" : "\"#d8d8d8\"" }, { "dark_shade", "\"black\"" },
                    { "tint", "\"none\"" }, { "material", "\"solid\"" }, { "tray_icon", "false" }, { "keep_running", "false" }, { "win_e_opens_arke", "false" } };
                string t = File.ReadAllText(f), n = t;
                foreach (var kv in want)
                    n = System.Text.RegularExpressions.Regex.Replace(n, "(\"" + kv.Key + "\"\\s*:\\s*)(\"[^\"]*\"|true|false|null)", "${1}" + kv.Value.Replace("$", "$$"));
                if (n != t) { File.WriteAllText(f, n, new UTF8Encoding(false)); Log.Write("arke: Moonlight look (" + (light ? "light" : "dark") + ")"); }
            }
            catch (Exception e) { Log.Write("arke look: " + e.Message); }
        }
        /// <summary>Give memory back now (after a picture-heavy panel closes) instead of at the next timed trim.</summary>
        public static void TrimSoon() { Jobs.Post(delegate { System.Threading.Thread.Sleep(400); GC.Collect(); GC.WaitForPendingFinalizers(); W.SetProcessWorkingSetSize(W.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); }); }
        static readonly uint MyPid = (uint)Process.GetCurrentProcess().Id;
        /// <summary>Settings switch "no-animations": panels open and close instantly.</summary>
        public static bool NoAnim { get { return File.Exists(Paths.Flag("no-animations")); } }
        static void CloseHovered()
        {
            POINT p;
            if (!W.GetCursorPos(out p) && Input.HavePt) p = Input.LastPt;
            IntPtr h = W.WindowFromPoint(p);
            if (h != IntPtr.Zero) h = W.GetAncestor(h, 2);
            if (!Closable(h)) h = W.GetForegroundWindow();
            if (!Closable(h)) return;
            W.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
        }
        static bool Closable(IntPtr h)
        {
            if (h == IntPtr.Zero || !W.IsWindowVisible(h)) return false;
            if (W.PidOf(h) == MyPid) return false;
            string c = W.ClassOf(h);
            return c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd" && c != "Shell_SecondaryTrayWnd";
        }
        static void Notifications_Test(string text)
        {
            UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = string.IsNullOrEmpty(text) ? "Toasts are on" : text, Body = "Top right, right under the bar. The line drains, then it slides away." }); });
        }
        static void Settings(string args)
        {
            Run.Python("settings_app.py", args);
        }

        // ---------------------------------------------------------------- talking to the running shell
        static void Send(string action)
        {
            IntPtr h = W.FindWindow(null, HubTitle);
            if (h == IntPtr.Zero) return;
            var bytes = Encoding.Unicode.GetBytes(action + "\0");
            IntPtr p = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            var cds = new COPYDATASTRUCT { dwData = (IntPtr)0x4D4C, cbData = bytes.Length, lpData = p };
            IntPtr pc = Marshal.AllocHGlobal(Marshal.SizeOf(cds)); Marshal.StructureToPtr(cds, pc, false);
            IntPtr r; W.SendMessageTimeout(h, 0x004A, IntPtr.Zero, pc, 0x2, 3000, out r);
            Marshal.FreeHGlobal(pc); Marshal.FreeHGlobal(p);
        }

        class Hub : Form
        {
            public Hub()
            {
                Text = HubTitle; ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; Size = new System.Drawing.Size(1, 1);
                StartPosition = FormStartPosition.Manual; Location = new System.Drawing.Point(-32000, -32000);
                CreateHandle();
                W.ChangeWindowMessageFilterEx(Handle, 0x004A, 1, IntPtr.Zero);
                AddClipboardFormatListener(Handle);   // screenshots: see Notifications.ClipboardChanged
            }
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
            protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }
            protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= (int)W.WS_EX_TOOLWINDOW; return cp; } }
            static uint taskbarCreated = W.RegisterWindowMessage("TaskbarCreated");
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x031D) { Features.ClipboardChanged(); Notifications.ClipboardChanged(); return; }   // WM_CLIPBOARDUPDATE
                if (m.Msg == 0x004A)
                {
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    if (cds.dwData.ToInt64() == 0x4D4C)
                    {
                        string s = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0');
                        Log.Write("action: " + s);
                        Internal(s); m.Result = (IntPtr)1; return;
                    }
                }
                if (m.Msg == taskbarCreated && taskbarCreated != 0)
                {
                    // Explorer restarted: our bars must claim their strip again
                    ExplorerSeenAt = DateTime.Now;
                    foreach (var b in Bars) b.Reregister();
                    Tray.ExplorerRestarted();
                    RestartTilingSoon("explorer restarted");
                }
                base.WndProc(ref m);
            }
        }
    }
}
