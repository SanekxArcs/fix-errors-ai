using System.Diagnostics;
using FixErrors.Core;
using FixErrorsAI.Native;
using FixErrorsAI.Views;
using Microsoft.UI.Xaml;

namespace FixErrorsAI.Services;

/// <summary>The result of running an action on a piece of text, before it is put anywhere.</summary>
internal sealed record TextRun(string Text, TokenUsage? Tokens, long ResponseTimeMs);

/// <summary>
/// Runs actions on the selection of whatever app is in front: capture the text,
/// ask the AI, paste the answer back, record the edit and report what happened.
/// The desktop counterpart of the extension's background worker.
/// </summary>
internal sealed partial class ActionRunner(AppStore store, AiService ai, HostWindow host)
{
    private const int RetryWindowMs = 15000;

    private sealed class Job
    {
        public CancellationTokenSource Cancel { get; } = new();
        public bool Superseded { get; set; }
        public bool Voice { get; init; }
    }

    private sealed record PendingRetry(Captured Captured, string Action, string Context);

    private Job? _job;
    private PendingRetry? _retry;
    private ToastWindow? _toast;
    private ReviewWindow? _review;
    private ReplyAssistWindow? _replyAssist;

    private ToastWindow Toast => _toast ??= new ToastWindow();

    public void CancelActive()
    {
        if (CancelRecording()) return;
        _job?.Cancel.Cancel();
    }

    /// <summary>A new change replaces an unfinished request, so its answer is not pasted next to it; the old one stays quiet.</summary>
    private void SupersedeJob()
    {
        if (_job is not { } job) return;
        _job = null;
        host.SetCancelHotkey(false);
        job.Superseded = true;
        job.Cancel.Cancel();
    }

    // ── Shortcuts ───────────────────────────────────────────────────────────

    public async Task HandleHotkeyAsync(string id)
    {
        try
        {
            var settings = store.Settings;
            switch (id)
            {
                case Catalog.HotkeyToggleWindow:
                    App.ToggleMainWindow();
                    break;
                case Catalog.HotkeyFixGrammar:
                    await RunOnSelectionAsync(Catalog.FixGrammar, settings.AutoSelectAll);
                    break;
                case Catalog.HotkeyFixSelected:
                    // Always use only the manually selected text, ignoring the auto-select setting.
                    await RunOnSelectionAsync(Catalog.FixGrammar, false);
                    break;
                case Catalog.HotkeyTranslit:
                    await RunOnSelectionAsync(Catalog.Translit, false);
                    break;
                case Catalog.HotkeyUndo:
                    await UndoLastAsync();
                    break;
                case Catalog.HotkeyReplyAssist:
                    await RunOnSelectionAsync(Catalog.ReplyAssist, false);
                    break;
                case Catalog.HotkeyReview:
                    OpenReview(await SelectionService.CaptureAsync(false), Catalog.FixGrammar);
                    break;
                case Catalog.HotkeyActionMenu:
                    await ShowActionMenuAsync();
                    break;
                default:
                    if (id.StartsWith(Catalog.ActionHotkeyPrefix, StringComparison.Ordinal))
                        await RunOnSelectionAsync(id[Catalog.ActionHotkeyPrefix.Length..], false);
                    break;
            }
        }
        catch (Exception error)
        {
            Toast.Show(ToastKind.Error, "Shortcut failed", error.Message, 7000);
        }
    }

    private async Task RunOnSelectionAsync(string action, bool autoSelectAll)
    {
        var captured = await SelectionService.CaptureAsync(autoSelectAll);
        if (!captured.HasText) { WarnNothingToFix(autoSelectAll); return; }
        await DispatchAsync(captured, action);
    }

    private Task DispatchAsync(Captured captured, string action)
    {
        if (action == Catalog.ReplyAssist) { OpenReplyAssist(captured); return Task.CompletedTask; }
        return ProcessAsync(captured, action);
    }

