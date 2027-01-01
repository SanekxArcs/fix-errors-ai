using System.Runtime.InteropServices;
using FixErrors.Core;
using Microsoft.UI.Dispatching;

namespace FixErrorsAI.Native;

/// <summary>
/// Watches the voice trigger with low-level keyboard and mouse hooks, on a thread of its
/// own with a message loop (a hook procedure runs on the thread that set it, and must
/// return within a few hundred milliseconds or Windows drops it).
///
/// Unlike a registered shortcut, a hook sees the trigger go up as well as down, which is
/// what hold-to-talk needs, and it can watch mouse buttons. The trigger itself is
/// swallowed so the app in front never sees it. The keys this app sends itself (Ctrl+V) are
/// ignored; those of mouse and macro tools count, so a mouse button they map to the trigger works.
/// The keyboard hook is only set while voice input or the layout fix with two spaces is on; the mouse hook only while
/// the trigger is a mouse button, a trigger is learned or the layout fix is on.
/// </summary>
internal sealed partial class InputHook : IDisposable
{
    private const uint RefreshMessage = Win32.WM_APP + 10;
    private const uint MaskMessage = Win32.WM_APP + 11;
    private const ushort MaskKey = 0xE8; // unassigned; breaks "Alt or Win tapped alone"
    private static readonly int[] ModifierKeys = [Win32.VK_SHIFT, Win32.VK_CONTROL, Win32.VK_MENU, Win32.VK_LWIN, Win32.VK_RWIN];

    private readonly DispatcherQueue _dispatcher;
    private readonly HookProc _keyboardProc, _mouseProc; // kept alive while the hooks are set
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly object _gate = new();
    private readonly TriggerMatcher _matcher = new();
    private TriggerLearner? _learner;
    private IntPtr _keyboardHook, _mouseHook;
    private uint _threadId;
    private bool _suspended, _blocked;

    /// <summary>A trigger press or release, or Esc while recording; with the time it happened (ms, Environment.TickCount64). Raised on the UI thread.</summary>
    public event Action<TriggerEdge, long>? Edge;

