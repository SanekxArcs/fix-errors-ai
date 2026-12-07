using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FixErrorsAI.Views;

/// <summary>
/// Review before applying: shows the selected text and an editable result, and
/// only touches the other app once the user confirms.
/// </summary>
internal sealed partial class ReviewWindow : Window
{
    private readonly ActionRunner _runner;
    private readonly Captured _captured;
    private readonly bool _canReplace;
    private CancellationTokenSource? _cancel;
    private TextRun? _lastRun;
    private string _lastOriginal = "";
    private string _lastAction = Catalog.FixGrammar;
    private bool _processing, _loading = true, _closed;

    public ReviewWindow(ActionRunner runner, Captured captured, string action)
    {
        InitializeComponent();
        _runner = runner;
        _captured = captured;
        // Text can only be put back when it came from another app's selection.
        _canReplace = captured.HasText && !Native.Win32.IsOwnWindow(captured.Target);
        Ui.MakeToolWindow(this, "Review text");
        Ui.SizeAndCenter(this, 480, 640, captured.Target);
        Ui.FillActions(ActionBox, includeReplyAssist: false);
        // A deleted action is not in the list, but a result made with it can still be reviewed here.
        if (!ActionBox.Items.OfType<ComboBoxItem>().Any(item => (string)item.Tag == action))
            ActionBox.Items.Add(Ui.Item(App.Store.Settings.ActionLabel(action), action));
        Ui.Select(ActionBox, action);
        SourceBox.Text = captured.Text;
        Description.Text = _canReplace
            ? "Refine, review, then apply it to the app you came from."
            : "Refine, review, then copy the result.";
        DoneButton.Content = _canReplace ? "Apply & copy" : "Done & copy";
        Closed += (_, _) => { _closed = true; _cancel?.Cancel(); };
        _loading = false;
        UpdateCounts();
        if (captured.HasText) _ = RunAsync();
        else SourceBox.Loaded += (_, _) => SourceBox.Focus(FocusState.Programmatic);
    }

    private void UpdateCounts()
    {
        SourceCount.Text = Ui.Plural(SourceBox.Text.Length, "character");
        ResultCount.Text = Ui.Plural(ResultBox.Text.Length, "character");
        DoneButton.IsEnabled = !_processing && _lastRun != null && !string.IsNullOrWhiteSpace(ResultBox.Text);
    }

    private void SetBadge(string text, string? brush = null)
    {
        BadgeText.Text = text;
        BadgeText.Foreground = Ui.Brush(brush ?? "TextFillColorSecondaryBrush");
        BadgeBorder.BorderBrush = Ui.Brush(brush ?? "ControlStrokeColorDefaultBrush");
    }

    private void SetStatus(string message, string? brush = null)
    {
        Status.Text = message;
        Status.Foreground = Ui.Brush(brush ?? "TextFillColorSecondaryBrush");
    }

    private async Task RunAsync()
    {
        if (string.IsNullOrWhiteSpace(SourceBox.Text))
        {
            SetStatus("Add or paste some text above to begin.", "SystemFillColorCriticalBrush");
            SourceBox.Focus(FocusState.Programmatic);
            return;
        }
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        var source = SourceBox.Text.ReplaceLineEndings("\n");
        var action = Ui.TagOf(ActionBox);
        _processing = true;
        _lastRun = null;
        SourceBox.IsEnabled = ActionBox.IsEnabled = RegenerateButton.IsEnabled = false;
        RegenerateButton.Content = "Working…";
        SetBadge("Processing");
        SetStatus("Working on your text…");
        UpdateCounts();
        try
        {
            var run = await _runner.RunTextAsync(source, action, "", null, cancel.Token);
            if (_closed) return;
            ResultBox.Text = run.Text;
            _lastRun = run;
            _lastOriginal = source;
            _lastAction = action;
            SetBadge("Editable", "SystemFillColorSuccessBrush");
            SetStatus(_canReplace ? "Ready. Make any final changes, then apply it." : "Ready. Make any final changes, then copy it.", "SystemFillColorSuccessBrush");
            ResultBox.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(_cancel, cancel)) { SetBadge("Ready"); SetStatus("Processing cancelled."); }
        }
        catch (Exception error)
        {
            if (_closed) return;
            SetBadge("Try again", "SystemFillColorCriticalBrush");
            SetStatus(error.Message, "SystemFillColorCriticalBrush");
        }
        finally
        {
            if (!_closed && ReferenceEquals(_cancel, cancel))
            {
                _processing = false;
                SourceBox.IsEnabled = ActionBox.IsEnabled = RegenerateButton.IsEnabled = true;
                RegenerateButton.Content = "Regenerate";
                UpdateCounts();
            }
        }
    }

    private async Task ApplyAsync()
    {
        if (_processing || _lastRun == null || string.IsNullOrWhiteSpace(ResultBox.Text)) return;
        var text = ResultBox.Text.ReplaceLineEndings("\n");
        DoneButton.IsEnabled = false;
        DoneButton.Content = "Applying…";
        string? applyError = null;
        if (_canReplace)
        {
            var pasted = AiService.MatchEdgeWhitespace(_captured.Text, text).ReplaceLineEndings("\r\n");
            AppWindow.Hide();
            applyError = await SelectionService.FocusAsync(_captured.Target)
                ? (await SelectionService.PasteAsync(_captured.Target, pasted, keepOnClipboard: true)).Error
                : "the window you started in is no longer available.";
        }
        if (!_canReplace || applyError != null) Ui.Copy(text.ReplaceLineEndings("\r\n"));
        _runner.Record(_lastOriginal, text, _lastAction, _lastRun, _canReplace ? applyError == null : null, applyError);
        if (applyError != null)
        {
            // The window comes back so the user can see why and still has the text.
            Ui.BringToFront(this);
            SetBadge("Copied", "SystemFillColorCautionBrush");
            SetStatus($"Not applied: {applyError} The result is on your clipboard; paste it where you need it.", "SystemFillColorCriticalBrush");
            DoneButton.Content = "Apply & copy";
            DoneButton.IsEnabled = true;
            return;
        }
        if (_canReplace) { Close(); return; }
        SetBadge("Copied", "SystemFillColorSuccessBrush");
        SetStatus("Copied to your clipboard. Paste it where you need it.", "SystemFillColorSuccessBrush");
        await Task.Delay(700);
        if (!_closed) Close();
    }

    private void Text_TextChanged(object sender, TextChangedEventArgs e) { if (!_loading) UpdateCounts(); }

    private void ActionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && !string.IsNullOrWhiteSpace(SourceBox.Text)) _ = RunAsync();
    }

    private void Regenerate_Click(object sender, RoutedEventArgs e) => _ = RunAsync();
    private void Done_Click(object sender, RoutedEventArgs e) => _ = ApplyAsync();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Apply_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _ = ApplyAsync();
    }

    private void Close_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }
}
