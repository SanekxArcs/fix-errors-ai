using System.Runtime.InteropServices;
using FixErrors.Core;

namespace FixErrorsAI.Native;

/// <summary>A fix that was typed, and where.</summary>
internal sealed record TypedLayoutFix(LayoutFix Fix, IntPtr Target);

// Two spaces in a row fix the words before them when they were typed in the wrong keyboard layout.
// The hook follows what is typed (see LayoutTyping; in memory only), holds the second space back,
// takes the words away with Backspace, types them again and changes the layout. The clipboard is not used.
internal sealed partial class InputHook
{
    private const uint RetypeMessage = Win32.WM_APP + 12;
    // Below the time after which Windows gives up on a hook (300 ms).
    private const int PasswordWaitMs = 150;

    private readonly LayoutTyping _typing = new();
    private KeyboardLayouts _layouts = KeyboardLayouts.Installed();
    private bool _layoutEnabled, _layoutBlocked, _spaceDown, _spaceHeldBack;
    private IntPtr _typingFocus;
    private Task<bool>? _passwordCheck;
    private TypedLayoutFix? _retype;

    private Hotkey? _undoHotkey;
    private uint _undoKeyDown;

    /// <summary>The undo shortcut was pressed right after a fix, in a program where the shortcuts are given up. Raised on the UI thread.</summary>
    public event Action<TypedLayoutFix>? UndoLayoutFix;

    private bool FollowsTyping => _layoutEnabled && !_layoutBlocked && !_suspended;

    /// <summary>Turns the fix with two spaces on or off (Settings).</summary>
    public void SetLayoutFix(bool enabled, string undoHotkey)
    {
        lock (_gate)
        {
            _layoutEnabled = enabled;
            _undoHotkey = Hotkey.TryParse(undoHotkey, out var hotkey) ? hotkey : null;
            _typing.Clear();
        }
        Refresh();
    }

    /// <summary>In a program where the fix stays off (see Catalog.FixesLayoutIn) nothing typed is followed.</summary>
    public void SetLayoutBlocked(bool blocked)
    {
        lock (_gate)
        {
            // Every window change asks again; what is typed meanwhile stays known.
            if (blocked == _layoutBlocked) return;
            _layoutBlocked = blocked;
            _typing.Clear();
        }
        Refresh();
    }

    /// <summary>The last fix, when nothing was typed or clicked since. It is given out once.</summary>
    public TypedLayoutFix? TakeLayoutFix()
    {
        lock (_gate) return _typing.TakeApplied(Environment.TickCount64) is { } fix ? new TypedLayoutFix(fix, _typingFocus) : null;
    }

