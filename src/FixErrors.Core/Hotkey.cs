namespace FixErrors.Core;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Ctrl = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

/// <summary>A global shortcut written like <c>Alt+Shift+F</c>.</summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, uint VirtualKey)
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Space"] = 0x20, ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Tab"] = 0x09,
        ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0,
        ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE
    };

    private static readonly Dictionary<uint, string> KeyNames = BuildKeyNames();

    private static Dictionary<uint, string> BuildKeyNames()
    {
        var names = new Dictionary<uint, string>();
        // The first name listed for a key is the one shown to the user.
        foreach (var (name, vk) in NamedKeys) names.TryAdd(vk, name);
        for (var c = 'A'; c <= 'Z'; c++) names[c] = c.ToString();
        for (var c = '0'; c <= '9'; c++) names[c] = c.ToString();
        for (uint i = 1; i <= 24; i++) names[0x70 + i - 1] = "F" + i;
        return names;
    }

    /// <summary>Name of a key that can end a shortcut, or null for modifiers and unsupported keys.</summary>
    public static string? KeyName(uint virtualKey) => KeyNames.GetValueOrDefault(virtualKey);

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        uint key = 0;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        // "Ctrl++" style input is not supported; every part must be a name.
        foreach (var part in parts)
        {
            if (part.Length == 0) return false;
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= HotkeyModifiers.Ctrl; continue;
                case "alt": modifiers |= HotkeyModifiers.Alt; continue;
                case "shift": modifiers |= HotkeyModifiers.Shift; continue;
                case "win": case "super": case "meta": modifiers |= HotkeyModifiers.Win; continue;
            }
            if (key != 0) return false;
            if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) key = char.ToUpperInvariant(part[0]);
            else if (part.Length is 2 or 3 && (part[0] is 'F' or 'f') && uint.TryParse(part[1..], out var f) && f is >= 1 and <= 24) key = 0x70 + f - 1;
            else if (NamedKeys.TryGetValue(part, out var named)) key = named;
            else return false;
        }
        // A shortcut without a modifier would swallow ordinary typing everywhere.
        if (key == 0 || modifiers == HotkeyModifiers.None) return false;
        hotkey = new Hotkey(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey) ?? $"0x{VirtualKey:X2}");
        return string.Join("+", parts);
    }
}
