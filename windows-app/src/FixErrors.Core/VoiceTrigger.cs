namespace FixErrors.Core;

/// <summary>The mouse buttons a voice trigger can use. Left and right never: they would break clicking.</summary>
public enum MouseButton { None = 0, Middle = 1, X1 = 2, X2 = 3 }

/// <summary>One thing the input hooks report: a key (virtual-key code) or a mouse button.</summary>
public readonly record struct InputPart(uint Key, MouseButton Mouse)
{
    public const uint Escape = 0x1B;

    public static InputPart OfKey(uint virtualKey) => new(virtualKey, MouseButton.None);
    public static InputPart OfMouse(MouseButton button) => new(0, button);

    public bool IsMouse => Mouse != MouseButton.None;

    /// <summary>The modifier this key is (left, right or either one), or None.</summary>
    public HotkeyModifiers AsModifier => IsMouse ? HotkeyModifiers.None : Key switch
    {
        0x10 or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => HotkeyModifiers.Ctrl,
        0x12 or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        0x5B or 0x5C => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None
    };

    public bool IsModifier => AsModifier != HotkeyModifiers.None;

    public override string ToString() => Mouse switch
    {
        MouseButton.Middle => "Mouse Middle",
        MouseButton.X1 => "Mouse X1",
        MouseButton.X2 => "Mouse X2",
        _ => Hotkey.KeyName(Key) ?? $"0x{Key:X2}"
    };
}

/// <summary>
/// What starts and stops voice input: Ctrl / Alt / Shift / Win (any of them, or none)
/// plus one key or mouse button. Saved the way shortcuts are written:
/// "Alt+Shift+V", "Ctrl+Mouse X1", "Mouse X2", "F13".
/// </summary>
public readonly record struct VoiceTrigger(HotkeyModifiers Modifiers, InputPart Main)
{
    public static bool TryParse(string? text, out VoiceTrigger trigger)
    {
        trigger = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        InputPart? main = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0) return false;
            var modifier = Hotkey.ModifierNamed(part);
            if (modifier != HotkeyModifiers.None) { modifiers |= modifier; continue; }
            if (main != null) return false;
            if (ParseMouse(part) is { } button) main = InputPart.OfMouse(button);
            else if (Hotkey.TryParseKey(part, out var key)) main = InputPart.OfKey(key);
            else return false;
        }
        if (main == null || Problem(modifiers, main.Value) != null) return false;
        trigger = new VoiceTrigger(modifiers, main.Value);
        return true;
    }

    private static MouseButton? ParseMouse(string part)
    {
        var name = part.Replace(" ", "").ToLowerInvariant();
        return name switch
        {
            "mousemiddle" or "middlemouse" or "mouse3" => MouseButton.Middle,
            "mousex1" or "mouse4" => MouseButton.X1,
            "mousex2" or "mouse5" => MouseButton.X2,
            _ => null
        };
    }

    /// <summary>Why this combination cannot be a trigger, or null when it can.</summary>
    public static string? Problem(HotkeyModifiers modifiers, InputPart main)
    {
        if (main.IsModifier) return "Add a key or a mouse button to Ctrl, Alt, Shift or Win.";
        if (main.IsMouse) return null;
        // Esc cancels a recording, so it cannot also start one.
        if (main.Key == InputPart.Escape) return "Esc cancels a recording, so it cannot start one. Pick another key.";
        if (Hotkey.KeyName(main.Key) == null) return "This key is not supported. Pick a letter, digit, F-key or a mouse button.";
        // A key alone would stop working for typing everywhere. F13-F24 exist only for macros.
        if (modifiers == HotkeyModifiers.None && main.Key is < 0x7C or > 0x87)
            return "Alone, this key would stop working for typing. Add Ctrl, Alt, Shift or Win, or use F13-F24 or a mouse button.";
        return null;
    }

    /// <summary>True when this trigger is the same key combination as a registered shortcut.</summary>
    public bool SameAs(Hotkey hotkey) => !Main.IsMouse && Main.Key == hotkey.VirtualKey && Modifiers == hotkey.Modifiers;

    public override string ToString()
    {
        var modifiers = Hotkey.ModifierText(Modifiers);
        return modifiers.Length > 0 ? modifiers + "+" + Main : Main.ToString();
    }
}

public enum TriggerEdge { None, Press, Release, Cancel }

