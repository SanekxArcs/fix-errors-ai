using System.Runtime.InteropServices;
using FixErrorsAI.Native;

namespace FixErrorsAI.Services;

/// <summary>Text taken from another app, and the window it came from.</summary>
internal sealed record Captured(string Text, IntPtr Target, bool UsedSelectAll)
{
    public bool HasText => !string.IsNullOrWhiteSpace(Text);
}

/// <summary>
/// Reads and replaces the selection in whatever app has the focus.
///
/// Windows has no general "get the selected text" call, so this copies the
/// selection with Ctrl+C, and later pastes the result with Ctrl+V. The keys are
/// sent with SendInput from this process, so there is no helper process to
/// start and the round trip takes a few tens of milliseconds.
/// </summary>
internal static class SelectionService
{
    private const ushort MaskKey = 0xE8; // unassigned; breaks "Alt tapped alone" menu activation
    private static readonly ushort[] Modifiers = [Win32.VK_SHIFT, Win32.VK_CONTROL, Win32.VK_MENU, Win32.VK_LWIN, Win32.VK_RWIN];

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = Win32.INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? Win32.KEYEVENTF_KEYUP : 0 } }
    };

    private static void Send(params INPUT[] inputs) => Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static void Chord(ushort modifier, ushort key) =>
        Send(Key(modifier, false), Key(key, false), Key(key, true), Key(modifier, true));

    private static bool IsDown(ushort vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    // A hotkey fires while its modifiers are still held; Ctrl+C sent now would
    // arrive as Ctrl+Alt+Shift+C. Wait for the user to let go.
    private static async Task ReleaseModifiersAsync()
    {
        if (!Modifiers.Any(IsDown)) return;
        Send(Key(MaskKey, false), Key(MaskKey, true));
        for (var waited = 0; waited < 1500 && Modifiers.Any(IsDown); waited += 15) await Task.Delay(15);
        // Still held after 1.5 s: release them for the user rather than give up.
        var held = Modifiers.Where(IsDown).Select(vk => Key(vk, true)).ToArray();
        if (held.Length > 0) Send(held);
        await Task.Delay(30);
    }

    private static async Task<bool> WaitForClipboardChangeAsync(uint sequence, int timeoutMs)
    {
        for (var waited = 0; waited < timeoutMs; waited += 15)
        {
            if (Win32.GetClipboardSequenceNumber() != sequence) return true;
            await Task.Delay(15);
        }
        return Win32.GetClipboardSequenceNumber() != sequence;
    }

    // The clipboard sequence number tells "nothing was copied" apart from "the
    // same text was copied again", without wiping the clipboard first.
    private static async Task<string?> CopyAsync()
    {
        var sequence = Win32.GetClipboardSequenceNumber();
        Chord(Win32.VK_CONTROL, 'C');
        if (!await WaitForClipboardChangeAsync(sequence, 450))
        {
            // Ctrl+Insert is the copy shortcut some editors and console apps listen for.
            Chord(Win32.VK_CONTROL, Win32.VK_INSERT);
            if (!await WaitForClipboardChangeAsync(sequence, 300)) return null;
        }
        // Give apps that publish several formats a moment to finish.
        await Task.Delay(30);
        return ClipboardText.Get();
    }

    /// <summary>
    /// Copies the selection of the focused app. With <paramref name="autoSelectAll"/>,
    /// an empty selection selects the whole field first.
    /// </summary>
    public static async Task<Captured> CaptureAsync(bool autoSelectAll)
    {
        var target = Win32.GetForegroundWindow();
        await ReleaseModifiersAsync();
        var previous = ClipboardText.Get();
        var usedSelectAll = false;
        var text = await CopyAsync();
        if (string.IsNullOrEmpty(text) && autoSelectAll)
        {
            Chord(Win32.VK_CONTROL, 'A');
            await Task.Delay(80);
            text = await CopyAsync();
            usedSelectAll = true;
        }
        // Put the user's own clipboard text back; the selection was only borrowed.
        if (text != null && previous != null) ClipboardText.Set(previous, transient: true);
        return new Captured(text ?? "", target, usedSelectAll);
    }

    public static async Task<bool> FocusAsync(IntPtr target)
    {
        if (target == IntPtr.Zero || !Win32.IsWindow(target)) return false;
        if (Win32.GetForegroundWindow() == target) return true;
        Win32.SetForegroundWindow(target);
        for (var waited = 0; waited < 600; waited += 20)
        {
            await Task.Delay(20);
            if (Win32.GetForegroundWindow() == target) { await Task.Delay(60); return true; }
        }
        return false;
    }

    /// <summary>
    /// Types the result over the selection by pasting it. Returns an error
    /// instead of pasting into a different window than the one the text came from.
    /// </summary>
    public static async Task<string?> PasteAsync(IntPtr target, string text, bool keepOnClipboard = false)
    {
        if (target == IntPtr.Zero || !Win32.IsWindow(target)) return "the window you started in was closed.";
        if (Win32.GetForegroundWindow() != target) return "the window you started in is no longer in front.";
        await ReleaseModifiersAsync();
        var previous = keepOnClipboard ? null : ClipboardText.Get();
        if (!ClipboardText.Set(text, transient: !keepOnClipboard)) return "the clipboard is in use by another app.";
        Chord(Win32.VK_CONTROL, 'V');
        // Apps read the clipboard a little after the key press; restoring earlier would paste the old text.
        await Task.Delay(300);
        if (previous != null) ClipboardText.Set(previous, transient: true);
        return null;
    }
}
