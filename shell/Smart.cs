// Moonlight shell: the launcher's smart answers. Nothing runs until you type, and each one is a few microseconds:
//   2^10 * sqrt(16)       real calculator (powers, sqrt sin cos tan log ln abs round, pi, e, "15% of 80")
//   5 km to mi            units: length, mass, temperature, data, time, speed, volume
//   255 to hex  0xff      number bases
//   g / yt / w / gh / r / maps <words>      search Google, YouTube, Wikipedia, GitHub, Reddit, Maps
//   :fire                 emoji (Enter copies)          clip [words]   clipboard history (Super+Shift+V)
//   win <title>           every open window, any workspace   ws 3       go to workspace 3
//   kill <name>           end an app                    timer 5m tea / timers
//   note <text> / notes   quick notes                   pass 24 / uuid
//   #ff8800  rgb(1,2,3)   colors                        time / time tokyo / date
//   f <name>              files in your Desktop, Documents, Downloads, Pictures, Videos, Music
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Moonlight
{
    public static class Smart
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static Result R(string title, string sub, int glyph, Action go) { return new Result { Title = title, Sub = sub, Glyph = Theme.Glyph(glyph), Score = 5000, Go = go }; }
        static void Copy(string s) { try { Clipboard.SetText(s); } catch { } }
        static string Num(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return d.ToString(Inv);
            return Math.Abs(d) >= 1e15 || (Math.Abs(d) < 1e-6 && d != 0) ? d.ToString("G10", Inv) : Math.Round(d, 10).ToString("0.##########", Inv);
        }

        /// <summary>Smart answers for what was typed. exclusive: a prefix mode ("clip", ":", "kill "...) shows only these.</summary>
        public static List<Result> For(string q, out bool exclusive)
        {
            exclusive = false; var o = new List<Result>();
            string t = q.Trim(); string tl = t.ToLowerInvariant();
            if (t.Length == 0) return o;
            try
            {
                if (Bang(t, o)) { exclusive = true; return o; }
                if (tl == "clip" || tl.StartsWith("clip ")) { ClipResults(t.Length > 4 ? t.Substring(5).Trim() : "", o); exclusive = true; return o; }
                if (t.StartsWith(":") && t.Length > 1) { Emoji(t.Substring(1).ToLowerInvariant(), o); exclusive = true; return o; }
                if (tl.StartsWith("kill ")) { Kill(t.Substring(5).Trim(), o); exclusive = true; return o; }
                if (tl.StartsWith("win ")) { WindowList(t.Substring(4).Trim(), o); exclusive = true; return o; }
                if (tl.StartsWith("f ") && t.Length > 3) { FileSearch(t.Substring(2).Trim(), o); exclusive = true; return o; }
                if (tl == "timers" || tl.StartsWith("timer")) { TimerCmd(t, o); exclusive = true; return o; }
                if (tl == "notes" || tl.StartsWith("note ")) { NoteCmd(t, o); exclusive = true; return o; }
                if (tl.StartsWith("pass") && Regex.IsMatch(tl, @"^pass(word)?\s*\d*$")) { Pass(tl, o); exclusive = true; return o; }
                if (tl == "uuid" || tl == "guid") { string g = Guid.NewGuid().ToString(); o.Add(R(g, "New UUID  ·  Enter copies", 0xF0B8A, () => Copy(g))); exclusive = true; return o; }
                if (tl == "time" || tl.StartsWith("time ")) { Time(tl.Length > 4 ? tl.Substring(5).Trim() : "", o); exclusive = true; return o; }
                if (tl == "date" || tl == "today") { Date(o); exclusive = true; return o; }
                var mw = Regex.Match(tl, @"^ws\s*([1-9])$"); if (mw.Success) { int n = int.Parse(mw.Groups[1].Value) - 1; o.Add(R("Workspace " + (n + 1), "Go there", 0xF0570, () => Jobs.Post(delegate { Workspaces.Goto(n, -1); }))); exclusive = true; return o; }
                if (Bases(tl, o)) return o;   // before colors: 0b1010 is a number, not #0B1010
                if (ColorAnswer(t, o)) { exclusive = true; return o; }
                if (Units(tl, o)) return o;
                Calc(tl, o);
            }
            catch (Exception e) { Log.Write("smart: " + e.Message); }
            return o;
        }

        // ------------------------------------------------------------ calculator (recursive descent, no eval)
        static void Calc(string s, List<Result> o)
        {
            var pc = Regex.Match(s, @"^([\d.]+)\s*%\s*of\s*([\d.,]+)$");
            if (pc.Success) { double r = double.Parse(pc.Groups[1].Value, Inv) / 100 * double.Parse(pc.Groups[2].Value.Replace(",", ""), Inv); string rs = Num(r); o.Add(R("= " + rs, s + "  ·  Enter copies", 0xF00EC, () => Copy(rs))); return; }
            if (!s.Any(char.IsDigit) && !s.Contains("pi")) return;
            if (!Regex.IsMatch(s, @"[-+*/^%()]|sqrt|sin|cos|tan|log|ln|abs|round|floor|ceil|exp")) return;
            if (Regex.IsMatch(s, @"[a-df-hj-mo-oq-z]{4,}") && !Regex.IsMatch(s, @"sqrt|round|floor|ceil|asin|acos|atan")) return;   // a word, not math
            var p = new Expr(s.Replace(",", "").Replace("×", "*").Replace("÷", "/"));
            double v = p.Parse(); if (!p.Done) return;
            string str = Num(v); o.Add(R("= " + str, "Enter copies the result", 0xF00EC, () => Copy(str)));
        }
        class Expr
        {
            readonly string s; int i;
            public Expr(string x) { s = x; }
            public bool Done { get { Ws(); return i >= s.Length; } }
            void Ws() { while (i < s.Length && s[i] == ' ') i++; }
            bool Eat(char c) { Ws(); if (i < s.Length && s[i] == c) { i++; return true; } return false; }
            public double Parse() { return Sum(); }
            double Sum() { double v = Prod(); while (true) { if (Eat('+')) v += Prod(); else if (Eat('-')) v -= Prod(); else return v; } }
            double Prod() { double v = Pow(); while (true) { if (Eat('*')) v *= Pow(); else if (Eat('/')) v /= Pow(); else if (Eat('%')) v %= Pow(); else return v; } }
            double Pow() { double b = Unary(); if (Eat('^')) return Math.Pow(b, Pow()); return b; }
            double Unary() { if (Eat('-')) return -Unary(); if (Eat('+')) return Unary(); return Atom(); }
            double Atom()
            {
                Ws();
                if (Eat('(')) { double v = Sum(); if (!Eat(')')) throw new FormatException(); return v; }
                int st = i;
                if (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.'))
                {
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    if (i < s.Length && (s[i] == 'e' || s[i] == 'E') && i + 1 < s.Length && (char.IsDigit(s[i + 1]) || s[i + 1] == '-')) { i += 2; while (i < s.Length && char.IsDigit(s[i])) i++; }
                    return double.Parse(s.Substring(st, i - st), Inv);
                }
                while (i < s.Length && char.IsLetter(s[i])) i++;
                string f = s.Substring(st, i - st);
                if (f == "pi") return Math.PI; if (f == "e") return Math.E; if (f == "tau") return 2 * Math.PI;
                if (f.Length == 0) throw new FormatException();
                double a = Unary();
                switch (f)
                {
                    case "sqrt": return Math.Sqrt(a); case "abs": return Math.Abs(a); case "round": return Math.Round(a);
                    case "floor": return Math.Floor(a); case "ceil": return Math.Ceiling(a); case "exp": return Math.Exp(a);
                    case "ln": return Math.Log(a); case "log": return Math.Log10(a);
                    case "sin": return Math.Sin(a); case "cos": return Math.Cos(a); case "tan": return Math.Tan(a);
                    case "asin": return Math.Asin(a); case "acos": return Math.Acos(a); case "atan": return Math.Atan(a);
                }
                throw new FormatException();
            }
        }

        // ------------------------------------------------------------ units
        static readonly Dictionary<string, KeyValuePair<string, double>> U = BuildUnits();
        static Dictionary<string, KeyValuePair<string, double>> BuildUnits()
        {
            var d = new Dictionary<string, KeyValuePair<string, double>>();
            Action<string, double, string[]> add = (kind, f, names) => { foreach (var n in names) d[n] = new KeyValuePair<string, double>(kind, f); };
            add("len", 0.001, new[] { "mm" }); add("len", 0.01, new[] { "cm" }); add("len", 1, new[] { "m", "meter", "meters", "metre" }); add("len", 1000, new[] { "km", "kilometer", "kilometers" });
            add("len", 0.0254, new[] { "in", "inch", "inches", "\"" }); add("len", 0.3048, new[] { "ft", "foot", "feet", "'" }); add("len", 0.9144, new[] { "yd", "yard", "yards" });
            add("len", 1609.344, new[] { "mi", "mile", "miles" }); add("len", 1852, new[] { "nmi" });
            add("mass", 0.001, new[] { "mg" }); add("mass", 1, new[] { "g", "gram", "grams" }); add("mass", 1000, new[] { "kg", "kilo", "kilos" }); add("mass", 1e6, new[] { "t", "ton", "tonne" });
            add("mass", 28.349523125, new[] { "oz", "ounce", "ounces" }); add("mass", 453.59237, new[] { "lb", "lbs", "pound", "pounds" }); add("mass", 6350.29318, new[] { "st", "stone" });
            add("data", 0.125, new[] { "bit", "bits" }); add("data", 1, new[] { "b", "byte", "bytes" }); add("data", 1e3, new[] { "kb" }); add("data", 1e6, new[] { "mb" }); add("data", 1e9, new[] { "gb" }); add("data", 1e12, new[] { "tb" });
            add("data", 1024, new[] { "kib" }); add("data", 1048576, new[] { "mib" }); add("data", 1073741824, new[] { "gib" }); add("data", 1099511627776, new[] { "tib" });
            add("time", 0.001, new[] { "ms" }); add("time", 1, new[] { "s", "sec", "secs", "second", "seconds" }); add("time", 60, new[] { "min", "mins", "minute", "minutes" });
            add("time", 3600, new[] { "h", "hr", "hrs", "hour", "hours" }); add("time", 86400, new[] { "d", "day", "days" }); add("time", 604800, new[] { "wk", "week", "weeks" }); add("time", 31557600, new[] { "yr", "year", "years" });
            add("speed", 1, new[] { "m/s", "mps" }); add("speed", 1 / 3.6, new[] { "km/h", "kmh", "kph" }); add("speed", 0.44704, new[] { "mph" }); add("speed", 0.514444, new[] { "kn", "knot", "knots" });
            add("vol", 0.001, new[] { "ml" }); add("vol", 1, new[] { "l", "liter", "liters", "litre" }); add("vol", 3.785411784, new[] { "gal", "gallon", "gallons" });
            add("vol", 0.946352946, new[] { "qt", "quart" }); add("vol", 0.473176473, new[] { "pt", "pint" }); add("vol", 0.2365882365, new[] { "cup", "cups" }); add("vol", 0.0295735296, new[] { "floz" });
            foreach (var n in new[] { "c", "°c", "celsius", "f", "°f", "fahrenheit", "k", "kelvin" }) d[n] = new KeyValuePair<string, double>("temp", 0);
            return d;
        }
        static bool Units(string s, List<Result> o)
        {
            var m = Regex.Match(s, @"^(-?[\d.,]+)\s*([a-z°/""']+)\s+(?:to|in|as|=)\s+([a-z°/""']+)$");
            if (!m.Success) return false;
            KeyValuePair<string, double> a, b;
            if (!U.TryGetValue(m.Groups[2].Value, out a) || !U.TryGetValue(m.Groups[3].Value, out b) || a.Key != b.Key) return false;
            double v = double.Parse(m.Groups[1].Value.Replace(",", ""), Inv), r;
            if (a.Key == "temp")
            {
                char fu = m.Groups[2].Value.TrimStart('°')[0], tu = m.Groups[3].Value.TrimStart('°')[0];
                double c = fu == 'c' ? v : fu == 'f' ? (v - 32) * 5 / 9 : v - 273.15;
                r = tu == 'c' ? c : tu == 'f' ? c * 9 / 5 + 32 : c + 273.15;
            }
            else r = v * a.Value / b.Value;
            string rs = Num(Math.Round(r, 6)) + " " + m.Groups[3].Value;
            o.Add(R(rs, m.Groups[1].Value + " " + m.Groups[2].Value + "  ·  Enter copies", 0xF1A7D, () => Copy(rs)));
            return true;
        }
        static bool Bases(string s, List<Result> o)
        {
            long v; string src;
            var m = Regex.Match(s, @"^(\d+)\s+(?:to|in)\s+(hex|bin|binary|oct|octal|dec)$");
            if (m.Success) { v = long.Parse(m.Groups[1].Value); src = m.Groups[1].Value; }
            else if (Regex.IsMatch(s, @"^0x[0-9a-f]{1,15}$")) { v = Convert.ToInt64(s.Substring(2), 16); src = s; }
            else if (Regex.IsMatch(s, @"^0b[01]{1,62}$")) { v = Convert.ToInt64(s.Substring(2), 2); src = s; }
            else return false;
            var forms = new[] { new[] { "dec", v.ToString() }, new[] { "hex", "0x" + v.ToString("X") }, new[] { "bin", "0b" + Convert.ToString(v, 2) }, new[] { "oct", "0o" + Convert.ToString(v, 8) } };
            string want = m.Success ? m.Groups[2].Value.Substring(0, 3) : "";
            foreach (var f in forms.OrderBy(f => f[0] == want ? 0 : 1))
            {
                string val = f[1]; o.Add(R(val, f[0] + " of " + src + "  ·  Enter copies", 0xF0B8A, () => Copy(val)));
            }
            return true;
        }

        // ------------------------------------------------------------ web search shortcuts
        static readonly Dictionary<string, string[]> Bangs = new Dictionary<string, string[]>
        {
            { "g", new[] { "Google", "https://www.google.com/search?q=" } }, { "yt", new[] { "YouTube", "https://www.youtube.com/results?search_query=" } },
            { "w", new[] { "Wikipedia", "https://en.wikipedia.org/w/index.php?search=" } }, { "gh", new[] { "GitHub", "https://github.com/search?q=" } },
            { "r", new[] { "Reddit", "https://www.reddit.com/search/?q=" } }, { "maps", new[] { "Maps", "https://www.google.com/maps/search/" } },
            { "ddg", new[] { "DuckDuckGo", "https://duckduckgo.com/?q=" } }, { "?", new[] { "the web", "https://duckduckgo.com/?q=" } },
        };
        static bool Bang(string t, List<Result> o)
        {
            string key, rest;
            if (t.StartsWith("?") && t.Length > 1) { key = "?"; rest = t.Substring(1).Trim(); }
            else { int sp = t.IndexOf(' '); if (sp < 1) return false; key = t.Substring(0, sp).ToLowerInvariant(); rest = t.Substring(sp + 1).Trim(); }
            string[] b; if (!Bangs.TryGetValue(key, out b) || rest.Length == 0) return false;
            string url = b[1] + Uri.EscapeDataString(rest);
            o.Add(R("Search " + b[0] + " for \"" + rest + "\"", url, 0xF0349, () => Run.Shell(url, "")));
            return true;
        }

        // ------------------------------------------------------------ emoji
        static readonly string[] EmojiTable = (
            "smile 😄|grin 😁|joy 😂|rofl 🤣|wink 😉|blush 😊|heart_eyes 😍|kiss 😘|yum 😋|cool 😎|thinking 🤔|neutral 😐|eyeroll 🙄|smirk 😏|sad 😢|cry 😭|angry 😠|rage 😡|" +
            "skull 💀|ghost 👻|clown 🤡|poop 💩|alien 👽|robot 🤖|fire 🔥|100 💯|sparkles ✨|star ⭐|moon 🌙|sun ☀️|rainbow 🌈|snow ❄️|zap ⚡|boom 💥|heart ❤️|black_heart 🖤|" +
            "white_heart 🤍|broken_heart 💔|thumbsup 👍|thumbsdown 👎|clap 👏|pray 🙏|wave 👋|ok 👌|muscle 💪|eyes 👀|brain 🧠|point_up ☝️|fingers_crossed 🤞|middle 🖕|" +
            "party 🎉|gift 🎁|cake 🎂|trophy 🏆|medal 🥇|crown 👑|gem 💎|money 💰|dollar 💵|rocket 🚀|car 🚗|plane ✈️|house 🏠|game 🎮|joystick 🕹️|music 🎵|headphones 🎧|" +
            "mic 🎤|camera 📷|tv 📺|phone 📱|computer 💻|keyboard ⌨️|lock 🔒|key 🔑|bulb 💡|tools 🛠️|hammer 🔨|gear ⚙️|bell 🔔|check ✅|x ❌|warning ⚠️|question ❓|" +
            "exclamation ❗|arrow_right ➡️|arrow_left ⬅️|up ⬆️|down ⬇️|pizza 🍕|burger 🍔|fries 🍟|taco 🌮|sushi 🍣|coffee ☕|tea 🍵|beer 🍺|cookie 🍪|apple 🍎|" +
            "cat 🐱|dog 🐶|fox 🦊|panda 🐼|monkey 🐒|unicorn 🦄|dragon 🐉|snake 🐍|bug 🐛|butterfly 🦋|tree 🌳|flower 🌸|rose 🌹|cactus 🌵|wave_water 🌊|earth 🌍|" +
            "sleep 😴|sick 🤢|hot 🥵|cold 🥶|nerd 🤓|shush 🤫|salute 🫡|melt 🫠|sob 😭|hug 🤗|facepalm 🤦|shrug 🤷|ninja 🥷|zombie 🧟|vampire 🧛|santa 🎅|tada 🎉|" +
            "flag 🏁|calendar 📅|clock ⏰|hourglass ⏳|book 📖|pencil ✏️|memo 📝|pin 📌|link 🔗|chart 📈|mail 📧|package 📦|cart 🛒|soccer ⚽|basketball 🏀").Split('|');
        static void Emoji(string q, List<Result> o)
        {
            foreach (var e in EmojiTable)
            {
                int sp = e.IndexOf(' '); string name = e.Substring(0, sp), ch = e.Substring(sp + 1);
                if (q.Length > 0 && name.IndexOf(q, StringComparison.Ordinal) < 0) continue;
                string c = ch; o.Add(new Result { Title = ch + "   " + name.Replace('_', ' '), Sub = "Enter copies the emoji", Glyph = Theme.Glyph(0xF0785), Score = name.StartsWith(q) ? 5100 : 5000, Go = () => Copy(c) });
                if (o.Count >= 40) break;
            }
            o.Sort((a, b) => b.Score.CompareTo(a.Score));
        }

        // ------------------------------------------------------------ clipboard history (kept in memory only)
        static void ClipResults(string q, List<Result> o)
        {
            var items = Features.ClipItems();
            if (items.Count == 0) { o.Add(R("Nothing copied yet", "Text you copy shows up here (kept in memory only, never saved)", 0xF014C, null)); return; }
            foreach (var s in items)
            {
                if (q.Length > 0 && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string one = s.Replace("\r", "").Replace("\n", " ⏎ ").Replace("\t", " "); if (one.Length > 90) one = one.Substring(0, 90) + "…";
                string full = s; o.Add(R(one, s.Length + " characters  ·  Enter copies it again", 0xF014C, () => Copy(full)));
            }
            o.Add(R("Clear clipboard history", "Forget everything listed here", 0xF0A7A, Features.ClearClips));
        }

        // ------------------------------------------------------------ windows / processes
        static void WindowList(string q, List<Result> o)
        {
            foreach (var a in Apps.Open)
            {
                if (q.Length > 0 && a.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && Path.GetFileNameWithoutExtension(a.ExePath).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                IntPtr h = a.Hwnd; string ws = "";
                foreach (var m in Komorebi.State.Monitors) foreach (var w in m.Workspaces) if (w.Hwnds.Contains(h)) ws = "workspace " + w.Name + (Komorebi.State.Monitors.Count > 1 ? " on monitor " + (m.Index + 1) : "");
                var r = R(a.Title, Path.GetFileNameWithoutExtension(a.ExePath) + (ws != "" ? "  ·  " + ws : ""), 0xF0614, () => Apps.Focus(h));
                try { r.Icon = Icons.ForWindow(h, a.ExePath, 32); } catch { }
                o.Add(r);
            }
            if (o.Count == 0) o.Add(R("No open window matches \"" + q + "\"", "", 0xF0614, null));
        }
        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "csrss", "winlogon", "wininit", "lsass", "services", "smss", "svchost", "dwm", "system", "idle", "registry", "fontdrvhost", "moonlight-shell", "explorer", "sihost", "ctfmon" };
        static void Kill(string q, List<Result> o)
        {
            if (q.Length < 2) { o.Add(R("Type part of the app's name", "kill chrome", 0xF0156, null)); return; }
            foreach (var g in Process.GetProcesses().Where(p => p.ProcessName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 && !Protected.Contains(p.ProcessName)).GroupBy(p => p.ProcessName).Take(12))
            {
                var ps = g.ToList(); long mb = 0; foreach (var p in ps) try { mb += p.WorkingSet64; } catch { }
                string name = g.Key;
                o.Add(R("End " + name, ps.Count + " process" + (ps.Count == 1 ? "" : "es") + "  ·  " + (mb >> 20) + " MB  ·  unsaved work in it is lost", 0xF0156, () => { foreach (var p in ps) try { p.Kill(); } catch { } Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = name + " ended", Body = "" }); }); }));
            }
            if (o.Count == 0) o.Add(R("Nothing called \"" + q + "\" is running", "", 0xF0156, null));
        }

        // ------------------------------------------------------------ timers, notes, passwords
        static void TimerCmd(string t, List<Result> o)
        {
            var m = Regex.Match(t, @"^timer\s+((?:\d+\s*[hms]\s*)+|\d+)\s*(.*)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                int secs = 0; string spec = m.Groups[1].Value.Replace(" ", "").ToLowerInvariant();
                if (Regex.IsMatch(spec, @"^\d+$")) secs = int.Parse(spec) * 60;
                else foreach (Match p in Regex.Matches(spec, @"(\d+)([hms])")) secs += int.Parse(p.Groups[1].Value) * (p.Groups[2].Value == "h" ? 3600 : p.Groups[2].Value == "m" ? 60 : 1);
                string label = m.Groups[2].Value.Trim(); if (label == "") label = "Timer";
                if (secs > 0 && secs <= 86400) { int s = secs; o.Add(R("Start " + Features.Dur(secs) + " timer" + (label != "Timer" ? ": " + label : ""), "A notification and a chime when it's done", 0xF13AB, () => Features.StartTimer(s, label))); }
            }
            foreach (var tm in Features.Timers())
            {
                var x = tm; o.Add(R(x.Label + "  ·  " + Features.Dur((int)Math.Max(0, (x.Due - DateTime.Now).TotalSeconds)) + " left", "Enter cancels it", 0xF13AB, () => Features.CancelTimer(x)));
            }
            if (o.Count == 0) o.Add(R("timer 5m tea", "Type a time: 30s, 10m, 1h30m (a plain number is minutes)", 0xF13AB, null));
        }
        static readonly string NotesFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Moonlight Notes.md");
        static void NoteCmd(string t, List<Result> o)
        {
            if (t.StartsWith("note ", StringComparison.OrdinalIgnoreCase) && t.Length > 5)
            {
                string text = t.Substring(5).Trim();
                o.Add(R("Save note: " + text, "Added to Documents\\Moonlight Notes.md", 0xF09ED, () =>
                {
                    try { File.AppendAllText(NotesFile, "- " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + text + Environment.NewLine); Program.UI(delegate { Toasts.Show(new Note { App = "Moonlight", Title = "Note saved", Body = text }); }); } catch { }
                }));
            }
            o.Add(R("Open notes", NotesFile, 0xF09ED, () => { if (!File.Exists(NotesFile)) File.WriteAllText(NotesFile, "# Moonlight notes" + Environment.NewLine); Run.Shell(NotesFile, ""); }));
            try { if (File.Exists(NotesFile)) foreach (var l in File.ReadAllLines(NotesFile).Reverse().Where(l => l.StartsWith("- ")).Take(6)) o.Add(R(l.Substring(2), "Recent note", 0xF09ED, null)); } catch { }
        }
        static void Pass(string t, List<Result> o)
        {
            var m = Regex.Match(t, @"(\d+)"); int n = m.Success ? Math.Max(8, Math.Min(128, int.Parse(m.Groups[1].Value))) : 20;
            const string set = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+";
            var b = new byte[n]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(b);
            var sb = new StringBuilder(); foreach (var x in b) sb.Append(set[x % set.Length]);
            string pw = sb.ToString();
            o.Add(R(new string('•', Math.Min(n, 32)) + "  (" + n + " characters)", "Strong random password  ·  Enter copies it (never shown or saved)", 0xF0306, () => Copy(pw)));
        }

        // ------------------------------------------------------------ colors
        static bool ColorAnswer(string t, List<Result> o)
        {
            int r, g, b;
            var hx = Regex.Match(t, @"^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$");
            var rg = Regex.Match(t, @"^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$", RegexOptions.IgnoreCase);
            if (hx.Success && (t.StartsWith("#") || Regex.IsMatch(t, "[a-fA-F]")))
            {
                string h = hx.Groups[1].Value; if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
                r = Convert.ToInt32(h.Substring(0, 2), 16); g = Convert.ToInt32(h.Substring(2, 2), 16); b = Convert.ToInt32(h.Substring(4, 2), 16);
            }
            else if (rg.Success) { r = Math.Min(255, int.Parse(rg.Groups[1].Value)); g = Math.Min(255, int.Parse(rg.Groups[2].Value)); b = Math.Min(255, int.Parse(rg.Groups[3].Value)); }
            else return false;
            var c = Color.FromArgb(r, g, b);
            string hex = "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2"), rgb = "rgb(" + r + ", " + g + ", " + b + ")";
            string hsl = "hsl(" + (int)Math.Round(c.GetHue()) + ", " + (int)Math.Round(c.GetSaturation() * 100) + "%, " + (int)Math.Round(c.GetBrightness() * 100) + "%)";
            var sw = new Bitmap(32, 32); using (var gr = Graphics.FromImage(sw)) { gr.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (var br = new SolidBrush(c)) gr.FillEllipse(br, 2, 2, 28, 28); using (var pn = new Pen(Color.FromArgb(90, 90, 90))) gr.DrawEllipse(pn, 2, 2, 28, 28); }
            foreach (var v in new[] { hex, rgb, hsl }) { string x = v; var res = R(x, "Enter copies", 0xF0266, () => Copy(x)); res.Icon = sw; o.Add(res); }
            return true;
        }

        // ------------------------------------------------------------ time and date
        static readonly string[][] Cities =
        {
            new[] { "new york", "Eastern Standard Time" }, new[] { "toronto", "Eastern Standard Time" }, new[] { "chicago", "Central Standard Time" }, new[] { "denver", "Mountain Standard Time" },
            new[] { "los angeles", "Pacific Standard Time" }, new[] { "vancouver", "Pacific Standard Time" }, new[] { "london", "GMT Standard Time" }, new[] { "paris", "Romance Standard Time" },
            new[] { "berlin", "W. Europe Standard Time" }, new[] { "moscow", "Russian Standard Time" }, new[] { "dubai", "Arabian Standard Time" }, new[] { "mumbai", "India Standard Time" },
            new[] { "singapore", "Singapore Standard Time" }, new[] { "tokyo", "Tokyo Standard Time" }, new[] { "seoul", "Korea Standard Time" }, new[] { "sydney", "AUS Eastern Standard Time" },
            new[] { "sao paulo", "E. South America Standard Time" }, new[] { "mexico city", "Central Standard Time (Mexico)" }, new[] { "utc", "UTC" },
        };
        static void Time(string q, List<Result> o)
        {
            foreach (var c in Cities)
            {
                if (q.Length > 0 && !c[0].Contains(q)) continue;
                try
                {
                    var tz = TimeZoneInfo.FindSystemTimeZoneById(c[1]); var t = TimeZoneInfo.ConvertTime(DateTime.Now, tz);
                    string s = t.ToString(Flags.Clock24 ? "HH:mm" : "h:mm tt") + "  " + CultureInfo.CurrentCulture.TextInfo.ToTitleCase(c[0]);
                    double diff = (t - DateTime.Now).TotalHours;
                    o.Add(R(s, t.ToString("dddd") + "  ·  " + (Math.Abs(diff) < 0.01 ? "same as here" : (diff > 0 ? "+" : "") + Num(Math.Round(diff, 1)) + " h from here"), 0xF0150, () => Copy(s)));
                }
                catch { }
            }
        }
        static void Date(List<Result> o)
        {
            var n = DateTime.Now; int week = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(n, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
            string d = n.ToString("dddd, MMMM d, yyyy"); o.Add(R(d, "Week " + week + "  ·  day " + n.DayOfYear + " of " + (DateTime.IsLeapYear(n.Year) ? 366 : 365), 0xF00ED, () => Copy(d)));
            string iso = n.ToString("yyyy-MM-dd"); o.Add(R(iso, "ISO date  ·  Enter copies", 0xF00ED, () => Copy(iso)));
            o.Add(R(((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds).ToString(), "Unix time  ·  Enter copies", 0xF00ED, null));
        }

        // ------------------------------------------------------------ files (your own folders only, list cached for 2 minutes)
        static volatile List<string> fileList; static DateTime fileListAt;
        static void FileSearch(string q, List<Result> o)
        {
            if (fileList == null || (DateTime.Now - fileListAt).TotalMinutes > 2) { fileList = ScanFiles(); fileListAt = DateTime.Now; }
            string ql = q.ToLowerInvariant();
            foreach (var f in fileList.Select(f => new { f, n = Path.GetFileName(f).ToLowerInvariant() }).Where(x => x.n.Contains(ql)).OrderBy(x => x.n.StartsWith(ql) ? 0 : 1).ThenBy(x => x.n.Length).Take(30))
            {
                string p = f.f; bool dir = Directory.Exists(p);
                var r = R(Path.GetFileName(p), p.Replace(Paths.Home, "~"), dir ? 0xF024B : 0xF0214, () => { if (dir) Program.Internal("files " + p); else Run.Shell(p, ""); });
                o.Add(r);
            }
            if (o.Count == 0) o.Add(R("No file called \"" + q + "\"", "Searched Desktop, Documents, Downloads, Pictures, Videos, Music", 0xF0214, null));
        }
        static List<string> ScanFiles()
        {
            var o = new List<string>(); var sw = Stopwatch.StartNew();
            foreach (var root in new[] { "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music" }.Select(x => Path.Combine(Paths.Home, x)))
            {
                var stack = new Stack<KeyValuePair<string, int>>(); stack.Push(new KeyValuePair<string, int>(root, 0));
                while (stack.Count > 0 && o.Count < 40000 && sw.ElapsedMilliseconds < 1500)
                {
                    var d = stack.Pop();
                    try
                    {
                        foreach (var f in Directory.EnumerateFileSystemEntries(d.Key))
                        {
                            FileAttributes fa; try { fa = File.GetAttributes(f); } catch { continue; }
                            if ((fa & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;   // desktop.ini, thumbs.db...
                            o.Add(f);
                            if (d.Value < 6 && Directory.Exists(f) && (File.GetAttributes(f) & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0 && !f.EndsWith("node_modules"))
                                stack.Push(new KeyValuePair<string, int>(f, d.Value + 1));
                        }
                    }
                    catch { }
                }
            }
            return o;
        }
    }
}
