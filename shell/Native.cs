// Moonlight shell: Win32 interop.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Moonlight
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; public SIZE(int w, int h) { W = w; H = h; } }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public RECT(int l, int t, int r, int b) { Left = l; Top = t; Right = r; Bottom = b; }
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
        public bool Contains(int x, int y) { return x >= Left && x < Right && y >= Top && y < Bottom; }
        public override string ToString() { return Left + "," + Top + "," + Right + "," + Bottom; }
    }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public KEYBDINPUT ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    public delegate bool MonitorEnumProc(IntPtr hmon, IntPtr hdc, ref RECT r, IntPtr data);

    public static class W
    {
        const string U = "user32.dll";
        [DllImport(U, SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
        [DllImport(U)] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport(U)] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc fn, uint pid, uint tid, uint flags);
        [DllImport(U)] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport(U)] public static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport(U)] public static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport(U)] public static extern bool TranslateMessage(ref MSG m);
        [DllImport(U)] public static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport(U)] public static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
        [DllImport(U)] public static extern short GetAsyncKeyState(int vk);
        [DllImport(U)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport(U)] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
        [DllImport(U)] public static extern IntPtr GetForegroundWindow();
        [DllImport(U)] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport(U)] public static extern bool BringWindowToTop(IntPtr h);
        [DllImport(U)] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport(U)] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport(U)] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
        [DllImport(U)] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
        [DllImport(U)] public static extern bool IsWindow(IntPtr h);
        [DllImport(U)] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport(U)] public static extern bool IsIconic(IntPtr h);
        [DllImport(U)] public static extern bool IsZoomed(IntPtr h);
        [DllImport(U)] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport(U)] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport(U)] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport(U)] public static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport(U)] public static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport(U)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport(U)] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport(U)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport(U)] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport(U)] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport(U)] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport(U, EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport(U, EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport(U, EntryPoint = "GetClassLongPtrW")] public static extern IntPtr GetClassLongPtr(IntPtr h, int i);
        [DllImport(U)] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport(U)] public static extern bool EnumWindows(EnumWindowsProc fn, IntPtr l);
        [DllImport(U)] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc fn, IntPtr l);
        [DllImport(U)] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc fn, IntPtr data);
        [DllImport(U)] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport(U)] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport(U)] public static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFOEX mi);
        [DllImport(U)] public static extern bool GetCursorPos(out POINT p);
        [DllImport(U)] public static extern bool SetCursorPos(int x, int y);
        [DllImport(U)] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pt, ref SIZE sz, IntPtr src, ref POINT srcPt, int key, ref BLENDFUNCTION bf, int flags);
        [DllImport(U)] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pt, IntPtr sz, IntPtr src, IntPtr srcPt, int key, ref BLENDFUNCTION bf, int flags);
        [DllImport(U)] public static extern IntPtr GetDC(IntPtr h);
        [DllImport(U)] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport(U)] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport(U)] public static extern int GetWindowRgnBox(IntPtr h, out RECT r);   // 0 = the window has no region
        [DllImport(U)] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint flags);
        [DllImport(U)] public static extern bool SystemParametersInfo(uint action, uint param, IntPtr p, uint flags);
        [DllImport(U)] public static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int cx, int cy, uint flags);
        [DllImport(U)] public static extern bool DestroyIcon(IntPtr h);
        [DllImport(U)] public static extern IntPtr CopyIcon(IntPtr h);
        [DllImport(U)] public static extern uint RegisterWindowMessage(string s);
        [DllImport(U)] public static extern bool LockWorkStation();
        [DllImport(U)] public static extern bool ExitWindowsEx(uint flags, uint reason);
        [DllImport(U)] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport(U)] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport(U)] public static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr p);
        [DllImport(U)] public static extern uint GetDoubleClickTime();
        [DllImport(U)] public static extern bool ReleaseCapture();
        [DllImport(U)] public static extern int GetSystemMetrics(int i);
        [DllImport(U)] public static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devs, uint n, uint size);
        [DllImport(U)] public static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
        [DllImport(U)] public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
        [DllImport(U)] public static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr sec, uint off);

        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();

        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int n);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateMutex(IntPtr attr, bool owner, string name);
        [DllImport("kernel32.dll")] public static extern bool SetPriorityClass(IntPtr p, uint c);

        [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] public static extern void SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr ExtractIcon(IntPtr inst, string file, int index);
        [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool force, bool wakeup);

        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const uint WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000,
            WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20;
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_ASYNC = 0x4000, SWP_FRAMECHANGED = 0x20;

        public static string Title(IntPtr h)
        {
            int n = GetWindowTextLength(h);
            if (n <= 0) return "";
            var sb = new StringBuilder(n + 2); GetWindowText(h, sb, n + 2); return sb.ToString();
        }
        public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
        public static uint PidOf(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
        public static string PathOfPid(uint pid)
        {
            IntPtr ph = OpenProcess(0x1000, false, pid);
            if (ph == IntPtr.Zero) return "";
            var sb = new StringBuilder(1024); int n = 1024;
            bool ok = QueryFullProcessImageName(ph, 0, sb, ref n); CloseHandle(ph);
            return ok ? sb.ToString() : "";
        }
        public static string ExePath(IntPtr h) { return PathOfPid(PidOf(h)); }
        public static string Exe(IntPtr h) { return System.IO.Path.GetFileName(ExePath(h)).ToLowerInvariant(); }
        public static uint ExStyle(IntPtr h) { return (uint)GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64(); }
        public static uint Style(IntPtr h) { return (uint)GetWindowLongPtr(h, GWL_STYLE).ToInt64(); }
        public static int Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 ? v : 0; }
        public static RECT VisibleRect(IntPtr h)
        {
            RECT r;
            if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(h, out r);
            return r;
        }
        public static bool KeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        /// <summary>Bring a window forward even when Windows' focus lock would refuse.</summary>
        public static void Activate(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);
            if (SetForegroundWindow(h)) return;
            // a harmless injected key makes this process "the last input" so the switch is allowed
            keybd_event(0xE8, 0, 0, IntPtr.Zero); keybd_event(0xE8, 0, 2, IntPtr.Zero);
            if (SetForegroundWindow(h)) return;
            IntPtr fg = GetForegroundWindow(); uint pid;
            uint a = GetWindowThreadProcessId(fg, out pid), b = GetCurrentThreadId();
            if (a != b) AttachThreadInput(b, a, true);
            BringWindowToTop(h); SetForegroundWindow(h);
            if (a != b) AttachThreadInput(b, a, false);
        }

        public static RECT WorkAreaOf(IntPtr hmon) { var mi = new MONITORINFOEX(); mi.cbSize = Marshal.SizeOf(mi); GetMonitorInfo(hmon, ref mi); return mi.rcWork; }
        public static RECT MonitorRectOf(IntPtr hmon) { var mi = new MONITORINFOEX(); mi.cbSize = Marshal.SizeOf(mi); GetMonitorInfo(hmon, ref mi); return mi.rcMonitor; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PROPERTYKEY { public Guid fmtid; public uint pid; public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; } }
    [StructLayout(LayoutKind.Explicit)]
    public struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(16)] public long pad; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        void GetCount(out uint c); void GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        void SetValue(ref PROPERTYKEY k, ref PROPVARIANT v); void Commit();
    }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbmp); }
}
