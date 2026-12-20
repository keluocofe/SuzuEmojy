using System;
using System.Runtime.InteropServices;

namespace SuzuEmojy.WinUI.Native;

internal delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

internal static class NativeMethods
{
    internal const uint WmHotkey = 0x0312;
    internal const uint WmDpiChanged = 0x02E0;
    internal const uint WmNcCalcSize = 0x0083;
    internal const uint WmNclButtonDown = 0x00A1;
    internal static readonly IntPtr HtCaption = new(2);
    internal const int GwlExStyle = -20;
    internal const int GwlWndProc = -4;
    internal const long WsExToolWindow = 0x00000080L;
    internal const long WsExAppWindow = 0x00040000L;
    internal const long WsExWindowEdge = 0x00000100L;
    internal const long WsExClientEdge = 0x00000200L;
    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpFrameChanged = 0x0020;
    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModNoRepeat = 0x4000;
    internal const uint ModWin = 0x0008;
    internal const uint VkE = 0x45;
    internal const uint VkF9 = 0x78;
    internal const uint VkV = 0x56;
    internal const uint VkControl = 0x11;
    internal const uint KeyEventKeyUp = 0x0002;
    internal const int SwShow = 5;
    internal const int SwRestore = 9;
    internal const uint DwmwaWindowCornerPreference = 33;
    internal const uint DwmwaBorderColor = 34;
    internal const int DwmwcpDoNotRound = 1;
    internal const int DwmwcpRoundSmall = 3;
    internal const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr SendMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool IsWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorPoint
    {
        internal int X;
        internal int Y;
    }

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out CursorPoint point);

    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int virtualKey);

    internal static bool IsLeftButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0;

    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    internal static extern IntPtr CallWindowProc(IntPtr previous, IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, uint attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool OpenClipboard(IntPtr newOwner);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint RegisterClipboardFormatW(string formatName);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalFree(IntPtr memory);

    internal static void SendCtrlV()
    {
        keybd_event((byte)VkControl, 0, 0, UIntPtr.Zero);
        keybd_event((byte)VkV, 0, 0, UIntPtr.Zero);
        keybd_event((byte)VkV, 0, KeyEventKeyUp, UIntPtr.Zero);
        keybd_event((byte)VkControl, 0, KeyEventKeyUp, UIntPtr.Zero);
    }

    /// <summary>Keeps the panel out of the taskbar and Alt+Tab, like the original quick panel.</summary>
    internal static void MakeToolWindow(IntPtr hWnd)
    {
        long style = GetWindowLongPtr(hWnd, GwlExStyle).ToInt64();
        style = (style | WsExToolWindow) & ~(WsExAppWindow | WsExWindowEdge | WsExClientEdge);
        SetWindowLongPtr(hWnd, GwlExStyle, new IntPtr(style));
        SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    internal static void MakeTopMost(IntPtr hWnd)
    {
        SetWindowPos(hWnd, new IntPtr(-1), 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    internal static void ApplyWindowCorners(IntPtr hWnd, bool rounded)
    {
        try
        {
            int preference = rounded ? DwmwcpRoundSmall : DwmwcpDoNotRound;
            DwmSetWindowAttribute(hWnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
            int border = DwmwaColorNone;
            DwmSetWindowAttribute(hWnd, DwmwaBorderColor, ref border, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    internal static IntPtr SubclassWindow(IntPtr hWnd, WndProcDelegate windowProc)
    {
        var previous = GetWindowLongPtr(hWnd, GwlWndProc);
        if (previous == IntPtr.Zero) return IntPtr.Zero;
        var pointer = Marshal.GetFunctionPointerForDelegate(windowProc);
        var result = SetWindowLongPtr(hWnd, GwlWndProc, pointer);
        if (result == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 0) return IntPtr.Zero;
        }
        return previous;
    }

    internal static void RestoreWindowProc(IntPtr hWnd, IntPtr previous)
    {
        if (previous != IntPtr.Zero) SetWindowLongPtr(hWnd, GwlWndProc, previous);
    }
}
