using System.Diagnostics;
using System.Text.Json;
using FixErrors.Core;
using FixErrorsAI.Native;
using FixErrorsAI.Views;
using Microsoft.UI.Xaml;

namespace FixErrorsAI.Services;

// Voice input. The trigger's presses and releases go through VoiceControl (the rules:
// hold to talk, click to toggle, one recording at a time), which calls back here for
// the microphone, the speech recognition, the paste and what the user sees.
internal sealed partial class ActionRunner : IVoiceParts
{
    public const int MaxRecordingSeconds = 120;

    private readonly AudioFeed _feed = new(prerollSeconds: 0.5, maxSeconds: MaxRecordingSeconds);
    private readonly Stopwatch _recordingClock = new();
    private MicCapture? _mic;
    private VoiceControl? _voice;
    private DispatcherTimer? _recordingLimit, _levelTimer;
    private IntPtr _voiceTarget;
    private bool _triggerActive;
    private byte[]? _lastRecording;
    private VoiceCompareWindow? _compare;

    private VoiceControl Voice => _voice ??= new VoiceControl(this);
    private MicCapture Mic => _mic ??= new MicCapture(_feed);

    private VoiceEngine Engine => VoiceEngines.Get(store.Settings.VoiceEngine);

    public bool IsRecording => _voice?.State == VoiceState.Recording;

    private static double Now => Environment.TickCount64 / 1000.0;

    /// <summary>A trigger press or release, or Esc, from the input hooks.</summary>
    public void OnVoiceTrigger(TriggerEdge edge, long timeMs)
    {
        VoiceInput? input = edge switch
        {
            TriggerEdge.Press => VoiceInput.Press,
            TriggerEdge.Release => VoiceInput.Release,
            TriggerEdge.Cancel => VoiceInput.Cancel,
            _ => null
        };
        if (input == null) return;
        var wasLatched = Voice.Latched;
        Voice.Input(input.Value, timeMs / 1000.0);
        // A short click turned out to start a recording that goes on: say how to end it.
        if (!wasLatched && Voice.Latched && IsRecording) ShowRecording(latched: true);
    }

    private bool CancelRecording()
    {
        if (!IsRecording) return false;
        Voice.Input(VoiceInput.Cancel, Now);
        return true;
    }

    /// <summary>Opens or closes the always-ready microphone to match the settings.</summary>
    public void ApplyVoiceSettings(bool triggerActive)
    {
        _triggerActive = triggerActive;
        if (IsRecording) return; // applied when the recording ends
        if (WantMicReady)
        {
            try { Mic.Open(); }
            catch (Exception error) { App.Log(error); } // said again when the trigger is pressed
        }
        else _mic?.Close();
    }

    private bool WantMicReady => _triggerActive && store.Settings.VoiceEnabled && store.Settings.VoiceKeepMicReady;

    private void CloseMicUnlessReady()
    {
        if (!WantMicReady) _mic?.Close();
    }

    private static void Beep(uint frequency)
    {
        // Beep blocks until the tone ends.
        _ = Task.Run(() => Win32.Beep(frequency, 70));
    }