    /// <summary>Takes a text back and types the other one, if the same field still has the focus.</summary>
    public void Retype(TypedLayoutFix fix)
    {
        lock (_gate) _retype = fix;
        Win32.PostThreadMessageW(_threadId, RetypeMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>A mouse button went down: the cursor may be somewhere else now.</summary>
    private void ForgetTyping()
    {
        lock (_gate) _typing.Clear();
    }

    /// <summary>Returns true to swallow the key. Runs on the hook thread.</summary>
    private bool FollowTyping(KBDLLHOOKSTRUCT key, bool down)
    {
        lock (_gate)
        {
            var isSpace = key.vkCode == Win32.VK_SPACE;
            if (key.vkCode == _undoKeyDown)
            {
                // The rest of an undo shortcut that was swallowed: its repeats and its release.
                if (!down) _undoKeyDown = 0;
                return true;
            }
            if (!down)
            {
                if (!isSpace) return false;
                var heldBack = _spaceHeldBack;
                _spaceDown = _spaceHeldBack = false;
                return heldBack;
            }
            // The space that was held back repeats while the key stays down.
            if (isSpace && _spaceHeldBack) return true;
            if (!FollowsTyping || _learner != null) return false;
            // Modifiers and lock keys type nothing.
            if (key.vkCode is 0x10 or 0x11 or 0x12 or 0x14 or 0x5B or 0x5C or 0x90 or 0x91 or >= 0xA0 and <= 0xA5 or MaskKey) return false;

            var focus = FocusedWindow();
            if (focus != _typingFocus)
            {
                _typingFocus = focus;
                _typing.Clear();
                _layouts = KeyboardLayouts.Installed();
            }
            if (!_layouts.HasBoth) return false;

            var held = HeldModifiers();
            if (_blocked && _undoHotkey is { } undo && key.vkCode == undo.VirtualKey && held == undo.Modifiers && _typing.TakeUntouched() is { } last)
            {
                // The undo shortcut is not registered in this program, so it is caught here, and only while there is a fix to take back.
                _undoKeyDown = key.vkCode;
                var typedFix = new TypedLayoutFix(last, focus);
                _dispatcher.TryEnqueue(() => UndoLayoutFix?.Invoke(typedFix));
                Win32.PostThreadMessageW(_threadId, MaskMessage, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            if ((held & ~HotkeyModifiers.Shift) != HotkeyModifiers.None)
            {
                // Ctrl+Alt is AltGr, which types letters such as "ґ".
                if (held.HasFlag(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt)) _typing.Clear(partOfWord: true);
                else _typing.Shortcut(Environment.TickCount64);
                return false;
            }
            if (key.vkCode == Win32.VK_BACK) { _typing.Backspace(); return false; }

            if (isSpace)
            {
                var repeats = _spaceDown;
                _spaceDown = true;
                if (!repeats && held == HotkeyModifiers.None && _typing.Find() is { } fix && NotInPasswordField())
                {
                    _spaceHeldBack = true;
                    _typing.Applied(fix);
                    Retype(new TypedLayoutFix(fix, focus));
                    return true;
                }
            }

            var layout = Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(focus, out _));
            var other = _layouts.OtherThan(layout);
            var shift = held.HasFlag(HotkeyModifiers.Shift);
            var capsLock = (Win32.GetKeyState(Win32.VK_CAPITAL) & 1) != 0;
            var typed = other == IntPtr.Zero ? '\0' : KeyboardLayouts.Char(layout, key.vkCode, key.scanCode, shift, capsLock);
            if (typed == '\0')
            {
                // Enter, Tab, arrows and the like, a dead key, or a language that is not handled.
                _typing.Clear(partOfWord: other == IntPtr.Zero);
                return false;
            }
            _typing.Type(typed, KeyboardLayouts.Char(other, key.vkCode, key.scanCode, shift, capsLock), other == _layouts.Ukrainian);
            // Asked after the first space, so the answer is there when the second one comes.
            if (isSpace) _passwordCheck = _typing.Find() == null ? null : PasswordField.HasFocusAsync();
            return false;
        }
    }

    // No answer in time counts as "maybe a password": the space is typed as usual.
    private bool NotInPasswordField() => _passwordCheck is { } check && check.Wait(PasswordWaitMs) && !check.Result;

    private static IntPtr FocusedWindow()
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        return Win32.GetGUIThreadInfo(0, ref info) && info.hwndFocus != IntPtr.Zero ? info.hwndFocus : Win32.GetForegroundWindow();
    }

    // Runs from the message loop: keys cannot be sent while the hook still handles one.
    private void SendRetype()
    {
        TypedLayoutFix? retype;
        lock (_gate) (retype, _retype) = (_retype, null);
        if (retype == null || FocusedWindow() != retype.Target) return;
        var (original, text, toUkrainian) = retype.Fix;
        var inputs = new List<INPUT>((original.Length + text.Length) * 2);
        void Press(ushort key, ushort scan, uint flags)
        {
            foreach (var up in new[] { 0u, Win32.KEYEVENTF_KEYUP })
                inputs.Add(new INPUT
                {
                    type = Win32.INPUT_KEYBOARD,
                    U = new InputUnion { ki = new KEYBDINPUT { wVk = key, wScan = scan, dwFlags = flags | up, dwExtraInfo = Win32.OwnRetype } }
                });
        }
        foreach (var _ in original) Press(Win32.VK_BACK, 0x0E, 0);
        foreach (var ch in text) Press(0, ch, Win32.KEYEVENTF_UNICODE);
        // In one call, so nothing the user types gets in between.
        Win32.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        var layout = toUkrainian ? _layouts.Ukrainian : _layouts.Latin;
        Win32.PostMessageW(retype.Target, Win32.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
    }
}
