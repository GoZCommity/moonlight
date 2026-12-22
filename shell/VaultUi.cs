// Moonlight shell: the little dialogs for the vault — turn cross-PC sync on, export a password-locked copy, or import
// one. All run on the UI thread (WinForms), dark to match the rest.
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Moonlight
{
    public static class VaultUi
    {
        static readonly Color Bg = Color.FromArgb(17, 17, 17), Fg = Color.FromArgb(222, 222, 222), Field = Color.FromArgb(28, 28, 28), Line = Color.FromArgb(60, 60, 60);

        static Form Dialog(string title, int w, int h)
        {
            var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Bg, ForeColor = Fg, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(w, h), TopMost = true };
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            return f;
        }
        static Label Lbl(string t, int x, int y, int w) { return new Label { Text = t, Left = x, Top = y, Width = w, Height = 20, ForeColor = Fg, AutoSize = false }; }
        static TextBox Box(int x, int y, int w, bool pw) { return new TextBox { Left = x, Top = y, Width = w, BackColor = Field, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = pw }; }
        static Button Btn(string t, int x, int y, int w, bool accent)
        {
            var b = new Button { Text = t, Left = x, Top = y, Width = w, Height = 30, FlatStyle = FlatStyle.Flat, BackColor = accent ? Color.FromArgb(232, 232, 232) : Field, ForeColor = accent ? Color.Black : Fg };
            b.FlatAppearance.BorderColor = Line; return b;
        }

        /// <summary>Turn cross-PC sync on: pick the shared folder (OneDrive etc.) and a password.</summary>
        public static void SetupSync()
        {
            Program.UI(delegate
            {
                var f = Dialog("Moonlight — sync across your PCs", 460, 300);
                var info = new Label { Left = 16, Top = 12, Width = 428, Height = 76, ForeColor = Color.FromArgb(170, 170, 170),
                    Text = "Pick a folder that already syncs between your computers (OneDrive, a shared drive, a USB stick) and a password. Moonlight keeps one encrypted copy of your data there. The password is needed to open it on another PC." };
                var fl = Lbl("Shared folder", 16, 96, 120); var fb = Box(16, 118, 320, false); var browse = Btn("Browse…", 344, 117, 100, false);
                string pre = VaultSync.Folder(); if (pre.Length > 0) fb.Text = pre; else { string od = Environment.GetEnvironmentVariable("OneDrive"); if (!string.IsNullOrEmpty(od) && Directory.Exists(od)) fb.Text = Path.Combine(od, "Moonlight"); }
                browse.Click += delegate { using (var d = new FolderBrowserDialog()) { if (fb.Text.Length > 0 && Directory.Exists(fb.Text)) d.SelectedPath = fb.Text; if (d.ShowDialog(f) == DialogResult.OK) fb.Text = d.SelectedPath; } };
                var pl = Lbl("Password", 16, 158, 120); var pb = Box(16, 180, 428, true);
                var pl2 = Lbl("Confirm password", 16, 212, 160); var pb2 = Box(16, 234, 428, true);
                var ok = Btn("Turn on sync", 236, 266, 120, true); var cancel = Btn("Cancel", 364, 266, 80, false);
                var msg = new Label { Left = 16, Top = 270, Width = 210, Height = 24, ForeColor = Color.FromArgb(238, 120, 120) };
                ok.Click += delegate
                {
                    msg.Text = "";
                    if (pb.Text != pb2.Text) { msg.Text = "Passwords don't match."; return; }
                    if (!Directory.Exists(fb.Text.Trim())) { try { Directory.CreateDirectory(fb.Text.Trim()); } catch { msg.Text = "Can't use that folder."; return; } }
                    string err = VaultSync.Enable(fb.Text, pb.Text);
                    if (err.Length > 0) { msg.Text = err; return; }
                    f.Close(); Toasts.Show(new Note { App = "Moonlight", Title = "Sync is on", Body = "Set up Moonlight on your other PC with the same folder and password." });
                };
                cancel.Click += delegate { f.Close(); };
                f.Controls.AddRange(new Control[] { info, fl, fb, browse, pl, pb, pl2, pb2, ok, cancel, msg });
                f.AcceptButton = ok; f.CancelButton = cancel; f.Show(); f.Activate();
            });
        }

        public static void Export()
        {
            Program.UI(delegate
            {
                string path = null;
                using (var d = new SaveFileDialog { Title = "Export Moonlight vault", Filter = "Moonlight vault (*.mlv)|*.mlv", FileName = "moonlight-vault.mlv" }) if (d.ShowDialog() == DialogResult.OK) path = d.FileName;
                if (path == null) return;
                string pw = AskPassword("Export", "Set a password for this file. You'll need it to import on another PC.", true);
                if (pw == null) return;
                if (Vault.ExportTo(path, pw)) Toasts.Show(new Note { App = "Moonlight", Title = "Vault exported", Body = Path.GetFileName(path) + " — keep it and the password safe." });
                else Toasts.Show(new Note { App = "Moonlight", Title = "Export failed", Body = "Couldn't write the file." });
            });
        }
        public static void Import()
        {
            Program.UI(delegate
            {
                string path = null;
                using (var d = new OpenFileDialog { Title = "Import Moonlight vault", Filter = "Moonlight vault (*.mlv)|*.mlv" }) if (d.ShowDialog() == DialogResult.OK) path = d.FileName;
                if (path == null) return;
                string pw = AskPassword("Import", "Enter the password this file was saved with.", false);
                if (pw == null) return;
                int n = Vault.ImportFrom(path, pw);
                if (n < 0) Toasts.Show(new Note { App = "Moonlight", Title = "Import failed", Body = "Wrong password, or the file is damaged." });
                else { RobloxDash.Reload(); Program.RedrawBars(); Toasts.Show(new Note { App = "Moonlight", Title = "Vault imported", Body = n + " item(s) restored." }); }
            });
        }
        static string AskPassword(string title, string prompt, bool confirm)
        {
            var f = Dialog("Moonlight — " + title, 420, confirm ? 200 : 150);
            var info = new Label { Left = 16, Top = 12, Width = 388, Height = 40, ForeColor = Color.FromArgb(170, 170, 170), Text = prompt };
            var pb = Box(16, 58, 388, true); TextBox pb2 = null;
            if (confirm) pb2 = Box(16, 92, 388, true);
            var ok = Btn("OK", 196, confirm ? 158 : 108, 100, true); var cancel = Btn("Cancel", 304, confirm ? 158 : 108, 100, false);
            string result = null;
            ok.Click += delegate { if (confirm && pb.Text != pb2.Text) { f.Text = "Passwords don't match"; return; } if (pb.Text.Length < 4) { f.Text = "Too short (4+ chars)"; return; } result = pb.Text; f.Close(); };
            cancel.Click += delegate { f.Close(); };
            f.Controls.Add(info); f.Controls.Add(pb); if (pb2 != null) f.Controls.Add(pb2); f.Controls.Add(ok); f.Controls.Add(cancel);
            f.AcceptButton = ok; f.CancelButton = cancel; f.ShowDialog();
            return result;
        }
    }
}
