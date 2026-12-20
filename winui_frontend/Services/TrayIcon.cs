using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SuzuEmojy.WinUI.Services;

internal sealed class TrayIcon : IDisposable
{
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const uint IconId = 1, Callback = 0x8000 + 0x371;
    private const uint DoubleClick = 0x203, RightUp = 0x205, ContextMenu = 0x7B, KeySelect = 0x401;
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private static readonly string[] Commands = { "panel", "manager", "recent", "import", "pause", "exit" };
    private readonly Action<string> _invoke;
    private readonly Notify _notify;
    private readonly Func<nint, uint> _trackMenu;
    private IconData _data;
    private bool _disposed, _paused, _version4, _menuOpen;

    internal TrayIcon(nint hwnd, Action<string> invoke)
        : this(hwnd, invoke, Shell_NotifyIconW, TrackMenu) { }

    // Keep shell registration and modal tracking replaceable for isolated HWND tests.
    internal TrayIcon(nint hwnd, Action<string> invoke, Notify notify, Func<nint, uint> trackMenu,
        string? iconPath = null)
    {
        _invoke = invoke;
        _notify = notify;
        _trackMenu = trackMenu;
        var path = iconPath ?? Path.Combine(AppContext.BaseDirectory, "ico.ico");
        const uint imageIcon = 1, fromFile = 0x10;
        var icon = LoadImageW(0, path, imageIcon, GetSystemMetrics(49), GetSystemMetrics(50), fromFile);
        _data = new IconData
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Window = hwnd, Id = IconId, Message = Callback,
            Flags = 1 | 2 | 4 | 0x80, // MESSAGE | ICON | TIP | SHOWTIP
            Icon = icon, Tip = "SuzuEmojy", Version = 4,
            Info = "", InfoTitle = ""
        };
        Register();
    }

    internal bool IsAvailable { get; private set; }

    internal bool Paused
    {
        get => _paused;
        set
        {
            if (_disposed || _paused == value) return;
            _paused = value;
            _data.Tip = value ? "SuzuEmojy · 热键已暂停" : "SuzuEmojy";
            if (!IsAvailable || !_notify(Modify, ref _data)) Register();
        }
    }

    private void Register()
    {
        if (_data.Window == 0 || _data.Icon == 0) return;
        IsAvailable = _notify(Add, ref _data) || _notify(Modify, ref _data);
        _version4 = IsAvailable && _notify(SetVersion, ref _data);
    }

    internal bool HandleMessage(uint message, nint wParam, nint lParam)
    {
        if (_disposed) return false;
        if (TaskbarCreated != 0 && message == TaskbarCreated)
        {
            Register();
            return false; // Other shell integrations may need the same broadcast.
        }
        if (!IsAvailable || message != Callback) return false;
        uint id = _version4 ? (uint)lParam >> 16 : (uint)wParam;
        if (id != IconId) return false;
        uint action = (uint)lParam & 0xffff;
        if (action is DoubleClick or KeySelect) _invoke("panel");
        else if (action == (_version4 ? ContextMenu : RightUp)) ShowMenu();
        return true;
    }

    private void ShowMenu()
    {
        if (_menuOpen) return;
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        _menuOpen = true;
        uint choice;
        try
        {
            string[] labels = { "打开表情面板", "打开表情库", "最近使用", "导入表情…",
                Paused ? "恢复热键" : "暂停热键", "退出" };
            for (int i = 0; i < labels.Length; i++)
            {
                if (i is 4 or 5) AppendMenuW(menu, 0x800, 0, null);
                if (!AppendMenuW(menu, 0, (nuint)(i + 1), labels[i])) return;
            }
            choice = _trackMenu(menu);
        }
        finally
        {
            DestroyMenu(menu);
            _menuOpen = false;
        }
        if (!_disposed && choice > 0 && choice <= Commands.Length) _invoke(Commands[choice - 1]);
    }

    private static uint TrackMenu(nint menu)
    {
        if (!GetCursorPos(out var point)) return 0;
        // A hidden panel cannot receive foreground activation. Give the popup an
        // independent, zero-sized tool window so outside clicks dismiss it.
        const uint toolWindow = 0x80, popupVisible = 0x90000000;
        nint host = CreateWindowExW(toolWindow, "STATIC", "", popupVisible, point.X, point.Y,
            0, 0, 0, 0, 0, 0);
        if (host == 0) return 0;
        try
        {
            SetForegroundWindow(host);
            const uint returnCommand = 0x100, rightButton = 2, noNotify = 0x80;
            return TrackPopupMenuEx(menu, returnCommand | rightButton | noNotify, point.X, point.Y, host, 0);
        }
        finally { DestroyWindow(host); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (IsAvailable) _notify(Delete, ref _data);
        IsAvailable = false;
        if (_data.Icon != 0) DestroyIcon(_data.Icon);
        _data.Icon = 0;
    }

    internal delegate bool Notify(uint action, ref IconData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct IconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, Message;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { internal int X, Y; }

    [DllImport("shell32.dll", ExactSpelling = true)] private static extern bool Shell_NotifyIconW(uint action, ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint LoadImageW(nint module, string file, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? label);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint param);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint options);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
}
