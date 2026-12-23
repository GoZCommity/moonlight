// Moonlight shell: the keybind cheat sheet (Super+/, the power-pill right-click, or the launcher).
// A native overlay built live from ~/.config/whkdrc, Hyprland-cheatsheet style: a dim backdrop with one
// centred panel of key rows grouped into sections, monochrome, matching the rest of the shell. This replaces
// the old keys.py, which opened an Edge --app window (slow, 270 MB, an Edge icon in the dock while open).
// Esc, Super+/ again, or a click anywhere closes it. Never opens over a game (focus-safe).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Moonlight
{
    public class KeySheet : LayerWindow
    {
        public static string Dump;                 // "keys-dump <png>": render once to a file for testing
        float S = 1; Rectangle area; DateTime shownAt;

        public KeySheet()
        {
            NoActivate = false; Topmost = true; Animated = true; AnimDy = 0; Text = "Moonlight Keys"; KeyPreview = true; CreateHandle();
        }

        public void Toggle()
        {
            if (IsOpen) { Dismiss(); return; }
            if (Program.Playing()) return;          // a game is in front: never steal its focus
            POINT p; W.GetCursorPos(out p);
            var scr = Screen.FromPoint(new Point(p.X, p.Y)); area = scr.Bounds; S = Program.ScaleFor(scr);
            Draw(); shownAt = DateTime.Now; Show(); W.Activate(Hwnd); Activate();
        }
        void Dismiss() { Hide(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (IsOpen && (DateTime.Now - shownAt).TotalMilliseconds > 200) Dismiss(); }
        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            Keys key = k & Keys.KeyCode;
            if (key == Keys.Escape || key == Keys.OemQuestion) { Dismiss(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override void OnMouseUp(MouseEventArgs e) { Dismiss(); }

        // ------------------------------------------------------------------ data
        class Row { public string[] Head; public string Last; public string Desc; public float CapsW; }
        class Sec { public string Name; public List<Row> Rows = new List<Row>(); public float H; }

        // friendly names for raw combo tokens (win -> super, arrows, oem_* punctuation)
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "win", "super" }, { "lwin", "super" }, { "return", "enter" },
            { "left", "\u2190" }, { "right", "\u2192" }, { "up", "\u2191" }, { "down", "\u2193" },
            { "oem_2", "/" }, { "oem_3", "`" }, { "oem_4", "[" }, { "oem_6", "]" }, { "oem_comma", "," }, { "oem_period", "." },
            { "oem_minus", "-" }, { "oem_plus", "+" }, { "escape", "esc" }, { "space", "space" }, { "tab", "tab" },
        };
        // first pattern that matches the command wins; ordered specific -> generic
        static readonly Tuple<Regex, string>[] Desc = MakeDesc();
        static Tuple<Regex, string>[] MakeDesc()
        {
            string[,] d = {
                { @"moonlight settings", "Moonlight Settings" },
                { @"ms-settings", "Windows Settings" },
                { @"moonlight launcher", "App launcher" },
                { @"moonlight power", "Power menu" },
                { @"moonlight keys", "This cheat sheet" },
                { @"moonlight notifications", "Notifications" },
                { @"moonlight control", "Control Center" },
                { @"moonlight clipboard", "Clipboard history" },
                { @"moonlight overview", "Workspace overview" },
                { @"moonlight roblox", "Roblox dashboard" },
                { @"moonlight close", "Close window under mouse" },
                { @"moonlight browser", "Web browser" },
                { @"moonlight files", "File manager" },
                { @"moonlight wallpapers", "Wallpaper finder" },
                { @"moonlight next-wallpaper", "Next wallpaper" },
                { @"moonlight pick-color", "Colour picker" },
                { @"moonlight nightshift", "Night Shift" },
                { @"moonlight caffeine", "Caffeine (stay awake)" },
                { @"moonlight lock", "Lock (Moonlight screen)" },
                { @"moonlight tiling toggle", "Tiling on / off" },
                { @"moonlight reload", "Reload config" },
                { @"scratchpad toggle", "Scratchpad show / hide" },
                { @"scratchpad send", "Send to scratchpad" },
                { @"komorebic pin", "Pin on top (all workspaces)" },
                { @"komorebic opacity", "Window opacity" },
                { @"toggle-gaps", "Gaps on / off" },
                { @"toggle-split", "Rotate split" },
                { @"komorebic equalize", "Equal sizes" },
                { @"komorebic center", "Float + centre" },
                { @"show-desktop", "Show desktop" },
                { @"close-workspace", "Close workspace" },
                { @"move-to-workspace-rel prev", "To previous workspace" },
                { @"move-to-workspace-rel next", "To next workspace" },
                { @"move-to-workspace", "Send to workspace" },
                { @"toggle-float", "Toggle floating" },
                { @"toggle-monocle", "Fullscreen (monocle)" },
                { @"toggle-maximize", "Maximise" },
                { @"cycle-layout", "Next layout" },
                { @"komorebic retile", "Retile" },
                { @"toggle-pause", "Pause tiling" },
                { @"cycle-focus", "Cycle focus" },
                { @"resize-axis horizontal", "Resize width" },
                { @"resize-axis vertical", "Resize height" },
                { @"komorebic focus ", "Focus window" },
                { @"komorebic move ", "Move window" },
                { @"start.*wt yazi", "yazi (terminal files)" },
                { @"Floating Terminal", "Floating terminal" },
                { @"start.*\bwt\b", "Terminal" },
                { @"\bexplorer\b", "File Explorer" },
                { @"\bnotepad\b", "Notepad" },
                { @"^rem$|^\$null$", "Blocked (Windows menu)" },
            };
            var list = new List<Tuple<Regex, string>>();
            for (int i = 0; i < d.GetLength(0); i++) list.Add(Tuple.Create(new Regex(d[i, 0], RegexOptions.IgnoreCase), d[i, 1]));
            return list.ToArray();
        }
        static string Describe(string cmd)
        {
            foreach (var t in Desc) if (t.Item1.IsMatch(cmd)) return t.Item2;
            return cmd.Length > 34 ? cmd.Substring(0, 33) + "\u2026" : cmd;
        }
        static string LastKey(List<string> alts)
        {
            if (alts.Count > 2)
            {
                bool allDigits = true; foreach (string a in alts) { int n; if (!int.TryParse(a, out n)) { allDigits = false; break; } }
                if (allDigits) return alts[0] + "\u2013" + alts[alts.Count - 1];
            }
            return string.Join(" ", alts.ToArray());
        }

        static List<Sec> Parse()
        {
            var secs = new List<Sec>();
            Sec cur = null;
            string path = File.Exists(Input.WhkdrcPath) ? Input.WhkdrcPath : Path.Combine(Paths.App, "whkdrc");
            // collect (headTokens, lastToken, desc) then fold rows that differ only in the last key
            var pending = new List<Tuple<Sec, List<string>, string, string>>();   // sec, head, last, desc
            try
            {
                foreach (string raw in File.ReadAllLines(path))
                {
                    string s = raw.Trim();
                    var mh = Regex.Match(s, @"^#\s*-+\s*(.+?)\s*-+\s*$");
                    if (mh.Success) { cur = new Sec { Name = Regex.Replace(mh.Groups[1].Value, @"\(.*?\)", "").Trim() }; secs.Add(cur); continue; }
                    if (s.Length == 0 || s.StartsWith("#") || s.StartsWith(".")) continue;
                    int c = s.IndexOf(" : "); if (c < 0) c = s.IndexOf(':'); if (c < 0) continue;
                    string combo = s.Substring(0, c).Trim(), cmd = s.Substring(c + 1).Trim();
                    if (cmd.StartsWith(":")) cmd = cmd.Substring(1).Trim();
                    if (cur == null) { cur = new Sec { Name = "Keys" }; secs.Add(cur); }
                    var toks = new List<string>();
                    foreach (string part in combo.Split('+'))
                    {
                        string k = part.Trim().ToLowerInvariant(); string nm;
                        if (Names.TryGetValue(k, out nm)) toks.Add(nm);
                        else toks.Add(k.Length == 1 ? k.ToUpperInvariant() : k);
                    }
                    if (toks.Count == 0) continue;
                    var head = toks.GetRange(0, toks.Count - 1);
                    pending.Add(Tuple.Create(cur, head, toks[toks.Count - 1], Describe(cmd)));
                }
            }
            catch { }
            // fold: a run of rows in one section with the same description and the same head collapses to one row
            int i2 = 0;
            while (i2 < pending.Count)
            {
                var p = pending[i2]; var alts = new List<string> { p.Item3 }; int j = i2 + 1;
                while (j < pending.Count && pending[j].Item1 == p.Item1 && pending[j].Item4 == p.Item4 && Same(pending[j].Item2, p.Item2))
                { alts.Add(pending[j].Item3); j++; }
                p.Item1.Rows.Add(new Row { Head = p.Item2.ToArray(), Last = LastKey(alts), Desc = p.Item4 });
                i2 = j;
            }
            // built-in binds the shell handles itself (not in whkdrc) + a couple of Windows ones that still work
            secs.Add(Group("Workspaces & launcher", new[] {
                Kb(new[]{"super"}, "1\u20139", "Go to workspace (slides)"),
                Kb(new[]{"super","ctrl"}, "\u2190 \u2192", "Previous / next workspace"),
                Kb(new[]{"super"}, "scroll", "Previous / next workspace"),
                Kb(new[]{"super"}, "space", "Launcher"),
                Kb(new[]{"super"}, "s", "Launcher (search)"),
            }));
            secs.Add(Group("Mouse", new[] {
                Kb(new[]{"super"}, "drag", "Move any window (un-fullscreens)"),
                Kb(new[]{"super"}, "right-drag", "Resize any window"),
                Kb(new[]{"super"}, "middle-click", "Close window"),
            }));
            secs.Add(Group("Windows (still there)", new[] {
                Kb(new[]{"super"}, "l", "Lock"),
                Kb(new[]{"super","shift"}, "s", "Snip screenshot"),
                Kb(new[]{"super"}, ".", "Emoji picker"),
                Kb(new[]{"ctrl","shift"}, "esc", "Task Manager"),
            }));
            // drop empty sections
            var outl = new List<Sec>(); foreach (var sc in secs) if (sc.Rows.Count > 0) outl.Add(sc);
            return outl;
        }
        static bool Same(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }
        static Row Kb(string[] head, string last, string desc) { return new Row { Head = head, Last = last, Desc = desc }; }
        static Sec Group(string name, Row[] rows) { var s = new Sec { Name = name }; s.Rows.AddRange(rows); return s; }

        // ------------------------------------------------------------------ draw
        public void Draw()
        {
            var secs = Parse();
            // lay out with the current scale; if the panel would overflow the screen, shrink once to fit
            float s = S; var lay = Plan(secs, s);
            float fitW = (area.Width - 40 * S) / lay.Item2, fitH = (area.Height - 40 * S) / lay.Item3;
            float fit = Math.Min(fitW, fitH);
            if (fit < 1f) { s = S * fit; lay = Plan(secs, s); }

            float colW = 322 * s, colGap = 22 * s, pad = 28 * s, rowH = 23 * s, headH = 22 * s, secGap = 16 * s;
            float panelW = lay.Item2, panelH = lay.Item3; int[] colOf = lay.Item1;
            var capF = Theme.Mono(11.5f * s); var sepF = Theme.Mono(11.5f * s); var descF = Theme.Ui(11.5f * s);
            var headF = Theme.Ui(10.5f * s, FontStyle.Bold);

            int w = area.Width, h = area.Height;
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.FromArgb(205, 0, 0, 0));
                    float px = (w - panelW) / 2, py = (h - panelH) / 2;
                    var panel = new RectangleF(px, py, panelW, panelH);
                    Gfx.Fill(g, panel, 18 * s, Color.FromArgb(252, 12, 12, 12));
                    Gfx.Stroke(g, panel, 18 * s, Color.FromArgb(46, 46, 46));
                    // header
                    Gfx.Text(g, Theme.Glyph(0xF0594) + "  keybinds", Theme.Ui(19 * s, FontStyle.Bold), Theme.Bright,
                        new RectangleF(px + pad, py + pad - 4 * s, 320 * s, 30 * s), Gfx.Left);
                    Gfx.Text(g, "live from ~/.config/whkdrc", Theme.Ui(11 * s), Theme.Faint,
                        new RectangleF(px + panelW - 280 * s - pad, py + pad + 4 * s, 280 * s, 20 * s), Gfx.Right);

                    float top = py + pad + 42 * s, left0 = px + pad;
                    var colY = new float[3]; for (int i = 0; i < 3; i++) colY[i] = top;
                    for (int si = 0; si < secs.Count; si++)
                    {
                        var sc = secs[si]; int col = colOf[si];
                        float cx = left0 + col * (colW + colGap), cy = colY[col];
                        Gfx.Text(g, sc.Name.ToUpperInvariant(), headF, Color.FromArgb(122, 122, 122), new RectangleF(cx, cy, colW, headH), Gfx.Left);
                        cy += headH;
                        foreach (var r in sc.Rows)
                        {
                            float kx = cx; float midY = cy + rowH / 2;
                            // modifier caps + the final key cap
                            var caps = new List<string>(r.Head) { r.Last };
                            for (int ci = 0; ci < caps.Count; ci++)
                            {
                                float cw = CapW(g, caps[ci], capF, s);
                                var kr = new RectangleF(kx, midY - 9 * s, cw, 18 * s);
                                Gfx.Fill(g, kr, 6 * s, Color.FromArgb(255, 24, 24, 24));
                                Gfx.Stroke(g, kr, 6 * s, Color.FromArgb(255, 52, 52, 52));
                                Gfx.Text(g, caps[ci], capF, Color.FromArgb(242, 242, 242), kr);
                                kx += cw;
                                if (ci < caps.Count - 1) { Gfx.Text(g, "+", sepF, Color.FromArgb(78, 78, 78), new RectangleF(kx, midY - 9 * s, 11 * s, 18 * s)); kx += 11 * s; }
                            }
                            // description, right-aligned, filling the rest of the column
                            float dx = kx + 8 * s, dw = cx + colW - dx;
                            if (dw > 30 * s) Gfx.Text(g, r.Desc, descF, Color.FromArgb(154, 154, 154), new RectangleF(dx, midY - 9 * s, dw, 18 * s), Gfx.Right);
                            cy += rowH;
                        }
                        colY[col] = cy + secGap;
                    }
                    Gfx.Text(g, "esc   ·   super + /   to close", Theme.Ui(11 * s), Theme.Faint,
                        new RectangleF(px, py + panelH - 26 * s, panelW - pad, 20 * s), Gfx.Right);
                }
                if (Dump != null) { try { bmp.Save(Dump); } catch { } Dump = null; }
                Present(bmp, area.Left, area.Top);
            }
        }

        // returns column assignment per section, panel width, panel height — all for a given scale
        Tuple<int[], float, float> Plan(List<Sec> secs, float s)
        {
            float colW = 322 * s, colGap = 22 * s, pad = 28 * s, rowH = 23 * s, headH = 22 * s, secGap = 16 * s;
            int[] colOf = new int[secs.Count];
            var colH = new float[3];
            for (int i = 0; i < secs.Count; i++)
            {
                int best = 0; for (int c = 1; c < 3; c++) if (colH[c] < colH[best] - 0.01f) best = c;
                colOf[i] = best;
                float sh = headH + secs[i].Rows.Count * rowH;
                colH[best] += sh + secGap;
            }
            float content = 0; for (int c = 0; c < 3; c++) content = Math.Max(content, colH[c] - secGap);
            float panelW = 3 * colW + 2 * colGap + 2 * pad;
            float panelH = pad + 42 * s + content + pad;
            return Tuple.Create(colOf, panelW, panelH);
        }
        static float CapW(Graphics g, string t, Font f, float s)
        {
            float m = Gfx.Measure(g, t, f); return Math.Max(20 * s, m + 14 * s);
        }
    }
}
