// Moonlight shell: a tiny weather fetch for the Control Center. Uses wttr.in (no API key; it locates you by IP),
// cached ~20 min, fetched on a background thread. If it's offline or slow, nothing shows — it never blocks anything.
using System;
using System.Net;
using System.Text;

namespace Moonlight
{
    public static class Weather
    {
        public static volatile string Temp = "", Cond = "";
        public static event Action Changed;
        static DateTime fetched; static volatile bool busy;
        public static bool Have { get { return Temp.Length > 0; } }

        public static void Refresh()
        {
            if (busy) return;
            if (Have && (DateTime.Now - fetched).TotalMinutes < 20) return;
            busy = true;
            Jobs.Post(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (var c = new WebClient())
                    {
                        c.Headers["User-Agent"] = "curl/8"; c.Encoding = Encoding.UTF8;   // wttr.in gives the plain format only to curl-like clients
                        string r = c.DownloadString("https://wttr.in/?format=%t|%C");
                        var parts = r.Trim().Split('|');
                        if (parts.Length >= 2 && parts[0].Length > 0 && parts[0].IndexOf("nknown", StringComparison.Ordinal) < 0 && parts[0].IndexOf('<') < 0)
                        {
                            Temp = parts[0].Replace("+", "").Trim(); Cond = parts[1].Trim(); fetched = DateTime.Now;
                            var ch = Changed; if (ch != null) Program.UI(delegate { try { ch(); } catch { } });
                        }
                    }
                }
                catch { }
                finally { busy = false; }
            });
        }
        /// <summary>A Material-Design glyph for the current condition.</summary>
        public static int Glyph()
        {
            string c = Cond.ToLowerInvariant();
            if (c.Contains("snow") || c.Contains("sleet") || c.Contains("blizzard")) return 0xF0F36; // snowflake
            if (c.Contains("thunder")) return 0xF0593;                                               // lightning
            if (c.Contains("rain") || c.Contains("drizzle") || c.Contains("shower")) return 0xF0597; // rainy
            if (c.Contains("fog") || c.Contains("mist") || c.Contains("haze")) return 0xF0591;       // foggy
            if (c.Contains("overcast") || c.Contains("cloud")) return 0xF0590;                       // cloudy
            if (c.Contains("clear") || c.Contains("sunny")) return 0xF0599;                          // sunny
            if (c.Contains("partly")) return 0xF0595;                                                // partly cloudy
            return 0xF0590;
        }
    }
}