    // A shortcut that finds no text must say why, or it looks like the app is broken.
    private void WarnNothingToFix(bool autoSelectAll)
    {
        if (autoSelectAll) Toast.Show(ToastKind.Warning, "Nothing to fix", "Click into a text field that has text in it, or select the text yourself.", 6000);
        else Toast.Show(ToastKind.Warning, "Nothing selected", "Select some text first, or turn on auto-select in Settings. Apps running as Administrator cannot be read.", 6000);
    }

    // The desktop version of the extension's right-click "AI Text Tools" menu.
    private async Task ShowActionMenuAsync()
    {
        var captured = await SelectionService.CaptureAsync(false);
        if (!captured.HasText) { WarnNothingToFix(false); return; }
        var choice = host.ShowMenu(BuildActionMenu());
        if (choice == null) { await SelectionService.FocusAsync(captured.Target); return; }
        if (choice == "review") { OpenReview(captured, Catalog.FixGrammar); return; }
        if (choice != Catalog.ReplyAssist) await SelectionService.FocusAsync(captured.Target);
        await DispatchAsync(captured, choice);
    }

    // The user's own action list. Names like "Translate → Polish" that share the
    // part before the arrow are folded into one submenu.
    private List<MenuEntry> BuildActionMenu()
    {
        static string Escape(string text) => text.Replace("&", "&&");
        var settings = store.Settings;
        var actions = settings.ActionList();
        (string Group, string Name)? Split(ActionDef action)
        {
            var label = settings.ActionLabel(action.Id);
            var at = label.IndexOf(" → ", StringComparison.Ordinal);
            return at > 0 && at + 3 < label.Length ? (label[..at], label[(at + 3)..]) : null;
        }
        var groupSizes = actions.Select(Split).Where(part => part != null).GroupBy(part => part!.Value.Group)
            .ToDictionary(group => group.Key, group => group.Count());

        var menu = new List<MenuEntry> { new("Review before applying…", "review"), MenuEntry.Separator };
        var done = new HashSet<string>();
        foreach (var action in actions)
        {
            var part = Split(action);
            if (part is { } grouped && groupSizes[grouped.Group] > 1)
            {
                if (!done.Add(grouped.Group)) continue;
                menu.Add(new MenuEntry(Escape(grouped.Group), Children: actions
                    .Select(other => (Action: other, Part: Split(other)))
                    .Where(item => item.Part?.Group == grouped.Group)
                    .Select(item => new MenuEntry(Escape(item.Part!.Value.Name), item.Action.Id)).ToList()));
                continue;
            }
            var label = settings.ActionLabel(action.Id);
            menu.Add(new MenuEntry(Escape(action.Id == Catalog.ReplyAssist ? label + "…" : label), action.Id));
        }
        return menu;
    }

    // ── Windows ─────────────────────────────────────────────────────────────

    public void OpenReview(Captured captured, string action)
    {
        Toast.Dismiss();
        _review?.Close();
        _review = new ReviewWindow(this, captured, action);
        _review.Closed += (sender, _) => { if (ReferenceEquals(_review, sender)) _review = null; };
        Ui.BringToFront(_review);
    }

    public void OpenReplyAssist(Captured captured)
    {
        Toast.Dismiss();
        _replyAssist?.Close();
        _replyAssist = new ReplyAssistWindow(captured, async context =>
        {
            await SelectionService.FocusAsync(captured.Target);
            await ProcessAsync(captured, Catalog.ReplyAssist, context);
        });
        _replyAssist.Closed += (sender, _) => { if (ReferenceEquals(_replyAssist, sender)) _replyAssist = null; };
        Ui.BringToFront(_replyAssist);
    }

    /// <summary>Shows the sample message from Settings, so its look can be judged in place.</summary>
    public void ShowSampleMessage() => Toast.Show(ToastKind.Success, SampleTitle, SampleDetail, 3000,
        new ToastButton(UndoLabel, Toast.Dismiss), new ToastButton("Copy", Toast.Dismiss));

