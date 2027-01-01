using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace FixErrorsAI.Views;

internal sealed partial class HistoryPage : UserControl, IRefreshable
{
    // The history can hold hundreds of edits; build the cards a page at a time.
    private const int PageSize = 30;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private List<HistoryEntry> _history = [], _found = [];
    private int _shown;

    public HistoryPage()
    {
        InitializeComponent();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RenderList(); };
        App.Store.DataChanged += () => DispatcherQueue.TryEnqueue(() => { if (IsLoaded) Refresh(); });
    }

    public void Refresh()
    {
        _history = App.Store.GetHistory();
        var lifetime = App.Store.GetLifetimeStats();
        // All-time stats: what was folded in when entries aged out, plus what is still listed.
        StatCount.Text = (lifetime.Count + _history.Count).ToString("N0");
        StatTime.Text = Ui.Duration(lifetime.TotalTimeMs + _history.Sum(item => item.ResponseTimeMs));
        StatTokens.Text = (lifetime.TotalTokens + _history.Sum(item => item.Tokens?.Total ?? 0)).ToString("N0");
        ClearButton.IsEnabled = _history.Count > 0;
        SearchBox.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RenderList();
    }

    private void RenderList()
    {
        var query = SearchBox.Text.Trim();
        bool Has(string text) => text.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        _found = query.Length == 0 ? _history
            : _history.Where(item => Has(item.Original) || Has(item.Fixed) || Has(App.Store.Settings.ActionLabel(item.Action))).ToList();
        ListNote.Text = query.Length == 0
            ? $"Your last {Catalog.HistoryLimit} edits are kept, with the changes highlighted."
            : $"{Ui.Plural(_found.Count, "edit")} found.";

        List.Children.Clear();
        _shown = 0;
        if (_history.Count == 0)
        {
            MoreButton.Visibility = Visibility.Collapsed;
            List.Children.Add(EmptyState("\uE81C", "No edits yet", "Select text in any app and run an action to see it here."));
            return;
        }
        if (_found.Count == 0)
        {
            MoreButton.Visibility = Visibility.Collapsed;
            List.Children.Add(EmptyState("\uE721", "Nothing found", "Try a shorter word, or the name of an action."));
            return;
        }
        ShowMore();
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    internal static FrameworkElement EmptyState(string glyph, string title, string text)
    {
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(0, 40, 0, 40), HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 32, Margin = new Thickness(0, 0, 0, 8), Foreground = Ui.Brush("TextFillColorTertiaryBrush") });
        panel.Children.Add(new TextBlock { Text = title, HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Brush("TextFillColorSecondaryBrush") });
        return panel;
    }

    private void ShowMore()
    {
        foreach (var item in _found.Skip(_shown).Take(PageSize)) List.Children.Add(BuildItem(item));
        _shown = Math.Min(_shown + PageSize, _found.Count);
        MoreButton.Visibility = _shown < _found.Count ? Visibility.Visible : Visibility.Collapsed;
    }

    private static TextBlock ClampedText(string? brush)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = false };
        if (brush != null) block.Foreground = Ui.Brush(brush);
        return block;
    }

    private static FrameworkElement BuildItem(HistoryEntry item)
    {
        var panel = new StackPanel { Spacing = 8 };

        // Head: action badge, relative time, copy button.
        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var badge = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Brush("SubtleFillColorSecondaryBrush"),
            Child = new TextBlock { Text = App.Store.Settings.ActionLabel(item.Action), Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] }
        };
        head.Children.Add(badge);
        var time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Brush("TextFillColorSecondaryBrush"), Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        if (DateTimeOffset.TryParse(item.Timestamp, out var date))
        {
            time.Text = Ui.RelativeTime(date);
            ToolTipService.SetToolTip(time, date.ToLocalTime().ToString("f"));
        }
        Grid.SetColumn(time, 1);
        head.Children.Add(time);
        var copy = new Button { Content = "Copy result", Padding = new Thickness(10, 3, 10, 4) };
        copy.Click += async (_, _) =>
        {
            if (!Ui.Copy(item.Fixed.ReplaceLineEndings("\r\n"))) return;
            copy.Content = "Copied";
            await Task.Delay(1500);
            copy.Content = "Copy result";
        };
        Grid.SetColumn(copy, 2);
        head.Children.Add(copy);
        panel.Children.Add(head);

        // The two texts with the differences highlighted. A rewrite (tone change,
        // translation) has nothing in common to highlight and stays plain.
        var original = ClampedText("TextFillColorSecondaryBrush");
        var fixedText = ClampedText(null);
        var result = item.Original != item.Fixed ? Learning.ExtractCorrections(item.Original, item.Fixed) : null;
        if (result == null || result.Similarity < Learning.MinSimilarity)
        {
            original.Text = item.Original;
            fixedText.Text = item.Fixed;
        }
        else
        {
            Ui.FillDiff(original, result.Ops, DiffType.Del);
            Ui.FillDiff(fixedText, result.Ops, DiffType.Ins);
        }
        // Dictation has no "before" text.
        if (item.Original.Length > 0) panel.Children.Add(original);
        panel.Children.Add(fixedText);

        // Footer: compact meta plus the "Show more" toggle when the text is clamped.
        var footer = new Grid();
        var meta = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Brush("TextFillColorTertiaryBrush"), Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        var parts = new List<string> { $"{item.ResponseTimeMs / 1000.0:0.00} s" };
        if (item.VoiceEngine != null) parts.Insert(0, VoiceEngines.Get(item.VoiceEngine).Label);
        if (item.Tokens?.Total is { } total)
        {
            parts.Add($"{total:N0} tokens");
            if (item.Tokens is { Input: { } input, Output: { } output }) ToolTipService.SetToolTip(meta, $"{input:N0} in / {output:N0} out");
        }
        if (item.Applied == false)
        {
            parts.Add("Not applied, copy to paste");
            meta.Foreground = Ui.Brush("SystemFillColorCriticalBrush");
            if (!string.IsNullOrEmpty(item.ApplyError)) ToolTipService.SetToolTip(meta, item.ApplyError);
        }
        meta.Text = string.Join(" · ", parts);
        footer.Children.Add(meta);

        var expanded = false;
        var toggle = new HyperlinkButton { Content = "Show more", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(6, 2, 6, 2), Visibility = Visibility.Collapsed };
        void UpdateToggle() => toggle.Visibility = expanded || original.IsTextTrimmed || fixedText.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;
        original.IsTextTrimmedChanged += (_, _) => UpdateToggle();
        fixedText.IsTextTrimmedChanged += (_, _) => UpdateToggle();
        toggle.Click += (_, _) =>
        {
            expanded = !expanded;
            original.MaxLines = fixedText.MaxLines = expanded ? 0 : 3;
            original.IsTextSelectionEnabled = fixedText.IsTextSelectionEnabled = expanded;
            toggle.Content = expanded ? "Show less" : "Show more";
            UpdateToggle();
        };
        footer.Children.Add(toggle);
        panel.Children.Add(footer);

        return new Border { Style = (Style)Application.Current.Resources["Card"], Child = panel };
    }

    private void More_Click(object sender, RoutedEventArgs e) => ShowMore();

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Clear your history?",
            Content = "The edits listed here are removed. All-time totals and learned mistakes are kept.",
            PrimaryButtonText = "Clear history",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) App.Store.ClearHistory();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        string title, text;
        ImportButton.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Ui.Handle(App.Main!));
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            var result = await Task.Run(() => App.Store.Import(File.ReadAllText(file.Path)));
            title = result.Added > 0 ? $"{Ui.Plural(result.Added, "edit")} added" : "No new edits";
            text = result.Known > 0 ? $"{Ui.Plural(result.Known, "edit")} in this file had been added before."
                : result.Added > 0 ? "The totals and learned mistakes from the file are added too." : "The file has no edits that are not here yet.";
        }
        catch (Exception error)
        {
            (title, text) = ("Could not import", error.Message);
        }
        finally { ImportButton.IsEnabled = true; }
        await new ContentDialog { XamlRoot = XamlRoot, Title = title, Content = text, CloseButtonText = "OK" }.ShowAsync();
    }

    private async void Export_Click(object sender, RoutedEventArgs e) => Notice.Text = await ExportAsync();

    /// <summary>Saves history, totals and mistakes as one JSON file. Returns the message to show.</summary>
    internal static async Task<string> ExportAsync()
    {
        try
        {
            var now = DateTimeOffset.Now;
            var json = App.Store.BuildExport(App.Version, now, out var edits, out var mistakes);
            if (edits == 0 && mistakes == 0) return "Nothing to export yet.";
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = $"fix-errors-ai-export-{now:yyyy-MM-dd}" };
            picker.FileTypeChoices.Add("JSON", [".json"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Ui.Handle(App.Main!));
            var file = await picker.PickSaveFileAsync();
            if (file == null) return "";
            await File.WriteAllTextAsync(file.Path, json);
            return $"Exported {Ui.Plural(edits, "edit")} and {Ui.Plural(mistakes, "mistake")} to {file.Path}";
        }
        catch (Exception error)
        {
            return $"Could not export: {error.Message}";
        }
    }
}
