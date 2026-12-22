// Moonlight shell: the local encrypted vault. Anything saved through here is written with Windows DPAPI at the
// CurrentUser scope, so only THIS Windows account (signed in with your password) can read it back. It never leaves
// the machine, and it never holds credentials (no passwords, no Roblox .ROBLOSECURITY cookie) — only your own data:
// settings, pins, your Roblox account identity (username + id), and play history.
// Files live in %LOCALAPPDATA%\Moonlight\vault\<name>.dat .
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Moonlight
{
    public static class Vault
    {
        /// <summary>Raised (on the Jobs thread already, since writes come from there) after any vault file changes,
        /// so the cross-PC sync can push a fresh bundle.</summary>
        public static event Action Changed;
        static void Fire() { var c = Changed; if (c != null) try { c(); } catch { } }
        [StructLayout(LayoutKind.Sequential)] struct BLOB { public int cb; public IntPtr pb; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string d, IntPtr e, IntPtr r, IntPtr p, int f, ref BLOB o);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref BLOB i, IntPtr d, IntPtr e, IntPtr r, IntPtr p, int f, ref BLOB o);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        static string Dir { get { return Paths.Flag("vault"); } }
        static string File_(string name) { return Path.Combine(Dir, name + ".dat"); }

        public static byte[] Protect(byte[] data)
        {
            var i = new BLOB { cb = data.Length, pb = Marshal.AllocHGlobal(Math.Max(1, data.Length)) }; var o = new BLOB();
            try { Marshal.Copy(data, 0, i.pb, data.Length); if (!CryptProtectData(ref i, "Moonlight vault", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref o)) return null; var r = new byte[o.cb]; Marshal.Copy(o.pb, r, 0, o.cb); return r; }
            finally { Marshal.FreeHGlobal(i.pb); if (o.pb != IntPtr.Zero) LocalFree(o.pb); }
        }
        public static byte[] Unprotect(byte[] data)
        {
            var i = new BLOB { cb = data.Length, pb = Marshal.AllocHGlobal(Math.Max(1, data.Length)) }; var o = new BLOB();
            try { Marshal.Copy(data, 0, i.pb, data.Length); if (!CryptUnprotectData(ref i, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref o)) return null; var r = new byte[o.cb]; Marshal.Copy(o.pb, r, 0, o.cb); return r; }
            finally { Marshal.FreeHGlobal(i.pb); if (o.pb != IntPtr.Zero) LocalFree(o.pb); }
        }

        /// <summary>Saves text encrypted. Returns false on failure (nothing is written).</summary>
        public static bool WriteText(string name, string text)
        {
            try
            {
                var enc = Protect(Encoding.UTF8.GetBytes(text ?? "")); if (enc == null) { Log.Write("vault: could not encrypt " + name); return false; }
                Directory.CreateDirectory(Dir);
                string f = File_(name), tmp = f + ".tmp";
                File.WriteAllBytes(tmp, enc); if (File.Exists(f)) File.Delete(f); File.Move(tmp, f);
                if (name != "sync-pw" && !name.StartsWith("_")) Fire();   // sync-pw is internal; don't loop on it
                return true;
            }
            catch (Exception e) { Log.Write("vault write " + name + ": " + e.Message); return false; }
        }
        /// <summary>Reads text back, or null if it isn't there / another account wrote it.</summary>
        public static string ReadText(string name)
        {
            try { string f = File_(name); if (!File.Exists(f)) return null; var raw = Unprotect(File.ReadAllBytes(f)); return raw == null ? null : Encoding.UTF8.GetString(raw); }
            catch (Exception e) { Log.Write("vault read " + name + ": " + e.Message); return null; }
        }
        public static bool Exists(string name) { return File.Exists(File_(name)); }
        public static void Delete(string name) { try { if (File.Exists(File_(name))) File.Delete(File_(name)); } catch { } }

        // ================================================================== portable, password-locked bundle (cross-PC)
        // A .mlv bundle holds the whole vault encrypted with a PASSWORD (not DPAPI), so it can move between the user's
        // PCs. The password protects it in transit; on each PC the imported data goes back under that machine's DPAPI.
        // Format: "MLV1" | salt(16) | iv(16) | hmac-sha256(32 over salt|iv|cipher) | AES-256-CBC(json of name->base64 raw)
        const string Magic = "MLV1";
        static readonly string[] Portable = { "roblox-games", "roblox-places", "roblox-pins", "roblox-account", "settings" };

        static void Derive(string password, byte[] salt, out byte[] encKey, out byte[] macKey)
        {
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password ?? ""), salt, 200000, HashAlgorithmName.SHA256))
            { var k = kdf.GetBytes(64); encKey = k.Take(32).ToArray(); macKey = k.Skip(32).ToArray(); }
        }
        /// <summary>Builds the encrypted bundle bytes from every portable vault file this account can read.</summary>
        public static byte[] MakeBundle(string password)
        {
            var map = new Dictionary<string, object>();
            foreach (var n in Portable.Concat(ExtraNames()).Distinct())
            {
                string f = File_(n); if (!File.Exists(f)) continue;
                var raw = Unprotect(File.ReadAllBytes(f)); if (raw == null) continue;
                map[n] = Convert.ToBase64String(raw);
            }
            map["_saved"] = DateTime.UtcNow.Ticks;
            byte[] plain = Encoding.UTF8.GetBytes(Json.Write(map));
            byte[] salt = Rand(16), iv = Rand(16), encKey, macKey; Derive(password, salt, out encKey, out macKey);
            byte[] cipher;
            using (var aes = Aes.Create()) { aes.KeySize = 256; aes.Key = encKey; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; using (var e = aes.CreateEncryptor()) cipher = e.TransformFinalBlock(plain, 0, plain.Length); }
            byte[] head = Encoding.ASCII.GetBytes(Magic).Concat(salt).Concat(iv).ToArray();
            byte[] mac; using (var h = new HMACSHA256(macKey)) mac = h.ComputeHash(head.Concat(cipher).ToArray());
            return head.Concat(mac).Concat(cipher).ToArray();
        }
        /// <summary>Opens a bundle with the password and writes each file back into the local (DPAPI) vault.
        /// Returns the names restored, or null on a wrong password / corrupt file.</summary>
        public static List<string> OpenBundle(byte[] data, string password)
        {
            try
            {
                if (data.Length < 68 || Encoding.ASCII.GetString(data, 0, 4) != Magic) return null;
                byte[] salt = data.Skip(4).Take(16).ToArray(), iv = data.Skip(20).Take(16).ToArray(), mac = data.Skip(36).Take(32).ToArray(), cipher = data.Skip(68).ToArray(), encKey, macKey;
                Derive(password, salt, out encKey, out macKey);
                byte[] want; using (var h = new HMACSHA256(macKey)) want = h.ComputeHash(data.Take(4).Concat(salt).Concat(iv).Concat(cipher).ToArray());
                if (!want.SequenceEqual(mac)) return null;   // wrong password or tampered
                byte[] plain; using (var aes = Aes.Create()) { aes.KeySize = 256; aes.Key = encKey; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; using (var d = aes.CreateDecryptor()) plain = d.TransformFinalBlock(cipher, 0, cipher.Length); }
                var map = Json.Parse(Encoding.UTF8.GetString(plain)) as IDictionary<string, object>; if (map == null) return null;
                var done = new List<string>();
                foreach (var kv in map) { if (kv.Key.StartsWith("_")) continue; try { WriteText(kv.Key, Encoding.UTF8.GetString(Convert.FromBase64String(kv.Value.ToString()))); done.Add(kv.Key); } catch { } }
                return done;
            }
            catch { return null; }
        }
        public static long BundleStamp(byte[] data, string password)
        {
            try { var tmp = OpenPreview(data, password); return tmp == null ? 0 : Json.Long(tmp, "_saved"); } catch { return 0; }
        }
        static object OpenPreview(byte[] data, string password)
        {
            if (data.Length < 68 || Encoding.ASCII.GetString(data, 0, 4) != Magic) return null;
            byte[] salt = data.Skip(4).Take(16).ToArray(), iv = data.Skip(20).Take(16).ToArray(), mac = data.Skip(36).Take(32).ToArray(), cipher = data.Skip(68).ToArray(), encKey, macKey;
            Derive(password, salt, out encKey, out macKey);
            byte[] want; using (var h = new HMACSHA256(macKey)) want = h.ComputeHash(data.Take(4).Concat(salt).Concat(iv).Concat(cipher).ToArray());
            if (!want.SequenceEqual(mac)) return null;
            byte[] plain; using (var aes = Aes.Create()) { aes.KeySize = 256; aes.Key = encKey; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; using (var d = aes.CreateDecryptor()) plain = d.TransformFinalBlock(cipher, 0, cipher.Length); }
            return Json.Parse(Encoding.UTF8.GetString(plain));
        }
        static IEnumerable<string> ExtraNames()
        {
            try { return Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.dat").Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => n != "sync-pw" && !n.StartsWith("_")) : new string[0]; }
            catch { return new string[0]; }
        }
        static byte[] Rand(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }

        /// <summary>Writes a password-locked bundle to a file (menu "Export"). Returns false on failure.</summary>
        public static bool ExportTo(string path, string password)
        {
            try { File.WriteAllBytes(path, MakeBundle(password)); return true; } catch (Exception e) { Log.Write("vault export: " + e.Message); return false; }
        }
        /// <summary>Reads a .mlv file and restores it. Returns the count restored, or -1 on a wrong password / bad file.</summary>
        public static int ImportFrom(string path, string password)
        {
            try { var l = OpenBundle(File.ReadAllBytes(path), password); return l == null ? -1 : l.Count; } catch (Exception e) { Log.Write("vault import: " + e.Message); return -1; }
        }
    }
}