    public const string SampleTitle = "2 fixes", SampleDetail = "teh → the, recieve → receive";

    // ── Running an action on text only ──────────────────────────────────────

    /// <summary>Runs an action and returns the text. Used by Compose and Review, which decide themselves what to do with it.</summary>
    public async Task<TextRun> RunTextAsync(string text, string action, string context, RetryOverride? retry, CancellationToken ct)
    {
        if (store.Settings.FindAction(action) == null) throw new InvalidOperationException("This action no longer exists. Pick another one.");
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Enter some text to refine first.");
        if (action == Catalog.Translit)
        {
            var converted = Translit.Convert(text);
            if (converted == text) throw new InvalidOperationException("No keyboard layout change was detected.");
            return new TextRun(converted, null, 0);
        }
        var watch = Stopwatch.StartNew();
        var result = await ai.CallConfiguredAsync(text, action, ct, context, retry);
        if (string.IsNullOrEmpty(result.Text)) throw new InvalidOperationException("The AI returned no text. Your original text is unchanged.");
        return new TextRun(result.Text, result.Tokens, watch.ElapsedMilliseconds);
    }

    /// <summary>Adds an edit to the history. A failure here (a full disk) must not turn an applied edit into an error.</summary>
    public void Record(string original, string fixedText, string action, TextRun run, bool? applied, string? applyError = null)
    {
        try
        {
            store.AddHistoryEntry(new HistoryEntry
            {
                Timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                Original = original,
                Fixed = fixedText,
                Action = action,
                Applied = applied,
                ApplyError = applyError,
                Tokens = run.Tokens,
                ResponseTimeMs = run.ResponseTimeMs
            });
        }
        catch (Exception error) { App.Log(error); }
    }

    // ── Running an action on the selection ──────────────────────────────────

    private async Task ProcessAsync(Captured captured, string action, string context = "", RetryOverride? retry = null)
    {
        _retry = null;
        _lastEdit = null;
        var original = captured.Text;

        if (action == Catalog.Translit)
        {
            var converted = Translit.Convert(original);
            if (converted == original) { Toast.Show(ToastKind.Info, "Nothing to change", "This text does not look typed in the wrong layout.", 5000); return; }
            SupersedeJob();
            var translitPaste = await SelectionService.PasteAsync(captured.Target, converted);
            Record(original, converted, action, new TextRun(converted, null, 0), translitPaste.Applied, translitPaste.Error);
            ShowOutcome(translitPaste, captured.Target, original, converted, "Layout fixed");
            return;
        }

        SupersedeJob();
        var job = new Job();
        _job = job;
        host.SetCancelHotkey(true);
        var cancelButton = new ToastButton("Cancel", CancelActive);
        try
        {
            var first = retry == null ? ai.PrimaryTarget().DisplayName : retry.Provider == "lmstudio" ? "LM Studio" : "Gemini";
            Toast.Show(ToastKind.Working, store.Settings.ActionLabel(action), $"Waiting for {first}…  {Catalog.CancelHotkey} cancels.", 0, cancelButton);

            var watch = Stopwatch.StartNew();
            var result = await ai.CallConfiguredAsync(original, action, job.Cancel.Token, context, retry,
                target => Toast.Show(ToastKind.Working, store.Settings.ActionLabel(action), $"The first provider failed. Trying {target.DisplayName}…", 0, cancelButton));
            var run = new TextRun(result.Text, result.Tokens, watch.ElapsedMilliseconds);

            if (string.IsNullOrEmpty(result.Text))
            {
                Toast.Show(ToastKind.Error, "No usable answer", "The AI returned no text. Yours was left unchanged.", 6000);
                return;
            }
            // A cancel that arrived with the answer still means "leave my text alone".
            job.Cancel.Token.ThrowIfCancellationRequested();
            var fixedText = AiService.MatchEdgeWhitespace(original, result.Text);
            // Models answer with bare "\n"; classic Windows editors need the line endings they had.
            if (original.Contains("\r\n")) fixedText = fixedText.ReplaceLineEndings("\r\n");

            var paste = await SelectionService.PasteAsync(captured.Target, fixedText);
            Record(original, fixedText, action, run, paste.Applied, paste.Error);

            // After a grammar fix the toast names what was wrong, e.g. "teh → the".
            var (title, detail) = action == Catalog.FixGrammar ? Learning.FixSummary(original, fixedText) : (store.Settings.ActionLabel(action), "Text replaced.");
            ShowOutcome(paste, captured.Target, original, fixedText, title, detail);
        }
        catch (OperationCanceledException)
        {
            if (!job.Superseded) Toast.Show(ToastKind.Info, "Cancelled", "Your text was left unchanged.", 4000);
        }
        catch (Exception error)
        {
            if (job.Superseded) return;
            if (AiService.IsRetryable(error))
            {
                _retry = new PendingRetry(captured, action, context);
                Toast.Show(ToastKind.Error, "The AI did not answer", error.Message, RetryWindowMs,
                    new ToastButton("Retry", () => _ = RetryAsync(retry), Accent: true),
                    new ToastButton("Other model…", PickRetryModel));
            }
            else
            {
                Toast.Show(ToastKind.Error, "Something went wrong", error.Message, 8000);
            }
        }
        finally
        {
            if (ReferenceEquals(_job, job))
            {
                _job = null;
                host.SetCancelHotkey(false);
            }
            job.Cancel.Dispose();
        }
    }

