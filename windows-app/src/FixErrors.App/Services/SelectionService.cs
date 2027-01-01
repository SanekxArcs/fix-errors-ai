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
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? Win32.KEYEVENTF_KEYUP : 0, dwExtraInfo = Win32.OwnInput } }
    };

    private static void Send(params INPUT[] inputs) => Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static void Chord(ushort modifier, ushort key) =>
        Send(Key(modifier, false), Key(key, false), Key(key, true), Key(modifier, true));

    private static bool IsDown(ushort vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    // A hotkey fires while its modifiers are still held; Ctrl+C sent now would
    // arrive as Ctrl+Alt+Shift+C. Wait for the user to let go.
    public static async Task ReleaseModifiersAsync()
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
        var previous = ClipboardText.Snapshot();
        // Read after the snapshot: formats rendered on demand for it change the number too.
        var sequence = Win32.GetClipboardSequenceNumber();
        var usedSelectAll = false;
        var text = await CopyAsync();
        if (string.IsNullOrEmpty(text) && autoSelectAll)
        {
            Chord(Win32.VK_CONTROL, 'A');
            await Task.Delay(80);
            text = await CopyAsync();
            usedSelectAll = true;
        }
        // Put the user's own clipboard back (pictures and files too); the selection was only borrowed.
        // Copying a selected file or picture gives no text but replaces the clipboard all the same.
        if (Win32.GetClipboardSequenceNumber() != sequence && previous is { Count: > 0 }) ClipboardText.Restore(previous);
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
    /// Types the result over the selection by pasting it. Fails instead of pasting
    /// into a different window than the one the text came from.
    ///
    /// The text is offered on the clipboard by delayed rendering (see <see cref="ClipboardOwner"/>),
    /// so the paste knows when the target read it and only then puts back everything the
    /// clipboard held before. When nothing reads it in time (an app run as Administrator
    /// ignores the keys, no text field has the focus), the text stays on the clipboard.
    /// With <paramref name="keepOnClipboard"/> the text is copied normally and stays there.
    /// </summary>
    public static async Task<PasteOutcome> PasteAsync(IntPtr target, string text, bool keepOnClipboard = false)
    {
        if (target == IntPtr.Zero || !Win32.IsWindow(target)) return PasteOutcome.Fail("the window you started in was closed.");
        if (Win32.GetForegroundWindow() != target) return PasteOutcome.Fail("the window you started in is no longer in front.");
        // A push-to-talk trigger like Ctrl+Alt+D can still be held: Ctrl+V would arrive as Ctrl+Alt+V.
        await ReleaseModifiersAsync();
        if (keepOnClipboard)
        {
            if (!ClipboardText.Set(text)) return PasteOutcome.Fail("the clipboard is in use by another app.");
            Chord(Win32.VK_CONTROL, 'V');
            return PasteOutcome.Done;
        }

        var previous = ClipboardText.Snapshot();
        var owner = Owner;
        if (!owner.Offer(text)) return PasteOutcome.Fail("the clipboard is in use by another app.");
        owner.Arm();
        Chord(Win32.VK_CONTROL, 'V');
        for (var waited = 0; waited < ReadWaitMs && !owner.Read; waited += 15) await Task.Delay(15);
        if (!owner.Read)
        {
            owner.Materialize();
            return PasteOutcome.LeftOnClipboard;
        }
        // A program may read more than one format, a moment apart.
        await Task.Delay(200);
        // Something copied since then belongs to the user and stays.
        if (owner.OwnsClipboard && previous != null) ClipboardText.Restore(previous);
        return PasteOutcome.Done;
    }

    /// <summary>Takes back the last paste with the target app's own undo (Ctrl+Z).</summary>
    public static async Task<bool> UndoAsync(IntPtr target)
    {
        await ReleaseModifiersAsync();
        if (Win32.GetForegroundWindow() != target) return false;
        Chord(Win32.VK_CONTROL, 'Z');
        return true;
    }

    private const int ReadWaitMs = 1500;
    private static ClipboardOwner? _owner;

    // Created on first use, on the UI thread whose message loop answers its render requests.
    private static ClipboardOwner Owner => _owner ??= new ClipboardOwner();

    public static void Shutdown()
    {
        _owner?.Dispose();
        _owner = null;
    }
}

internal enum PasteStatus { Pasted, OnClipboard, Failed }

/// <summary>How a paste ended. <see cref="PasteStatus.OnClipboard"/>: nothing read the text, so it was left on the clipboard.</summary>
internal sealed record PasteOutcome(PasteStatus Status, string? Error = null)
{
    public static readonly PasteOutcome Done = new(PasteStatus.Pasted);
    public static readonly PasteOutcome LeftOnClipboard = new(PasteStatus.OnClipboard, "the app did not take the text. It is on the clipboard.");
    public static PasteOutcome Fail(string error) => new(PasteStatus.Failed, error);

    public bool Applied => Status == PasteStatus.Pasted;
}
