// Moonlight shell: the wide grab zone between tiles. An invisible strip over the gap (and a few pixels into each
// window) appears only while the mouse is in it: it shows the resize cursor and drags the split between the two tiles.
// Never shows while a game is in front, while a mouse button is already held, or over a window that floats on top.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Moonlight
{
    public class GrabBar : LayerWindow
    {
        static GrabBar inst;
        static Tiler.GrabZone cur;          // the zone the mouse is in (hook thread)
        static Tiler.GrabZone shownFor;     // the zone the strip is placed on (UI thread)
        static volatile bool dragging, shown;

        GrabBar() { Animated = false; }

        /// <summary>From the mouse hook on every move: a handful of comparisons, the rest happens on the UI thread.</summary>
        public static void MouseAt(POINT p)
        {
            if (dragging) return;
            var zs = Tiler.Zones; Tiler.GrabZone hit = null;
            for (int i = 0; i < zs.Length; i++)
            {
                var r = zs[i].R;
                if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) { hit = zs[i]; break; }
            }
            if (hit == cur) return;
            cur = hit;
            if (hit == null && !shown) return;
            var z = hit; Program.UI(delegate { Place(z); });
        }
        /// <summary>The tiles changed (from the tiler): look again where the mouse is.</summary>
        public static void Recheck()
        {
            if (dragging) return;
            cur = null; POINT p; if (W.GetCursorPos(out p)) MouseAt(p);
            if (cur == null && shown) Program.UI(delegate { Place(null); });
        }

        static void Place(Tiler.GrabZone z)
        {
            if (dragging) return;
            if (z == null || z != cur || !Allowed(z)) { if (inst != null && shown) { inst.Hide(); shown = false; shownFor = null; } return; }
            if (inst == null) { inst = new GrabBar(); inst.CreateControl(); var force = inst.Handle; }
            int w = Math.Max(1, z.R.Width), h = Math.Max(1, z.R.Height);
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(1, 0, 0, 0));   // invisible, but it takes the mouse
                inst.Present(bmp, z.R.Left, z.R.Top, 255);
            }
            inst.Cursor = z.Vert ? Cursors.SizeWE : Cursors.SizeNS;
            shownFor = z;
            if (!shown) { inst.Show(); shown = true; }
            W.SetWindowPos(inst.Hwnd, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);
        }
        /// <summary>Only on a plain gap: no game in front, no button held, and the mouse really is over one of the two
        /// tiles or the desktop between them (not a floating window, a menu or a popup on top).</summary>
        static bool Allowed(Tiler.GrabZone z)
        {
            if (Program.Playing() || Program.IsGame(W.GetForegroundWindow())) return false;
            if (W.KeyDown(0x01) || W.KeyDown(0x02) || W.KeyDown(0x04)) return false;
            if (Tiler.DragHwnd != IntPtr.Zero) return false;
            POINT p; if (!W.GetCursorPos(out p)) return false;
            IntPtr at = W.WindowFromPoint(p); if (at == IntPtr.Zero) return false;
            IntPtr root = W.GetAncestor(at, 2);
            if (inst != null && root == inst.Hwnd) return true;
            if (root == z.A || root == z.B) return true;
            string cls = W.ClassOf(root);
            return cls == "Progman" || cls == "WorkerW";
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || shownFor == null) return;
            dragging = true; Capture = true;
            Tiler.GapBegin(shownFor, Pt());
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) Tiler.GapMove(Pt()); }
        protected override void OnMouseUp(MouseEventArgs e) { Finish(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (dragging && !Capture) Finish(); }
        void Finish()
        {
            if (!dragging) return;
            dragging = false;
            Tiler.GapMove(Pt()); Tiler.GapEnd();
            Hide(); shown = false; shownFor = null; cur = null;   // the tiler re-checks once the tiles have settled
        }
        static POINT Pt() { POINT p; W.GetCursorPos(out p); return p; }
    }
}
