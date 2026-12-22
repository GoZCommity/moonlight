// Moonlight shell: the workspace overview (Super+Tab), like Hyprland's hyprexpo. Every workspace of the monitor under
// the mouse, live (DWM thumbnails keep drawing windows of hidden workspaces), in a 3 x 3 grid over your blurred
// wallpaper. Opening it zooms the current workspace out into its cell; picking one zooms it back to full screen.
//  * click a workspace (or press 1-9 / arrows + Enter) to go there; click a window to go there and focus it
//  * drag a window onto another workspace to move it there; middle-click a window to close it
//  * Esc or Super+Tab again: back where you were
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Moonlight
{
    public class Overview : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct TP { public int Flags; public RECT Dst, Src; public byte Opacity; public bool Visible, ClientOnly; }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref TP p);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte a, uint f);

        class T { public Tiler.OvWin W; public int Ws; public IntPtr Thumb; public RectangleF Real, Cell, From, To, Now; public float A0, A1, ANow = 1; public string Title; }

        Tiler.OvMon mon; List<Tiler.OvMon> all;
        readonly List<T> thumbs = new List<T>();
        RectangleF[] cells = new RectangleF[9];
        Bitmap back; string backKey = "";
        float S = 1f; int hover = -1, sel = -1, gen; bool open, leaving;
        T hoverT, dragT; Point downAt; bool dragging; IntPtr before;
        DateTime shownAt;

        public Overview()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black; KeyPreview = true; DoubleBuffered = true; Text = "Moonlight Overview";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            CreateHandle();
        }
        protected override CreateParams CreateParams
        {
            get { var c = base.CreateParams; c.ExStyle |= (int)(W.WS_EX_LAYERED | W.WS_EX_TOOLWINDOW | W.WS_EX_TOPMOST); return c; }
        }
        public bool IsOpen { get { return open; } }

        public void Toggle() { if (open) { if ((DateTime.Now - shownAt).TotalMilliseconds > 150) Leave(-1, IntPtr.Zero); } else Open(); }

        // ------------------------------------------------------------ open / close
        void Open()
        {
            if (!Tiler.Running) { Toasts.Show(new Note { App = "Moonlight", Title = "Overview needs Moonlight's tiling", Body = "Turn tiling on (Super+M) to see your workspaces." }); return; }
            all = Tiler.Snapshot(); if (all.Count == 0) return;
            POINT p; W.GetCursorPos(out p);
            mon = all.FirstOrDefault(m => p.X >= m.Size.Left && p.X < m.Size.Right && p.Y >= m.Size.Top && p.Y < m.Size.Bottom) ?? all[0];
            var scr = Screen.AllScreens.FirstOrDefault(s => s.Bounds.Left == mon.Size.Left && s.Bounds.Top == mon.Size.Top) ?? Screen.PrimaryScreen;
            S = Program.ScaleFor(scr);
            before = W.GetForegroundWindow();
            Bounds = new Rectangle(mon.Size.Left, mon.Size.Top, mon.Size.Width, mon.Size.Height);
            Ghosts.Duration(180); Backdrop(); Layout_(); Build(true);
            sel = mon.Cur; hover = -1; hoverT = null; dragT = null; dragging = false; leaving = false;
            open = true; shownAt = DateTime.Now; int g = ++gen;
            SetLayeredWindowAttributes(Handle, 0, 0, 2);
            Show(); W.SetWindowPos(Handle, new IntPtr(-1), mon.Size.Left, mon.Size.Top, mon.Size.Width, mon.Size.Height, 0x40);
            W.Activate(Handle); Activate(); Focus();
            Invalidate(); Update();
            // the current workspace starts exactly where its windows are, then everything settles into the grid
            foreach (var t in thumbs) { bool cur = t.Ws == mon.Cur; t.From = cur ? t.Real : Shrink(t.Cell, 0.9f); t.To = t.Cell; t.A0 = cur ? 1 : 0; t.A1 = 1; }
            Run(g, 340, true, null);
        }
        /// <summary>ws = the workspace to land on (-1: where you were), focus = a window to focus there.</summary>
        void Leave(int ws, IntPtr focus)
        {
            if (!open || leaving) return;
            leaving = true; int g = ++gen;
            int target = ws < 0 ? mon.Cur : ws;
            foreach (var t in thumbs) { t.From = t.Now; t.A0 = t.ANow; bool tg = t.Ws == target; t.To = tg ? t.Real : Shrink(t.Now, 0.92f); t.A1 = tg ? 1 : 0; }
            Run(g, 260, false, delegate
            {
                // the real windows of that workspace show under the overlay (where the pictures ended), then it fades
                if (target != mon.Cur) Tiler.FocusMonitorWorkspace(mon.Index, target);
                if (focus != IntPtr.Zero) Tiler.FocusWindow(focus);
                else if (target == mon.Cur && before != IntPtr.Zero && W.IsWindow(before)) W.Activate(before);
                Anim.Run(130, p => { if (g == gen) SetLayeredWindowAttributes(Handle, 0, (byte)(255 * (1 - p)), 2); }, delegate { if (g == gen) Close_(); });
            });
        }
        void Close_()
        {
            open = false; leaving = false; Hide();
            foreach (var t in thumbs) if (t.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(t.Thumb);
            thumbs.Clear();
            Later.Run(60000, delegate { Program.UI(delegate { if (!open && back != null) { back.Dispose(); back = null; backKey = ""; } }); });
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (open && !leaving && !dragging && (DateTime.Now - shownAt).TotalMilliseconds > 300) Leave(-1, IntPtr.Zero); }

        void Run(int g, int ms, bool fadeIn, Action done)
        {
            Anim.Run(ms, p =>
            {
                if (g != gen) return;
                double e = Ghosts.Ease(p);
                if (fadeIn) SetLayeredWindowAttributes(Handle, 0, (byte)(255 * Math.Min(1, p / 0.45)), 2);
                foreach (var t in thumbs.ToArray())
                {
                    if (t == dragT && dragging) continue;
                    t.Now = Lerp(t.From, t.To, (float)e); t.ANow = t.A0 + (t.A1 - t.A0) * (float)Math.Min(1, p * 1.4);
                    Put(t);
                }
            }, delegate { if (g == gen && done != null) done(); });
        }

        // ------------------------------------------------------------ model
        void Layout_()
        {
            float w = mon.Size.Width, h = mon.Size.Height, aspect = w / h;
            float top = 86 * S, bottom = 70 * S, side = 60 * S, gap = 28 * S, label = 30 * S;
            float cw = Math.Min((w - 2 * side - 2 * gap) / 3f, ((h - top - bottom - 2 * gap - 3 * label) / 3f) * aspect), ch = cw / aspect;
            float gx = (w - (3 * cw + 2 * gap)) / 2f, gy = top + (h - top - bottom - (3 * (ch + label) + 2 * gap)) / 2f;
            for (int i = 0; i < 9; i++) { int c = i % 3, r = i / 3; cells[i] = new RectangleF(gx + c * (cw + gap), gy + r * (ch + label + gap), cw, ch); }
        }
        void Build(bool fresh)
        {
            var old = thumbs.ToDictionary(t => t.W.H, t => t);
            var keep = new List<T>();
            for (int i = 0; i < mon.Ws.Count && i < 9; i++)
                foreach (var ow in mon.Ws[i].Wins)
                {
                    T t; if (!old.TryGetValue(ow.H, out t)) { t = new T(); IntPtr th; if (DwmRegisterThumbnail(Handle, ow.H, out th) != 0) continue; t.Thumb = th; t.Now = RectangleF.Empty; }
                    else old.Remove(ow.H);
                    t.W = ow; t.Ws = i; t.Title = W.Title(ow.H);
                    t.Real = new RectangleF(ow.R.Left - mon.Size.Left, ow.R.Top - mon.Size.Top, ow.R.Width, ow.R.Height);
                    var c = cells[i]; float k = c.Width / mon.Size.Width;
                    t.Cell = new RectangleF(c.X + t.Real.X * k, c.Y + t.Real.Y * k, t.Real.Width * k, t.Real.Height * k);
                    t.Cell.Intersect(c);
                    keep.Add(t);
                }
            foreach (var t in old.Values) if (t.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(t.Thumb);
            thumbs.Clear(); thumbs.AddRange(keep.OrderBy(t => t.W.Floating ? 1 : 0));
        }
        /// <summary>After a move or close: ask the tiler again and glide every picture to its new place.</summary>
        void Refresh_()
        {
            if (!open || leaving) return;
            all = Tiler.Snapshot(); var m = all.FirstOrDefault(x => x.Index == mon.Index); if (m == null) return;
            mon = m; Build(false);
            int g = ++gen;
            foreach (var t in thumbs) { t.From = t.Now.IsEmpty ? Shrink(t.Cell, 0.9f) : t.Now; t.A0 = t.Now.IsEmpty ? 0 : t.ANow; t.To = t.Cell; t.A1 = 1; }
            Invalidate(); Run(g, 260, false, null);
        }
        void Put(T t)
        {
            if (t.Thumb == IntPtr.Zero) return;
            RECT wr; if (!W.GetWindowRect(t.W.H, out wr)) return;
            RECT vr = W.VisibleRect(t.W.H);
            var src = new RECT(Math.Max(0, vr.Left - wr.Left), Math.Max(0, vr.Top - wr.Top), Math.Max(1, vr.Right - wr.Left), Math.Max(1, vr.Bottom - wr.Top));
            if (vr.Width <= 0) src = new RECT(0, 0, wr.Width, wr.Height);
            var r = t.Now;
            var p = new TP { Flags = 1 | 2 | 4 | 8 | 16, Dst = new RECT((int)r.Left, (int)r.Top, (int)Math.Max(r.Left + 1, r.Right), (int)Math.Max(r.Top + 1, r.Bottom)), Src = src,
                Opacity = (byte)Math.Max(0, Math.Min(255, t.ANow * 255)), Visible = t.ANow > 0.01f, ClientOnly = false };
            DwmUpdateThumbnailProperties(t.Thumb, ref p);
        }
        static RectangleF Shrink(RectangleF r, float k) { float w = r.Width * k, h = r.Height * k; return new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h); }
        static RectangleF Lerp(RectangleF a, RectangleF b, float e) { return new RectangleF(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.Width + (b.Width - a.Width) * e, a.Height + (b.Height - a.Height) * e); }

        void Backdrop()
        {
            string wp = ""; try { using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) wp = k == null ? "" : (k.GetValue("WallPaper", "") as string ?? ""); } catch { }
            string key = wp + "|" + (File.Exists(wp) ? File.GetLastWriteTimeUtc(wp).Ticks : 0) + "|" + mon.Size.Width + "x" + mon.Size.Height;
            if (back != null && key == backKey) return;
            if (back != null) back.Dispose();
            back = LockScreen.Backdrop(new Size(mon.Size.Width, mon.Size.Height), 150); backKey = key;
        }

        // ------------------------------------------------------------ drawing (the pictures themselves are DWM's)
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Gfx.Setup(g);
            if (back != null) g.DrawImageUnscaled(back, 0, 0); else g.Clear(Color.FromArgb(10, 10, 10));
            if (mon == null) return;
            var tf = Theme.Ui(15 * S); var hf = Theme.Ui(12 * S);
            Gfx.Text(g, Theme.Glyph(0xF0594) + "   Workspaces", Theme.Ui(18 * S, FontStyle.Bold), Color.FromArgb(235, 235, 235), new RectangleF(0, 24 * S, Width, 36 * S));
            for (int i = 0; i < 9; i++)
            {
                var c = cells[i]; bool cur = i == mon.Cur, hv = i == hover || (hover < 0 && i == sel);
                int n = i < mon.Ws.Count ? mon.Ws[i].Wins.Count : 0;
                Gfx.Fill(g, c, 12 * S, Color.FromArgb(hv ? 70 : 46, 255, 255, 255));
                Gfx.Fill(g, c, 12 * S, Color.FromArgb(hv ? 90 : 120, 0, 0, 0));
                if (cur) Gfx.Stroke(g, RectangleF.Inflate(c, 3 * S, 3 * S), 14 * S, Color.FromArgb(240, 240, 240), 2f * S);
                else if (hv) Gfx.Stroke(g, RectangleF.Inflate(c, 2 * S, 2 * S), 13 * S, Color.FromArgb(150, 220, 220, 220), 1.4f * S);
                if (n == 0) Gfx.Text(g, "empty", hf, Color.FromArgb(110, 200, 200, 200), c);
                string lab = (i + 1) + (n > 0 ? "   ·   " + n + (n == 1 ? " window" : " windows") : "");
                Gfx.Text(g, lab, tf, cur ? Color.White : Color.FromArgb(170, 170, 170), new RectangleF(c.X, c.Bottom + 4 * S, c.Width, 26 * S));
            }
            string foot = hoverT != null ? (hoverT.Title.Length > 90 ? hoverT.Title.Substring(0, 89) + "…" : hoverT.Title) + "      click: go there   ·   drag: move   ·   middle-click: close"
                : "click or 1-9: go to a workspace   ·   drag a window to move it   ·   esc: back";
            Gfx.Text(g, foot, hf, Color.FromArgb(150, 150, 150), new RectangleF(0, Height - 50 * S, Width, 30 * S));
        }

        // ------------------------------------------------------------ input
        int CellAt(Point p) { for (int i = 0; i < 9; i++) if (RectangleF.Inflate(cells[i], 10 * S, 10 * S).Contains(p)) return i; return -1; }
        T ThumbAt(Point p) { for (int i = thumbs.Count - 1; i >= 0; i--) if (thumbs[i].Now.Contains(p) && thumbs[i].ANow > 0.5f) return thumbs[i]; return null; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!open || leaving) return;
            if (dragT != null && e.Button == MouseButtons.Left)
            {
                if (!dragging && (Math.Abs(e.X - downAt.X) > 6 || Math.Abs(e.Y - downAt.Y) > 6)) dragging = true;
                if (dragging)
                {
                    float w = dragT.Cell.Width, h = dragT.Cell.Height;
                    dragT.Now = new RectangleF(e.X - w / 2, e.Y - h / 2, w, h); dragT.ANow = 0.85f; Put(dragT);
                }
            }
            int c = CellAt(e.Location); var t = dragging ? dragT : ThumbAt(e.Location);
            if (c != hover || t != hoverT) { hover = c; hoverT = t; Invalidate(); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!open || leaving) return;
            if (e.Button == MouseButtons.Left) { dragT = ThumbAt(e.Location); downAt = e.Location; dragging = false; }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!open || leaving) return;
            int c = CellAt(e.Location);
            if (e.Button == MouseButtons.Middle)
            {
                var t = ThumbAt(e.Location);
                if (t != null) { W.PostMessage(t.W.H, 0x0010, IntPtr.Zero, IntPtr.Zero); Later.Run(450, delegate { Program.UI(Refresh_); }); }
                return;
            }
            if (e.Button == MouseButtons.Right) { Leave(-1, IntPtr.Zero); return; }
            if (e.Button != MouseButtons.Left) return;
            var d = dragT; bool was = dragging; dragT = null; dragging = false;
            if (was && d != null)
            {
                if (c >= 0 && c != d.Ws) { Tiler.MoveWindowTo(d.W.H, mon.Index, c); Later.Run(160, delegate { Program.UI(Refresh_); }); }
                else { int g = ++gen; d.From = d.Now; d.To = d.Cell; d.A0 = d.ANow; d.A1 = 1; Run(g, 220, false, null); }
                return;
            }
            if (d != null) { Leave(d.Ws, d.W.H); return; }
            if (c >= 0) Leave(c, IntPtr.Zero);
            else Leave(-1, IntPtr.Zero);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys key = k & Keys.KeyCode;
            if (!open || leaving) return true;
            if (key == Keys.Escape || key == Keys.Tab && (k & Keys.Shift) == 0 && W.GetAsyncKeyState(0x5B) < 0) { Leave(-1, IntPtr.Zero); return true; }
            if (key >= Keys.D1 && key <= Keys.D9) { Leave(key - Keys.D1, IntPtr.Zero); return true; }
            if (key >= Keys.NumPad1 && key <= Keys.NumPad9) { Leave(key - Keys.NumPad1, IntPtr.Zero); return true; }
            int s = sel < 0 ? mon.Cur : sel;
            switch (key)
            {
                case Keys.Left: case Keys.H: s = (s + 8) % 9; break;
                case Keys.Right: case Keys.L: case Keys.Tab: s = (s + 1) % 9; break;
                case Keys.Up: case Keys.K: s = (s + 6) % 9; break;
                case Keys.Down: case Keys.J: s = (s + 3) % 9; break;
                case Keys.Enter: case Keys.Space: Leave(s, IntPtr.Zero); return true;
                default: return base.ProcessCmdKey(ref msg, k);
            }
            sel = s; hover = -1; Invalidate(); return true;
        }
    }
}