    private void ShowRecording(bool latched)
    {
        var settings = store.Settings;
        var trigger = settings.GetHotkey(Catalog.HotkeyVoice);
        var message = latched ? $"Press {(trigger.Length > 0 ? trigger : "Done")} again when you are done{(settings.VoiceSilenceMs > 0 ? $", or stay silent for {settings.VoiceSilenceMs / 1000.0:0.#} s" : "")}." : "Let go when you are done.";
        if (settings.VoiceEscCancels) message += " Esc cancels.";
        var buttons = new List<ToastButton>
        {
            new("Done", () => Voice.Input(VoiceInput.Stop, Now), Accent: true),
            new("Cancel", () => Voice.Input(VoiceInput.Cancel, Now))
        };
        if (Engine.Id == VoiceEngines.TinyAsr) buttons.Add(new(VoiceEngines.LanguageLabel(settings.VoiceLanguage), NextVoiceLanguage));
        Toast.Show(ToastKind.Recording, "Listening…", message, 0, [.. buttons]);
        Toast.SetVoice(recording: true, private_: true);
    }

    // The language is only needed once the recording ends, so it can still be changed during it.
    private void NextVoiceLanguage()
    {
        if (!IsRecording) return;
        store.Settings.VoiceLanguage = VoiceEngines.NextLanguage(store.Settings.VoiceLanguage);
        store.SaveSettings();
        PrepareVoice();
        ShowRecording(Voice.Latched);
    }

    /// <summary>Loads the offline model while the user is still speaking.</summary>
    private async void PrepareVoice()
    {
        var engine = Engine;
        if (!engine.IsLocal) return;
        try { await localVoice.PrepareAsync(engine, VoiceEngines.Language(store.Settings.VoiceLanguage)); }
        catch (Exception error) { App.Log(error); } // said when the recording is written down
    }

    // ── IVoiceParts ─────────────────────────────────────────────────────────

    bool IVoiceParts.StartRecording()
    {
        var settings = store.Settings;
        var engine = Engine;
        if (engine.IsLocal && !localVoice.IsReady(engine))
        {
            Toast.Show(ToastKind.Error, $"{engine.Label} is not ready", "Download its model in Settings → Voice input, or choose another one there.", 7000);
            return false;
        }
        if (!engine.IsLocal && string.IsNullOrWhiteSpace(settings.GeminiApiKey))
        {
            Toast.Show(ToastKind.Error, "Voice input needs a key", "It uses Gemini. Add your Gemini API key in Settings, or choose an offline model under Voice input.", 7000);
            return false;
        }
        _voiceTarget = Win32.GetForegroundWindow();
        try
        {
            // Already open when "keep the microphone ready" is on.
            Mic.Open();
        }
        catch (Exception error)
        {
            Toast.Show(ToastKind.Error, "The microphone did not start", error.Message, 9000);
            return false;
        }
        _lastEdit = null;
        _feed.Begin();
        App.VoiceHook.SetRecording(true);
        if (settings.VoiceBeep) Beep(880);
        _recordingClock.Restart();

        if (_recordingLimit == null)
        {
            // Reaching the length limit ends the recording as if Done was pressed.
            _recordingLimit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(MaxRecordingSeconds) };
            _recordingLimit.Tick += (_, _) => Voice.Input(VoiceInput.Stop, Now);
            _levelTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _levelTimer.Tick += (_, _) =>
            {
                Toast.PushLevel(_feed.Level, _recordingClock.Elapsed);
                StopWhenSilent();
            };
        }
        _recordingLimit.Start();
        _levelTimer!.Start();
        ShowRecording(latched: false);
        PrepareVoice();
        return true;
    }

    /// <summary>Ends a clicked recording once the user goes quiet. While the trigger is held, only letting go ends it.</summary>
    private void StopWhenSilent()
    {
        var pause = store.Settings.VoiceSilenceMs;
        if (pause <= 0 || !IsRecording || !Voice.Latched) return;
        switch (_feed.Silence(pause))
        {
            case SilenceVerdict.Finished: Voice.Input(VoiceInput.Stop, Now); break;
            case SilenceVerdict.NothingHeard: Voice.Input(VoiceInput.NothingHeard, Now); break;
        }
    }

    void IVoiceParts.StopRecording(VoiceStop how)
    {
        _recordingLimit?.Stop();
        _levelTimer?.Stop();
        App.VoiceHook.SetRecording(false);
        if (how == VoiceStop.Keep)
        {
            if (store.Settings.VoiceBeep) Beep(660);
            _ = FinishRecordingAsync();
            return;
        }
        _feed.End(out var silent);
        CloseMicUnlessReady();
        if (how == VoiceStop.NothingHeard && silent) ShowMicrophoneSilent();
        else Toast.Show(ToastKind.Info, how == VoiceStop.Cancel ? "Cancelled" : "Nothing heard", how == VoiceStop.TooShort ? "That was too short." : "Nothing was typed.", 3000);
        Toast.SetVoice(recording: false, private_: true);
    }

    private void ShowMicrophoneSilent() =>
        Toast.Show(ToastKind.Error, "The microphone sent only silence", "Check that it is not muted, and that Windows Settings → Privacy & security → Microphone lets desktop apps use it.", 10000);

    void IVoiceParts.CancelFinishing()
    {
        if (_job is { Voice: true }) _job.Cancel.Cancel();
    }

    // ── Writing it down and typing it ───────────────────────────────────────

