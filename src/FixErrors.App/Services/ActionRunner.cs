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
internal sealed class ActionRunner(AppStore store, AiService ai, HostWindow host)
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
    private readonly VoiceRecorder _recorder = new();
    private readonly DispatcherTimer _recordingLimit = new() { Interval = TimeSpan.FromSeconds(VoiceRecorder.MaxSeconds) };
    private IntPtr _voiceTarget;

    private ToastWindow Toast => _toast ??= new ToastWindow();

    public void CancelActive()
    {
        if (_recorder.IsRecording) { _ = DiscardRecordingAsync(); return; }
        _job?.Cancel.Cancel();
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
                case Catalog.HotkeyReplyAssist:
                    await RunOnSelectionAsync(Catalog.ReplyAssist, false);
                    break;
                case Catalog.HotkeyReview:
                    OpenReview(await SelectionService.CaptureAsync(false), Catalog.FixGrammar);
                    break;
                case Catalog.HotkeyVoice:
                    await ToggleVoiceAsync();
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
            Toast.Show(ToastKind.Error, $"Shortcut failed: {error.Message}", 7000);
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
        Toast.Show(ToastKind.Error, autoSelectAll
            ? "Nothing to fix. Click into a text field that has text in it, or select the text yourself."
            : "Nothing selected. Select some text first, or turn on auto-select in Settings. Apps running as Administrator cannot be read.", 6000);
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

    // ── Voice input ─────────────────────────────────────────────────────────

    /// <summary>
    /// The voice shortcut: the first press starts listening, the next one writes
    /// down what was said and types it at the cursor. A press while it is being
    /// written down cancels.
    /// </summary>
    public async Task ToggleVoiceAsync()
    {
        if (_recorder.IsRecording) { await FinishRecordingAsync(); return; }
        if (_job is { Voice: true }) { CancelActive(); return; }
        if (string.IsNullOrWhiteSpace(store.Settings.GeminiApiKey))
        {
            Toast.Show(ToastKind.Error, "Voice input uses Gemini. Add your Gemini API key in Settings.", 7000);
            return;
        }
        _voiceTarget = Win32.GetForegroundWindow();
        try
        {
            await _recorder.StartAsync();
        }
        catch (Exception error)
        {
            Toast.Show(ToastKind.Error, error.Message, 9000);
            return;
        }
        host.SetCancelHotkey(true);
        // Reaching the length limit ends the recording as if the shortcut was pressed again.
        _recordingLimit.Tick -= RecordingLimitReached;
        _recordingLimit.Tick += RecordingLimitReached;
        _recordingLimit.Start();
        var shortcut = store.Settings.GetHotkey(Catalog.HotkeyVoice);
        Toast.Show(ToastKind.Recording, $"Listening… press {(shortcut.Length > 0 ? shortcut : "Done")} when you are done.", 0,
            new ToastButton("Cancel", CancelActive),
            new ToastButton("Done", () => _ = FinishRecordingAsync(), Accent: true));
    }

    private void RecordingLimitReached(object? sender, object e) => _ = FinishRecordingAsync();

    private async Task DiscardRecordingAsync()
    {
        _recordingLimit.Stop();
        await _recorder.DiscardAsync();
        host.SetCancelHotkey(false);
        Toast.Show(ToastKind.Info, "Recording discarded.", 2500);
    }

    private async Task FinishRecordingAsync()
    {
        if (!_recorder.IsRecording) return;
        _recordingLimit.Stop();
        byte[]? wav;
        try
        {
            wav = await _recorder.StopAsync();
        }
        catch (Exception error)
        {
            host.SetCancelHotkey(false);
            Toast.Show(ToastKind.Error, $"The recording failed: {error.Message}", 7000);
            return;
        }
        if (wav == null)
        {
            host.SetCancelHotkey(false);
            Toast.Show(ToastKind.Info, "That was too short to hear anything.", 3000);
            return;
        }

        if (_job != null) { _job.Superseded = true; _job.Cancel.Cancel(); }
        var job = new Job { Voice = true };
        _job = job;
        host.SetCancelHotkey(true);
        try
        {
            Toast.Show(ToastKind.Working, $"Writing it down…  ({Catalog.CancelHotkey} cancels)", 0, new ToastButton("Cancel", CancelActive));
            var watch = Stopwatch.StartNew();
            var result = await ai.TranscribeAsync(wav, store.Settings.VoiceFixGrammar, job.Cancel.Token);
            job.Cancel.Token.ThrowIfCancellationRequested();
            var spoken = result.Text.Trim();
            if (spoken.Length == 0)
            {
                Toast.Show(ToastKind.Info, "No speech was heard. Nothing was typed.", 4000);
                return;
            }
            var applyError = await SelectionService.PasteAsync(_voiceTarget, spoken);
            // Dictation has no "before" text.
            Record("", spoken, Catalog.Voice, new TextRun(spoken, result.Tokens, watch.ElapsedMilliseconds), applyError == null, applyError);
            ShowOutcome(applyError, spoken, "Typed what you said.");
        }
        catch (OperationCanceledException)
        {
            if (!job.Superseded) Toast.Show(ToastKind.Info, "Cancelled. Nothing was typed.", 3000);
        }
        catch (Exception error)
        {
            if (!job.Superseded) Toast.Show(ToastKind.Error, "Error: " + error.Message, 8000);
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

    /// <summary>Shows the sample message from Settings, so its look can be judged in place.</summary>
    public void ShowSampleMessage() => Toast.Show(ToastKind.Success, "Done! 2 fixes: teh → the, recieve → receive", 3000);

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

    public void Record(string original, string fixedText, string action, TextRun run, bool? applied, string? applyError = null)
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

    // ── Running an action on the selection ──────────────────────────────────

    private async Task ProcessAsync(Captured captured, string action, string context = "", RetryOverride? retry = null)
    {
        _retry = null;
        var original = captured.Text;

        if (action == Catalog.Translit)
        {
            var converted = Translit.Convert(original);
            if (converted == original) { Toast.Show(ToastKind.Error, "No layout change detected.", 5000); return; }
            var translitError = await SelectionService.PasteAsync(captured.Target, converted);
            Record(original, converted, action, new TextRun(converted, null, 0), translitError == null, translitError);
            ShowOutcome(translitError, converted, "Layout fixed!");
            return;
        }

        // A new request replaces an unfinished one; the old one stays quiet.
        if (_job != null) { _job.Superseded = true; _job.Cancel.Cancel(); }
        var job = new Job();
        _job = job;
        host.SetCancelHotkey(true);
        var cancelButton = new ToastButton("Cancel", CancelActive);
        try
        {
            var first = retry == null ? ai.PrimaryTarget().DisplayName : retry.Provider == "lmstudio" ? "LM Studio" : "Gemini";
            Toast.Show(ToastKind.Working, $"Waiting for {first}…  ({Catalog.CancelHotkey} cancels)", 0, cancelButton);

            var watch = Stopwatch.StartNew();
            var result = await ai.CallConfiguredAsync(original, action, job.Cancel.Token, context, retry,
                target => Toast.Show(ToastKind.Working, $"Trying {target.DisplayName} fallback…", 0, cancelButton));
            var run = new TextRun(result.Text, result.Tokens, watch.ElapsedMilliseconds);

            if (string.IsNullOrEmpty(result.Text))
            {
                Toast.Show(ToastKind.Error, "AI returned no usable text. Original text kept.", 6000);
                return;
            }
            // A cancel that arrived with the answer still means "leave my text alone".
            job.Cancel.Token.ThrowIfCancellationRequested();
            var fixedText = AiService.MatchEdgeWhitespace(original, result.Text);
            // Models answer with bare "\n"; classic Windows editors need the line endings they had.
            if (original.Contains("\r\n")) fixedText = fixedText.ReplaceLineEndings("\r\n");

            var applyError = await SelectionService.PasteAsync(captured.Target, fixedText);
            Record(original, fixedText, action, run, applyError == null, applyError);

            // After a grammar fix the toast names what was wrong, e.g. "teh → the".
            ShowOutcome(applyError, fixedText, action == Catalog.FixGrammar ? Learning.FixSummaryMessage(original, fixedText) : "Done!");
        }
        catch (OperationCanceledException)
        {
            if (!job.Superseded) Toast.Show(ToastKind.Info, "Cancelled. Your text was left unchanged.", 4000);
        }
        catch (Exception error)
        {
            if (job.Superseded) return;
            if (AiService.IsRetryable(error))
            {
                _retry = new PendingRetry(captured, action, context);
                Toast.Show(ToastKind.Error, error.Message, RetryWindowMs,
                    new ToastButton("Other model…", PickRetryModel),
                    new ToastButton("Retry", () => _ = RetryAsync(retry), Accent: true));
            }
            else
            {
                Toast.Show(ToastKind.Error, "Error: " + error.Message, 8000);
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
    private void ShowOutcome(string? applyError, string fixedText, string successMessage)
    {
        if (applyError == null)
        {
            // A message that lists corrections needs longer on screen than a bare "Done!".
            Toast.Show(ToastKind.Success, successMessage, successMessage.Length > 24 ? 7000 : 3000);
            return;
        }
        Toast.Show(ToastKind.Error, $"Not applied: {applyError} The result is saved in History.", 12000,
            new ToastButton("Copy result", () =>
            {
                Ui.Copy(fixedText);
                Toast.Show(ToastKind.Success, "Copied. Paste it where you need it.", 3000);
            }, Accent: true));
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
            Toast.Show(ToastKind.Error, "This retry expired. Select the text and run the action again.", 6000);
            return;
        }
        // Choosing from the menu moved the focus away from the app being edited.
        await SelectionService.FocusAsync(retry.Captured.Target);
        await ProcessAsync(retry.Captured, retry.Action, retry.Context, choice);
    }

    public void Shutdown()
    {
        _recordingLimit.Stop();
        _ = _recorder.DiscardAsync();
        _job?.Cancel.Cancel();
        _review?.Close();
        _replyAssist?.Close();
        _toast?.Close();
    }
}
