using FixErrorsAI.Native;
using FixErrorsAI.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FixErrorsAI.Views;

internal enum ToastKind { Working, Success, Error, Info, Recording }

internal sealed record ToastButton(string Label, Action Click, bool Accent = false);

/// <summary>
/// The status message shown while an action runs and when it is done. It never
/// takes the focus, so the app the user is typing in stays active and the result
/// can be pasted straight back into it. Where it shows, its colours, text size
/// and time on screen come from Settings → Result message.
/// </summary>
internal sealed partial class ToastWindow : Window
{
    private const double Margin = 20;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _timer = new();
    private readonly Brush _defaultBackground;
    private readonly Brush _defaultText;
    private IntPtr _anchor;
    private POINT _cursor;
    private RectInt32 _placed;

    public ToastWindow()
    {
        InitializeComponent();
        _hwnd = Ui.Handle(this);
        _defaultBackground = Root.Background;
        _defaultText = Message.Foreground;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;
        Win32.AddExStyle(_hwnd, Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST);
        Win32.RoundCorners(_hwnd);
        _timer.Tick += (_, _) => Dismiss();
        Root.SizeChanged += (_, _) => Place();
        Root.Loaded += (_, _) =>
        {
            Root.XamlRoot.Changed += (_, _) => Place();
            Place();
        };
    }

    public void Dismiss()
    {
        _timer.Stop();
        AppWindow.Hide();
    }

    // ── Voice recording ─────────────────────────────────────────────────────

    private const int WaveBars = 32;
    private readonly float[] _levels = new float[WaveBars];

