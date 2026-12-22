// Moonlight shell: system tray host. Apps add their tray icons by sending WM_COPYDATA to the window of class
// "Shell_TrayWnd"; we register one above Explorer's, keep a copy of every icon for the bar, and forward everything
// to Explorer as well, so nothing is lost if Moonlight stops. Appbar messages are passed straight through.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace Moonlight
{
    public class TrayItem
    {
        public string Key = ""; public uint Hwnd, Id, CallbackMsg, Version; public Guid Guid; public Bitmap Icon; public string Tip = "";
        public bool Hidden; public string Exe = "";
    }

    public static class Tray
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NID32
        {
            public int cbSize; public uint hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public uint hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags; public Guid guidItem; public uint hBalloonIcon;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct NOTIFYICONIDENTIFIER32 { public uint dwMagic, dwMessage, cbSize, dwPadding, hWnd, uID; public Guid guidItem; }

        delegate IntPtr WndProcDelegate(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX { public int cbSize; public uint style; public WndProcDelegate lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);

        static WndProcDelegate proc = WndProc;
        static IntPtr hwnd;
        static readonly List<TrayItem> items = new List<TrayItem>();
        public static event Action Changed;
        static uint taskbarCreated;
        public static bool Enabled = true;

        public static List<TrayItem> Snapshot() { lock (items) return items.Where(i => !i.Hidden && i.Icon != null && !IsMicIcon(i) && !IsSystemIcon(i)).ToList(); }
        /// <summary>Windows' own volume / network / power icons (GUIDs 7820AE7x-...): the bar already has those pills.</summary>
        static bool IsSystemIcon(TrayItem i) { return i.Guid.ToString().StartsWith("7820ae7", StringComparison.OrdinalIgnoreCase); }
        /// <summary>Windows' own "an app is using your microphone" tray icon: Moonlight's mic pill shows that instead
        /// (it lights up), so the blurry system icon is left out of the tray.</summary>
        static bool IsMicIcon(TrayItem i)
        {
            return (i.Exe == "" || i.Exe == "explorer.exe") && i.Tip.IndexOf("microphone", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        /// <summary>The tooltip of that icon ("Discord is using your microphone"), or "" when nothing listens.</summary>
        public static string MicInUse
        {
            get { lock (items) { var i = items.FirstOrDefault(x => !x.Hidden && IsMicIcon(x)); return i == null ? "" : i.Tip.Trim(); } }
        }

        public static void Start()
        {
            Enabled = !System.IO.File.Exists(Paths.Flag("no-tray"));
            if (!Enabled) return;
            taskbarCreated = W.RegisterWindowMessage("TaskbarCreated");
            var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = proc, hInstance = W.GetModuleHandle(null), lpszClassName = "Shell_TrayWnd" };
            RegisterClassEx(ref wc);
            hwnd = CreateWindowEx(W.WS_EX_TOOLWINDOW | W.WS_EX_TOPMOST, "Shell_TrayWnd", "", 0x80000000 /*POPUP*/, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) { Log.Write("tray: window failed"); return; }
            W.ChangeWindowMessageFilterEx(hwnd, 0x004A, 1, IntPtr.Zero);   // WM_COPYDATA from any integrity level
            if (taskbarCreated != 0) W.ChangeWindowMessageFilterEx(hwnd, taskbarCreated, 1, IntPtr.Zero);
            Raise();
            var t = new System.Windows.Forms.Timer(); t.Interval = 3000; t.Tick += delegate { Raise(); Prune(); }; t.Start();
            // ask every app to (re)add its icons: they now reach us first
            AnnounceToApps();
            Log.Write("tray host up");
        }
        /// <summary>Explorer restarted: its new taskbar may sit above our tray window, so take the top spot back and
        /// ask apps to re-add their icons.</summary>
        public static void ExplorerRestarted()
        {
            if (hwnd == IntPtr.Zero) return;
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            t.Tick += delegate { t.Stop(); t.Dispose(); Raise(); AnnounceToApps(); Log.Write("tray: explorer restarted, icons re-requested"); };
            t.Start();
        }
        static void Raise() { W.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE); }
        public static void Stop()
        {
            if (hwnd != IntPtr.Zero) { DestroyWindow(hwnd); hwnd = IntPtr.Zero; }
            AnnounceToApps();   // icons go back to Explorer
        }
        /// <summary>"TaskbarCreated" to every app, but not to Explorer itself (it would forget every appbar, our bar's
        /// reserved strip included) and not to ourselves.</summary>
        static void AnnounceToApps()
        {
            IntPtr ex = ExplorerTray(); uint exPid = ex == IntPtr.Zero ? 0 : W.PidOf(ex);
            W.EnumWindows(delegate (IntPtr h, IntPtr p)
            {
                uint pid = W.PidOf(h);
                if (pid != exPid && pid != Program.Pid) W.PostMessage(h, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }

        static IntPtr ExplorerTray()
        {
            IntPtr h = IntPtr.Zero;
            while ((h = W.FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
                if (h != hwnd && W.PidOf(h) != Program.Pid) return h;
            return IntPtr.Zero;
        }
        static IntPtr Forward(uint msg, IntPtr w, IntPtr l)
        {
            IntPtr ex = ExplorerTray(); if (ex == IntPtr.Zero) return IntPtr.Zero;
            IntPtr r; W.SendMessageTimeout(ex, msg, w, l, 0x2 /*ABORTIFHUNG*/, 1000, out r); return r;
        }

        static IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
        {
            try
            {
                if (msg == 0x004A && l != IntPtr.Zero)
                {
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(l, typeof(COPYDATASTRUCT));
                    long kind = cds.dwData.ToInt64();
                    if (kind == 1 && cds.cbData >= 8 + Marshal.SizeOf(typeof(NID32)) - 64)
                    {
                        IntPtr res = Forward(msg, w, l);
                        uint nim = (uint)Marshal.ReadInt32(cds.lpData, 4);
                        var nid = (NID32)Marshal.PtrToStructure(cds.lpData + 8, typeof(NID32));
                        bool ok = Handle(nim, nid);
                        return (IntPtr)(ok ? 1 : (res != IntPtr.Zero ? 1 : 0));
                    }
                    if (kind == 3)
                    {
                        var id = (NOTIFYICONIDENTIFIER32)Marshal.PtrToStructure(cds.lpData, typeof(NOTIFYICONIDENTIFIER32));
                        var r = IconRect(id.hWnd, id.uID, id.guidItem);
                        if (r.HasValue) return id.dwMessage == 1 ? MakeL(r.Value.Left, r.Value.Top) : MakeL(r.Value.Right, r.Value.Bottom);
                        return Forward(msg, w, l);
                    }
                    if (kind == 0)
                    {
                        IntPtr ex = ExplorerTray(); IntPtr res; W.SendMessageTimeout(ex, msg, w, l, 0x2, 1000, out res);
                        return res;
                    }
                    return Forward(msg, w, l);   // anything else: Explorer handles it
                }
                if (msg >= 0x0400 && msg < 0xC000) return Forward(msg, w, l);
            }
            catch (Exception e) { Log.Write("tray: " + e.Message); }
            return DefWindowProc(h, msg, w, l);
        }
        static IntPtr MakeL(int lo, int hi) { return (IntPtr)(((hi & 0xFFFF) << 16) | (lo & 0xFFFF)); }

        static bool Handle(uint nim, NID32 n)
        {
            bool useGuid = (n.uFlags & 0x20) != 0 && n.guidItem != Guid.Empty;
            string key = useGuid ? n.guidItem.ToString() : n.hWnd + ":" + n.uID;
            bool changed = false;
            lock (items)
            {
                var it = items.FirstOrDefault(i => i.Key == key);
                if (it == null && !useGuid) it = items.FirstOrDefault(i => i.Hwnd == n.hWnd && i.Id == n.uID);
                if (nim == 2) { if (it != null) { items.Remove(it); changed = true; } }
                else if (nim == 0 || nim == 1)
                {
                    if (it == null)
                    {
                        if (nim == 1 && !useGuid) return false;
                        it = new TrayItem { Key = key, Hwnd = n.hWnd, Id = n.uID, Guid = n.guidItem };
                        try { it.Exe = W.Exe(new IntPtr(n.hWnd)); } catch { }
                        items.Add(it);
                    }
                    if (n.hWnd != 0) it.Hwnd = n.hWnd;
                    it.Id = n.uID;
                    if ((n.uFlags & 1) != 0) it.CallbackMsg = n.uCallbackMessage;
                    if ((n.uFlags & 2) != 0 && n.hIcon != 0)
                    {
                        try
                        {
                            using (var ic = Icon.FromHandle(new IntPtr(n.hIcon)))
                            {
                                var bmp = ic.ToBitmap(); var old = it.Icon; it.Icon = bmp; if (old != null) old.Dispose();
                            }
                        }
                        catch { }
                    }
                    if ((n.uFlags & 4) != 0) it.Tip = n.szTip ?? "";
                    if ((n.uFlags & 8) != 0) it.Hidden = (n.dwState & n.dwStateMask & 1) != 0;
                    changed = true;
                }
                else if (nim == 4) { if (it != null) { it.Version = n.uVersion; } }
            }
            if (changed) { var c = Changed; if (c != null) c(); }
            return true;
        }

        static void Prune()
        {
            bool changed = false;
            lock (items) changed = items.RemoveAll(i => !W.IsWindow(new IntPtr(i.Hwnd))) > 0;
            if (changed) { var c = Changed; if (c != null) c(); }
        }

        static RECT? IconRect(uint h, uint id, Guid g)
        {
            var r = Program.TrayRect(h, id, g);
            return r;
        }

        public static void Click(TrayItem t, string button)
        {
            IntPtr owner = new IntPtr(t.Hwnd);
            if (!W.IsWindow(owner)) { Prune(); return; }
            // Windows Security (Defender) ignores clicks that don't come from Explorer itself: open it directly
            if (t.Exe == "securityhealthsystray.exe")
            {
                if (button == "right")
                {
                    var m = Menus.Create(); Menus.Header(m, "Windows Security");
                    Menus.Item(m, "Open Windows Security", () => Run.Shell("windowsdefender:", ""));
                    Menus.Sep(m);
                    Menus.Item(m, "Virus & threat protection", () => Run.Shell("windowsdefender://threat", ""));
                    Menus.Item(m, "Firewall & network", () => Run.Shell("windowsdefender://network", ""));
                    Menus.Item(m, "App & browser control", () => Run.Shell("windowsdefender://appbrowser", ""));
                    Menus.Item(m, "Device security", () => Run.Shell("windowsdefender://devicesecurity", ""));
                    Menus.Item(m, "Protection history", () => Run.Shell("windowsdefender://history", ""));
                    POINT mp; W.GetCursorPos(out mp); Menus.Show(m, new System.Drawing.Point(mp.X, mp.Y + 8));
                }
                else Run.Shell("windowsdefender:", "");
                return;
            }
            W.AllowSetForegroundWindow((int)W.PidOf(owner));
            POINT p; W.GetCursorPos(out p);
            uint down, up;
            if (button == "left") { down = 0x201; up = 0x202; }
            else if (button == "right") { down = 0x204; up = 0x205; }
            else { down = 0x207; up = 0x208; }
            if (t.Version >= 4)
            {
                IntPtr wp = MakeL(p.X, p.Y);
                Post(owner, t, wp, down); Post(owner, t, wp, up);
                if (button == "left") Post(owner, t, wp, 0x400);         // NIN_SELECT
                if (button == "right") Post(owner, t, wp, 0x007B);       // WM_CONTEXTMENU
            }
            else
            {
                W.PostMessage(owner, t.CallbackMsg, (IntPtr)t.Id, (IntPtr)down);
                W.PostMessage(owner, t.CallbackMsg, (IntPtr)t.Id, (IntPtr)up);
            }
        }
        static void Post(IntPtr owner, TrayItem t, IntPtr wp, uint m)
        {
            W.PostMessage(owner, t.CallbackMsg, wp, (IntPtr)(((t.Id & 0xFFFF) << 16) | (m & 0xFFFF)));
        }
    }
}