    // Say why a result was not applied; the Copy button keeps the result usable.
    private void ShowOutcome(PasteOutcome paste, IntPtr target, string original, string fixedText, string title, string detail = "")
    {
        switch (paste.Status)
        {
            case PasteStatus.Pasted:
                var copy = new ToastButton("Copy", () => CopyFromToast(fixedText));
                if (original == fixedText)
                {
                    Toast.Show(ToastKind.Success, title, detail, 3000);
                    return;
                }
                Toast.Show(ToastKind.Success, title, detail, 5000, new ToastButton(UndoLabel, () => _ = UndoLastAsync()), copy);
                OfferUndo(target, original);
                return;
            case PasteStatus.OnClipboard:
                // Nothing read the pasted text, so it was left on the clipboard for the user.
                Toast.Show(ToastKind.Info, "Press Ctrl+V to paste", "The app did not take the text, so it is on the clipboard. It is also saved in History.", 9000);
                return;
            default:
                Toast.Show(ToastKind.Error, "Not applied", $"{char.ToUpperInvariant(paste.Error![0])}{paste.Error[1..]} The result is saved in History.", 12000,
                    new ToastButton("Copy result", () => CopyFromToast(fixedText), Accent: true));
                return;
        }
    }

    private void PickRetryModel()
    {
        if (_retry == null) return;
        Toast.KeepFor(RetryWindowMs);
        var choices = ai.RetryChoices();
        var picked = host.ShowMenu(choices.Select((choice, index) => new MenuEntry(choice.Label, index.ToString())).ToList());
        if (picked == null) return;
        _ = RetryAsync(choices[int.Parse(picked)].Choice);
    }

    private async Task RetryAsync(RetryOverride? choice)
    {
        var retry = _retry;
        if (retry == null)
        {
            Toast.Show(ToastKind.Error, "This retry expired", "Select the text and run the action again.", 6000);
            return;
        }
        // Choosing from the menu moved the focus away from the app being edited.
        await SelectionService.FocusAsync(retry.Captured.Target);
        await ProcessAsync(retry.Captured, retry.Action, retry.Context, choice);
    }

    public void Shutdown()
    {
        ShutdownVoice();
        _undoWatch?.Stop();
        SelectionService.Shutdown();
        _job?.Cancel.Cancel();
        _review?.Close();
        _replyAssist?.Close();
        _toast?.Close();
    }
}