    /// <summary>
    /// Shows or hides the level wave and timer of a voice recording. While voice states are
    /// shown the window is left out of screenshots and screen sharing, like a dictation pill.
    /// </summary>
    public void SetVoice(bool recording, bool private_)
    {
        Win32.SetWindowDisplayAffinity(_hwnd, private_ ? Win32.WDA_EXCLUDEFROMCAPTURE : Win32.WDA_NONE);
        VoicePanel.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        if (!recording) return;
        if (Wave.Children.Count == 0)
        {
            for (var i = 0; i < WaveBars; i++)
                Wave.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 3, Height = 2, RadiusX = 1.5, RadiusY = 1.5, VerticalAlignment = VerticalAlignment.Center });
        }
        Array.Clear(_levels);
        var brush = Icon.Foreground;
        foreach (var bar in Wave.Children.OfType<Microsoft.UI.Xaml.Shapes.Rectangle>()) { bar.Height = 2; bar.Fill = brush; }
        Clock.Text = "0:00";
        Clock.Foreground = Message.Foreground;
    }

    /// <summary>Adds the newest loudness (0 to 1) on the right of the wave and updates the timer.</summary>
    public void PushLevel(float level, TimeSpan elapsed)
    {
        if (VoicePanel.Visibility != Visibility.Visible) return;
        Array.Copy(_levels, 1, _levels, 0, WaveBars - 1);
        _levels[^1] = Math.Clamp(level, 0, 1);
        for (var i = 0; i < WaveBars && i < Wave.Children.Count; i++)
            ((FrameworkElement)Wave.Children[i]).Height = 2 + _levels[i] * 22;
        Clock.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
    }

    /// <param name="durationMs">
    /// How long to stay; 0 keeps the toast until it is replaced or dismissed. Other
    /// values are a minimum for errors (they take longer to read) and are replaced
    /// by the "time on screen" setting for everything else.
    /// </param>
    public void Show(ToastKind kind, string message, int durationMs, params ToastButton[] buttons)
    {
        _timer.Stop();
        // Voice states turn these back on after showing (SetVoice).
        VoicePanel.Visibility = Visibility.Collapsed;
        Win32.SetWindowDisplayAffinity(_hwnd, Win32.WDA_NONE);
        var settings = App.Store.Settings;
        _anchor = Win32.GetForegroundWindow();
        Win32.GetCursorPos(out _cursor);
        Message.Text = message;
        Message.FontSize = Math.Clamp(settings.ToastTextSize, FixErrors.Core.Settings.MinToastTextSize, FixErrors.Core.Settings.MaxToastTextSize);
        Spinner.IsActive = kind == ToastKind.Working;
        Spinner.Visibility = kind == ToastKind.Working ? Visibility.Visible : Visibility.Collapsed;
        Icon.Visibility = kind == ToastKind.Working ? Visibility.Collapsed : Visibility.Visible;
        (Icon.Glyph, var brush) = kind switch
        {
            ToastKind.Success => ("", "SystemFillColorSuccessBrush"),
            ToastKind.Error => ("", "SystemFillColorCriticalBrush"),
            ToastKind.Recording => ("", "SystemFillColorCriticalBrush"),
            _ => ("", "TextFillColorSecondaryBrush")
        };

        if (Look.Message(kind, settings) is { } look)
        {
            Root.Background = new SolidColorBrush(look.Background);
            Message.Foreground = new SolidColorBrush(look.Text);
            Icon.Foreground = Spinner.Foreground = new SolidColorBrush(look.Icon);
            // The buttons follow the message's own background, not the app theme.
            Root.RequestedTheme = Look.IsLight(look.Background) ? ElementTheme.Light : ElementTheme.Dark;
        }
        else
        {
            Root.Background = _defaultBackground;
            Message.Foreground = _defaultText;
            Icon.Foreground = Ui.Brush(brush);
            Spinner.ClearValue(Control.ForegroundProperty);
            Root.RequestedTheme = ElementTheme.Default;
        }

        Buttons.Children.Clear();
        foreach (var button in buttons)
        {
            var control = new Button { Content = button.Label, Padding = new Thickness(10, 4, 10, 5), IsTabStop = false };
            if (button.Accent) control.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            control.Click += (_, _) => button.Click();
            Buttons.Children.Add(control);
        }
        Buttons.Visibility = buttons.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        Place();
        // Shown without activation: the focus stays where the user is typing.
        Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        if (durationMs > 0)
        {
            var chosen = settings.ToastDurationMs;
            _timer.Interval = TimeSpan.FromMilliseconds(kind == ToastKind.Error ? Math.Max(durationMs, chosen) : chosen);
            _timer.Start();
        }
    }

    /// <summary>Restarts the countdown, e.g. while the user is choosing a retry model.</summary>
    public void KeepFor(int durationMs)
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(durationMs);
        _timer.Start();
    }

    // Sized to its content and put where the settings say, on the monitor the
    // user is working on.
    private void Place()
    {
        var (work, monitorScale) = Win32.MonitorFor(_anchor);
        // The content is drawn at the window's own scale, which matches the target
        // monitor only once the window is on it; XamlRoot.Changed then re-places it.
        var scale = Root.XamlRoot?.RasterizationScale is > 0 and var own ? own : monitorScale;
        var available = Math.Max(240, (work.Right - work.Left) / scale - 2 * Margin);
        Root.MaxWidth = Math.Min(460 * Math.Max(1, Message.FontSize / 14), available);
        Root.Measure(new Windows.Foundation.Size(Root.MaxWidth, double.PositiveInfinity));
        var desired = Root.DesiredSize;
        if (desired.Width < 1 || desired.Height < 1) desired = new Windows.Foundation.Size(320, 48);
        // A borderless window still keeps a thin frame; without it the text wraps and clips.
        var width = (int)Math.Ceiling(desired.Width * scale) + 1 + Math.Max(0, AppWindow.Size.Width - AppWindow.ClientSize.Width);
        var height = (int)Math.Ceiling(desired.Height * scale) + 1 + Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        var edge = (int)(Margin * scale);

        var left = work.Left + edge;
        var right = work.Right - width - edge;
        var top = work.Top + edge;
        var bottom = work.Bottom - height - edge;
        var centerX = work.Left + (work.Right - work.Left - width) / 2;
        var (x, y) = App.Store.Settings.ToastPosition switch
        {
            "bottomCenter" => (centerX, bottom),
            "topRight" => (right, top),
            "topCenter" => (centerX, top),
            "center" => (centerX, work.Top + (work.Bottom - work.Top - height) / 2),
            // Just below the pointer, like a tooltip.
            "cursor" => (_cursor.X + edge / 2, _cursor.Y + edge),
            _ => (right, bottom)
        };
        var rect = new RectInt32(Math.Clamp(x, left, Math.Max(left, right)), Math.Clamp(y, top, Math.Max(top, bottom)), width, height);
        if (rect == _placed) return;
        _placed = rect;
        AppWindow.MoveAndResize(rect);
    }
}
