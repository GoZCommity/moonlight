using System; using System.Drawing; using System.Windows.Forms;
class MinWin : Form {
  [STAThread] static void Main(string[] a){
    var f = new MinWin();
    f.Text = a.Length>0?a[0]:"MinWin";
    int w = a.Length>1?int.Parse(a[1]):760, h = a.Length>2?int.Parse(a[2]):560;
    f.StartPosition = FormStartPosition.Manual; f.Location = new Point(300,200); f.Size = new Size(w,h);
    f.MinimumSize = new Size(w,h);   // refuses to get smaller than this (like Electron apps)
    Application.Run(f);
  }
}
