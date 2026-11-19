using FixErrorsAI.Native;
using FixErrorsAI.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace FixErrorsAI.Views;

internal enum ToastKind { Working, Success, Error, Info }

internal sealed record ToastButton(string Label, Action Click, bool Accent = false);

/// <summary>
/// The status message shown in the corner of the screen while an action runs.
/// It never takes the focus, so the app the user is typing in stays active and
/// the result can be pasted straight back into it.
/// </summary>
internal sealed partial class ToastWindow : Window
{
    private const double Margin = 20;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _timer = new();
    private IntPtr _anchor;
    private RectInt32 _placed;

    public ToastWindow()
    {
        InitializeComponent();
        _hwnd = Ui.Handle(this);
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
        };    }

    public void Dismiss()
    {
        _timer.Stop();
        AppWindow.Hide();
    }

    /// <param name="durationMs">How long to stay; 0 keeps the toast until it is replaced or dismissed.</param>
    public void Show(ToastKind kind, string message, int durationMs, params ToastButton[] buttons)
    {
        _timer.Stop();
        _anchor = Win32.GetForegroundWindow();
        Message.Text = message;
        Spinner.IsActive = kind == ToastKind.Working;
        Spinner.Visibility = kind == ToastKind.Working ? Visibility.Visible : Visibility.Collapsed;
        Icon.Visibility = kind == ToastKind.Working ? Visibility.Collapsed : Visibility.Visible;
        (Icon.Glyph, var brush) = kind switch
        {
            ToastKind.Success => ("", "SystemFillColorSuccessBrush"),
            ToastKind.Error => ("", "SystemFillColorCriticalBrush"),
            _ => ("", "TextFillColorSecondaryBrush")
        };
        Icon.Foreground = Ui.Brush(brush);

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
            _timer.Interval = TimeSpan.FromMilliseconds(durationMs);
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

    // Sized to its content and parked in the bottom-right corner of the monitor
    // the user is working on.
    private void Place()
    {
        var (work, monitorScale) = Win32.MonitorFor(_anchor);
        // The content is drawn at the window's own scale, which matches the target
        // monitor only once the window is on it; XamlRoot.Changed then re-places it.
        var scale = Root.XamlRoot?.RasterizationScale is > 0 and var own ? own : monitorScale;
        var available = Math.Max(240, (work.Right - work.Left) / scale - 2 * Margin);
        Root.MaxWidth = Math.Min(460, available);
        Root.Measure(new Windows.Foundation.Size(Root.MaxWidth, double.PositiveInfinity));
        var desired = Root.DesiredSize;
        if (desired.Width < 1 || desired.Height < 1) desired = new Windows.Foundation.Size(320, 48);
        // A borderless window still keeps a thin frame; without it the text wraps and clips.
        var width = (int)Math.Ceiling(desired.Width * scale) + 1 + Math.Max(0, AppWindow.Size.Width - AppWindow.ClientSize.Width);
        var height = (int)Math.Ceiling(desired.Height * scale) + 1 + Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        var edge = (int)(Margin * scale);
        var rect = new RectInt32(work.Right - width - edge, work.Bottom - height - edge, width, height);
        if (rect == _placed) return;
        _placed = rect;
        AppWindow.MoveAndResize(rect);
    }
}
