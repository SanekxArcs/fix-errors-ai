using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

// Voice input: what writes the speech down, and the offline models on this computer.
internal sealed partial class SettingsPage
{
    private readonly Dictionary<string, (SettingRow Row, ProgressBar Progress, Button Button)> _voiceModels = new();

    private void BuildVoiceModels()
    {
        foreach (var engine in VoiceEngines.All.Where(engine => engine.IsLocal))
        {
            var progress = new ProgressBar { Width = 120, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(progress, engine.Label);
            var button = new Button { MinWidth = 96 };
            button.Click += (_, _) => VoiceModel_Click(engine);
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            controls.Children.Add(progress);
            controls.Children.Add(button);
            var row = new SettingRow { Glyph = "\uE896", Header = engine.Label, Content = controls };
            _voiceModels[engine.Id] = (row, progress, button);
            VoiceModelRows.Children.Add(row);
        }
        App.VoiceDownloads.Changed += UpdateVoice;
    }

    private void UpdateVoiceEngine(VoiceEngine selected)
    {
        var wasLoading = _loading;
        _loading = true;
        Ui.Select(VoiceEngineBox, selected.Id);
        Ui.Select(VoiceLanguageBox, VoiceEngines.Language(S.VoiceLanguage));
        _loading = wasLoading;
        VoiceEngineRow.Description = selected.IsLocal && !App.LocalVoice.IsReady(selected)
            ? "Download its model below before you use it" : selected.Description;
        VoiceLanguageRow.Visibility = selected.Id == VoiceEngines.TinyAsr ? Visibility.Visible : Visibility.Collapsed;
        VoiceFixRow.Description = selected.IsLocal
            ? "The text (not the recording) goes to your AI provider. Off, or without a connection: typed word for word"
            : "Also leaves out filler words and false starts. Off: written down word for word";
        VoiceCompareButton.IsEnabled = App.Runner.CanCompare;

        foreach (var engine in VoiceEngines.All.Where(engine => engine.IsLocal))
        {
            var (row, progress, button) = _voiceModels[engine.Id];
            var share = App.VoiceDownloads.Progress(engine);
            var installed = App.VoiceModels.IsInstalled(engine);
            var size = $"{engine.DownloadSize / 1e6:0} MB";
            progress.Visibility = share == null ? Visibility.Collapsed : Visibility.Visible;
            progress.Value = share ?? 0;
            button.Content = share != null ? "Cancel" : installed ? "Delete" : "Download";
            AutomationProperties.SetName(button, $"{button.Content} {engine.Label}");
            button.IsEnabled = installed || App.LocalVoice.IsSupported(engine);
            row.Description =
                share is { } part ? $"Downloading {part:P0} of {size}"
                : App.VoiceDownloads.Error(engine) is { } error ? error
                : !App.LocalVoice.IsSupported(engine) ? "Not part of this copy of the app. The README says how to add it"
                : installed ? $"Downloaded, {size}. {engine.Description}"
                : $"Not downloaded, {size}. {engine.Description}";
        }
    }

    private void VoiceEngine_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.VoiceEngine = Ui.TagOf(VoiceEngineBox);
        S.VoiceLanguage = Ui.TagOf(VoiceLanguageBox);
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        UpdateVoice();
    }

    private void VoiceModel_Click(VoiceEngine engine)
    {
        if (App.VoiceDownloads.Progress(engine) != null) App.VoiceDownloads.Cancel(engine);
        else if (App.VoiceModels.IsInstalled(engine)) _ = App.VoiceDownloads.DeleteAsync(engine);
        else _ = App.VoiceDownloads.StartAsync(engine);
    }

    private void VoiceCompare_Click(object sender, RoutedEventArgs e) => App.Runner.OpenCompare();
}
