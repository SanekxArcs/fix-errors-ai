using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

// Voice input: the switches, and learning a new trigger by pressing it twice.
internal sealed partial class SettingsPage
{
    private const int LearnSeconds = 20;
    private DispatcherTimer? _learnTimer;
    private bool _learning;

    private void LoadVoice()
    {
        VoiceSwitch.IsOn = S.VoiceEnabled;
        VoiceFixSwitch.IsOn = S.VoiceFixGrammar;
        VoiceReadySwitch.IsOn = S.VoiceKeepMicReady;
        VoiceEscSwitch.IsOn = S.VoiceEscCancels;
        VoiceBeepSwitch.IsOn = S.VoiceBeep;
        VoiceSpaceSwitch.IsOn = S.VoiceTrailingSpace;
        foreach (var ms in Settings.VoiceSilencesMs) VoiceSilenceBox.Items.Add(Ui.Item(ms == 0 ? "Off" : $"After {ms / 1000.0:0.#} s of silence", ms.ToString()));
        Ui.Select(VoiceSilenceBox, (Settings.VoiceSilencesMs.Contains(S.VoiceSilenceMs) ? S.VoiceSilenceMs : 0).ToString());
        foreach (var engine in VoiceEngines.All) VoiceEngineBox.Items.Add(Ui.Item(engine.Label, engine.Id));
        foreach (var (code, label) in VoiceEngines.Languages) VoiceLanguageBox.Items.Add(Ui.Item(label, code));
        BuildVoiceModels();
        Unloaded += (_, _) => StopLearning(null);
        UpdateVoice();
    }

    private void UpdateVoice()
    {
        var text = S.GetHotkey(Catalog.HotkeyVoice);
        VoiceTriggerText.Text = text.Length > 0 ? text : "Not set";
        var engine = VoiceEngines.Get(S.VoiceEngine);
        UpdateVoiceEngine(engine);
        var model = string.IsNullOrEmpty(S.GeminiModel) ? Catalog.DefaultGeminiModel : S.GeminiModel;
        var trigger = text.Length > 0 ? text : "the trigger (set one above)";
        VoiceNote.Text = $"Hold {trigger} while you speak and let go when you are done, or click it once to start and again to finish. " +
                         (engine.IsLocal
                             ? "The recording is written down on this computer and typed at the cursor. "
                             : $"The recording is sent to Gemini ({model}) with your API key, written down and typed at the cursor. ") +
                         $"Up to {ActionRunner.MaxRecordingSeconds / 60} minutes at a time. The last one stays in memory for comparing and is never saved to a file. " +
                         $"{Catalog.CancelHotkey} cancels" + (S.VoiceEscCancels ? ", and so does Esc while recording." : ".");
        if (VoiceTrigger.TryParse(text, out var parsed) && parsed is { Modifiers: HotkeyModifiers.None, Main.Mouse: MouseButton.Middle })
            VoiceNote.Text += " The middle button alone no longer opens links in new tabs or scrolls while voice input is on.";
        VoiceKeyWarning.Visibility = S.VoiceEnabled && !engine.IsLocal && string.IsNullOrWhiteSpace(S.GeminiApiKey) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Voice_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.VoiceEnabled = VoiceSwitch.IsOn;
        S.VoiceFixGrammar = VoiceFixSwitch.IsOn;
        S.VoiceKeepMicReady = VoiceReadySwitch.IsOn;
        S.VoiceEscCancels = VoiceEscSwitch.IsOn;
        S.VoiceBeep = VoiceBeepSwitch.IsOn;
        S.VoiceTrailingSpace = VoiceSpaceSwitch.IsOn;
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        UpdateVoice();
        // Installs or removes the trigger hooks and opens or closes the ready microphone.
        App.ApplyHotkeys();
    }

    private void VoiceSilence_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !int.TryParse(Ui.TagOf(VoiceSilenceBox), out var ms)) return;
        S.VoiceSilenceMs = ms;
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
    }

    private void SaveTrigger(string value)
    {
        S.Hotkeys[Catalog.HotkeyVoice] = value;
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        UpdateVoice();
        App.ApplyHotkeys();
    }

    private void ResetTrigger_Click(object sender, RoutedEventArgs e)
    {
        StopLearning(null);
        S.Hotkeys.Remove(Catalog.HotkeyVoice);
        SaveTrigger(S.GetHotkey(Catalog.HotkeyVoice));
    }

    // ── Learning a new trigger ──────────────────────────────────────────────

    private void LearnTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (_learning) { StopLearning("Not changed."); return; }
        _learning = true;
        LearnTriggerButton.Content = "Cancel";
        ShowLearnStatus("Press the key combination or mouse button you want, then press it again to confirm. Esc stops.");
        // The current shortcuts would otherwise act on the keys being pressed.
        App.SuspendShortcuts();
        App.VoiceHook.StartLearning(OnLearnStep);
        _learnTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(LearnSeconds) };
        _learnTimer.Tick -= LearnTimedOut;
        _learnTimer.Tick += LearnTimedOut;
        _learnTimer.Start();
    }

    private void LearnTimedOut(object? sender, object e) => StopLearning("Nothing was pressed twice. The trigger was not changed.");

    private void OnLearnStep(LearnStep step)
    {
        if (!_learning) return;
        switch (step.Status)
        {
            case LearnStatus.Pressed:
                // More time once the user is clearly at it.
                _learnTimer?.Stop();
                _learnTimer?.Start();
                ShowLearnStatus($"{step.Trigger}: press it once more to confirm.");
                break;
            case LearnStatus.Rejected:
                ShowLearnStatus(step.Problem + " Try another one.");
                break;
            case LearnStatus.Cancelled:
                StopLearning("Not changed.");
                break;
            case LearnStatus.Done:
                StopLearning($"Saved. {step.Trigger} now starts voice input.");
                SaveTrigger(step.Trigger!.Value.ToString());
                break;
        }
    }

    private void StopLearning(string? message)
    {
        if (!_learning) return;
        _learning = false;
        _learnTimer?.Stop();
        App.VoiceHook.StopLearning();
        LearnTriggerButton.Content = "Change…";
        if (message != null) ShowLearnStatus(message);
        else VoiceLearnStatus.Visibility = Visibility.Collapsed;
        // Brings back every shortcut and the trigger.
        App.ApplyHotkeys();
    }

    private void ShowLearnStatus(string message)
    {
        VoiceLearnStatus.Text = message;
        VoiceLearnStatus.Visibility = Visibility.Visible;
    }
}