    public InputHook(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "Voice trigger hooks" };
        _thread.Start();
        _ready.Wait();
    }

    // ── Settings (any thread) ───────────────────────────────────────────────

    /// <summary>The trigger to watch, or null to watch nothing. Also ends a suspension.</summary>
    public void SetTrigger(VoiceTrigger? trigger, bool escCancels)
    {
        lock (_gate)
        {
            if (_matcher.Trigger != trigger) _matcher.Trigger = trigger;
            _matcher.EscCancels = escCancels;
            _suspended = false;
            UpdateBlocked();
        }
        Refresh();
    }

    /// <summary>In a program where the shortcuts stay off, the trigger reaches the program itself.</summary>
    public void SetBlocked(bool blocked)
    {
        lock (_gate) { _blocked = blocked; UpdateBlocked(); }
    }

    /// <summary>While a shortcut field has the focus, the trigger is typed into it instead.</summary>
    public void Suspend()
    {
        lock (_gate) { _suspended = true; _typing.Clear(); UpdateBlocked(); }
    }

    private void UpdateBlocked()
    {
        var blocked = _blocked || _suspended;
        _matcher.Blocked = blocked;
    }

    /// <summary>A recording runs: Esc cancels it.</summary>
    public void SetRecording(bool recording)
    {
        lock (_gate) _matcher.Recording = recording;
    }

    /// <summary>Reports every combination pressed until <see cref="StopLearning"/>. Everything but left and right clicks is swallowed meanwhile.</summary>
    public void StartLearning(Action<LearnStep> step)
    {
        lock (_gate)
        {
            var learner = new TriggerLearner();
            _learner = learner;
            _onLearn = step;
        }
        Refresh();
    }

    private Action<LearnStep>? _onLearn;

    public void StopLearning()
    {
        lock (_gate)
        {
            _learner = null;
            _onLearn = null;
        }
        Refresh();
    }

    private void Refresh()
    {
        if (_threadId != 0) Win32.PostThreadMessageW(_threadId, RefreshMessage, IntPtr.Zero, IntPtr.Zero);
    }

    // ── The hook thread ─────────────────────────────────────────────────────

    private void Run()
    {
        // Creates the thread's message queue before anyone posts to it.
        Win32.PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
        _threadId = Win32.GetCurrentThreadId();
        _ready.Set();
        while (Win32.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == RefreshMessage) InstallWanted();
            else if (msg.message == MaskMessage) SendMaskKey();
            else if (msg.message == RetypeMessage) SendRetype();
            else Win32.DispatchMessageW(ref msg);
        }
        Uninstall(ref _keyboardHook);
        Uninstall(ref _mouseHook);
    }

    private void InstallWanted()
    {
        bool keyboard, mouse;
        lock (_gate)
        {
            keyboard = _learner != null || _matcher.Trigger != null || _layoutEnabled && !_layoutBlocked;
            mouse = _learner != null || _matcher.Trigger is { Main.IsMouse: true } || _layoutEnabled && !_layoutBlocked;
        }
        var module = Win32.GetModuleHandleW(null);
        if (keyboard && _keyboardHook == IntPtr.Zero) _keyboardHook = Win32.SetWindowsHookExW(Win32.WH_KEYBOARD_LL, _keyboardProc, module, 0);
        if (!keyboard) Uninstall(ref _keyboardHook);
        if (mouse && _mouseHook == IntPtr.Zero) _mouseHook = Win32.SetWindowsHookExW(Win32.WH_MOUSE_LL, _mouseProc, module, 0);
        if (!mouse) Uninstall(ref _mouseHook);
    }

    private static void Uninstall(ref IntPtr hook)
    {
        if (hook == IntPtr.Zero) return;
        Win32.UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    private static void SendMaskKey()
    {
        INPUT Key(bool up) => new()
        {
            type = Win32.INPUT_KEYBOARD,
            U = new InputUnion { ki = new KEYBDINPUT { wVk = MaskKey, dwFlags = up ? Win32.KEYEVENTF_KEYUP : 0, dwExtraInfo = Win32.OwnInput } }
        };
        Win32.SendInput(2, [Key(false), Key(true)], Marshal.SizeOf<INPUT>());
    }

    private IntPtr KeyboardProc(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0)
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var message = (uint)wParam.ToInt64();
                var down = message is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                // The app's own paste changes the text in a way the typed keys do not tell.
                if (info.dwExtraInfo == Win32.OwnInput) ForgetTyping();
                else if (info.dwExtraInfo != Win32.OwnRetype && (down || message is Win32.WM_KEYUP or Win32.WM_SYSKEYUP) &&
                         (Handle(InputPart.OfKey(info.vkCode), down) || FollowTyping(info, down)))
                    return new IntPtr(1);
            }
        }
        catch (Exception)
        {
            // An exception must never cross back into native code.
        }
        return Win32.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            var message = (uint)wParam.ToInt64();
            // Mouse moves are by far the most common event: leave them at once.
            if (code >= 0 && message is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN or Win32.WM_XBUTTONDOWN) ForgetTyping();
            if (code >= 0 && message is Win32.WM_MBUTTONDOWN or Win32.WM_MBUTTONUP or Win32.WM_XBUTTONDOWN or Win32.WM_XBUTTONUP)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (info.dwExtraInfo != Win32.OwnInput)
                {
                    var button = message is Win32.WM_MBUTTONDOWN or Win32.WM_MBUTTONUP ? MouseButton.Middle
                        : (info.mouseData >> 16) == 1 ? MouseButton.X1 : MouseButton.X2;
                    if (Handle(InputPart.OfMouse(button), message is Win32.WM_MBUTTONDOWN or Win32.WM_XBUTTONDOWN))
                        return new IntPtr(1);
                }
            }
        }
        catch (Exception) { }
        return Win32.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static HotkeyModifiers HeldModifiers()
    {
        // The async key state does not include the event being handled, only what came before it.
        static bool Down(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;
        var held = HotkeyModifiers.None;
        if (Down(Win32.VK_CONTROL)) held |= HotkeyModifiers.Ctrl;
        if (Down(Win32.VK_MENU)) held |= HotkeyModifiers.Alt;
        if (Down(Win32.VK_SHIFT)) held |= HotkeyModifiers.Shift;
        if (Down(Win32.VK_LWIN) || Down(Win32.VK_RWIN)) held |= HotkeyModifiers.Win;
        return held;
    }

    /// <summary>Returns true to swallow the event. Runs on the hook thread and must stay quick.</summary>
    private bool Handle(InputPart part, bool down)
    {
        var time = Environment.TickCount64;
        lock (_gate)
        {
            if (_learner != null)
            {
                var step = _learner.Feed(part, down);
                var report = _onLearn;
                if (step != null && report != null) _dispatcher.TryEnqueue(() => report(step));
                // Learning: keep keys from typing and side buttons from going back a page.
                return true;
            }
            var held = HeldModifiers();
            var (swallow, edge) = _matcher.Feed(part, down, held);
            if (edge != TriggerEdge.None) _dispatcher.TryEnqueue(() => Edge?.Invoke(edge, time));
            // With Alt or Win held, the swallowed trigger leaves a bare "Alt tapped" behind,
            // which opens the menu bar or the Start menu. A dummy key in between prevents it.
            if (edge == TriggerEdge.Press && held != HotkeyModifiers.None)
                Win32.PostThreadMessageW(_threadId, MaskMessage, IntPtr.Zero, IntPtr.Zero);
            return swallow;
        }
    }

    public void Dispose()
    {
        if (_threadId != 0) Win32.PostThreadMessageW(_threadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }
}
