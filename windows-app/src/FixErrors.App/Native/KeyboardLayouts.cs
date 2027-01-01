namespace FixErrorsAI.Native;

/// <summary>What a key types in the Ukrainian and in the Latin keyboard layout installed in Windows.</summary>
internal sealed class KeyboardLayouts
{
    private const int UkrainianLanguage = 0x22;

    public IntPtr Ukrainian { get; }
    public IntPtr Latin { get; }
    public bool HasBoth => Ukrainian != IntPtr.Zero && Latin != IntPtr.Zero;

    private KeyboardLayouts(IntPtr ukrainian, IntPtr latin) => (Ukrainian, Latin) = (ukrainian, latin);

    public static KeyboardLayouts Installed()
    {
        var all = new IntPtr[Win32.GetKeyboardLayoutList(0, null)];
        Win32.GetKeyboardLayoutList(all.Length, all);
        return new KeyboardLayouts(all.FirstOrDefault(IsUkrainian), all.FirstOrDefault(IsLatin));
    }

    private static bool IsUkrainian(IntPtr layout) => (layout.ToInt64() & 0x3FF) == UkrainianLanguage;

    // The key right of Tab: "q" on most Latin keyboards, "a" on a French one.
    private static bool IsLatin(IntPtr layout) => char.IsAsciiLetter(Char(layout, 0, 0x10, false, false));

    /// <summary>The layout to change to from this one, or zero when it is neither of the two kinds.</summary>
    public IntPtr OtherThan(IntPtr layout) => IsUkrainian(layout) ? Latin : IsLatin(layout) ? Ukrainian : IntPtr.Zero;

    /// <summary>The character a key types, or '\0' when it types none.</summary>
    public static char Char(IntPtr layout, uint virtualKey, uint scanCode, bool shift, bool capsLock)
    {
        // The number pad has the same characters everywhere, but shares its scan codes with the arrows.
        var numberPad = virtualKey is >= 0x60 and <= 0x6F;
        if (!numberPad && scanCode != 0) virtualKey = Win32.MapVirtualKeyExW(scanCode, Win32.MAPVK_VSC_TO_VK_EX, layout);
        if (virtualKey == 0) return '\0';
        var state = new byte[256];
        if (shift) state[Win32.VK_SHIFT] = 0x80;
        if (capsLock) state[Win32.VK_CAPITAL] = 0x01;
        var text = new char[8];
        // Flag 4: do not disturb a dead key the user has just pressed.
        var length = Win32.ToUnicodeEx(virtualKey, scanCode, state, text, text.Length, 4, layout);
        return length == 1 && !char.IsControl(text[0]) ? text[0] : '\0';
    }
}
