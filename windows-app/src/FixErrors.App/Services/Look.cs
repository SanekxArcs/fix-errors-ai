using FixErrors.Core;
using FixErrorsAI.Views;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FixErrorsAI.Services;

/// <summary>A colour set the user can pick in Settings → Appearance. The same sets as the Android app.</summary>
internal sealed record Palette(string Id, string Label, uint LightAccent, uint DarkAccent, uint LightBackground, uint DarkBackground);

/// <summary>How the app and the result message look, from the settings.</summary>
internal static class Look
{
    /// <summary>Windows' own accent colour and Mica background.</summary>
    public const string SystemTheme = "system";

    public static readonly IReadOnlyList<Palette> Palettes =
    [
        // The colours of the browser extension: navy surfaces, periwinkle accent.
        new("brand", "Fix Errors (extension colours)", 0x3355C8, 0xB3C8FF, 0xF6F8FC, 0x10151E),
        new("mono", "Black & white", 0x000000, 0xFFFFFF, 0xFFFFFF, 0x000000),
        new("violet", "Violet", 0x5B43E6, 0xB9ADFF, 0xFAF9FF, 0x13121A),
    ];

    /// <summary>The look the running app started with. A change needs a restart.</summary>
    public static string AppliedTheme { get; private set; } = SystemTheme;
    public static string AppliedMode { get; private set; } = "system";

    public static bool IsDark => Application.Current.RequestedTheme == ApplicationTheme.Dark;

    private static Palette? Current => Palettes.FirstOrDefault(palette => palette.Id == AppliedTheme);

    private static Color Rgb(uint value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private static Color Mix(Color a, Color b, double amount) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));

    /// <summary>Sets light or dark. Must run in the App constructor: it cannot change once a window exists.</summary>
    public static void ApplyToApp(Application app, Settings settings)
    {
        AppliedTheme = settings.Theme;
        AppliedMode = settings.ThemeMode;
        if (settings.ThemeMode == "light") app.RequestedTheme = ApplicationTheme.Light;
        else if (settings.ThemeMode == "dark") app.RequestedTheme = ApplicationTheme.Dark;
    }

    /// <summary>
    /// Sets the colour set's accent colours. Must run when the app has launched (the resources
    /// do not exist yet in the constructor) and before the first window is made.
    /// </summary>
    public static void ApplyAccent(Application app)
    {
        if (Current is not { } palette) return;
        var light = Rgb(palette.LightAccent);
        var dark = Rgb(palette.DarkAccent);
        // The dark theme draws accents with the "Light" shades and the light theme with the "Dark" ones.
        app.Resources["SystemAccentColor"] = light;
        app.Resources["SystemAccentColorDark1"] = light;
        app.Resources["SystemAccentColorDark2"] = Mix(light, Colors.Black, 0.2);
        app.Resources["SystemAccentColorDark3"] = Mix(light, Colors.Black, 0.4);
        app.Resources["SystemAccentColorLight1"] = Mix(light, dark, 0.5);
        app.Resources["SystemAccentColorLight2"] = dark;
        app.Resources["SystemAccentColorLight3"] = Mix(dark, Colors.White, 0.3);
    }

    /// <summary>Gives a window the colour set's background in place of Mica.</summary>
    public static void ApplyToWindow(Window window)
    {
        if (Current is not { } palette) return;
        window.SystemBackdrop = null;
        if (window.Content is Panel root) root.Background = new SolidColorBrush(Rgb(IsDark ? palette.DarkBackground : palette.LightBackground));
    }

    // ── Result message ──────────────────────────────────────────────────────

    public sealed record MessageLook(Color Background, Color Text, Color Icon);

    private static (uint Fill, uint Accent) Status(ToastKind kind) => kind switch
    {
        ToastKind.Working => (0x27335C, 0xB3C8FF),
        ToastKind.Success => (0x1B7A4E, 0x76CB9A),
        ToastKind.Warning => (0x8A5300, 0xFFCA68),
        ToastKind.Error => (0xB3261E, 0xEF8F8F),
        ToastKind.Recording => (0xC62F2F, 0xEF8F8F),
        _ => (0x394150, 0x97A1AF)
    };

    /// <summary>"#RRGGBB" or "RRGGBB" to a colour, or null.</summary>
    public static Color? ParseColor(string? text)
    {
        var hex = (text ?? "").Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value)) return null;
        return Rgb(value);
    }

    public static bool IsLight(Color color) => 0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 150;

    /// <summary>The message colours for a style, or null for the "system" style that follows the app theme.</summary>
    public static MessageLook? Message(ToastKind kind, Settings settings)
    {
        var (fill, accent) = Status(kind);
        MessageLook Neutral(Color background, Color? text)
        {
            var light = IsLight(background);
            return new MessageLook(background, text ?? Rgb(light ? 0x10151Eu : 0xE8EBF3u), Rgb(light ? fill : accent));
        }
        return settings.ToastStyle switch
        {
            "color" => new MessageLook(Rgb(fill), Colors.White, Colors.White),
            "dark" => Neutral(Rgb(0x181F2A), null),
            "light" => Neutral(Colors.White, null),
            "custom" => Neutral(ParseColor(settings.ToastBackground) ?? Rgb(0x181F2A), ParseColor(settings.ToastTextColor)),
            _ => null
        };
    }
}
