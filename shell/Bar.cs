// Moonlight shell: the top bar (one per monitor). Floating monochrome pills, drawn natively in one pass:
//  [moon | workspaces] [dock: pinned + open apps]      [media | clock]      tray [cpu mem net vol bell] [settings power]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Moonlight
{
    public class Hit
    {
        public RectangleF R; public string Id = "", Tip = "";
        public Action Left, Right, Middle; public Action<int> Wheel; public Action<Point> RightAt;
    }

    public class Bar : LayerWindow
    {
        public static string Dump;   // test: save the composed bar bitmap to this path once
        public Screen Scr; public float S = 1f;
        public int H { get { return (int)Math.Round(40 * S); } }
        public float PillTop { get { return 6 * S; } }
        public float PillH { get { return 30 * S; } }
        /// <summary>Screen y where the pills end: toasts and popups line up right under it.</summary>
        public int PillBottom { get { return Scr.Bounds.Top + (int)Math.Round(PillTop + PillH); } }
        public float RightEdge;   // screen x of the right edge of the last pill
        public bool Hidden;      // a fullscreen app / game is in front on this monitor
        /// <summary>Like a Hyprland layer: above normal windows, gone while something fullscreen is on top of its monitor
        /// (focused or not: a fullscreen video on the other screen hides that screen's bar). Small floating things
        /// (picture-in-picture, dialogs) and invisible overlays don't count.</summary>
        public static void FullscreenCheckAll(List<Bar> bars)
        {
            var open = bars.ToList(); var fs = new Dictionary<Bar, bool>();
            W.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (open.Count == 0) return false;
                if (!W.IsWindowVisible(h)) return true;
                string cls = W.ClassOf(h);
                if (cls == "Progman" || cls == "WorkerW") { foreach (var b in open) fs[b] = false; open.Clear(); return false; }   // the desktop
                if (W.PidOf(h) == Program.Pid || W.Cloaked(h) != 0) return true;
                uint ex = W.ExStyle(h);
                if ((ex & (W.WS_EX_TOOLWINDOW | 0x20 /*TRANSPARENT*/ | W.WS_EX_NOACTIVATE)) != 0 && (ex & W.WS_EX_APPWINDOW) == 0) return true;
                RECT r; W.GetWindowRect(h, out r);
                foreach (var b in open.ToList())
                {
                    var m = b.Scr.Bounds;
                    int iw = Math.Min(r.Right, m.Right) - Math.Max(r.Left, m.Left), ih = Math.Min(r.Bottom, m.Bottom) - Math.Max(r.Top, m.Top);
                    if (iw <= 0 || ih <= 0) continue;
                    if ((long)iw * ih * 4 < (long)m.Width * m.Height) continue;   // under a quarter of the screen: look past it
                    bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
                    // fullscreen or maximized over the whole monitor (bar area included): the bar steps aside rather than
                    // covering the window's title and tabs. Super+F (monocle) fills the space under the bar and keeps it.
                    fs[b] = covers;
                    open.Remove(b);
                }
                return true;
            }, IntPtr.Zero);
            foreach (var b in bars) { bool v; b.SetHidden(fs.TryGetValue(b, out v) && v); }
        }
        void SetHidden(bool fs)
        {
            if (fs == Hidden) return;
            Hidden = fs;
            W.ShowWindow(Hwnd, fs ? 0 : 4);
            if (!fs) W.SetWindowPos(Hwnd, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
        }
        List<Hit> hits = new List<Hit>(); string hover = "";
        // drag a pinned app along the dock to reorder it
        List<KeyValuePair<string, RectangleF>> pinSlots = new List<KeyValuePair<string, RectangleF>>();
        string dragKey; int downX; bool dragging;
        static bool longClock;

        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint x, out uint y);

        public Bar(Screen s)
        {
            Scr = s; NoActivate = true; Topmost = true; Text = "Moonlight Bar";
            IntPtr hm = W.MonitorFromPoint(new POINT(s.Bounds.Left + 1, s.Bounds.Top + 1), 2);
            uint dx, dy; if (GetDpiForMonitor(hm, 0, out dx, out dy) == 0) S = dx / 96f;
            CreateHandle();
            Register();
            Redraw();
            W.ShowWindow(Handle, 4);
        }

        // ---------------------------------------------------------------- the strip under the bar
        // Tiling keeps clear of the bar through komorebi's own work-area offset (Program.EnsureBarGap). Windows' work
        // area is left alone: Explorer rewrites it whenever it likes, and fighting it made tiles jump under the bar.
        void Register() { }
        public void Unregister() { }
        public void Reregister() { }

        // ---------------------------------------------------------------- drawing
        static Color A(int a, Color c) { return Color.FromArgb(a, c); }

        // ---- workspace indicator: the wide pill slides from the old workspace to the new one
        double[] wsCur; int wsFocus = -1; volatile int wsGen;
        double[] WsWeights(int n, int focused)
        {
            if (wsCur == null || wsCur.Length != n) { wsCur = new double[n]; if (focused >= 0 && focused < n) wsCur[focused] = 1; wsFocus = focused; return wsCur; }
            if (focused != wsFocus)
            {
                wsFocus = focused; var from = (double[])wsCur.Clone(); var to = new double[n]; if (focused >= 0 && focused < n) to[focused] = 1;
                if (Program.NoAnim) { wsCur = to; return wsCur; }
                int g = ++wsGen;
                Anim.Run(220, p =>
                {
                    if (g != wsGen) return; double e = Anim.OutCubic(p); var cur = new double[n];
                    for (int i = 0; i < n; i++) cur[i] = from[i] + (to[i] - from[i]) * e;
                    wsCur = cur; Program.UI(Redraw);
                }, null);
            }
            return wsCur;
        }

        public void Redraw()
        {
            int w = Scr.Bounds.Width, h = H;
            var nh = new List<Hit>();
            var ps = new List<KeyValuePair<string, RectangleF>>();
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Gfx.Setup(g); g.Clear(Color.Transparent);
                    float y = PillTop, ph = PillH, pad = 8 * S;
                    var font = Theme.Mono(13 * S);

                    // ---- left: moon + workspaces
                    float x = pad;
                    var km = KMon();
                    float wsW = km == null ? 0 : km.Workspaces.Count * 14 * S + 14 * S;
                    float aw = 34 * S + wsW + 6 * S;
                    Pill(g, x, y, aw, ph);
                    var moon = new RectangleF(x + 4 * S, y, 30 * S, ph);
                    Gfx.Text(g, Theme.Glyph(0xF0594), Theme.Mono(17 * S), hover == "moon" ? Theme.Dim : Theme.Bright, moon);
                    nh.Add(new Hit { R = moon, Id = "moon", Tip = "Launcher  (Super+Space)\nRight-click: Moonlight Settings", Left = () => Program.Internal("launcher"), Right = () => Program.Internal("settings") });
                    if (km != null)
                    {
                        float dx = x + 36 * S; int mi = km.Index;
                        var wt = WsWeights(km.Workspaces.Count, km.Focused); int areaAt = nh.Count;
                        for (int i = 0; i < km.Workspaces.Count; i++)
                        {
                            var ws = km.Workspaces[i]; float k = (float)wt[i]; float cw = 8 * S + 18 * S * k;
                            var slot = new RectangleF(dx, y, 14 * S + 16 * S * k, ph);
                            var dot = new RectangleF(slot.X + (slot.Width - cw) / 2, y + ph / 2 - 4 * S, cw, 8 * S);
                            bool hv = hover == "ws" + i;
                            Color rest = hv ? Theme.Bright : ws.Windows > 0 ? Theme.Dim : Color.FromArgb(55, 55, 55);
                            Color c = Color.FromArgb((int)(rest.R + (Theme.Bright.R - rest.R) * k), (int)(rest.G + (Theme.Bright.G - rest.G) * k), (int)(rest.B + (Theme.Bright.B - rest.B) * k));
                            Gfx.Fill(g, dot, 4 * S, c);
                            int wi = i;
                            nh.Add(new Hit { R = slot, Id = "ws" + i, Tip = "Workspace " + ws.Name + (ws.Windows > 0 ? "  ·  " + ws.Windows + " window" + (ws.Windows == 1 ? "" : "s") : ""),
                                Left = () => Jobs.Post(delegate { Workspaces.Goto(wi, mi); }),
                                Wheel = d => Jobs.Post(delegate { Workspaces.StepAt(d, new POINT(Scr.Bounds.Left + 5, Scr.Bounds.Top + 5)); }) });
                            dx += slot.Width;
                        }
                        nh.Insert(areaAt, new Hit { R = new RectangleF(x + 34 * S, y, wsW, ph), Id = "wsarea", Wheel = d => Jobs.Post(delegate { Workspaces.StepAt(d, new POINT(Scr.Bounds.Left + 5, Scr.Bounds.Top + 5)); }) });
                    }
                    else
                    {
                        Gfx.Text(g, "tiling off", Theme.Mono(11 * S), Theme.Faint, new RectangleF(x + 36 * S, y, wsW + 70 * S, ph), Gfx.Left);
                        aw += 60 * S;
                    }
                    x += aw + 8 * S;

                    // ---- dock
                    var dock = Flags.BarShows("dock") ? Apps.Dock() : new List<DockItem>();
                    if (dock.Count > 0)
                    {
                        float iw = 32 * S, dw = dock.Count * iw + 8 * S;
                        Pill(g, x, y, dw, ph);
                        float ix = x + 4 * S; IntPtr fg = Apps.Foreground;
                        foreach (var d in dock)
                        {
                            var slot = new RectangleF(ix, y + 3 * S, iw, ph - 6 * S);
                            bool focused = d.Windows.Any(a => a.Hwnd == fg), hv = hover == "app" + d.Key;
                            if (focused) Gfx.Fill(g, slot, 7 * S, Color.FromArgb(36, 36, 36));
                            else if (hv) Gfx.Fill(g, slot, 7 * S, Color.FromArgb(26, 26, 26));
                            var icon = Apps.IconFor(d, (int)Math.Round(18 * S));
                            float isz = 18 * S;
                            if (icon != null)
                            {
                                var ir = new RectangleF(slot.X + (iw - isz) / 2, y + (ph - isz) / 2 - 1 * S, isz, isz);
                                if (d.Windows.Count == 0)
                                {
                                    var cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = 0.55f;
                                    using (var ia = new System.Drawing.Imaging.ImageAttributes()) { ia.SetColorMatrix(cm); g.DrawImage(icon, Rectangle.Round(ir), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, ia); }
                                }
                                else g.DrawImage(icon, ir);
                            }
                            else Gfx.Text(g, d.Name.Length > 0 ? d.Name.Substring(0, 1).ToUpper() : "?", font, Theme.Fg, slot);
                            // running indicator: a short line for the focused app, dots for open windows
                            if (focused) Gfx.Fill(g, new RectangleF(slot.X + iw / 2 - 7 * S, y + ph - 4 * S, 14 * S, 2 * S), 1 * S, Color.FromArgb(229, 229, 229));
                            else if (d.Windows.Count > 0)
                            {
                                int n = Math.Min(3, d.Windows.Count); float sx = slot.X + iw / 2 - (n * 4 * S - 1.5f * S) / 2;
                                for (int k = 0; k < n; k++) Gfx.Fill(g, new RectangleF(sx + k * 4 * S, y + ph - 4 * S, 2.5f * S, 2 * S), 1 * S, Theme.Dim);
                            }
                            if (d.Pinned) ps.Add(new KeyValuePair<string, RectangleF>(d.Key, slot));
                            if (dragging && d.Key == dragKey) Gfx.Stroke(g, slot, 7 * S, Color.FromArgb(120, 120, 120), 1f);
                            var di = d;
                            string tip = d.Windows.Count == 1 ? d.Windows[0].Title : d.Windows.Count > 1 ? d.Name + "  ·  " + d.Windows.Count + " windows" : d.Name;
                            nh.Add(new Hit { R = slot, Id = "app" + d.Key, Tip = tip, Left = () => Apps.Click(di), Middle = () => Apps.Launch(di), RightAt = p => DockMenu(di, p),
                                Wheel = dd => { if (di.Windows.Count > 1) Apps.Click(di); } });
                            ix += iw;
                        }
                        x += dw + 8 * S;
                    }

                    // ---- right: power pill, status pill, tray
                    float rx = w - pad;
                    bool showGear = Flags.BarShows("gear");
                    bool showWall = Flags.BarShows("wallpapers");
                    float pw = (showGear ? 64 * S : 36 * S) + (showWall ? 28 * S : 0); rx -= pw; Pill(g, rx, y, pw, ph);
                    var wallR = new RectangleF(rx + 4 * S, y, 28 * S, ph);
                    var gear = new RectangleF(rx + 4 * S + (showWall ? 28 * S : 0), y, 28 * S, ph); var pwr = new RectangleF(rx + pw - 32 * S, y, 28 * S, ph);
                    if (showWall)
                    {
                        Gfx.Text(g, Theme.Glyph(0xF02E9), Theme.Mono(15 * S), hover == "wallpapers" ? Theme.Dim : Theme.Fg, wallR);
                        nh.Add(new Hit { R = wallR, Id = "wallpapers", Tip = "Wallpapers  (Super+Shift+W)\nFind one: anime, cars, night, anything", Left = () => Program.Internal("wallpapers") });
                    }
                    if (showGear) Gfx.Text(g, Theme.Glyph(0xF0493), Theme.Mono(15 * S), hover == "gear" ? Theme.Dim : Theme.Fg, gear);
                    Gfx.Text(g, Theme.Glyph(0xF0425), Theme.Mono(15 * S), hover == "power" ? Theme.Dim : Theme.Bright, pwr);
                    if (showGear) nh.Add(new Hit { R = gear, Id = "gear", Tip = "Moonlight Settings  (Super+I)", Left = () => Program.Internal("settings") });
                    nh.Add(new Hit { R = pwr, Id = "power", Tip = "Power  (Super+Esc)  ·  " + Live.Uptime + "\nRight-click: keybinds", Left = () => Program.Internal("power"), Right = () => Program.Internal("keys") });
                    RightEdge = Scr.Bounds.Left + w - pad;
                    rx -= 8 * S;

                    var parts = new List<Tuple<string, string, Action, Action, Action<int>, string>>();
                    parts.Add(Tuple.Create("cpu", Theme.Glyph(0xF4BC) + " " + Stats.Cpu + "%", (Action)(() => Run.Shell("taskmgr.exe", "")), (Action)null, (Action<int>)null, "CPU " + Stats.Cpu + "%  ·  click: Task Manager" + (Live.TopCpu != "" ? "\nBusiest right now:\n" + Live.TopCpu : "")));
                    parts.Add(Tuple.Create("mem", Theme.Glyph(0xEFC5) + " " + Stats.Mem + "%", (Action)(() => Program.Internal("settings --page performance")), (Action)null, (Action<int>)null, "Memory " + Stats.Mem + "% in use" + (Live.Disk != "" ? "\n" + Live.Disk : "") + (Live.TopMem != "" ? "\nBiggest:\n" + Live.TopMem : "")));
                    string net = Stats.Net == "wifi" ? Theme.Glyph(0xF0928) : Stats.Net == "none" ? Theme.Glyph(0xF05AA) : Theme.Glyph(0xF0200);
                    parts.Add(Tuple.Create("net", net, (Action)(() => Program.Internal("settings --page network")), (Action)null, (Action<int>)null, (Stats.Net == "none" ? "Offline" : Stats.Net == "wifi" ? "Wi-Fi" : "Ethernet") + (Live.Down != "" ? "\n↓ " + Live.Down + "    ↑ " + Live.Up : "")));
                    int lv = Sound.MasterPct;
                    if (lv >= 0)
                    {
                        string vi = Audio.Muted || lv == 0 ? Theme.Glyph(0xF075F) : lv < 34 ? Theme.Glyph(0xF057F) : lv < 67 ? Theme.Glyph(0xF0580) : Theme.Glyph(0xF057E);
                        parts.Add(Tuple.Create("vol", vi + " " + (Audio.Muted ? "mute" : lv + "%"), (Action)Audio.ToggleMute, (Action)null, (Action<int>)(d => Sound.StepMaster(-d)),
                            "Volume " + lv + "%  ·  scroll: 25 % steps (Shift: 1 %)\nClick: mute  ·  right-click: mixer"));
                    }
                    int ml = Sound.MicLevel;
                    if (ml >= 0)
                    {
                        string inUse = Tray.MicInUse;
                        string mg = Sound.MicMuted ? Theme.Glyph(0xF036D) : Theme.Glyph(0xF036C);
                        parts.Add(Tuple.Create("mic", mg + " " + (Sound.MicMuted ? "mute" : ml + "%"), (Action)Sound.ToggleMicMute, (Action)null, (Action<int>)(d => Sound.StepMic(-d)),
                            "Microphone " + ml + "%" + (Sound.MicMax > 100 ? " (up to 150 %)" : "") + (inUse.Length > 0 ? "\n" + inUse : "") + "\nScroll: 25 % steps (Shift: 1 %)  ·  click: mute  ·  right-click: mixer"));
                    }
                    parts.Add(Tuple.Create("mixer", Theme.Glyph(0xF066A), (Action)null, (Action)null, (Action<int>)null, "Volume mixer\nEvery app's volume, the mic and the output"));
                    parts.Add(Tuple.Create("control", Theme.Glyph(0xF0210), (Action)null, (Action)null, (Action<int>)null, "Control Center  (Super+Shift+A)\nToggles, volume, brightness, media, power"));
                    int nc = Notifications.Count;
                    string bellG = Flags.Dnd ? Theme.Glyph(0xF009B) : nc > 0 ? Theme.Glyph(0xF0F3) : Theme.Glyph(0xF0A2);
                    parts.Add(Tuple.Create("bell", bellG + (nc > 0 ? " " + (nc > 9 ? "9+" : nc.ToString()) : ""), (Action)(() => Program.Internal("notifications")), (Action)Notifications.ClearAll, (Action<int>)null,
                        nc + " notification" + (nc == 1 ? "" : "s") + (Flags.Dnd ? "  ·  silent mode on" : "") + "  ·  Super+A\nRight-click: clear all"));
                    parts = parts.Where(p => Flags.BarShows(p.Item1)).ToList();
                    // boosted above 100 %: the sound / mic pill fades to red (and back)
                    RedTo(true, lv > 100 && !Audio.Muted); RedTo(false, ml > 100 && !Sound.MicMuted);
                    var widths = parts.Select(p => Gfx.Measure(g, p.Item2, font) + 16 * S).ToList();
                    float sw = widths.Sum() + 8 * S;
                    if (parts.Count > 0) { rx -= sw; Pill(g, rx, y, sw, ph); }
                    float px = rx + 4 * S;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        var p = parts[i]; var r = new RectangleF(px, y, widths[i], ph);
                        bool hv = hover == p.Item1;
                        bool micLive = p.Item1 == "mic" && Tray.MicInUse.Length > 0 && !Sound.MicMuted;   // something is listening: lit
                        Color c = (p.Item1 == "bell" && nc > 0) || micLive ? Theme.Bright : hv ? Theme.Bright : Color.FromArgb(160, 160, 160);
                        if (p.Item1 == "vol") c = Mix(c, Boosted, redVol); else if (p.Item1 == "mic") c = Mix(c, Boosted, redMic);
                        Gfx.Text(g, p.Item2, (p.Item1 == "bell" && nc > 0) || micLive ? Theme.Mono(13 * S, FontStyle.Bold) : font, c, r);
                        var hit = new Hit { R = r, Id = p.Item1, Tip = p.Item6, Left = p.Item3, Right = p.Item4, Wheel = p.Item5 };
                        if (p.Item1 == "mixer" || p.Item1 == "vol" || p.Item1 == "mic" || p.Item1 == "control")
                        {
                            // the mixer / control center drop down right under their pill
                            int mcx = Scr.Bounds.Left + (int)(r.X + r.Width / 2); var bself = this;
                            if (p.Item1 == "control") { Action copen = () => { Tip.Hide(); Program.ShowControl(bself, mcx); }; hit.Left = copen; }
                            else { Action open = () => { Tip.Hide(); Program.ShowMixer(bself, mcx); }; if (p.Item1 == "mixer") hit.Left = open; else hit.Right = open; }
                        }
                        nh.Add(hit);
                        px += widths[i];
                    }
                    rx -= 8 * S;

                    // ---- what's on right now (only while something is): Caffeine, Night Shift, timers, scratchpad
                    var modes = new List<Tuple<string, int, string, Action>>();
                    if (Features.Caffeine) modes.Add(Tuple.Create("caf", 0xF0176, "Caffeine: the PC and screen stay awake\nClick: turn it off  ·  Super+Ctrl+C", (Action)Features.ToggleCaffeine));
                    if (Features.NightOn) modes.Add(Tuple.Create("night", 0xF0594, "Night Shift: warmer colors\nClick: turn it off  ·  Super+Shift+N", (Action)Features.ToggleNight));
                    var tms = Features.Timers();
                    if (tms.Count > 0) modes.Add(Tuple.Create("timer", 0xF13AB, string.Join("\n", tms.Select(tmr => tmr.Label + "  ·  " + Features.Dur((int)Math.Max(0, (tmr.Due - DateTime.Now).TotalSeconds)) + " left")) + "\nClick: see or cancel", (Action)(() => Program.Internal("ask timers"))));
                    int scn = Tiler.ScratchCount;
                    if (scn > 0) modes.Add(Tuple.Create("scratch", 0xF0614, "Scratchpad: " + scn + " window" + (scn == 1 ? "" : "s") + "\nClick: show / hide  ·  Super+`", (Action)(() => Komorebi.Command("scratchpad toggle"))));
                    if (modes.Count > 0)
                    {
                        float bw = 28 * S, nw = bw * modes.Count + 8 * S; rx -= nw; Pill(g, rx, y, nw, ph);
                        for (int i = 0; i < modes.Count; i++)
                        {
                            var md = modes[i]; var mr = new RectangleF(rx + 4 * S + bw * i, y, bw, ph);
                            Gfx.Text(g, Theme.Glyph(md.Item2), Theme.Mono(14 * S), hover == "mode" + md.Item1 ? Theme.Dim : Theme.Bright, mr);
                            nh.Add(new Hit { R = mr, Id = "mode" + md.Item1, Tip = md.Item3, Left = md.Item4 });
                        }
                        rx -= 8 * S;
                    }

                    // ---- Moonlight Ad Block + Moonlight VPN switches
                    if (Flags.BarShows("privacy"))
                    {
                        float bw = 28 * S, nw = bw * 2 + 8 * S; rx -= nw; Pill(g, rx, y, nw, ph);
                        var ar = new RectangleF(rx + 4 * S, y, bw, ph); var vr = new RectangleF(rx + 4 * S + bw, y, bw, ph);
                        bool ab = Net.AdblockOn, vp = Net.VpnOn, busy = Net.Busy;
                        bool connecting = vp && Net.Connecting;
                        Color off = Color.FromArgb(105, 105, 105);
                        Gfx.Text(g, Theme.Glyph(ab ? 0xF0565 : 0xF099E), Theme.Mono(15 * S), hover == "adblock" || ab ? Theme.Bright : off, ar);
                        Gfx.Text(g, Theme.Glyph(vp ? 0xF01E7 : 0xF059F), Theme.Mono(15 * S), hover == "vpn" || (vp && !connecting) ? Theme.Bright : connecting ? Theme.Fg : off, vr);
                        if (busy || connecting)   // a small dot under the icon while it switches / connects
                        {
                            var dr = busy && Net.AdblockWanted != ab ? ar : vr; float ds = 3 * S;
                            Gfx.Fill(g, new RectangleF(dr.X + dr.Width / 2 - ds / 2, y + ph - 6 * S, ds, ds), ds / 2, Theme.Bright);
                        }
                        nh.Add(new Hit { R = ar, Id = "adblock", Tip = Net.AdblockTip(), Left = Net.ToggleAdblock, Right = () => Program.Internal("settings --page vpn") });
                        nh.Add(new Hit { R = vr, Id = "vpn", Tip = Net.VpnTip(), Left = Net.ToggleVpn, Right = () => Program.Internal("settings --page vpn") });
                        rx -= 8 * S;
                    }

                    var tray = Flags.BarShows("tray") ? Tray.Snapshot() : new List<TrayItem>();
                    if (tray.Count > 0)
                    {
                        // one button; the icons drop down under it (TrayPanel), so the bar never runs out of room
                        float tw = 28 * S; rx -= tw + 8 * S;
                        Pill(g, rx, y, tw + 8 * S, ph);
                        var r = new RectangleF(rx + 4 * S, y, tw, ph);
                        {   // the arrow spins around as the dropdown opens / closes
                            var st = g.Save(); float acx = r.X + r.Width / 2, acy = r.Y + r.Height / 2;
                            g.TranslateTransform(acx, acy); g.RotateTransform(TrayPanel.Arrow); g.TranslateTransform(-acx, -acy);
                            Gfx.Text(g, Theme.Glyph(0xF0140), Theme.Mono(15 * S), TrayPanel.Opened || hover == "trays" ? Theme.Bright : Theme.Fg, r);
                            g.Restore(st);
                        }
                        int tcx = Scr.Bounds.Left + (int)(r.X + r.Width / 2); var tself = this;
                        Action open = () => { Tip.Hide(); Program.ShowTray(tself, tcx); };
                        nh.Add(new Hit { R = r, Id = "trays", Tip = "Background apps: " + tray.Count + "\n" + string.Join("  ·  ", tray.Take(6).Select(t => (t.Tip ?? "").Split('\n')[0]).Where(s => s.Length > 0).ToArray()), Left = open, Right = open });
                        rx -= 8 * S;
                    }

                    // ---- center: media + clock
                    var now = DateTime.Now;
                    string clock = longClock ? now.ToString(Flags.Clock24 ? "dddd, MMMM d   HH:mm:ss" : "dddd, MMMM d   h:mm:ss tt")
                                             : now.ToString(Flags.Clock24 ? "HH:mm" : "h:mm tt");
                    var bold = Theme.Mono(13 * S, FontStyle.Bold);
                    float cwid = Gfx.Measure(g, clock, bold) + 24 * S;
                    string media = "";
                    if (Media.HasSession && Flags.BarShows("media"))
                    {
                        media = Media.Title; if (!string.IsNullOrEmpty(Media.Artist)) media = Media.Artist + " - " + media;
                        if (media.Length > 34) media = media.Substring(0, 33) + "…";
                    }
                    float mw = media.Length > 0 ? Gfx.Measure(g, Theme.Glyph(0xF001) + "  " + media, font) + 16 * S + 3 * 22 * S + 8 * S : 0;
                    float cw2 = cwid + mw + 8 * S;
                    float cx = (w - cw2) / 2;
                    if (cx < x) cx = x;
                    if (cx + cw2 > rx) { mw = 0; media = ""; cw2 = cwid + 8 * S; cx = Math.Max(x, (w - cw2) / 2); }
                    if (cx + cw2 > rx - 2 * S) cx = Math.Max(x, rx - 2 * S - cw2);   // still no room in the middle: slide left, never over the right side
                    Pill(g, cx, y, cw2, ph);
                    float mx = cx + 4 * S;
                    if (media.Length > 0)
                    {
                        float tw = mw - 3 * 22 * S - 8 * S;
                        var mr = new RectangleF(mx, y, tw, ph);
                        Gfx.Text(g, Theme.Glyph(0xF001) + "  " + media, font, hover == "media" ? Theme.Bright : Color.FromArgb(160, 160, 160), mr);
                        nh.Add(new Hit { R = mr, Id = "media", Tip = media, Left = () => Media.Control("toggle") });
                        mx += tw;
                        string[] ids = { "prev", "toggle", "next" }; int[] gl = { 0xF048, Media.Playing ? 0xF04C : 0xF04B, 0xF051 };
                        for (int i = 0; i < 3; i++)
                        {
                            var br = new RectangleF(mx, y, 22 * S, ph); string id = ids[i];
                            Gfx.Text(g, Theme.Glyph(gl[i]), Theme.Mono(11 * S), hover == "m" + id ? Theme.Bright : Theme.Fg, br);
                            nh.Add(new Hit { R = br, Id = "m" + id, Left = () => Media.Control(id) });
                            mx += 22 * S;
                        }
                        mx += 8 * S;
                    }
                    var clr = new RectangleF(mx, y, cwid, ph);
                    Gfx.Text(g, clock, bold, Theme.Bright, clr);
                    int ccx = Scr.Bounds.Left + (int)(clr.X + clr.Width / 2);
                    nh.Add(new Hit { R = clr, Id = "clock", Tip = now.ToString("dddd, MMMM d, yyyy") + Live.WorldClocks() + "\nClick: calendar  ·  middle-click: seconds", Left = () => { Tip.Hide(); Program.ShowCalendar(this, ccx); },
                        Middle = () => { longClock = !longClock; Program.RedrawBars(); }, Right = () => Program.Internal("settings --page time") });
                }
                hits = nh; pinSlots = ps;
                // the hover text follows live numbers (network speed, busiest apps) while it is shown
                if (tipText != null && hover != "") { var th = nh.FirstOrDefault(x => x.Id == hover); if (th != null && !string.IsNullOrEmpty(th.Tip) && th.Tip != tipText) { tipText = th.Tip; Tip.Show(th.Tip, Scr.Bounds.Left + (int)(th.R.X + th.R.Width / 2), PillBottom + (int)(6 * S), this); } }
                if (Dump != null) { try { bmp.Save(Dump); } catch { } Dump = null; }
                Present(bmp, Scr.Bounds.Left, Scr.Bounds.Top);
            }
        }

        // ---- the red fade for a boosted (over 100 %) volume / mic
        static readonly Color Boosted = Color.FromArgb(255, 238, 92, 92);
        static float redVol, redMic; static int redVolTo = -1, redMicTo = -1, redVolGen, redMicGen;
        static void RedTo(bool vol, bool on)
        {
            int t = on ? 1 : 0;
            if ((vol ? redVolTo : redMicTo) == t) return;
            bool first = (vol ? redVolTo : redMicTo) < 0;
            if (vol) redVolTo = t; else redMicTo = t;
            if (first || Program.NoAnim) { if (vol) redVol = t; else redMic = t; return; }   // how it starts: no fade
            float from = vol ? redVol : redMic; int gen = vol ? ++redVolGen : ++redMicGen;
            Anim.Run(320, p =>
            {
                if (gen != (vol ? redVolGen : redMicGen)) return;
                float v = from + (t - from) * (float)Anim.OutCubic(p);
                if (vol) redVol = v; else redMic = v;
                Program.RedrawBars();
            }, null);
        }
        static Color Mix(Color a, Color b, float k)
        {
            k = Math.Max(0, Math.Min(1, k));
            return Color.FromArgb(a.A + (int)((b.A - a.A) * k), a.R + (int)((b.R - a.R) * k), a.G + (int)((b.G - a.G) * k), a.B + (int)((b.B - a.B) * k));
        }

        void Pill(Graphics g, float x, float y, float w, float h)
        {
            var r = new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1);
            Gfx.Fill(g, r, h / 2.2f, Theme.Bg);
            Gfx.Stroke(g, r, h / 2.2f, Theme.Border, 1f);
        }

        KMonitor KMon()
        {
            var st = Komorebi.State;
            foreach (var m in st.Monitors) if (m.Size.Left == Scr.Bounds.Left && m.Size.Top == Scr.Bounds.Top) return m;
            foreach (var m in st.Monitors) if (m.Size.Contains(Scr.Bounds.Left + Scr.Bounds.Width / 2, Scr.Bounds.Top + Scr.Bounds.Height / 2)) return m;
            return null;
        }

        // ---------------------------------------------------------------- mouse
        string tipText;
        Hit At(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i]; return null; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            dragKey = null; dragging = false;
            if (e.Button != MouseButtons.Left) return;
            foreach (var kv in pinSlots) if (kv.Value.Contains(e.Location)) { dragKey = kv.Key; downX = e.X; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragKey != null && (MouseButtons & MouseButtons.Left) != 0)
            {
                if (!dragging && Math.Abs(e.X - downX) > 6 * S) { dragging = true; Tip.Hide(); }
                if (dragging)
                {
                    var slots = pinSlots;
                    int target = slots.FindIndex(kv => e.X < kv.Value.Right);
                    if (target < 0) target = slots.Count - 1;
                    int cur = slots.FindIndex(kv => kv.Key == dragKey);
                    if (target >= 0 && cur >= 0 && target != cur) Apps.BarPins.MoveTo(dragKey, target);
                    return;
                }
            }
            var h = At(e.Location); string id = h == null ? "" : h.Id;
            if (id == "wsarea") id = "";
            if (id != hover)
            {
                hover = id; Redraw();
                if (id == "cpu" || id == "mem") Live.Want();   // the top-apps lists are only worked out while you look
                if (h != null && !string.IsNullOrEmpty(h.Tip)) { tipText = h.Tip; Tip.Show(h.Tip, Scr.Bounds.Left + (int)(h.R.X + h.R.Width / 2), PillBottom + (int)(6 * S), this); }
                else { tipText = null; Tip.Hide(); }
            }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != "") { hover = ""; Redraw(); } Tip.Hide(); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging) { dragging = false; dragKey = null; Redraw(); return; }   // a drag, not a click
            dragKey = null;
            var h = At(e.Location); if (h == null) return;
            Tip.Hide();
            try
            {
                if (e.Button == MouseButtons.Left && h.Left != null) h.Left();
                else if (e.Button == MouseButtons.Right)
                {
                    if (h.RightAt != null) h.RightAt(new Point(Scr.Bounds.Left + (int)h.R.X, PillBottom + (int)(4 * S)));
                    else if (h.Right != null) h.Right();
                }
                else if (e.Button == MouseButtons.Middle && h.Middle != null) h.Middle();
            }
            catch (Exception ex) { Log.Write("bar click: " + ex.Message); }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var h = At(e.Location); if (h == null || h.Wheel == null) return;
            h.Wheel(e.Delta > 0 ? -1 : 1);
        }

        void DockMenu(DockItem d, Point at)
        {
            var m = Menus.Create();
            Menus.Header(m, d.Name);
            Menus.Item(m, d.Windows.Count > 0 ? "Open new window" : "Open", () => Apps.Launch(d));
            bool pinned = d.Pinned || Apps.IsPinned(d.Key, d.ExePath);
            Menus.Sep(m);
            if (pinned) Menus.Item(m, "Unpin from bar", () => Apps.Unpin(d.Key, d.ExePath));
            else Menus.Item(m, "Pin to bar", () => Apps.PinItem(d));
            var ce = Apps.CatalogMatch(d);
            string lt = ce != null ? ce.Target : d.Target;
            if (Apps.LauncherPins.Has(d.Key, d.ExePath, lt)) Menus.Item(m, "Unpin from launcher", () => Apps.LauncherPins.Remove(d.Key, d.ExePath, lt));
            else Menus.Item(m, "Pin to launcher", () => Apps.PinToLauncher(d));
            if (pinned)
            {
                Menus.Item(m, "Move left", () => Apps.MovePin(d.Key, -1));
                Menus.Item(m, "Move right", () => Apps.MovePin(d.Key, 1));
            }
            if (d.Windows.Count > 0)
            {
                Menus.Sep(m);
                var st = Komorebi.State;
                if (st.Monitors.Count > 0 && d.Windows.Count == 1)
                {
                    var sub = Menus.Sub(m, "Move to workspace");
                    var km = st.Monitors[Math.Max(0, Math.Min(st.FocusedMonitor, st.Monitors.Count - 1))];
                    for (int i = 0; i < km.Workspaces.Count; i++)
                    {
                        int wi = i; IntPtr hw = d.Windows[0].Hwnd;
                        Menus.Item(sub, "Workspace " + km.Workspaces[i].Name, () => Jobs.Post(delegate { W.Activate(hw); System.Threading.Thread.Sleep(80); Komorebi.Command("move-to-workspace " + wi); }));
                    }
                    IntPtr fh = d.Windows[0].Hwnd;
                    Menus.Item(m, "Float / tile", () => Jobs.Post(delegate { W.Activate(fh); System.Threading.Thread.Sleep(80); Komorebi.Command("toggle-float"); }));
                }
                Menus.Item(m, d.Windows.Count > 1 ? "Close all " + d.Windows.Count + " windows" : "Close window", () => Apps.CloseAll(d));
            }
            Menus.Show(m, at);
        }
    }

    /// <summary>Hover hint under the bar.</summary>
    public static class Tip
    {
        static TipWindow win; static Timer timer; static string pending; static int px, py;
        class TipWindow : LayerWindow { public TipWindow() { ClickThrough = true; Text = "Moonlight Tip"; CreateHandle(); } }
        public static void Show(string text, int cx, int y, Bar bar)
        {
            if (win == null) { win = new TipWindow(); timer = new Timer(); timer.Interval = 450; timer.Tick += delegate { timer.Stop(); Draw(); }; }
            pending = text; px = cx; py = y;
            timer.Stop(); timer.Start();
        }
        public static void Hide() { if (timer != null) timer.Stop(); if (win != null) W.ShowWindow(win.Handle, 0); }
        static void Draw()
        {
            if (string.IsNullOrEmpty(pending)) return;
            var f = Theme.Ui(12.5f);
            string[] lines = pending.Split('\n');
            using (var tmp = new Bitmap(1, 1)) using (var tg = Graphics.FromImage(tmp))
            {
                Gfx.Setup(tg);   // measured exactly as it is drawn, plus slack: a line must never end in "…"
                float tw = lines.Max(l => Gfx.Measure(tg, l, f)); int w = (int)Math.Ceiling(tw * 1.04f) + 30, h = lines.Length * 18 + 12;
                using (var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(b))
                {
                    Gfx.Setup(g);
                    var r = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                    Gfx.Fill(g, r, 7, Color.FromArgb(250, 14, 14, 14)); Gfx.Stroke(g, r, 7, Color.FromArgb(48, 48, 48));
                    for (int i = 0; i < lines.Length; i++) Gfx.Text(g, lines[i], f, i == 0 ? Theme.Fg : Theme.Dim, new RectangleF(11, 6 + i * 18, w - 22, 18), Gfx.Left);
                    var scr = Screen.FromPoint(new Point(px, py)).Bounds;
                    int x = Math.Max(scr.Left + 6, Math.Min(px - w / 2, scr.Right - w - 6));
                    win.Present(b, x, py); W.ShowWindow(win.Handle, 4);
                    W.SetWindowPos(win.Handle, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
                }
            }
        }
    }

    /// <summary>Dark, flat right-click menus.</summary>
    public static class Menus
    {
        class Colors : ProfessionalColorTable
        {
            static readonly Color bg = Color.FromArgb(16, 16, 16), sel = Color.FromArgb(40, 40, 40), line = Color.FromArgb(44, 44, 44);
            public override Color ToolStripDropDownBackground { get { return bg; } }
            public override Color ImageMarginGradientBegin { get { return bg; } }
            public override Color ImageMarginGradientMiddle { get { return bg; } }
            public override Color ImageMarginGradientEnd { get { return bg; } }
            public override Color MenuBorder { get { return line; } }
            public override Color MenuItemBorder { get { return sel; } }
            public override Color MenuItemSelected { get { return sel; } }
            public override Color MenuItemSelectedGradientBegin { get { return sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return sel; } }
            public override Color MenuItemPressedGradientBegin { get { return sel; } }
            public override Color MenuItemPressedGradientEnd { get { return sel; } }
            public override Color SeparatorDark { get { return line; } }
            public override Color SeparatorLight { get { return bg; } }
        }
        class Renderer : ToolStripProfessionalRenderer
        {
            public Renderer() : base(new Colors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = !e.Item.Enabled ? Color.FromArgb(120, 120, 120) : e.Item.Selected ? Color.White : Color.FromArgb(215, 215, 215);
                base.OnRenderItemText(e);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Color.FromArgb(180, 180, 180); base.OnRenderArrow(e); }
        }
        public static ContextMenuStrip Create()
        {
            var m = new ContextMenuStrip(); m.Renderer = new Renderer(); m.ShowImageMargin = false;
            m.Font = new Font("Segoe UI", 9.5f); m.Padding = new Padding(2, 4, 2, 4);
            return m;
        }
        public static void Header(ContextMenuStrip m, string text)
        {
            var it = new ToolStripMenuItem(text) { Enabled = false };
            it.Font = new Font("Segoe UI Semibold", 9f); m.Items.Add(it); m.Items.Add(new ToolStripSeparator());
        }
        public static ToolStripMenuItem Item(ToolStrip m, string text, Action a)
        {
            var it = new ToolStripMenuItem(text); it.Padding = new Padding(4, 3, 4, 3);
            it.Click += delegate { try { a(); } catch (Exception e) { Log.Write("menu: " + e.Message); } };
            if (m is ContextMenuStrip) m.Items.Add(it); else m.Items.Add(it);
            return it;
        }
        public static ToolStripDropDownMenu Sub(ContextMenuStrip m, string text)
        {
            var it = new ToolStripMenuItem(text); it.Padding = new Padding(4, 3, 4, 3); m.Items.Add(it);
            var dd = new ToolStripDropDownMenu(); dd.Renderer = m.Renderer; dd.ShowImageMargin = false; dd.Font = m.Font;
            it.DropDown = dd; return dd;
        }
        public static void Sep(ContextMenuStrip m) { m.Items.Add(new ToolStripSeparator()); }
        public static void Show(ContextMenuStrip m, Point at)
        {
            m.Closed += delegate { Program.UI(delegate { m.Dispose(); }); };
            m.Show(at);
        }
    }
}
