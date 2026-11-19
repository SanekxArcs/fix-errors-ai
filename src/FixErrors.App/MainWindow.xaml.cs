using FixErrorsAI.Services;
using FixErrorsAI.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FixErrorsAI;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly DispatcherTimer _savedTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        Look.ApplyToWindow(this);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        // The caption buttons follow Windows, not the app's own light or dark setting.
        var caption = Look.IsDark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor = caption;
        AppWindow.TitleBar.ButtonHoverForegroundColor = caption;
        AppWindow.TitleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(Look.IsDark ? (byte)0x22 : (byte)0x14, caption.R, caption.G, caption.B);
        AppWindow.SetIcon(Ui.IconPath);
        VersionText.Text = "v" + App.Version;
        Ui.SizeAndCenter(this, 1040, 760);

        // Closing the window keeps the app (and its shortcuts) alive in the tray.
        AppWindow.Closing += (_, args) =>
        {
            if (App.Quitting) return;
            args.Cancel = true;
            AppWindow.Hide();
        };
        _savedTimer.Tick += (_, _) => { _savedTimer.Stop(); SavedIndicator.Visibility = Visibility.Collapsed; };
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    /// <summary>Stands in for Save buttons: every change is written at once and confirmed here.</summary>
    internal void FlashSaved()
    {
        SavedIndicator.Visibility = Visibility.Visible;
        _savedTimer.Stop();
        _savedTimer.Start();
    }

    internal void Navigate(string tag)
    {
        if (tag == "settings") { Nav.SelectedItem = Nav.SettingsItem; return; }
        foreach (var item in Nav.MenuItems)
        {
            if (item is NavigationViewItem { Tag: string value } && value == tag) { Nav.SelectedItem = item; return; }
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "compose";
        if (!_pages.TryGetValue(tag, out var page))
        {
            page = tag switch
            {
                "history" => new HistoryPage(),
                "mistakes" => new MistakesPage(),
                "prompts" => new PromptsPage(),
                "settings" => new SettingsPage(),
                _ => new ComposePage()
            };
            _pages[tag] = page;
        }
        PageHost.Content = page;
        (page as IRefreshable)?.Refresh();
    }
}

/// <summary>A page that reloads its data each time it is shown.</summary>
internal interface IRefreshable
{
    void Refresh();
}
