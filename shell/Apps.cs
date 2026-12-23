// Moonlight shell: open app windows (for the dock), pinned apps, and the catalog of installed apps (for the launcher).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Moonlight
{
    public class AppWin { public IntPtr Hwnd; public string Title = "", ExePath = "", AppId = "", Key = ""; public bool Flashing; }

    public class DockItem
    {
        public string Key = "", Name = "", Target = "", Args = "", ExePath = "", AppId = "";
        public bool Pinned; public Bitmap Icon; public List<AppWin> Windows = new List<AppWin>();
    }

    public class Pin { public string Key = "", Name = "", Target = "", Args = "", ExePath = "", AppId = ""; }

    /// <summary>An ordered list of pinned apps saved as JSON (one for the bar, one for the launcher).</summary>
    public class PinList
    {
        readonly string file; readonly List<Pin> items = new List<Pin>();
        public PinList(string name) { file = Path.Combine(Paths.Root, name); }
        public List<Pin> Items { get { lock (items) return items.ToList(); } }
        /// <summary>Pins that start an exe by its full path follow the app when an update moves it to a new folder.</summary>
        public void Heal()
        {
            int n = 0;
            lock (items)
                foreach (var p in items)
                {
                    string was = p.ExePath, to = Shortcuts.Moved(p.ExePath), t = Shortcuts.Moved(p.Target);
                    if (t != null) { p.Target = t; n++; }
                    if (to != null) { p.ExePath = to; if (p.Key == Apps.KeyFor("", was)) p.Key = Apps.KeyFor("", to); n++; }
                }
            if (n > 0) { Log.Write("pins: followed " + n + " moved path(s) in " + Path.GetFileName(file)); Save(); }
        }
        public void Load()
        {
            var list = new List<Pin>();
            try
            {
                if (File.Exists(file))
                    foreach (var o in Json.List(Json.Parse(File.ReadAllText(file))))
                        list.Add(new Pin { Key = Json.Str(o, "key"), Name = Json.Str(o, "name"), Target = Json.Str(o, "target"), Args = Json.Str(o, "args"), ExePath = Json.Str(o, "exe"), AppId = Json.Str(o, "appid") });
            }
            catch (Exception e) { Log.Write("pins " + Path.GetFileName(file) + ": " + e.Message); }
            lock (items) { items.Clear(); items.AddRange(list); }
        }
        void Save()
        {
            var arr = new List<object>();
            lock (items) foreach (var p in items) arr.Add(new Dictionary<string, object> { { "key", p.Key }, { "name", p.Name }, { "target", p.Target }, { "args", p.Args }, { "exe", p.ExePath }, { "appid", p.AppId } });
            try { File.WriteAllText(file, Json.Write(arr)); } catch (Exception e) { Log.Write("pins save: " + e.Message); }
            Apps.PinsChanged();
        }
        static bool Same(Pin p, string key, string exe, string target)
        {
            return p.Key == key
                || (!string.IsNullOrEmpty(exe) && string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(target) && string.Equals(p.Target, target, StringComparison.OrdinalIgnoreCase));
        }
        public bool Has(string key, string exe, string target) { lock (items) return items.Any(p => Same(p, key, exe, target)); }
        public void Add(string key, string name, string target, string args, string exe, string appId)
        {
            lock (items)
            {
                if (items.Any(p => Same(p, key, exe, target))) return;
                items.Add(new Pin { Key = key, Name = name ?? "", Target = target ?? "", Args = args ?? "", ExePath = exe ?? "", AppId = appId ?? "" });
            }
            Save();
        }
        public void Remove(string key, string exe, string target) { lock (items) items.RemoveAll(p => Same(p, key, exe, target)); Save(); }
        public void MoveTo(string key, int index)
        {
            lock (items)
            {
                int i = items.FindIndex(p => p.Key == key);
                index = Math.Max(0, Math.Min(items.Count - 1, index));
                if (i < 0 || i == index) return;
                var p0 = items[i]; items.RemoveAt(i); items.Insert(index, p0);
            }
            Save();
        }
        public void Move(string key, int delta)
        {
            lock (items)
            {
                int i = items.FindIndex(p => p.Key == key); int j = i + delta;
                if (i < 0 || j < 0 || j >= items.Count) return;
                var p0 = items[i]; items.RemoveAt(i); items.Insert(j, p0);
            }
            Save();
        }
    }

    public static class Apps
    {
        public static volatile List<AppWin> Open = new List<AppWin>();
        public static volatile IntPtr Foreground;
        public static event Action Changed;
        static readonly AutoResetEvent wake = new AutoResetEvent(true);
        static WinEventProc evProc = OnEvent;
        static readonly Dictionary<IntPtr, AppWin> known = new Dictionary<IntPtr, AppWin>();
        static readonly List<IntPtr> order = new List<IntPtr>();
        public static List<Pin> Pins = new List<Pin>();

        public static void Start()
        {
            LoadPins();
            Program.UI(delegate
            {
                W.SetWinEventHook(0x8000, 0x8003, IntPtr.Zero, evProc, 0, 0, 2);   // create, destroy, show, hide
                W.SetWinEventHook(0x800C, 0x800C, IntPtr.Zero, evProc, 0, 0, 2);   // name change
                W.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, evProc, 0, 0, 2);   // cloaked / uncloaked
                W.SetWinEventHook(3, 3, IntPtr.Zero, evProc, 0, 0, 2);             // foreground
                W.SetWinEventHook(0x16, 0x17, IntPtr.Zero, evProc, 0, 0, 2);       // minimize start / end
            });
            var t = new Thread(Loop); t.IsBackground = true; t.Name = "apps"; t.Start();
        }
        static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || child != 0) return;
            if (ev == 3) { Foreground = hwnd; }
            wake.Set();
        }
        static void Loop()
        {
            while (true)
            {
                wake.WaitOne(5000);
                Thread.Sleep(40);   // gather a burst of events into one refresh
                try { Refresh(); } catch (Exception e) { Log.Write("apps: " + e.Message); }
            }
        }

        public static bool IsAppWindow(IntPtr h)
        {
            if (!W.IsWindowVisible(h)) return false;
            uint ex = W.ExStyle(h);
            if ((ex & W.WS_EX_TOOLWINDOW) != 0 && (ex & W.WS_EX_APPWINDOW) == 0) return false;
            if (W.GetWindow(h, 4) != IntPtr.Zero && (ex & W.WS_EX_APPWINDOW) == 0) return false;   // owned popups
            int cloak = W.Cloaked(h);
            if (cloak != 0 && cloak != 2) return false;   // 2 = hidden by the shell/komorebi (other workspace): still open
            if (W.GetWindowTextLength(h) == 0) return false;
            string cls = W.ClassOf(h);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Windows.UI.Core.CoreWindow") return false;
            if (W.PidOf(h) == Program.Pid) return false;
            if (cls == "ApplicationFrameWindow" && W.FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null) == IntPtr.Zero && cloak != 0) return false;
            return true;
        }

        static void Refresh()
        {
            Foreground = W.GetForegroundWindow();
            var now = new List<IntPtr>();
            W.EnumWindows(delegate (IntPtr h, IntPtr l) { if (IsAppWindow(h)) now.Add(h); return true; }, IntPtr.Zero);
            bool changed = false;
            foreach (var h in now)
            {
                AppWin a;
                string title = W.Title(h);
                if (!known.TryGetValue(h, out a))
                {
                    a = new AppWin { Hwnd = h, ExePath = W.ExePath(h) };
                    a.AppId = Icons.AppId(h) ?? "";
                    if (W.ClassOf(h) == "ApplicationFrameWindow")
                    {
                        IntPtr core = W.FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                        if (core != IntPtr.Zero) { string id = Icons.AppId(core); if (!string.IsNullOrEmpty(id)) a.AppId = id; a.ExePath = W.ExePath(core); }
                    }
                    a.Key = KeyFor(a.AppId, a.ExePath);
                    known[h] = a; order.Add(h); changed = true;
                }
                if (a.Title != title) { a.Title = title; changed = true; }
            }
            var gone = known.Keys.Where(h => !now.Contains(h)).ToList();
            foreach (var h in gone) { known.Remove(h); order.Remove(h); changed = true; }
            var list = order.Select(h => known[h]).ToList();
            Open = list;
            if (changed || true) { var c = Changed; if (c != null) c(); }
        }

        public static string KeyFor(string appId, string exePath)
        {
            if (!string.IsNullOrEmpty(appId)) return "id:" + appId.ToLowerInvariant();
            return "exe:" + (exePath ?? "").ToLowerInvariant();
        }

        // -------------------------------------------------------------- dock = pins + running
        public static List<DockItem> Dock()
        {
            var items = new List<DockItem>(); var byKey = new Dictionary<string, DockItem>();
            List<Pin> pins; lock (Pins) pins = Pins.ToList();
            foreach (var p in pins)
            {
                var d = new DockItem { Key = p.Key, Name = p.Name, Target = p.Target, Args = p.Args, ExePath = p.ExePath, AppId = p.AppId, Pinned = true };
                items.Add(d); byKey[p.Key] = d;
                if (!string.IsNullOrEmpty(p.ExePath)) byKey["exe:" + p.ExePath.ToLowerInvariant()] = d;
                if (!string.IsNullOrEmpty(p.AppId)) byKey["id:" + p.AppId.ToLowerInvariant()] = d;
            }
            foreach (var a in Open)
            {
                DockItem d;
                if (!byKey.TryGetValue(a.Key, out d) && !byKey.TryGetValue("exe:" + a.ExePath.ToLowerInvariant(), out d))
                {
                    d = new DockItem { Key = a.Key, Name = AppName(a), ExePath = a.ExePath, AppId = a.AppId,
                        Target = !string.IsNullOrEmpty(a.AppId) ? "shell:AppsFolder\\" + a.AppId : a.ExePath };
                    items.Add(d); byKey[a.Key] = d;
                }
                d.Windows.Add(a);
            }
            return items;
        }

        public static string AppName(AppWin a)
        {
            try
            {
                if (!string.IsNullOrEmpty(a.ExePath) && File.Exists(a.ExePath))
                {
                    var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(a.ExePath);
                    if (!string.IsNullOrEmpty(vi.FileDescription) && vi.FileDescription.Length < 40) return vi.FileDescription;
                }
            }
            catch { }
            string t = a.Title; int i = t.LastIndexOf(" - "); return i > 0 ? t.Substring(i + 3) : t;
        }

        public static Bitmap IconFor(DockItem d, int size)
        {
            if (d.Windows.Count > 0) { var b = Icons.ForWindow(d.Windows[0].Hwnd, d.Windows[0].ExePath, size); if (b != null) return b; }
            if (!string.IsNullOrEmpty(d.Target)) { var b = Icons.Shell(d.Target, size); if (b != null) return b; }
            if (!string.IsNullOrEmpty(d.ExePath)) return Icons.Shell(d.ExePath, size);
            return null;
        }

        // -------------------------------------------------------------- pins (bar) + launcher pins
        public static readonly PinList BarPins = new PinList("pins.json");
        public static readonly PinList LauncherPins = new PinList("launcher-pins.json");
        public static void LoadPins() { BarPins.Load(); LauncherPins.Load(); lock (Pins) { Pins.Clear(); Pins.AddRange(BarPins.Items); } }
        internal static void PinsChanged() { lock (Pins) { Pins.Clear(); Pins.AddRange(BarPins.Items); } var c = Changed; if (c != null) c(); }
        public static bool IsPinned(string key, string exe) { return BarPins.Has(key, exe, null); }
        public static void PinItem(DockItem d) { PinApp(d.Key, d.Name, d.Target, d.Args, d.ExePath, d.AppId); }
        public static void PinApp(string key, string name, string target, string args, string exe, string appId) { BarPins.Add(key, name, target, args, exe, appId); }
        public static void Unpin(string key, string exe) { BarPins.Remove(key, exe, null); }
        public static void MovePin(string key, int delta) { BarPins.Move(key, delta); }
        /// <summary>The installed-app entry (launcher catalog) for a dock item, so its launcher pin gets the proper name and shortcut.</summary>
        public static AppEntry CatalogMatch(DockItem d)
        {
            foreach (var e in Catalog.All)
            {
                if (!string.IsNullOrEmpty(d.AppId) && string.Equals(e.AppId, d.AppId, StringComparison.OrdinalIgnoreCase)) return e;
                if (!string.IsNullOrEmpty(d.ExePath) && string.Equals(e.ExePath, d.ExePath, StringComparison.OrdinalIgnoreCase)) return e;
                if (!string.IsNullOrEmpty(d.Target) && string.Equals(e.Target, d.Target, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }
        public static void PinToLauncher(DockItem d)
        {
            var e = CatalogMatch(d);
            if (e != null) LauncherPins.Add(KeyFor(e.AppId, e.ExePath), e.Name, e.Target, "", e.ExePath, e.AppId);
            else LauncherPins.Add(d.Key, d.Name, d.Target, d.Args, d.ExePath, d.AppId);
        }

        // -------------------------------------------------------------- actions
        public static void Launch(DockItem d)
        {
            if (!string.IsNullOrEmpty(d.Target)) Run.Shell(d.Target, d.Args);
            else if (!string.IsNullOrEmpty(d.ExePath)) Run.Shell(d.ExePath, "");
        }
        /// <summary>Click on a dock icon: start it, bring it forward, cycle its windows, or tuck it away if it is in front.</summary>
        public static void Click(DockItem d)
        {
            if (d.Windows.Count == 0) { Launch(d); return; }
            IntPtr fg = W.GetForegroundWindow();
            int idx = d.Windows.FindIndex(w => w.Hwnd == fg);
            if (idx >= 0 && d.Windows.Count == 1) { W.ShowWindowAsync(fg, 6); return; }   // focused -> minimize
            var next = d.Windows[idx >= 0 ? (idx + 1) % d.Windows.Count : 0];
            Focus(next.Hwnd);
        }
        public static void Focus(IntPtr h)
        {
            // a window on another workspace: switch there first (komorebi), then raise it
            var st = Komorebi.State;
            foreach (var m in st.Monitors)
                for (int i = 0; i < m.Workspaces.Count; i++)
                    if (i != m.Focused && m.Workspaces[i].Hwnds.Contains(h))
                    {
                        int mi = m.Index, wi = i;
                        Jobs.Post(delegate { Workspaces.Goto(wi, mi); Thread.Sleep(60); W.Activate(h); });
                        return;
                    }
            Jobs.Post(delegate { W.Activate(h); });
        }
        public static void CloseAll(DockItem d) { foreach (var w in d.Windows) W.PostMessage(w.Hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); }
    }

    /// <summary>Everything installed (Start menu apps, Store apps), for the launcher.</summary>
    public class AppEntry { public string Name = "", Target = "", ExePath = "", AppId = ""; public string Lower = ""; }

    public static class Catalog
    {
        public static volatile List<AppEntry> All = new List<AppEntry>();
        static DateTime loaded = DateTime.MinValue;
        static int busy;
        static readonly string CacheFile = Path.Combine(Paths.Root, "apps-cache.json");

        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        public static void Init()
        {
            try
            {
                if (File.Exists(CacheFile))
                {
                    var list = new List<AppEntry>();
                    foreach (var o in Json.List(Json.Parse(File.ReadAllText(CacheFile))))
                    {
                        var e = new AppEntry { Name = Json.Str(o, "n"), Target = Json.Str(o, "t"), ExePath = Json.Str(o, "e"), AppId = Json.Str(o, "a") };
                        e.Lower = e.Name.ToLowerInvariant(); list.Add(e);
                    }
                    All = list;
                }
            }
            catch { }
            Refresh();
        }

        public static void Refresh()
        {
            if ((DateTime.Now - loaded).TotalSeconds < 30) return;
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            var t = new Thread(delegate ()
            {
                try { Shortcuts.Heal(); } catch (Exception e) { Log.Write("shortcuts: " + e.Message); }
                try { Load(); loaded = DateTime.Now; }
                catch (Exception e) { Log.Write("catalog: " + e.Message); }
                finally { busy = 0; }
            });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal; t.Start();
        }

        static void Load()
        {
            var list = new List<AppEntry>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name, path = item.Path;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) continue;
                string ln = name.ToLowerInvariant();
                if (ln.Contains("uninstall") || ln.Contains("readme") || ln.Contains("documentation") || ln.EndsWith(" help") || ln.Contains("release notes")) continue;
                if (!seen.Add(name + "|" + path)) continue;
                var e = new AppEntry { Name = name, Lower = ln, Target = "shell:AppsFolder\\" + path };
                string exe = ResolveKnownFolder(path);
                if (exe != null) e.ExePath = exe; else if (!path.Contains("\\")) e.AppId = path;
                list.Add(e);
            }
            System.Runtime.InteropServices.Marshal.ReleaseComObject(folder); System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            All = list;
            var arr = list.Select(e => (object)new Dictionary<string, object> { { "n", e.Name }, { "t", e.Target }, { "e", e.ExePath }, { "a", e.AppId } }).ToList();
            try { File.WriteAllText(CacheFile, Json.Write(arr)); } catch { }
            Log.Write("catalog: " + list.Count + " apps");
            // warm every app icon in the background, so the launcher never waits on the shell while you type
            foreach (var e in list) { try { Icons.Shell(e.Target, IconSize); } catch { } }
            Log.Write("catalog icons ready");
        }
        public static int IconSize = 32;

        /// <summary>AppsFolder names desktop apps like "{6D809377-...}\Mozilla Firefox\firefox.exe": turn that into a real path.</summary>
        public static string ResolveKnownFolder(string p)
        {
            if (p.Length > 38 && p[0] == '{' && p[37] == '}')
            {
                try
                {
                    Guid g = new Guid(p.Substring(1, 36)); IntPtr s;
                    if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out s) == 0)
                    {
                        string root = Marshal.PtrToStringUni(s); Marshal.FreeCoTaskMem(s);
                        return Path.Combine(root, p.Substring(39));
                    }
                }
                catch { }
            }
            if (p.Length > 3 && p[1] == ':' && p[2] == '\\') return p;
            return null;
        }
    }
}
