using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace FixErrorsAI.Views;

internal enum ToastKind { Working, Success, Warning, Error, Info, Recording }

internal sealed record ToastButton(string Label, Action Click, bool Accent = false);

/// <summary>
/// What a result message looks like: status icon, title, details and buttons. Used by the
/// message on the screen and by its preview in Settings, so the two cannot drift apart.
/// </summary>
internal sealed partial class ToastCard : UserControl
{
    private const int WaveBars = 32;
    private readonly float[] _levels = new float[WaveBars];
    private readonly Brush _border;

    public event Action? CloseRequested;

    public ToastCard()
    {
        InitializeComponent();
        _border = Root.BorderBrush;
    }

    /// <summary>The message's own background; null while it shows the window's.</summary>
    public Brush? Fill => Root.Background;

    public bool IsRecordingShown => VoicePanel.Visibility == Visibility.Visible;

    /// <param name="solid">Draw the theme's own background. The window leaves it out to let its acrylic show.</param>
    public void Show(ToastKind kind, string title, string detail, Settings settings, bool solid, params ToastButton[] buttons)
    {
        var size = Math.Clamp(settings.ToastTextSize, Settings.MinToastTextSize, Settings.MaxToastTextSize);
        Title.Text = title;
        Title.FontSize = Detail.FontSize = size;
        // The style's fixed line heights belong to 14 px text.
        Title.LineHeight = Detail.LineHeight = Math.Round(size * 1.43);
        Detail.Text = detail;
        Detail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MaxWidth = 400 * Math.Max(1, size / 14.0);
        VoicePanel.Visibility = Visibility.Collapsed;

        var working = kind == ToastKind.Working;
        Spinner.IsActive = working;
        Spinner.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        Status.Visibility = working ? Visibility.Collapsed : Visibility.Visible;
        // Closing a recording's message would leave the microphone on with nothing to show it.
        CloseButton.Visibility = kind == ToastKind.Recording ? Visibility.Collapsed : Visibility.Visible;
        (Sign.Glyph, var status) = kind switch
        {
            ToastKind.Success => ("\uF13E", "SystemFillColorSuccessBrush"),
            ToastKind.Warning => ("\uF13C", "SystemFillColorCautionBrush"),
            ToastKind.Error => ("\uF13D", "SystemFillColorCriticalBrush"),
            ToastKind.Recording => ("\uE720", "SystemFillColorCriticalBrush"),
            _ => ("\uF13F", "SystemFillColorAttentionBrush")
        };
        Sign.FontSize = kind == ToastKind.Recording ? 10 : 18;

        if (Look.Message(kind, settings) is { } look)
        {
            Root.Background = new SolidColorBrush(look.Background);
            Root.BorderBrush = Root.Background;
            Title.Foreground = Detail.Foreground = Clock.Foreground = new SolidColorBrush(look.Text);
            Circle.Foreground = Spinner.Foreground = new SolidColorBrush(look.Icon);
            Sign.Foreground = new SolidColorBrush(Look.IsLight(look.Icon) ? Colors.Black : Colors.White);
            // The buttons follow the message's own background, not the app theme.
            Root.RequestedTheme = Look.IsLight(look.Background) ? ElementTheme.Light : ElementTheme.Dark;
        }
        else
        {
            Root.Background = solid ? Ui.Brush("SolidBackgroundFillColorQuarternaryBrush") : null;
            Root.BorderBrush = _border;
            Title.Foreground = Clock.Foreground = Ui.Brush("TextFillColorPrimaryBrush");
            Detail.Foreground = Ui.Brush("TextFillColorSecondaryBrush");
            Circle.Foreground = Ui.Brush(status);
            Sign.Foreground = Ui.Brush("TextFillColorInverseBrush");
            Spinner.ClearValue(ForegroundProperty);
            Root.RequestedTheme = ElementTheme.Default;
        }

        Buttons.Children.Clear();
        foreach (var button in buttons)
        {
            var control = new Button { Content = button.Label, MinWidth = 80, IsTabStop = false };
            if (button.Accent) control.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            control.Click += (_, _) => button.Click();
            Buttons.Children.Add(control);
        }
        Buttons.Visibility = buttons.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Takes a button away once it no longer applies.</summary>
    public void RemoveButton(string label)
    {
        foreach (var button in Buttons.Children.OfType<Button>().Where(button => (string)button.Content == label).ToList())
            Buttons.Children.Remove(button);
        if (Buttons.Children.Count == 0) Buttons.Visibility = Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    // ── Voice recording ─────────────────────────────────────────────────────

    public void ShowWave(bool recording)
    {
        VoicePanel.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        if (!recording) return;
        if (Wave.Children.Count == 0)
        {
            for (var i = 0; i < WaveBars; i++)
                Wave.Children.Add(new Rectangle { Width = 3, Height = 2, RadiusX = 1.5, RadiusY = 1.5, VerticalAlignment = VerticalAlignment.Center });
        }
        Array.Clear(_levels);
        foreach (var bar in Wave.Children.OfType<Rectangle>()) { bar.Height = 2; bar.Fill = Circle.Foreground; }
        Clock.Text = "0:00";
    }

    /// <summary>Adds the newest loudness (0 to 1) on the right of the wave and updates the timer.</summary>
    public void PushLevel(float level, TimeSpan elapsed)
    {
        if (!IsRecordingShown) return;
        Array.Copy(_levels, 1, _levels, 0, WaveBars - 1);
        _levels[^1] = Math.Clamp(level, 0, 1);
        for (var i = 0; i < WaveBars && i < Wave.Children.Count; i++)
            ((FrameworkElement)Wave.Children[i]).Height = 2 + _levels[i] * 22;
        Clock.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
    }
}
