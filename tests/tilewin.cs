// Test window for the tiler: tilewin.exe "Title" x y w h  (a plain resizable app window)
using System; using System.Drawing; using System.Windows.Forms;
static class P {
  [STAThread] static void Main(string[] a) {
    Application.EnableVisualStyles();
    var f = new Form { Text = a.Length > 0 ? a[0] : "MLT Tile", StartPosition = FormStartPosition.Manual, BackColor = Color.FromArgb(24, 24, 24) };
    int x = a.Length > 1 ? int.Parse(a[1]) : 200, y = a.Length > 2 ? int.Parse(a[2]) : 200, w = a.Length > 3 ? int.Parse(a[3]) : 640, h = a.Length > 4 ? int.Parse(a[4]) : 420;
    f.Location = new Point(x, y); f.Size = new Size(w, h);
    if (a.Length > 6) f.MinimumSize = new Size(int.Parse(a[5]), int.Parse(a[6]));   // like Chrome: refuses to get smaller
    f.Controls.Add(new Label { Text = f.Text, ForeColor = Color.Gainsboro, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 18) });
    Application.Run(f);
  }
}