    private async Task FinishRecordingAsync()
    {
        SupersedeJob();
        var job = new Job { Voice = true };
        _job = job;
        host.SetCancelHotkey(true);
        var settings = store.Settings;
        try
        {
            Toast.Show(ToastKind.Working, "Writing it down…", $"{Catalog.CancelHotkey} cancels.", 0, new ToastButton("Cancel", CancelActive));
            Toast.SetVoice(recording: false, private_: true);

            // Closing the microphone hands over the last block; one kept open delivers it a moment later.
            if (WantMicReady) await Task.Delay(60);
            else _mic?.Close();
            var pcm = _feed.End(out var silent);
            CloseMicUnlessReady();
            if (silent)
            {
                ShowMicrophoneSilent();
                return;
            }

            _lastRecording = pcm;
            var engine = Engine;
            var watch = Stopwatch.StartNew();
            var (spoken, tokens, problem) = await WriteDownAsync(engine, pcm, job.Cancel.Token);
            job.Cancel.Token.ThrowIfCancellationRequested();
            if (spoken.Length == 0)
            {
                Toast.Show(ToastKind.Info, "Nothing heard", "Nothing was typed.", 4000);
                Toast.SetVoice(recording: false, private_: true);
                return;
            }
            var text = settings.VoiceTrailingSpace ? spoken + " " : spoken;
            var paste = await SelectionService.PasteAsync(_voiceTarget, text);
            // Dictation has no "before" text.
            Record("", spoken, Catalog.Voice, new TextRun(spoken, tokens, watch.ElapsedMilliseconds, engine.Id), paste.Applied, paste.Error);
            ToastButton[] more = CanCompare ? [new ToastButton("Compare", OpenCompare)] : [];
            ShowOutcome(paste, _voiceTarget, "", text, "Typed what you said", problem, more);
            Toast.SetVoice(recording: false, private_: true);
        }
        catch (OperationCanceledException)
        {
            if (!job.Superseded)
            {
                Toast.Show(ToastKind.Info, "Cancelled", "Nothing was typed.", 3000);
                Toast.SetVoice(recording: false, private_: true);
            }
        }
        catch (Exception error)
        {
            if (!job.Superseded) Toast.Show(ToastKind.Error, "Something went wrong", error.Message, 8000);
        }
        finally
        {
            if (ReferenceEquals(_job, job))
            {
                _job = null;
                host.SetCancelHotkey(false);
            }
            job.Cancel.Dispose();
            // The next press of the trigger may start a new recording.
            Voice.Finished();
        }
    }

    /// <summary>
    /// The recording as text. An offline engine writes the words as they were said; the configured
    /// AI then fixes them if wanted, and when it cannot, the words are typed as they are.
    /// </summary>
    private async Task<(string Text, TokenUsage? Tokens, string Problem)> WriteDownAsync(VoiceEngine engine, byte[] pcm, CancellationToken ct)
    {
        var settings = store.Settings;
        if (!engine.IsLocal)
        {
            var result = await ai.TranscribeAsync(Wav.FromPcm16(pcm), settings.VoiceFixGrammar, ct);
            return (result.Text.Trim(), result.Tokens, "");
        }
        var said = (await localVoice.TranscribeAsync(engine, VoiceEngines.Language(settings.VoiceLanguage), pcm, ct)).Text;
        if (said.Length == 0 || !settings.VoiceFixGrammar) return (said, null, "");
        try
        {
            var result = await ai.CallConfiguredAsync(said, Catalog.FixGrammar, ct);
            return result.Text.Trim() is { Length: > 0 } better ? (better, result.Tokens, "") : (said, result.Tokens, "The grammar was not fixed.");
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            if (error is not (InvalidOperationException or HttpRequestException or RequestTimeoutException or JsonException)) App.Log(error);
            return (said, null, "The grammar was not fixed: " + error.Message);
        }
    }

    // ── Comparing the engines ───────────────────────────────────────────────

    /// <summary>True once something was dictated and there is an offline engine to compare with.</summary>
    public bool CanCompare => _lastRecording != null && VoiceEngines.All.Any(localVoice.IsReady);

    /// <summary>Writes the last recording down with every engine, side by side.</summary>
    public void OpenCompare()
    {
        if (_lastRecording is not { } pcm) return;
        Toast.Dismiss();
        _compare?.Close();
        _compare = new VoiceCompareWindow(pcm);
        _compare.Closed += (sender, _) => { if (ReferenceEquals(_compare, sender)) _compare = null; };
        Ui.BringToFront(_compare);
    }

    private void ShutdownVoice()
    {
        _recordingLimit?.Stop();
        _levelTimer?.Stop();
        _feed.End(out _);
        _mic?.Dispose();
        _mic = null;
    }
}
