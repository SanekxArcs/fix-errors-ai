using System.Runtime.InteropServices;

namespace FixErrorsAI.Native;

internal delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
internal delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hWnd, int idObject, int idChild, uint thread, uint time);
internal delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public IntPtr hwnd;
    public uint message;
    public IntPtr wParam, lParam;
    public uint time;
    public POINT pt;
    public uint lPrivate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KBDLLHOOKSTRUCT
{
    public uint vkCode, scanCode, flags, time;
    public IntPtr dwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MSLLHOOKSTRUCT
{
    public POINT pt;
    public uint mouseData, flags, time;
    public IntPtr dwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct POINT { public int X, Y; }

[StructLayout(LayoutKind.Sequential)]
internal struct RECT { public int Left, Top, Right, Bottom; }

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct MONITORINFO
{
    public uint cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct WNDCLASSEX
{
    public uint cbSize;
    public uint style;
    public IntPtr lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public IntPtr hInstance;
    public IntPtr hIcon;
    public IntPtr hCursor;
    public IntPtr hbrBackground;
    public string? lpszMenuName;
    public string lpszClassName;
    public IntPtr hIconSm;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NOTIFYICONDATA
{
    public uint cbSize;
    public IntPtr hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public IntPtr hIcon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
    public uint dwState;
    public uint dwStateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
    public uint uVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
    public uint dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KEYBDINPUT
{
    public ushort wVk;
    public ushort wScan;
    public uint dwFlags;
    public uint time;
    public IntPtr dwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MOUSEINPUT
{
    public int dx, dy;
    public uint mouseData, dwFlags, time;
    public IntPtr dwExtraInfo;
}

[StructLayout(LayoutKind.Explicit)]
internal struct InputUnion
{
    [FieldOffset(0)] public MOUSEINPUT mi;
    [FieldOffset(0)] public KEYBDINPUT ki;
}

[StructLayout(LayoutKind.Sequential)]
internal struct INPUT
{
    public uint type;
    public InputUnion U;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GUITHREADINFO
{
    public uint cbSize, flags;
    public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
    public RECT rcCaret;
}

internal static class Win32
{
    public const uint WM_DESTROY = 0x0002, WM_NULL = 0x0000, WM_HOTKEY = 0x0312, WM_APP = 0x8000;
    public const uint WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
    public const uint MOD_NOREPEAT = 0x4000;
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
    public const uint WS_POPUP = 0x80000000;
    public const uint MF_STRING = 0x0, MF_GRAYED = 0x1, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    public const uint TPM_RIGHTBUTTON = 0x2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    public const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    public const int SM_CXSMICON = 49, SM_CYSMICON = 50;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2;
    public const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 0x2;
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_INSERT = 0x2D;

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern bool EmptyClipboard();
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] public static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalFree(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool AppendMenuW(IntPtr menu, uint flags, UIntPtr idOrSubmenu, string? text);
    [DllImport("user32.dll")] public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hWnd, IntPtr tpm);
    [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int cx, int cy, uint load);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);

    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    // Undocumented but stable since Windows 10 1903: lets Win32 popup menus follow the dark theme.
    [DllImport("uxtheme.dll", EntryPoint = "#135")] private static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] private static extern void FlushMenuThemes();

    public static void AllowDarkMenus()
    {
        try { SetPreferredAppMode(1); FlushMenuThemes(); } catch (Exception) { }
    }

    public static void AddExStyle(IntPtr hWnd, long styles)
    {
        var current = GetWindowLongPtr(hWnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hWnd, GWL_EXSTYLE, new IntPtr(current | styles));
    }

    public static void RoundCorners(IntPtr hWnd)
    {
        var round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(hWnd, 33, ref round, sizeof(int));
    }

    /// <summary>Takes away the thin light frame that Windows keeps around a window without a border.</summary>
    public static void RemoveFrame(IntPtr hWnd)
    {
        var none = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hWnd, 34, ref none, sizeof(int)); // DWMWA_BORDER_COLOR
        var style = GetWindowLongPtr(hWnd, GWL_STYLE).ToInt64();
        SetWindowLongPtr(hWnd, GWL_STYLE, new IntPtr(style & ~(WS_CAPTION | WS_THICKFRAME)));
        SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>Work area and scale of the monitor a window (or the cursor) is on.</summary>
    public static (RECT Work, double Scale) MonitorFor(IntPtr hWnd)
    {
        IntPtr monitor;
        if (hWnd != IntPtr.Zero && IsWindow(hWnd)) monitor = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        else { GetCursorPos(out var point); monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST); }
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(monitor, ref info);
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        return (info.rcWork, scale);
    }

    // ── Low-level input hooks, message loops ────────────────────────────────

    public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    public const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, WM_QUIT = 0x0012;
    public const uint WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    /// <summary>
    /// Put in dwExtraInfo of every key this app sends, so its own hooks can tell them from the
    /// ones mouse and macro tools send, which count as the user's.
    /// </summary>
    public static readonly IntPtr OwnInput = 0x46454149; // "FEAI"
    /// <summary>The same for the keys that type a text again in the right layout.</summary>
    public static readonly IntPtr OwnRetype = 0x4645414A; // "FEAJ"
    public static readonly IntPtr HWND_MESSAGE = new(-3);

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookExW(int idHook, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern int GetMessageW(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG msg, IntPtr hWnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] public static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    // ── Keyboard layouts ────────────────────────────────────────────────────

    public const uint WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_INPUTLANGCHANGEREQUEST = 0x0050;
    public const uint KEYEVENTF_UNICODE = 0x4, MAPVK_VSC_TO_VK_EX = 3;
    public const ushort VK_BACK = 0x08, VK_CAPITAL = 0x14, VK_SPACE = 0x20;

    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] public static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? layouts);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyExW(uint code, uint mapType, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ToUnicodeEx(uint virtualKey, uint scanCode, byte[] keyState, [Out] char[] text, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll")] public static extern short GetKeyState(int virtualKey);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

    // ── Clipboard ownership (delayed rendering) ─────────────────────────────

    public const uint WM_RENDERFORMAT = 0x0305, WM_RENDERALLFORMATS = 0x0306, WM_DESTROYCLIPBOARD = 0x0307;
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] public static extern uint EnumClipboardFormats(uint format);
    [DllImport("kernel32.dll")] public static extern UIntPtr GlobalSize(IntPtr handle);

    // ── Recording indicator ─────────────────────────────────────────────────

    public const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("kernel32.dll")] public static extern bool Beep(uint frequency, uint durationMs);

    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZEEND = 0x0017;

    [DllImport("user32.dll")]
    public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

    /// <summary>The program a window belongs to, like "chrome", or "" when it cannot be read.</summary>
    public static string ProcessName(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return "";
        GetWindowThreadProcessId(hWnd, out var pid);
        if (pid == 0) return "";
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception) { return ""; }
    }

    public static bool IsOwnWindow(IntPtr hWnd)
    {
        GetWindowThreadProcessId(hWnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }
}

/// <summary>Plain-text clipboard access that works from any thread and retries while another app holds the clipboard.</summary>
internal static class ClipboardText
{
    private static readonly uint[] PrivacyFormats =
    [
        Win32.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"),
        Win32.RegisterClipboardFormatW("CanIncludeInClipboardHistory"),
        Win32.RegisterClipboardFormatW("CanUploadToCloudClipboard")
    ];

    // Above this, the clipboard is not saved (and so not put back) around a paste.
    private const long MaxSnapshotBytes = 64L << 20;

    /// <param name="owner">Becomes the clipboard owner on EmptyClipboard; needed for delayed rendering.</param>
    public static bool Open(IntPtr owner = default)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            if (Win32.OpenClipboard(owner)) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    /// <summary>Marks the open clipboard's contents to be kept out of the clipboard history (Win+V), cloud sync and monitors.</summary>
    public static void MarkPrivate()
    {
        foreach (var format in PrivacyFormats)
        {
            var flag = Allocate(new byte[4]);
            if (flag != IntPtr.Zero && Win32.SetClipboardData(format, flag) == IntPtr.Zero) Win32.GlobalFree(flag);
        }
    }

    /// <summary>Hands text to the open clipboard (or to a delayed-rendering request).</summary>
    public static bool PutText(string text)
    {
        var handle = Allocate(System.Text.Encoding.Unicode.GetBytes(text + "\0"));
        if (handle == IntPtr.Zero) return false;
        if (Win32.SetClipboardData(Win32.CF_UNICODETEXT, handle) != IntPtr.Zero) return true;
        Win32.GlobalFree(handle);
        return false;
    }

    // Formats whose data is plain movable memory. GDI handles (bitmaps, palettes,
    // metafiles), owner-drawn and private formats cannot be copied byte for byte;
    // Windows rebuilds a bitmap from its DIB anyway.
    private static bool IsMemoryFormat(uint format) => format switch
    {
        2 or 3 or 9 or 14 => false,
        >= 0x80 and <= 0x8E => false,
        >= 0x200 and <= 0x3FF => false,
        _ => true
    };

    /// <summary>Everything on the clipboard that can be put back later: text, files, pictures, rich text. Null when it cannot be read.</summary>
    public static List<(uint Format, byte[] Data)>? Snapshot()
    {
        if (!Open()) return null;
        try
        {
            var items = new List<(uint, byte[])>();
            long total = 0;
            for (var format = Win32.EnumClipboardFormats(0); format != 0; format = Win32.EnumClipboardFormats(format))
            {
                if (!IsMemoryFormat(format)) continue;
                var handle = Win32.GetClipboardData(format);
                if (handle == IntPtr.Zero) continue;
                var size = (long)(ulong)Win32.GlobalSize(handle);
                if (size <= 0) continue;
                total += size;
                if (total > MaxSnapshotBytes) return null;
                var pointer = Win32.GlobalLock(handle);
                if (pointer == IntPtr.Zero) continue;
                try
                {
                    var data = new byte[size];
                    Marshal.Copy(pointer, data, 0, (int)size);
                    items.Add((format, data));
                }
                finally { Win32.GlobalUnlock(handle); }
            }
            return items;
        }
        finally { Win32.CloseClipboard(); }
    }

    /// <summary>Puts a snapshot back, kept out of the clipboard history so it is not listed twice.</summary>
    public static bool Restore(List<(uint Format, byte[] Data)> items)
    {
        if (!Open()) return false;
        try
        {
            Win32.EmptyClipboard();
            foreach (var (format, data) in items)
            {
                var handle = Allocate(data);
                if (handle != IntPtr.Zero && Win32.SetClipboardData(format, handle) == IntPtr.Zero) Win32.GlobalFree(handle);
            }
            if (items.Count > 0) MarkPrivate();
            return true;
        }
        finally { Win32.CloseClipboard(); }
    }

    public static string? Get()
    {
        if (!Open()) return null;
        try
        {
            var handle = Win32.GetClipboardData(Win32.CF_UNICODETEXT);
            if (handle == IntPtr.Zero) return null;
            var pointer = Win32.GlobalLock(handle);
            if (pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(pointer); }
            finally { Win32.GlobalUnlock(handle); }
        }
        finally { Win32.CloseClipboard(); }
    }

    private static IntPtr Allocate(byte[] bytes)
    {
        var handle = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
        if (handle == IntPtr.Zero) return IntPtr.Zero;
        var pointer = Win32.GlobalLock(handle);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        Win32.GlobalUnlock(handle);
        return handle;
    }

    /// <param name="transient">Keep this entry out of the Windows clipboard history (Win+V) and cloud sync.</param>
    public static bool Set(string text, bool transient = false)
    {
        if (!Open()) return false;
        try
        {
            Win32.EmptyClipboard();
            if (!PutText(text)) return false;
            if (transient) MarkPrivate();
            return true;
        }
        finally { Win32.CloseClipboard(); }
    }
}
