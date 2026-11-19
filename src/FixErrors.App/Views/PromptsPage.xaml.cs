using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

/// <summary>The instruction sent to the AI for each action. Only customised prompts are stored.</summary>
internal sealed partial class PromptsPage : UserControl, IRefreshable
{
    private sealed record Editor(string Id, TextBox Box, FrameworkElement Badge, Button Reset, TextBlock Note);

    private readonly List<Editor> _editors = [];
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _loading;

    public PromptsPage()
    {
        InitializeComponent();
        _saveTimer.Tick += (_, _) => Save();
        // Leaving the page must not lose the last keystrokes.
        Unloaded += (_, _) => { if (_saveTimer.IsEnabled) Save(); };
        Build();
    }

    private static string Default(string id) => Catalog.DefaultPrompts[id] ?? "";

    private static string Normalize(string text) => text.ReplaceLineEndings("\n").Trim();

    // Empty means "use the default" (it is restored when the field loses focus),
    // so it never counts as a customisation and is never stored.
    private static bool IsCustom(string id, string value)
    {
        var text = Normalize(value);
        return text.Length > 0 && text != Normalize(Default(id));
    }

    private void Build()
    {
        foreach (var action in Catalog.Actions)
        {
            if (Catalog.NoPromptActions.TryGetValue(action.Id, out var note))
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(new TextBlock { Text = action.Label, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                row.Children.Add(new TextBlock { Text = note, Style = (Style)Application.Current.Resources["Muted"] });
                NoPromptList.Children.Add(new Border { Style = (Style)Application.Current.Resources["Card"], Padding = new Thickness(14, 10, 14, 10), Child = row });
                continue;
            }

            var id = action.Id;
            var head = new Grid { ColumnSpacing = 10 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = action.Label, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });

            var badge = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center,
                Background = Ui.Brush("SubtleFillColorSecondaryBrush"), Visibility = Visibility.Collapsed,
                Child = new TextBlock { Text = "Customized", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] }
            };
            Grid.SetColumn(badge, 1);
            head.Children.Add(badge);

            var note2 = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["Muted"] };
            Grid.SetColumn(note2, 2);
            head.Children.Add(note2);

            var reset = new Button { Content = "Reset", Padding = new Thickness(10, 3, 10, 4), Visibility = Visibility.Collapsed };
            ToolTipService.SetToolTip(reset, $"Reset {action.Label} to default");
            Grid.SetColumn(reset, 3);
            head.Children.Add(reset);

            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false, MaxHeight = 220 };
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            var editor = new Editor(id, box, badge, reset, note2);
            _editors.Add(editor);

            box.TextChanged += (_, _) =>
            {
                if (_loading) return;
                UpdateState(editor);
                _saveTimer.Stop();
                _saveTimer.Start();
            };
            box.LostFocus += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(box.Text))
                {
                    box.Text = Default(id);
                    ShowNote(editor, "Empty prompt restored to default.");
                }
                if (_saveTimer.IsEnabled) Save();
            };
            reset.Click += (_, _) =>
            {
                box.Text = Default(id);
                Save();
                box.Focus(FocusState.Programmatic);
                ShowNote(editor, "Restored to default.");
            };

            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(head);
            panel.Children.Add(box);
            List.Children.Add(new Border { Style = (Style)Application.Current.Resources["Card"], Child = panel });
        }
    }

    public void Refresh()
    {
        if (_saveTimer.IsEnabled) Save();
        _loading = true;
        foreach (var editor in _editors)
        {
            editor.Box.Text = App.Store.Settings.CustomPrompts.GetValueOrDefault(editor.Id) is { Length: > 0 } custom ? custom : Default(editor.Id);
            UpdateState(editor, summary: false);
        }
        _loading = false;
        UpdateSummary();
    }

    private void UpdateState(Editor editor, bool summary = true)
    {
        var custom = IsCustom(editor.Id, editor.Box.Text);
        editor.Badge.Visibility = editor.Reset.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (summary) UpdateSummary();
    }

    private void UpdateSummary()
    {
        var count = _editors.Count(editor => IsCustom(editor.Id, editor.Box.Text));
        ResetAllButton.IsEnabled = count > 0;
        CustomStatus.Text = count == 0 ? "All prompts use defaults" : Ui.Plural(count, "customized prompt");
    }

    private static async void ShowNote(Editor editor, string text)
    {
        editor.Note.Text = text;
        await Task.Delay(3000);
        if (editor.Note.Text == text) editor.Note.Text = "";
    }

    private void Save()
    {
        _saveTimer.Stop();
        var prompts = App.Store.Settings.CustomPrompts;
        foreach (var editor in _editors)
        {
            if (IsCustom(editor.Id, editor.Box.Text)) prompts[editor.Id] = Normalize(editor.Box.Text);
            else prompts.Remove(editor.Id);
        }
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
    }

    private async void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Reset all prompts to defaults?",
            Content = "Your custom prompts will be lost.",
            PrimaryButtonText = "Reset all prompts",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _saveTimer.Stop();
        App.Store.Settings.CustomPrompts.Clear();
        App.Store.SaveSettings();
        Refresh();
        App.Main?.FlashSaved();
    }
}
