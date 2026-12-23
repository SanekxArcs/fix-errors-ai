using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

/// <summary>
/// The list of actions in the menus. Each one is a name and the instruction sent
/// to the AI; any of them can be renamed, rewritten, moved or deleted, and new
/// ones added.
/// </summary>
internal sealed partial class PromptsPage : UserControl, IRefreshable
{
    private sealed record Row(ActionDef Action, TextBlock Name, TextBlock Preview, FrameworkElement Tag, TextBlock TagText, Button Reset);

    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly List<Row> _rows = [];
    private readonly HashSet<string> _open = [];
    private List<ActionDef> _actions = [];
    private bool _loading;

    public PromptsPage()
    {
        InitializeComponent();
        _saveTimer.Tick += (_, _) => Save();
        // Leaving the page must not lose the last keystrokes.
        Unloaded += (_, _) => { if (_saveTimer.IsEnabled) Save(); };
    }

    private static Style Resource(string key) => (Style)Application.Current.Resources[key];

    private static bool IsEdited(ActionDef action) =>
        Catalog.DefaultAction(action.Id) is { } original &&
        (action.Label.Trim() != original.Label || Normalize(action.Prompt) != Normalize(original.Prompt));

    private static string Normalize(string text) => text.ReplaceLineEndings("\n").Trim();

    private static string NewId() => $"custom_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

    public void Refresh()
    {
        if (_saveTimer.IsEnabled) Save();
        _loading = true;
        KeepWordsBox.Text = App.Store.Settings.KeepWords.ReplaceLineEndings("\r");
        _loading = false;
        _actions = App.Store.Settings.ActionList()
            .Select(action => new ActionDef { Id = action.Id, Label = action.Label, Prompt = action.Prompt }).ToList();
        Build();
    }

