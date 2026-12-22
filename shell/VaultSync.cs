// Moonlight shell: cross-PC vault sync. You pick a folder that already syncs between your computers (OneDrive, a
// shared drive, a USB stick) and a password. Moonlight keeps one password-locked bundle (moonlight-vault.mlv) there:
// it writes a fresh one whenever your vault changes, and pulls a newer one in when another PC wrote it. The password
// is held in THIS PC's DPAPI vault, so the sync runs unattended here, while the bundle itself needs the password to
// open anywhere else — exactly the "only my password gets in" idea.
// Config: data\vault-sync.json {"folder":"...","on":true}. The password lives in the vault as "sync-pw".
using System;
using System.IO;
using System.Threading;

namespace Moonlight
{
    public static class VaultSync
    {
        const string Bundle = "moonlight-vault.mlv";
        static string Cfg { get { return Paths.Flag("vault-sync.json"); } }
        static int pushQueued; static long lastSeen; static DateTime lastPush; static FileSystemWatcher watcher;
        static volatile bool busy;

        public static bool On { get { var o = Read(); return o != null && Json.Get(o, "on") is bool && (bool)Json.Get(o, "on") && Folder().Length > 0; } }
        public static string Folder() { var o = Read(); return o == null ? "" : Json.Str(o, "folder"); }
        static object Read() { try { return File.Exists(Cfg) ? Json.Parse(File.ReadAllText(Cfg)) : null; } catch { return null; } }
        static string Path_ { get { string f = Folder(); return f.Length == 0 ? "" : System.IO.Path.Combine(f, Bundle); } }
        static string Pw { get { return Vault.ReadText("sync-pw") ?? ""; } }

        /// <summary>Turn on with a folder + password (password saved in this PC's DPAPI vault). Pushes right away.</summary>
        public static string Enable(string folder, string password)
        {
            folder = (folder ?? "").Trim().Trim('"');
            if (folder.Length == 0 || !Directory.Exists(folder)) return "That folder doesn't exist.";
            if ((password ?? "").Length < 4) return "Pick a longer password (4+ characters).";
            Vault.WriteText("sync-pw", password);
            File.WriteAllText(Cfg, Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "folder", folder }, { "on", true } }));
            Start(); Jobs.Post(delegate { Pull(true); Push(); });
            return "";
        }
        public static void Disable() { try { if (File.Exists(Cfg)) { var o = Read(); File.WriteAllText(Cfg, Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "folder", Json.Str(o, "folder") }, { "on", false } })); } } catch { } StopWatch(); }

        public static void Start()
        {
            Vault.Changed -= OnVaultChanged; Vault.Changed += OnVaultChanged;
            if (!On) return;
            Jobs.Post(delegate { Pull(false); });
            Watch();
        }
        static void OnVaultChanged() { if (On) SchedulePush(); }
        static void SchedulePush()
        {
            if (Interlocked.Exchange(ref pushQueued, 1) == 1) return;
            Later.Run(2500, delegate { Jobs.Post(delegate { pushQueued = 0; Push(); }); });
        }

        static void Push()
        {
            if (!On || busy) return; string path = Path_, pw = Pw; if (path.Length == 0 || pw.Length == 0) return;
            try
            {
                busy = true;
                var bytes = Vault.MakeBundle(pw);
                long stamp = Vault.BundleStamp(bytes, pw);
                Directory.CreateDirectory(Folder());
                string tmp = path + ".tmp"; File.WriteAllBytes(tmp, bytes); if (File.Exists(path)) File.Delete(path); File.Move(tmp, path);
                lastSeen = stamp; lastPush = DateTime.Now;
                Log.Write("vault sync: pushed (" + bytes.Length + " bytes)");
            }
            catch (Exception e) { Log.Write("vault sync push: " + e.Message); }
            finally { busy = false; }
        }
        /// <summary>Pull the bundle if another PC wrote a newer one. force = import even if timestamps tie (first setup).</summary>
        static void Pull(bool force)
        {
            if (!On || busy) return; string path = Path_, pw = Pw; if (path.Length == 0 || pw.Length == 0 || !File.Exists(path)) return;
            try
            {
                busy = true;
                var bytes = File.ReadAllBytes(path);
                long stamp = Vault.BundleStamp(bytes, pw);
                if (stamp == 0) { Log.Write("vault sync: can't open the bundle (wrong password?)"); return; }
                if (!force && stamp <= lastSeen) return;   // not newer than what we already have
                if ((DateTime.Now - lastPush).TotalSeconds < 3) return;   // we just wrote it ourselves
                var done = Vault.OpenBundle(bytes, pw);
                if (done != null) { lastSeen = stamp; Log.Write("vault sync: pulled " + done.Count + " item(s) from another PC"); RobloxDash.Reload(); Program.UI(Program.RedrawBars); }
            }
            catch (Exception e) { Log.Write("vault sync pull: " + e.Message); }
            finally { busy = false; }
        }

        static void Watch()
        {
            StopWatch(); string f = Folder(); if (f.Length == 0 || !Directory.Exists(f)) return;
            try
            {
                watcher = new FileSystemWatcher(f, Bundle) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
                FileSystemEventHandler h = delegate { Later.Run(900, delegate { Jobs.Post(delegate { Pull(false); }); }); };
                watcher.Changed += h; watcher.Created += h; watcher.Renamed += delegate { Later.Run(900, delegate { Jobs.Post(delegate { Pull(false); }); }); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Write("vault sync watch: " + e.Message); }
        }
        static void StopWatch() { try { if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; } } catch { } }

        public static string Status()
        {
            if (!On) return "off";
            return "on  ·  " + Folder() + (File.Exists(Path_) ? "  ·  bundle present" : "  ·  no bundle yet");
        }
    }
}
