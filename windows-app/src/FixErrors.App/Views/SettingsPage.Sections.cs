using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace FixErrorsAI.Views;

// Settings is a list of sections; opening one shows it alone, with the way back in the title.
internal sealed partial class SettingsPage
{
    private sealed record Section(string Id, string Title, string Description, string Glyph, FrameworkElement Panel);

    private const string Home = "Settings";
    private IReadOnlyList<Section> _sections = [];
    private string _section = "";

    private void BuildSections()
    {
        _sections =
        [
            new("provider", "AI provider", "Gemini or LM Studio, API key, model, fallback, budgets", "\uE99A", Section_provider),
            new("general", "General", "Selecting text, keyboard layout, starting with Windows, apps where it stays off", "\uE713", Section_general),
            new("shortcuts", "Keyboard shortcuts", "Change the keys, or give each action its own", "\uE765", Section_shortcuts),
            new("notifications", "Notifications", "Where the result message shows, its style, size and time", "\uEA8F", Section_notifications),
            new("appearance", "Appearance", "Theme, light or dark", "\uE771", Section_appearance),
            new("voice", "Voice input (beta)", "Speak instead of typing", "\uE720", Section_voice),
            new("about", "About", "Version, links and your data", "\uE946", Section_about),
        ];
        foreach (var section in _sections)
        {
            var button = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(16, 14, 16, 14), Background = Ui.Brush("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = Ui.Brush("CardStrokeColorDefaultBrush")
            };
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new FontIcon { Glyph = section.Glyph, FontSize = 20 });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = section.Title });
            text.Children.Add(new TextBlock
            {
                Text = section.Description, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Brush("TextFillColorSecondaryBrush"),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            var chevron = new FontIcon { Glyph = "\uE974", FontSize = 12 };
            Grid.SetColumn(chevron, 2);
            grid.Children.Add(chevron);
            button.Content = grid;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, section.Title);
            button.Click += (_, _) => OpenSection(section.Id);
            SectionList.Children.Add(button);
        }
        foreach (var panel in _sections.Select(section => section.Panel).Append(SectionList))
            ((Panel)panel).Transitions = [new EntranceThemeTransition { FromVerticalOffset = 24 }];
    }

    /// <summary>Shows one section, or the list of them for an unknown or empty id.</summary>
    public void OpenSection(string id)
    {
        var open = _sections.FirstOrDefault(section => section.Id == id);
        var left = _sections.ToList().FindIndex(section => section.Id == _section);
        _section = open?.Id ?? "";
        // The focused row is about to be hidden. Without a new place the focus jumps to "Compose" in the menu,
        // and the next Space or Enter leaves Settings. The page itself is neutral: focusing the first control
        // could start recording a shortcut.
        if (open != null) Scroller.Focus(FocusState.Programmatic);
        foreach (var section in _sections) section.Panel.Visibility = section == open ? Visibility.Visible : Visibility.Collapsed;
        SectionList.Visibility = open == null ? Visibility.Visible : Visibility.Collapsed;
        Crumbs.ItemsSource = open == null ? new[] { Home } : new[] { Home, open.Title };
        Scroller.ChangeView(null, 0, null, true);
        if (open?.Id == "provider") RenderLimits();
        if (open == null && left >= 0)
        {
            SectionList.UpdateLayout();
            ((Control)SectionList.Children[left]).Focus(FocusState.Programmatic);
        }
    }

    private void Crumbs_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0) OpenSection("");
    }

    private AppRelease? _update;

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_update != null)
        {
            OpenInShell(_update.PageUrl);
            return;
        }
        UpdateButton.IsEnabled = false;
        UpdateRow.Description = "Checking…";
        try
        {
            _update = await Updates.CheckAsync(App.Version, CancellationToken.None);
            UpdateRow.Description = _update == null
                ? $"You have the newest version, {App.Version}"
                : $"Version {_update.Version} is available. Quit the app from the tray, then replace its folder with the new one";
            if (_update != null) UpdateButton.Content = "Open download page";
        }
        catch (Exception error)
        {
            App.Log(error);
            // Our own messages say what GitHub answered; without a status there was no connection.
            UpdateRow.Description = error is HttpRequestException { InnerException: null } ? error.Message : "Could not reach GitHub. Check your connection.";
        }
        UpdateButton.IsEnabled = true;
    }

    private static void OpenInShell(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception error) { App.Log(error); }
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) => OpenInShell(App.Store.Directory);
}
