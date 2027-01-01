using System.Diagnostics;
using FixErrorsAI.Native;
using FixErrorsAI.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FixErrorsAI.Views;

/// <summary>
/// The status message shown while an action runs and when it is done. It never
/// takes the focus, so the app the user is typing in stays active and the result
/// can be pasted straight back into it. Where it shows, its colours, text size
/// and time on screen come from Settings → Notifications.
/// </summary>
internal sealed partial class ToastWindow : Window
{
    private const double Margin = 16, SlideDistance = 24, SlideMs = 220;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _timer = new();
    private readonly Stopwatch _shownFor = new();
    private readonly Stopwatch _slide = new();
    private readonly bool _animate = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private IntPtr _anchor;
    private POINT _cursor;
    private RectInt32 _target, _placed;
    private bool _hovered;

    public ToastWindow()
    {
        InitializeComponent();
        _hwnd = Ui.Handle(this);
        SystemBackdrop = new ActiveAcrylic();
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
        Win32.RemoveFrame(_hwnd);
        _timer.Tick += (_, _) => Dismiss();
        Card.CloseRequested += Dismiss;
        Card.SizeChanged += (_, _) => Place();
        Card.Loaded += (_, _) =>
        {
            Card.XamlRoot.Changed += (_, _) => Place();
            Place();
        };
    }

    public void Dismiss()
    {
        _timer.Stop();
        StopSlide();
        _hovered = false;
        AppWindow.Hide();
    }

    /// <summary>True while the point (in screen pixels) is on the visible message.</summary>
    public bool Contains(POINT point) => AppWindow.IsVisible &&
        point.X >= _target.X && point.X < _target.X + _target.Width && point.Y >= _target.Y && point.Y < _target.Y + _target.Height;

    public void RemoveButton(string label) => Card.RemoveButton(label);

    /// <summary>
    /// Shows or hides the level wave and timer of a voice recording. While voice states are
    /// shown the window is left out of screenshots and screen sharing, like a dictation pill.
    /// </summary>
    public void SetVoice(bool recording, bool private_)
    {
        Win32.SetWindowDisplayAffinity(_hwnd, private_ ? Win32.WDA_EXCLUDEFROMCAPTURE : Win32.WDA_NONE);
        Card.ShowWave(recording);
        // The wave changes the height; waiting for SizeChanged would keep the window's old one and cut the buttons off.
        Place();
    }

    public void PushLevel(float level, TimeSpan elapsed) => Card.PushLevel(level, elapsed);

    /// <param name="durationMs">
    /// How long to stay; 0 keeps the toast until it is replaced or dismissed. Other
    /// values are a minimum for errors (they take longer to read) and are replaced
    /// by the "time on screen" setting for everything else.
    /// </param>
    public void Show(ToastKind kind, string title, string detail, int durationMs, params ToastButton[] buttons)
    {
        _timer.Stop();
        // Voice states turn this back on after showing (SetVoice).
        Win32.SetWindowDisplayAffinity(_hwnd, Win32.WDA_NONE);
        var settings = App.Store.Settings;
        var appearing = !AppWindow.IsVisible;
        _anchor = Win32.GetForegroundWindow();
        // An update stays where the message already is instead of following the pointer.
        if (appearing) Win32.GetCursorPos(out _cursor);
        Card.Show(kind, title, detail, settings, solid: false, buttons);
        // A message with its own colour fills the window, or the light acrylic shows around its edge.
        Host.Background = Card.Fill ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        if (appearing && _animate) _slide.Restart();
        Place();
        // Shown without activation: the focus stays where the user is typing.
        Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        if (_slide.IsRunning)
        {
            CompositionTarget.Rendering -= SlideStep;
            CompositionTarget.Rendering += SlideStep;
        }
        if (durationMs > 0)
        {
            var chosen = settings.ToastDurationMs;
            KeepFor(kind is ToastKind.Error or ToastKind.Warning ? Math.Max(durationMs, chosen) : chosen);
        }
    }

    /// <summary>Restarts the countdown, e.g. while the user is choosing a retry model.</summary>
    public void KeepFor(int durationMs)
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(durationMs);
        _shownFor.Restart();
        _counting = true;
        if (!_hovered) _timer.Start();
    }

    // ── Staying while it is being read ──────────────────────────────────────

    private bool _counting;

    private void Host_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _hovered = true;
        _counting = _timer.IsEnabled;
        _timer.Stop();
    }

    private void Host_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hovered = false;
        if (!_counting) return;
        // What was left, but never so little that it vanishes under the leaving pointer.
        var left = _timer.Interval - _shownFor.Elapsed;
        _timer.Interval = left > TimeSpan.FromSeconds(2) ? left : TimeSpan.FromSeconds(2);
        _shownFor.Restart();
        _timer.Start();
    }

    // ── Sliding in ──────────────────────────────────────────────────────────

    private void SlideStep(object? sender, object e)
    {
        if (_slide.ElapsedMilliseconds >= SlideMs) StopSlide();
        MoveToTarget();
    }

    private void StopSlide()
    {
        CompositionTarget.Rendering -= SlideStep;
        _slide.Reset();
        Card.Opacity = 1;
    }

    private void MoveToTarget()
    {
        var rect = _target;
        if (_slide.IsRunning)
        {
            var progress = Math.Clamp(_slide.ElapsedMilliseconds / SlideMs, 0, 1);
            var left = Math.Pow(1 - progress, 3);
            var distance = (int)Math.Round(SlideDistance * (Card.XamlRoot?.RasterizationScale ?? 1) * left);
            Card.Opacity = Math.Min(1, progress * 2);
            // In from the edge it sits at.
            switch (App.Store.Settings.ToastPosition)
            {
                case "topRight" or "topCenter": rect.Y -= distance; break;
                default: rect.Y += distance; break;
            }
        }
        if (rect == _placed) return;
        _placed = rect;
        AppWindow.MoveAndResize(rect);
    }

    // Sized to its content and put where the settings say, on the monitor the
    // user is working on.
    private void Place()
    {
        var (work, monitorScale) = Win32.MonitorFor(_anchor);
        // The content is drawn at the window's own scale, which matches the target
        // monitor only once the window is on it; XamlRoot.Changed then re-places it.
        var scale = Card.XamlRoot?.RasterizationScale is > 0 and var own ? own : monitorScale;
        var available = Math.Max(240, (work.Right - work.Left) / scale - 2 * Margin);
        if (Card.MaxWidth > available) Card.MaxWidth = available;
        Card.Measure(new Windows.Foundation.Size(Card.MaxWidth, double.PositiveInfinity));
        var desired = Card.DesiredSize;
        // That measure ignored the window. Without a new one the content keeps the size it had in the old window.
        Card.InvalidateMeasure();
        if (desired.Width < 1 || desired.Height < 1) desired = new Windows.Foundation.Size(320, 64);
        // Room for a window frame, if there is one; without it the text wraps and clips.
        var width = (int)Math.Ceiling(desired.Width * scale) + Math.Max(0, AppWindow.Size.Width - AppWindow.ClientSize.Width);
        var height = (int)Math.Ceiling(desired.Height * scale) + Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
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
        _target = new RectInt32(Math.Clamp(x, left, Math.Max(left, right)), Math.Clamp(y, top, Math.Max(top, bottom)), width, height);
        MoveToTarget();
    }
}
