using System.Runtime.InteropServices;
using FixErrors.Core;
using Microsoft.UI.Dispatching;

namespace FixErrorsAI.Native;

internal sealed record MenuEntry(string Text, string? Id = null, IReadOnlyList<MenuEntry>? Children = null)
{
    public static readonly MenuEntry Separator = new("");
    public bool IsSeparator => Text.Length == 0;
}

internal enum HotkeyStatus { Ok, Invalid, Duplicate, Taken }

/// <summary>
/// A hidden top-level window that owns everything Win32 needs a window for:
/// global hotkeys, the tray icon and native popup menus.
/// </summary>
internal sealed class HostWindow : IDisposable
{
    public const string ClassName = "FixErrorsAI.Host";
    private const uint TrayMessage = Win32.WM_APP + 1;
    private const int CancelHotkeyId = 0x7000;

    public static readonly uint ShowMessage = Win32.RegisterWindowMessageW("FixErrorsAI.Show");
    private static readonly uint TaskbarCreated = Win32.RegisterWindowMessageW("TaskbarCreated");

    private readonly WndProc _proc; // kept alive for the lifetime of the window
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<int, string> _hotkeyIds = new();
    private List<(string Id, string Accelerator)> _configured = new();
    private NOTIFYICONDATA _tray;
    private IntPtr _icon;
    private readonly WinEventProc _foregroundProc; // kept alive while the hook is set
    private readonly IntPtr _foregroundHook;
    private bool _trayAdded, _cancelRegistered, _suspended, _blocked;

    public IntPtr Handle { get; }

    public event Action<string>? HotkeyPressed;
    public event Action? CancelPressed;
    public event Action? TrayClicked;
    public event Action? TrayMenuRequested;
    public event Action? ShowRequested;
    /// <summary>Another window came to the front.</summary>
    public event Action? ForegroundChanged;

