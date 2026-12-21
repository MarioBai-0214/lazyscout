using System.Runtime.InteropServices;

namespace LazyScout.Win;

internal static class NativeMethods
{
    // SetWindowDisplayAffinity
    internal const uint WDA_NONE = 0x00000000;
    internal const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    // Extended window styles (WS_EX_*)
    internal const int WS_EX_TOPMOST = 0x00000008;
    internal const int WS_EX_TRANSPARENT = 0x00000020;
    internal const int WS_EX_TOOLWINDOW = 0x00000080;
    internal const int WS_EX_APPWINDOW = 0x00040000;
    internal const int WS_EX_LAYERED = 0x00080000;
    internal const int WS_EX_NOACTIVATE = 0x08000000;
    internal const int WS_EX_COMPOSITED = 0x02000000;

    // Window styles (WS_*)
    internal const int WS_POPUP = unchecked((int)0x80000000);
    internal const int WS_VISIBLE = 0x10000000;
    internal const int WS_CHILD = 0x40000000;

    // GetWindowLong / SetWindowLong indices
    internal const int GWL_STYLE = -16;
    internal const int GWL_EXSTYLE = -20;
    internal const int GWLP_WNDPROC = -4;
    internal const int GWLP_USERDATA = -21;

    // Window messages (WM_*)
    internal const int WM_HOTKEY = 0x0312;
    internal const int WM_NCHITTEST = 0x0084;
    internal const int WM_MOUSEACTIVATE = 0x0021;
    internal const int WM_NCLBUTTONDOWN = 0x00A1;
    internal const int WM_MOUSEMOVE = 0x0200;
    internal const int WM_LBUTTONDOWN = 0x0201;
    internal const int WM_LBUTTONUP = 0x0202;
    internal const int WM_RBUTTONUP = 0x0205;
    internal const int WM_CAPTURECHANGED = 0x0215;
    internal const int WM_SETTINGCHANGE = 0x001A;
    internal const int WM_DISPLAYCHANGE = 0x007E;
    internal const int WM_DPICHANGED = 0x02E0;
    internal const int WM_APP = 0x8000;

    // Hit test / activation results
    internal const int HTTRANSPARENT = -1;
    internal const int HTCAPTION = 2;
    internal const int MA_NOACTIVATE = 3;

    // Special HWND z-order targets
    internal static readonly IntPtr HWND_TOPMOST = new(-1);

    // SetWindowPos flags (SWP_*)
    internal const int SWP_NOSIZE = 0x0001;
    internal const int SWP_NOMOVE = 0x0002;
    internal const int SWP_NOZORDER = 0x0004;
    internal const int SWP_NOREDRAW = 0x0008;
    internal const int SWP_NOACTIVATE = 0x0010;
    internal const int SWP_FRAMECHANGED = 0x0020;
    internal const int SWP_SHOWWINDOW = 0x0040;
    internal const int SWP_HIDEWINDOW = 0x0080;
    internal const int SWP_NOOWNERZORDER = 0x0200;
    internal const int SWP_NOSENDCHANGING = 0x0400;

    // Hotkey modifiers
    internal const uint MOD_ALT = 0x0001;
    internal const uint MOD_CONTROL = 0x0002;
    internal const uint MOD_SHIFT = 0x0004;
    internal const uint MOD_WIN = 0x0008;
    internal const uint MOD_NOREPEAT = 0x4000;

    // DwmSetWindowAttribute attributes
    internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    // COLORREF returned by GetPixel when the pixel is outside the DC bounds.
    internal const uint CLR_INVALID = 0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    // --- user32.dll: display affinity -------------------------------------

    [DllImport("user32.dll", SetLastError = true, EntryPoint = "SetWindowDisplayAffinity")]
    private static extern bool SetWindowDisplayAffinityCore(IntPtr hwnd, uint dwAffinity);

    internal static bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity)
        => SetWindowDisplayAffinityCore(hwnd, dwAffinity);

    internal static bool SetWindowDisplayAffinity(IntPtr hwnd, int dwAffinity)
        => SetWindowDisplayAffinityCore(hwnd, unchecked((uint)dwAffinity));

    // --- user32.dll: window long (32 / 64-bit safe) -----------------------

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    internal static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
    {
        if (IntPtr.Size == 8)
        {
            return GetWindowLongPtr64(hWnd, nIndex);
        }
        return new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    internal static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        if (IntPtr.Size == 8)
        {
            return SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
        }
        return new IntPtr(SetWindowLong32(hWnd, nIndex, unchecked((int)dwNewLong.ToInt64())));
    }

    internal static IntPtr GetWindowLong(IntPtr hWnd, int nIndex) => GetWindowLongPtr(hWnd, nIndex);

    internal static IntPtr SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => SetWindowLongPtr(hWnd, nIndex, dwNewLong);

    // --- user32.dll: window positioning -----------------------------------

    [DllImport("user32.dll", SetLastError = true, EntryPoint = "SetWindowPos")]
    private static extern bool SetWindowPosCore(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    internal static bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags)
        => SetWindowPosCore(hWnd, hWndInsertAfter, X, Y, cx, cy, uFlags);

    internal static bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, int uFlags)
        => SetWindowPosCore(hWnd, hWndInsertAfter, X, Y, cx, cy, unchecked((uint)uFlags));

    // --- user32.dll: global hotkeys ---------------------------------------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // --- user32.dll: cursor + pixel sampling ------------------------------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetPixel(IntPtr hdc, int nX, int nY);

    // --- user32.dll: caption drag (ReleaseCapture + SendMessage) ----------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReleaseCapture();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageCore(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    internal static IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => SendMessageCore(hWnd, msg, wParam, lParam);

    internal static IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
        => SendMessageCore(hWnd, unchecked((uint)msg), wParam, lParam);

    internal static IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam)
        => SendMessageCore(hWnd, unchecked((uint)msg), new IntPtr(wParam), new IntPtr(lParam));

    // --- dwmapi.dll: window attributes ------------------------------------

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int DwmSetWindowAttributeInt(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int DwmSetWindowAttributePtr(IntPtr hwnd, int dwAttribute, IntPtr pvAttribute, int cbAttribute);

    internal static int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute)
        => DwmSetWindowAttributeInt(hwnd, dwAttribute, ref pvAttribute, cbAttribute);

    internal static int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, IntPtr pvAttribute, int cbAttribute)
        => DwmSetWindowAttributePtr(hwnd, dwAttribute, pvAttribute, cbAttribute);
}
