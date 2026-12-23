// Moonlight shell: keeps app shortcuts alive. Roblox, Discord and other self-updating apps install every update into a
// new folder (Roblox\Versions\version-xxxx) and delete the old one, but don't always move their shortcuts along: the
// shortcut then points at nothing and loses its icon. Moonlight checks at start, whenever the app list is read again
// (opening the launcher), and shortly after Roblox changes its Versions folder, and points dead shortcuts and pins at the
// same program in the newest version folder. Only shortcut files are changed, never the apps.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Moonlight
{
    public static class Shortcuts
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int ev, uint flags, string item1, IntPtr item2);

        class Seen { public DateTime Stamp; public string Target = "", Icon = ""; }
        static readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        static readonly object gate = new object();
        static FileSystemWatcher watcher; static int turn;

        static string[] Roots()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(home, @"Documents\Desktop Shortcuts"),
                Path.Combine(data, @"Microsoft\Internet Explorer\Quick Launch")
            }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        /// <summary>Where a program that is no longer at this path lives now: the same file name in the newest folder next
        /// to its old version folder. Null when it is still there, isn't in a version folder, or is really gone.</summary>
        public static string Moved(string exe)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || exe.Length < 4 || exe[1] != ':' || File.Exists(exe)) return null;
                string dir = Path.GetDirectoryName(exe), name = Path.GetFileName(exe), ver = Path.GetFileName(dir), all = Path.GetDirectoryName(dir);
                if (string.IsNullOrEmpty(all) || !ver.Any(char.IsDigit) || !Directory.Exists(all)) return null;
                return Directory.GetDirectories(all).Where(d => Path.GetFileName(d).Any(char.IsDigit)).Select(d => Path.Combine(d, name)).Where(File.Exists)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault();
            }
            catch { return null; }
        }

        /// <summary>Repairs every dead shortcut and pin it can. Runs on a single-threaded-apartment thread (COM). A shortcut
        /// that hasn't changed since the last look isn't opened again, so a normal pass only checks that files exist.</summary>
        public static int Heal()
        {
            int n = 0;
            lock (gate)
            {
                dynamic wsh = null;
                try
                {
                    foreach (string root in Roots())
                    {
                        string[] files; try { files = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories); } catch { continue; }
                        foreach (string f in files)
                        {
                            try
                            {
                                DateTime stamp = File.GetLastWriteTimeUtc(f); Seen s;
                                if (!seen.TryGetValue(f, out s) || s.Stamp != stamp)
                                {
                                    if (wsh == null) wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                                    dynamic l = wsh.CreateShortcut(f);
                                    s = new Seen { Stamp = stamp, Target = (string)l.TargetPath ?? "", Icon = IconFile((string)l.IconLocation) };
                                    Marshal.ReleaseComObject(l); seen[f] = s;
                                }
                                string target = Moved(s.Target), icon = Moved(s.Icon);
                                if (target == null && icon == null) continue;
                                if (wsh == null) wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                                dynamic k = wsh.CreateShortcut(f);
                                if (target != null)
                                {
                                    k.TargetPath = target;
                                    string wd = (string)k.WorkingDirectory;
                                    if (!string.IsNullOrEmpty(wd) && !Directory.Exists(wd)) k.WorkingDirectory = Path.GetDirectoryName(target);
                                }
                                if (icon != null)
                                {
                                    string at = (string)k.IconLocation; int c = at.LastIndexOf(',');
                                    k.IconLocation = icon + (c > 0 ? at.Substring(c) : ",0");
                                }
                                k.Save(); Marshal.ReleaseComObject(k); seen.Remove(f);
                                SHChangeNotify(0x2000, 0x0005, f, IntPtr.Zero);   // Windows re-reads the item and its icon
                                Log.Write("shortcut repaired: " + Path.GetFileName(f) + " -> " + (target ?? icon)); n++;
                            }
                            catch (Exception e) { Log.Write("shortcut " + Path.GetFileName(f) + ": " + e.Message); }
                        }
                    }
                }
                finally { if (wsh != null) Marshal.ReleaseComObject(wsh); }
            }
            if (n > 0) Icons.Forget();
            Apps.BarPins.Heal(); Apps.LauncherPins.Heal();
            return n;
        }
        static string IconFile(string loc)
        {
            if (string.IsNullOrEmpty(loc)) return "";
            int c = loc.LastIndexOf(','); return Environment.ExpandEnvironmentVariables(c >= 0 ? loc.Substring(0, c) : loc);
        }

        /// <summary>Roblox updates while you play or start it: look again once its Versions folder has settled.</summary>
        public static void Watch()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\Versions");
                if (!Directory.Exists(dir)) return;
                watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.DirectoryName, IncludeSubdirectories = false };
                FileSystemEventHandler h = delegate { Soon(15000); };
                watcher.Created += h; watcher.Deleted += h; watcher.Renamed += delegate { Soon(15000); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Write("shortcuts watch: " + e.Message); }
        }
        /// <summary>One check after things have been quiet for this long, and another two minutes later (a slow download).</summary>
        public static void Soon(int ms)
        {
            int me = Interlocked.Increment(ref turn);
            Action look = delegate
            {
                if (me != turn) return;
                var t = new Thread(delegate () { try { Heal(); } catch (Exception e) { Log.Write("shortcuts: " + e.Message); } });
                t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Name = "shortcuts"; t.Start();
            };
            Later.Run(ms, look); Later.Run(ms + 120000, look);
        }
    }
}