    public HostWindow(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = WindowProc;
        var instance = Win32.GetModuleHandleW(null);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = instance,
            lpszClassName = ClassName
        };
        Win32.RegisterClassExW(ref wc);
        // A real (never shown) top-level window rather than a message-only one:
        // popup menus only close correctly when their owner can take the foreground.
        Handle = Win32.CreateWindowExW((uint)Win32.WS_EX_TOOLWINDOW, ClassName, Catalog.AppName, Win32.WS_POPUP,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("Could not create the background window.");

        // Reported on this thread through its message loop; nothing is injected into other programs.
        _foregroundProc = (_, eventType, _, _, _, _, _) =>
        {
            if (eventType is Win32.EVENT_SYSTEM_FOREGROUND or Win32.EVENT_SYSTEM_MINIMIZEEND)
                _dispatcher.TryEnqueue(() => ForegroundChanged?.Invoke());
        };
        _foregroundHook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero, _foregroundProc, 0, 0, 0);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == Win32.WM_HOTKEY)
            {
                var id = wParam.ToInt32();
                // Handlers run after this message returns: they wait, show menus and open windows.
                if (id == CancelHotkeyId) _dispatcher.TryEnqueue(() => CancelPressed?.Invoke());
                else if (_hotkeyIds.TryGetValue(id, out var name)) _dispatcher.TryEnqueue(() => HotkeyPressed?.Invoke(name));
                return IntPtr.Zero;
            }
            if (msg == TrayMessage)
            {
                var mouse = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouse == Win32.WM_LBUTTONUP) _dispatcher.TryEnqueue(() => TrayClicked?.Invoke());
                else if (mouse is Win32.WM_RBUTTONUP or Win32.WM_CONTEXTMENU) _dispatcher.TryEnqueue(() => TrayMenuRequested?.Invoke());
                return IntPtr.Zero;
            }
            if (msg == ShowMessage)
            {
                _dispatcher.TryEnqueue(() => ShowRequested?.Invoke());
                return IntPtr.Zero;
            }
            // Explorer restarted: the tray lost every icon, so add ours again.
            if (msg == TaskbarCreated && _trayAdded) Win32.Shell_NotifyIconW(Win32.NIM_ADD, ref _tray);
        }
        catch (Exception)
        {
            // An exception must never cross back into native code.
        }
        return Win32.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    // ── Hotkeys ─────────────────────────────────────────────────────────────

    /// <summary>Replaces every registered shortcut. Returns the shortcuts that could not be registered.</summary>
    public Dictionary<string, HotkeyStatus> ApplyHotkeys(IEnumerable<(string Id, string Accelerator)> hotkeys)
    {
        _configured = hotkeys.ToList();
        _suspended = false;
        var problems = Register();
        if (_blocked) Unregister();
        return problems;
    }

    private void Unregister()
    {
        foreach (var id in _hotkeyIds.Keys) Win32.UnregisterHotKey(Handle, id);
        _hotkeyIds.Clear();
    }

    /// <summary>
    /// Gives the shortcuts up while a program the user switched the app off for is in front,
    /// so that program (or a browser extension in it) receives the keys itself.
    /// </summary>
    public void SetBlocked(bool blocked)
    {
        if (blocked == _blocked) return;
        _blocked = blocked;
        if (blocked) Unregister();
        else if (!_suspended) Register();
    }

    private Dictionary<string, HotkeyStatus> Register()
    {
        foreach (var id in _hotkeyIds.Keys) Win32.UnregisterHotKey(Handle, id);
        _hotkeyIds.Clear();
        var problems = new Dictionary<string, HotkeyStatus>();
        var used = new HashSet<Hotkey>();
        Hotkey.TryParse(Catalog.CancelHotkey, out var cancel);
        used.Add(cancel);
        var next = 1;
        foreach (var (id, accelerator) in _configured)
        {
            if (string.IsNullOrWhiteSpace(accelerator)) continue;
            if (!Hotkey.TryParse(accelerator, out var hotkey)) { problems[id] = HotkeyStatus.Invalid; continue; }
            if (!used.Add(hotkey)) { problems[id] = HotkeyStatus.Duplicate; continue; }
            if (Win32.RegisterHotKey(Handle, next, (uint)hotkey.Modifiers | Win32.MOD_NOREPEAT, hotkey.VirtualKey))
                _hotkeyIds[next++] = id;
            else problems[id] = HotkeyStatus.Taken;
        }
        return problems;
    }

    /// <summary>Lets a shortcut field receive key presses that are otherwise swallowed as hotkeys.</summary>
    public void SuspendHotkeys()
    {
        if (_suspended) return;
        _suspended = true;
        Unregister();
    }

    // The cancel shortcut only exists while a request is running, so Alt+Shift+Esc
    // stays free for other apps the rest of the time.
    public void SetCancelHotkey(bool enabled)
    {
        if (enabled == _cancelRegistered) return;
        if (enabled)
        {
            Hotkey.TryParse(Catalog.CancelHotkey, out var cancel);
            _cancelRegistered = Win32.RegisterHotKey(Handle, CancelHotkeyId, (uint)cancel.Modifiers | Win32.MOD_NOREPEAT, cancel.VirtualKey);
        }
        else
        {
            Win32.UnregisterHotKey(Handle, CancelHotkeyId);
            _cancelRegistered = false;
        }
    }

    // ── Tray ────────────────────────────────────────────────────────────────

    public void AddTrayIcon(string iconPath, string tooltip)
    {
        _icon = Win32.LoadImageW(IntPtr.Zero, iconPath, Win32.IMAGE_ICON,
            Win32.GetSystemMetrics(Win32.SM_CXSMICON), Win32.GetSystemMetrics(Win32.SM_CYSMICON), Win32.LR_LOADFROMFILE);
        _tray = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = Handle,
            uID = 1,
            uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP,
            uCallbackMessage = TrayMessage,
            hIcon = _icon,
            szTip = tooltip,
            szInfo = "",
            szInfoTitle = ""
        };
        _trayAdded = Win32.Shell_NotifyIconW(Win32.NIM_ADD, ref _tray);
    }

    // ── Menus ───────────────────────────────────────────────────────────────

    /// <summary>Shows a native popup menu at the cursor and returns the chosen id, or null when dismissed.</summary>
    public string? ShowMenu(IReadOnlyList<MenuEntry> entries)
    {
        var ids = new List<string>();
        var menus = new List<IntPtr>();

        IntPtr Build(IReadOnlyList<MenuEntry> items)
        {
            var menu = Win32.CreatePopupMenu();
            menus.Add(menu);
            foreach (var item in items)
            {
                if (item.IsSeparator) Win32.AppendMenuW(menu, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
                else if (item.Children != null) Win32.AppendMenuW(menu, Win32.MF_POPUP, (UIntPtr)(ulong)Build(item.Children).ToInt64(), item.Text);
                else if (item.Id == null) Win32.AppendMenuW(menu, Win32.MF_STRING | Win32.MF_GRAYED, UIntPtr.Zero, item.Text);
                else
                {
                    ids.Add(item.Id);
                    Win32.AppendMenuW(menu, Win32.MF_STRING, (UIntPtr)(uint)ids.Count, item.Text);
                }
            }
            return menu;
        }

        var root = Build(entries);
        try
        {
            Win32.GetCursorPos(out var point);
            // Without the foreground, the menu would stay open when the user clicks elsewhere.
            Win32.SetForegroundWindow(Handle);
            var chosen = Win32.TrackPopupMenuEx(root, Win32.TPM_RETURNCMD | Win32.TPM_RIGHTBUTTON | Win32.TPM_NONOTIFY, point.X, point.Y, Handle, IntPtr.Zero);
            Win32.PostMessageW(Handle, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            return chosen > 0 && chosen <= ids.Count ? ids[chosen - 1] : null;
        }
        finally
        {
            // Destroying the root also destroys its submenus.
            Win32.DestroyMenu(root);
        }
    }

    public void Dispose()
    {
        if (_foregroundHook != IntPtr.Zero) Win32.UnhookWinEvent(_foregroundHook);
        Unregister();
        SetCancelHotkey(false);
        if (_trayAdded) { Win32.Shell_NotifyIconW(Win32.NIM_DELETE, ref _tray); _trayAdded = false; }
        if (_icon != IntPtr.Zero) { Win32.DestroyIcon(_icon); _icon = IntPtr.Zero; }
        Win32.DestroyWindow(Handle);
    }
}