/// <summary>
/// Turns what the input hooks see into trigger presses and releases. The trigger fires
/// when its key or button goes down while exactly its modifiers are held, and ends when
/// that key or button goes up. Both are swallowed, so the app in front never sees them;
/// modifiers always pass through. While recording, Esc cancels (and is swallowed).
/// </summary>
public sealed class TriggerMatcher
{
    private VoiceTrigger? _trigger;
    private bool _down, _escDown;

    public VoiceTrigger? Trigger
    {
        get => _trigger;
        set { _trigger = value; _down = false; }
    }

    /// <summary>The app in front is one where the shortcuts stay off, or a shortcut field has the focus.</summary>
    public bool Blocked { get; set; }
    public bool EscCancels { get; set; } = true;
    public bool Recording { get; set; }

    /// <param name="held">The modifiers held just before this event.</param>
    public (bool Swallow, TriggerEdge Edge) Feed(InputPart part, bool down, HotkeyModifiers held)
    {
        if (part == InputPart.OfKey(InputPart.Escape))
        {
            if (down)
            {
                if (_escDown) return (true, TriggerEdge.None); // auto-repeat of a swallowed Esc
                if (!Recording || !EscCancels) return (false, TriggerEdge.None);
                _escDown = true;
                return (true, TriggerEdge.Cancel);
            }
            if (!_escDown) return (false, TriggerEdge.None);
            _escDown = false;
            return (true, TriggerEdge.None);
        }

        if (_trigger is not { } trigger || part != trigger.Main) return (false, TriggerEdge.None);
        if (down)
        {
            // A held key repeats its "down"; only the first one counts.
            if (_down) return (true, TriggerEdge.None);
            if (Blocked || held != trigger.Modifiers) return (false, TriggerEdge.None);
            _down = true;
            return (true, TriggerEdge.Press);
        }
        // The "up" of a "down" that was passed through belongs to the app in front.
        if (!_down) return (false, TriggerEdge.None);
        _down = false;
        return (true, TriggerEdge.Release);
    }
}

public enum LearnStatus { Pressed, Rejected, Done, Cancelled }

public sealed record LearnStep(LearnStatus Status, VoiceTrigger? Trigger = null, int Count = 0, string? Problem = null);

/// <summary>
/// Learns a new trigger from what the user presses: everything held at once counts as one
/// combination, taken when all of it is let go. The same combination pressed
/// <see cref="Confirm"/> times in a row is the answer. Esc alone stops learning.
/// </summary>
public sealed class TriggerLearner(int confirm = 2)
{
    private readonly HashSet<InputPart> _held = new();
    private readonly List<InputPart> _mains = new();
    private HotkeyModifiers _modifiers;
    private VoiceTrigger? _candidate;
    private int _count;

    public int Confirm => confirm;

    /// <summary>Returns a step when a combination was let go (or learning was cancelled), otherwise null.</summary>
    public LearnStep? Feed(InputPart part, bool down)
    {
        if (down)
        {
            if (!_held.Add(part)) return null; // auto-repeat
            if (part.IsModifier) _modifiers |= part.AsModifier;
            else if (!_mains.Contains(part)) _mains.Add(part);
            if (part == InputPart.OfKey(InputPart.Escape) && _held.Count == 1)
            {
                Reset();
                return new LearnStep(LearnStatus.Cancelled);
            }
            return null;
        }
        // An "up" whose "down" came before learning started.
        if (!_held.Remove(part) || _held.Count > 0) return null;

        var modifiers = _modifiers;
        var mains = _mains.ToList();
        _modifiers = HotkeyModifiers.None;
        _mains.Clear();

        string? problem = mains.Count switch
        {
            0 => "Add a key or a mouse button to Ctrl, Alt, Shift or Win.",
            > 1 => "Press one key or one mouse button, with Ctrl, Alt, Shift or Win if you like.",
            _ => VoiceTrigger.Problem(modifiers, mains[0])
        };
        if (problem != null)
        {
            _candidate = null;
            _count = 0;
            return new LearnStep(LearnStatus.Rejected, Problem: problem);
        }
        var trigger = new VoiceTrigger(modifiers, mains[0]);
        if (_candidate == trigger) _count++;
        else { _candidate = trigger; _count = 1; }
        return _count >= confirm
            ? new LearnStep(LearnStatus.Done, trigger, _count)
            : new LearnStep(LearnStatus.Pressed, trigger, _count);
    }

    private void Reset()
    {
        _held.Clear();
        _mains.Clear();
        _modifiers = HotkeyModifiers.None;
        _candidate = null;
        _count = 0;
    }
}
