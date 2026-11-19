using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FixErrorsAI.Views;

/// <summary>Paste text, run an action, copy the result. Works without any other app.</summary>
internal sealed partial class ComposePage : UserControl, IRefreshable
{
    private CancellationTokenSource? _cancel;

    public ComposePage()
    {
        InitializeComponent();
        Ui.FillActions(ActionBox, includeReplyAssist: true);
    }

    // The action list is the user's own and may have changed on the Prompts page.
    public void Refresh() => Ui.FillActions(ActionBox, includeReplyAssist: true);

    private void ActionBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ContextBox.Visibility = Ui.TagOf(ActionBox) == Catalog.ReplyAssist ? Visibility.Visible : Visibility.Collapsed;

    private void SetRunning(bool running)
    {
        RunButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = Spinner.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        Spinner.IsActive = running;
        ActionBox.IsEnabled = !running;
    }

    private async Task RunAsync(RetryOverride? retry = null)
    {
        if (_cancel != null) return;
        var text = InputBox.Text.ReplaceLineEndings("\n");
        var action = Ui.TagOf(ActionBox);
        var context = action == Catalog.ReplyAssist ? ContextBox.Text.ReplaceLineEndings("\n").Trim() : "";
        ErrorBar.IsOpen = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Enter some text first.";
            InputBox.Focus(FocusState.Programmatic);
            return;
        }
        var cancel = _cancel = new CancellationTokenSource();
        SetRunning(true);
        StatusText.Text = action == Catalog.Translit ? "" : $"Waiting for {(retry == null ? App.Ai.PrimaryTarget().DisplayName : retry.Provider == "lmstudio" ? "LM Studio" : "Gemini")}…";
        try
        {
            var run = await App.Runner.RunTextAsync(text, action, context, retry, cancel.Token);
            OutputBox.Text = run.Text;
            App.Runner.Record(text, run.Text, action, run, applied: null);
            StatusText.Text = action == Catalog.FixGrammar
                ? Learning.FixSummaryMessage(text, AiService.MatchEdgeWhitespace(text, run.Text))
                : "Done!";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception error)
        {
            StatusText.Text = "";
            ShowError(error);
        }
        finally
        {
            _cancel = null;
            cancel.Dispose();
            SetRunning(false);
        }
    }

    // After an overload or a timeout, offer the other models right next to the message.
    private void ShowError(Exception error)
    {
        ErrorBar.Message = error.Message;
        var retryable = AiService.IsRetryable(error);
        RetryButton.Visibility = retryable ? Visibility.Visible : Visibility.Collapsed;
        if (retryable)
        {
            var menu = new MenuFlyout();
            foreach (var (choice, label) in App.Ai.RetryChoices())
            {
                var item = new MenuFlyoutItem { Text = label };
                item.Click += (_, _) => _ = RunAsync(choice);
                menu.Items.Add(item);
            }
            RetryButton.Flyout = menu;
        }
        ErrorBar.IsOpen = true;
    }

    private void Run_Click(object sender, RoutedEventArgs e) => _ = RunAsync();
    private void Cancel_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void Run_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _ = RunAsync();
    }

    private void OutputBox_TextChanged(object sender, TextChangedEventArgs e) =>
        CopyButton.IsEnabled = !string.IsNullOrEmpty(OutputBox.Text);

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!Ui.Copy(OutputBox.Text.ReplaceLineEndings("\r\n"))) return;
        CopyButton.Content = "Copied";
        await Task.Delay(1500);
        CopyButton.Content = "Copy result";
    }
}