    private void KeepWords_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        App.Store.Settings.KeepWords = Normalize(KeepWordsBox.Text);
        SaveSoon();
    }

    // ── Saving ──────────────────────────────────────────────────────────────

    private void Save()
    {
        _saveTimer.Stop();
        var settings = App.Store.Settings;
        // Editing only the words to keep leaves an untouched default list on the defaults.
        if (settings.Actions != null || _actions.Count != Catalog.Actions.Count || _actions.Any(IsEdited) || !_actions.Select(action => action.Id).SequenceEqual(Catalog.Actions.Select(action => action.Id)))
            settings.Actions = _actions.Select(action => new ActionDef { Id = action.Id, Label = action.Label.Trim(), Prompt = Normalize(action.Prompt) }).ToList();
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
    }

    private void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // A changed list also changes which per-action shortcuts exist.
    private void SaveList()
    {
        Save();
        App.ApplyHotkeys();
        Build();
    }

    // ── The list ────────────────────────────────────────────────────────────

    private void Build()
    {
        List.Children.Clear();
        _rows.Clear();
        for (var index = 0; index < _actions.Count; index++) List.Children.Add(BuildCard(_actions[index], index));
        if (_actions.Count == 0)
            List.Children.Add(HistoryPage.EmptyState("\uE8FD", "No actions", "Add a prompt above, or restore the default ones below."));
        UpdateSummary();
    }

    private static Button IconButton(string glyph, string tip, bool enabled = true)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
            Padding = new Thickness(8, 6, 8, 6), IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Bottom
        };
        ToolTipService.SetToolTip(button, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    private FrameworkElement BuildCard(ActionDef action, int index)
    {
        var head = new Grid { ColumnSpacing = 6 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 3; i++) head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBox { Header = "Name", Text = action.Label, PlaceholderText = "Untitled action", IsSpellCheckEnabled = false };
        head.Children.Add(name);

        var up = IconButton("", "Move up", index > 0);
        up.Click += (_, _) => Move(index, index - 1);
        Grid.SetColumn(up, 1);
        head.Children.Add(up);
        var down = IconButton("", "Move down", index < _actions.Count - 1);
        down.Click += (_, _) => Move(index, index + 1);
        Grid.SetColumn(down, 2);
        head.Children.Add(down);
        var delete = IconButton("", "Delete");
        delete.Click += (_, _) => _ = DeleteAsync(action);
        Grid.SetColumn(delete, 3);
        head.Children.Add(delete);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(head);

        TextBox? prompt = null;
        if (Catalog.HasPrompt(action.Id))
        {
            prompt = new TextBox
            {
                Header = "Prompt", Text = action.Prompt, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                IsSpellCheckEnabled = false, MaxHeight = 220, PlaceholderText = "What should the AI do with the text?"
            };
            ScrollViewer.SetVerticalScrollBarVisibility(prompt, ScrollBarVisibility.Auto);
            panel.Children.Add(prompt);
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = Catalog.NoPromptActions[action.Id], TextWrapping = TextWrapping.Wrap, Style = Resource("Muted") });
        }
        if (action.Id == Catalog.FixGrammar)
            panel.Children.Add(new TextBlock { Text = "Also what the main fix shortcuts run.", Style = Resource("Muted") });

        var tagText = new TextBlock { Style = Resource("CaptionTextBlockStyle") };
        var tag = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Brush("SubtleFillColorSecondaryBrush"), Child = tagText
        };
        var reset = new Button { Content = "Reset", Padding = new Thickness(10, 3, 10, 4) };
        ToolTipService.SetToolTip(reset, "Back to the original name and prompt");
        panel.Children.Add(reset);

        // Closed, a row shows the name and the start of the prompt.
        var header = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 12, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleText = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var preview = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, MaxLines = 1,
            Foreground = Ui.Brush("TextFillColorSecondaryBrush"), Style = Resource("CaptionTextBlockStyle")
        };
        var titles = new StackPanel();
        titles.Children.Add(titleText);
        titles.Children.Add(preview);
        header.Children.Add(titles);
        Grid.SetColumn(tag, 1);
        header.Children.Add(tag);

        var row = new Row(action, titleText, preview, tag, tagText, reset);
        _rows.Add(row);
        UpdateRow(row);

        name.TextChanged += (_, _) => { action.Label = name.Text; UpdateRow(row); UpdateSummary(); SaveSoon(); };
        if (prompt != null)
        {
            var box = prompt;
            box.TextChanged += (_, _) => { action.Prompt = box.Text; UpdateRow(row); UpdateSummary(); SaveSoon(); };
        }
        reset.Click += (_, _) =>
        {
            if (Catalog.DefaultAction(action.Id) is not { } original) return;
            action.Label = original.Label;
            action.Prompt = original.Prompt;
            SaveList();
        };
        var expander = new Expander
        {
            Header = header, Content = panel, IsExpanded = _open.Contains(action.Id),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(expander, App.Store.Settings.ActionLabel(action.Id));
        expander.Expanding += (_, _) => _open.Add(action.Id);
        expander.Collapsed += (_, _) => _open.Remove(action.Id);
        return expander;
    }

    private static void UpdateRow(Row row)
    {
        row.Name.Text = string.IsNullOrWhiteSpace(row.Action.Label) ? "Untitled action" : row.Action.Label;
        row.Preview.Text = Catalog.HasPrompt(row.Action.Id) ? Normalize(row.Action.Prompt).Replace('\n', ' ') : Catalog.NoPromptActions[row.Action.Id];
        var builtIn = Catalog.IsBuiltIn(row.Action.Id);
        var edited = builtIn && IsEdited(row.Action);
        row.TagText.Text = builtIn ? "Edited" : "Yours";
        row.Reset.Visibility = edited ? Visibility.Visible : Visibility.Collapsed;
        row.Tag.Visibility = !builtIn || edited ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSummary()
    {
        var missing = Catalog.Actions.Count(original => _actions.All(action => action.Id != original.Id));
        CountText.Text = Ui.Plural(_actions.Count, "action") + (missing > 0 ? $" · {missing} default one{(missing == 1 ? "" : "s")} deleted" : "");
        RestoreButton.IsEnabled = missing > 0 || _actions.Any(IsEdited);
    }

    private void Move(int from, int to)
    {
        if (to < 0 || to >= _actions.Count) return;
        var action = _actions[from];
        _actions.RemoveAt(from);
        _actions.Insert(to, action);
        SaveList();
    }

    // ── Dialogs ─────────────────────────────────────────────────────────────

    private async Task DeleteAsync(ActionDef action)
    {
        var name = string.IsNullOrWhiteSpace(action.Label) ? "Untitled action" : action.Label.Trim();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete “{name}”?",
            Content = Catalog.IsBuiltIn(action.Id)
                ? "It leaves the menus. “Restore defaults” brings it back."
                : "It leaves the menus and its prompt is deleted for good.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _actions.Remove(action);
        // Its own shortcut goes with it.
        App.Store.Settings.Hotkeys.Remove(Catalog.ActionHotkeyPrefix + action.Id);
        SaveList();
    }

    private async Task<(string Name, string Prompt)?> AskAsync(string title, string nameLabel, string namePlaceholder, bool withPrompt)
    {
        var name = new TextBox { Header = nameLabel, PlaceholderText = namePlaceholder };
        var prompt = new TextBox
        {
            Header = "Prompt", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 110, MaxHeight = 220,
            PlaceholderText = "What should the AI do with the text? End with “Only return the result.”"
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(name);
        if (withPrompt)
        {
            panel.Children.Add(prompt);
            panel.Children.Add(new TextBlock { Text = "Your text is added after the prompt when the action runs.", TextWrapping = TextWrapping.Wrap, Style = Resource("Muted") });
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = title, Content = panel,
            PrimaryButtonText = "Add", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };
        void Check() => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length > 0 && (!withPrompt || prompt.Text.Trim().Length > 0);
        name.TextChanged += (_, _) => Check();
        prompt.TextChanged += (_, _) => Check();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        return (name.Text.Trim(), prompt.Text.Trim());
    }

    private async void AddPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (await AskAsync("Add a prompt", "Name", "e.g. Explain like I'm five", withPrompt: true) is not { } added) return;
        _actions.Add(new ActionDef { Id = NewId(), Label = added.Name, Prompt = added.Prompt });
        SaveList();
    }

    private async void AddTranslation_Click(object sender, RoutedEventArgs e)
    {
        if (await AskAsync("Add a translation", "Language", "e.g. German, Spanish (Mexico)", withPrompt: false) is not { } added) return;
        // Next to the other translations when there are any.
        var after = _actions.FindLastIndex(action => action.Label.StartsWith("Translate", StringComparison.Ordinal));
        var action = new ActionDef { Id = NewId(), Label = $"Translate → {added.Name}", Prompt = Catalog.TranslatePrompt(added.Name) };
        _actions.Insert(after >= 0 ? after + 1 : _actions.Count, action);
        SaveList();
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Restore the default actions?",
            Content = "Deleted default actions come back and edited ones return to their original name and prompt. The actions you added stay.",
            PrimaryButtonText = "Restore",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _actions = [.. Catalog.DefaultActions(), .. _actions.Where(action => !Catalog.IsBuiltIn(action.Id))];
        SaveList();
    }
}
