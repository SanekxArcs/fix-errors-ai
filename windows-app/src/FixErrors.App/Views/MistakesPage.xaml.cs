using System.Text.RegularExpressions;
using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FixErrorsAI.Views;

/// <summary>What gets corrected most often, learned locally from "Fix spelling &amp; grammar" edits.</summary>
internal sealed partial class MistakesPage : UserControl, IRefreshable
{
    private const int Shown = 50;
    private string _kind = "";
    private bool _summarizing;

    public MistakesPage()
    {
        InitializeComponent();
        App.Store.DataChanged += () => DispatcherQueue.TryEnqueue(() => { if (IsLoaded) Refresh(); });
    }

    public void Refresh()
    {
        var mistakes = App.Store.GetMistakes();
        Note.Text = mistakes.Analyzed > 0
            ? $"Learned from {Ui.Plural(mistakes.Analyzed, "“Fix spelling & grammar” edit")}. Stays on this device."
            : "Learned from your “Fix spelling & grammar” edits. Stays on this device.";
        RenderKinds(mistakes);

        var items = Learning.Top(mistakes, Shown, _kind);
        List.Children.Clear();
        if (items.Count == 0)
            List.Children.Add(HistoryPage.EmptyState("\uE82D", "No mistakes learned yet",
                "Run “Fix spelling & grammar” on your text. What gets corrected most often will show up here."));
        else
            foreach (var item in items) List.Children.Add(BuildItem(item));

        if (!_summarizing)
        {
            SummaryButton.IsEnabled = mistakes.Items.Count >= 3;
            ToolTipService.SetToolTip(SummaryButton, SummaryButton.IsEnabled ? null : "Needs at least 3 learned corrections");
        }
        ResetButton.IsEnabled = mistakes.Analyzed > 0 || items.Count > 0;
        RenderSummary(App.Store.GetMistakesSummary());
    }

    private void RenderKinds(Mistakes mistakes)
    {
        // Spacing fixes are counted but have no words to list, so no filter for them.
        var kinds = Learning.KindOrder
            .Where(kind => kind != "spacing" && mistakes.Totals.GetValueOrDefault(kind) > 0)
            .OrderByDescending(kind => mistakes.Totals[kind])
            .ToList();
        if (!kinds.Contains(_kind)) _kind = "";
        Kinds.Children.Clear();
        if (kinds.Count < 2) return;
        var chips = new List<(string Kind, string Label, int Count)> { ("", "All", kinds.Sum(kind => mistakes.Totals[kind])) };
        chips.AddRange(kinds.Select(kind => (kind, Learning.KindLabels[kind], mistakes.Totals[kind])));
        foreach (var (kind, label, count) in chips)
        {
            var chip = new ToggleButton
            {
                Content = $"{label}  {count:N0}",
                IsChecked = kind == _kind,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(10, 3, 10, 4)
            };
            chip.Click += (_, _) => { _kind = kind; Refresh(); };
            Kinds.Children.Add(chip);
        }
    }

    private static string OneLine(string? text) => Regex.Replace(text ?? "", @"\s+", " ");

    private static FrameworkElement BuildItem(MistakeItem item)
    {
        var panel = new StackPanel { Spacing = 4 };
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var change = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (item.From.Length == 0)
        {
            Ui.AppendMarked(change, "Add ", null);
            Ui.AppendMarked(change, item.To, false);
        }
        else if (item.To.Length == 0)
        {
            Ui.AppendMarked(change, "Remove ", null);
            Ui.AppendMarked(change, item.From, true);
        }
        else
        {
            Ui.AppendMarked(change, item.From, true);
            Ui.AppendMarked(change, "  →  ", null);
            Ui.AppendMarked(change, item.To, false);
        }
        head.Children.Add(change);

        var kind = new TextBlock
        {
            Text = Learning.KindLabels.GetValueOrDefault(item.Kind, item.Kind),
            Foreground = Ui.Brush("TextFillColorSecondaryBrush"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(kind, 1);
        head.Children.Add(kind);

        var count = new TextBlock { Text = "×" + item.Count, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
        ToolTipService.SetToolTip(count, $"Corrected {Ui.Plural(item.Count, "time")}");
        Grid.SetColumn(count, 2);
        head.Children.Add(count);
        panel.Children.Add(head);

        if (item.Example != null)
        {
            var example = new TextBlock
            {
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Ui.Brush("TextFillColorSecondaryBrush"),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
            };
            Ui.AppendMarked(example, "…" + OneLine(item.Example.Before), null);
            Ui.AppendMarked(example, OneLine(item.Example.Del), true);
            Ui.AppendMarked(example, OneLine(item.Example.Ins), false);
            Ui.AppendMarked(example, OneLine(item.Example.After) + "…", null);
            panel.Children.Add(example);
        }
        return new Border { Style = (Style)Application.Current.Resources["Card"], Padding = new Thickness(14, 10, 14, 10), Child = panel };
    }

    private void RenderSummary(MistakesSummary? summary)
    {
        SummaryText.Visibility = SummaryMeta.Visibility = summary != null ? Visibility.Visible : Visibility.Collapsed;
        if (!_summarizing) SummaryButton.Content = summary != null ? "Refresh summary" : "Explain my mistakes";
        if (summary == null) return;
        SummaryText.Text = summary.Text;
        SummaryMeta.Text = DateTimeOffset.TryParse(summary.At, out var date) ? $"Written {Ui.RelativeTime(date).ToLowerInvariant()}." : "";
    }

    private async void Summary_Click(object sender, RoutedEventArgs e)
    {
        _summarizing = true;
        SummaryButton.IsEnabled = false;
        SummaryButton.Content = "Asking the AI…";
        SummaryError.Visibility = Visibility.Collapsed;
        try
        {
            await App.Ai.SummarizeMistakesAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            SummaryError.Text = error.Message;
            SummaryError.Visibility = Visibility.Visible;
        }
        _summarizing = false;
        Refresh();
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Forget all learned mistakes?",
            Content = "Your edit history is kept.",
            PrimaryButtonText = "Reset mistakes",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) App.Store.ResetMistakes();
    }

    private async void Export_Click(object sender, RoutedEventArgs e) => Notice.Text = await HistoryPage.ExportAsync();
}
