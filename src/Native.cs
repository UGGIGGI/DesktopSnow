using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace DesktopSnow
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int left, top, right, bottom;
        public int Width { get { return right - left; } }
        public int Height { get { return bottom - top; } }
        public bool Same(ref RECT o) { return left == o.left && top == o.top && right == o.right && bottom == o.bottom; }
        public bool Contains(float x, float y) { return x >= left && x < right && y >= top && y < bottom; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lp);
    delegate bool EnumMonitorsProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr lp);
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string lpszMenuName, lpszClassName; public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [SuppressUnmanagedCodeSecurity]
    static class Native
    {
        const string U = "user32.dll";
        [DllImport(U, CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEX c);
        [DllImport(U, CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport(U)] public static extern bool DestroyWindow(IntPtr h);
        [DllImport(U)] public static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern bool PeekMessageW(out MSG m, IntPtr h, uint a, uint b, uint remove);
        [DllImport(U)] public static extern IntPtr DispatchMessageW(ref MSG m);
        [DllImport(U)] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport(U)] public static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr handles, uint ms, uint mask, uint flags);
        [DllImport(U)] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport(U)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport(U)] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool SetPropW(IntPtr h, string name, IntPtr v);
        [DllImport(U)] public static extern bool EnumWindows(EnumWindowsProc p, IntPtr l);
        [DllImport(U)] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMonitorsProc p, IntPtr l);
        [DllImport(U)] public static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO mi);
        [DllImport(U)] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport(U)] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport(U)] public static extern bool IsIconic(IntPtr h);
        [DllImport(U)] public static extern bool IsZoomed(IntPtr h);
        [DllImport(U)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport(U)] public static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport(U)] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport(U)] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageNameW(IntPtr p, uint flags, StringBuilder s, ref uint n);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string id);
        [DllImport(U)] public static extern bool GetCursorPos(out POINT p);
        [DllImport(U)] public static extern short GetAsyncKeyState(int k);
        [DllImport(U)] public static extern IntPtr SetCapture(IntPtr h);
        [DllImport(U)] public static extern bool ReleaseCapture();
        [DllImport(U)] public static extern IntPtr LoadCursorW(IntPtr inst, IntPtr id);
        [DllImport(U)] public static extern IntPtr SetCursor(IntPtr c);
        [DllImport(U)] public static extern IntPtr LoadImageW(IntPtr inst, IntPtr id, uint type, int w, int h, uint flags);
        [DllImport(U)] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport(U)] public static extern IntPtr CreatePopupMenu();
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool AppendMenuW(IntPtr m, uint flags, UIntPtr id, string text);
        [DllImport(U)] public static extern int TrackPopupMenu(IntPtr m, uint flags, int x, int y, int r, IntPtr h, IntPtr rect);
        [DllImport(U)] public static extern bool DestroyMenu(IntPtr m);
        [DllImport(U)] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport(U, CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string s);
        [DllImport(U)] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATA d);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibraryW(string s);
        [DllImport("kernel32.dll")] public static extern bool FreeLibrary(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] public static extern IntPtr GetProcAddress(IntPtr h, string s);
    }
}
