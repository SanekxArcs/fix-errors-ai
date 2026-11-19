using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace FixErrorsAI.Views;

// The parts of the Settings page about looks and voice: theme, result message,
// and the voice input switches.
internal sealed partial class SettingsPage
{
    private static readonly string[] Swatches = ["#181F2A", "#000000", "#FFFFFF", "#1B7A4E", "#3355C8", "#5B43E6", "#B3261E", "#FFCA68"];

    private void BuildLook()
    {
        ThemeBox.Items.Add(Ui.Item("Windows (your accent colour)", Look.SystemTheme));
        foreach (var palette in Look.Palettes) ThemeBox.Items.Add(Ui.Item(palette.Label, palette.Id));
        ThemeModeBox.Items.Add(Ui.Item("Same as Windows", "system"));
        ThemeModeBox.Items.Add(Ui.Item("Light", "light"));
        ThemeModeBox.Items.Add(Ui.Item("Dark", "dark"));

        ToastPositionBox.Items.Add(Ui.Item("Bottom right corner", "bottomRight"));
        ToastPositionBox.Items.Add(Ui.Item("Bottom of the screen", "bottomCenter"));
        ToastPositionBox.Items.Add(Ui.Item("Top right corner", "topRight"));
        ToastPositionBox.Items.Add(Ui.Item("Top of the screen", "topCenter"));
        ToastPositionBox.Items.Add(Ui.Item("Middle of the screen", "center"));
        ToastPositionBox.Items.Add(Ui.Item("Next to the mouse pointer", "cursor"));

        ToastStyleBox.Items.Add(Ui.Item("Same as the app", "system"));
        ToastStyleBox.Items.Add(Ui.Item("Filled with the status colour", "color"));
        ToastStyleBox.Items.Add(Ui.Item("Dark", "dark"));
        ToastStyleBox.Items.Add(Ui.Item("Light", "light"));
        ToastStyleBox.Items.Add(Ui.Item("My own colours", "custom"));

        foreach (var (panel, box) in new[] { (BackgroundSwatches, ToastBackgroundBox), (TextSwatches, ToastTextColorBox) })
        {
            foreach (var swatch in Swatches)
            {
                var button = new Button
                {
                    Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Look.ParseColor(swatch)!.Value),
                    // So white and near-black stay visible on a light or dark card.
                    BorderThickness = new Thickness(1), BorderBrush = Ui.Brush("ControlStrongStrokeColorDefaultBrush")
                };
                // Keep the swatch its own colour under the pointer.
                button.Resources["ButtonBackgroundPointerOver"] = button.Background;
                button.Resources["ButtonBackgroundPressed"] = button.Background;
                ToolTipService.SetToolTip(button, swatch);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, swatch);
                button.Click += (_, _) => box.Text = swatch;
                panel.Children.Add(button);
            }
        }
    }

    private void LoadLook()
    {
        Ui.Select(ThemeBox, S.Theme);
        if (ThemeBox.SelectedItem == null) Ui.Select(ThemeBox, Look.SystemTheme);
        Ui.Select(ThemeModeBox, S.ThemeMode is "light" or "dark" ? S.ThemeMode : "system");
        Ui.Select(ToastPositionBox, S.ToastPosition);
        if (ToastPositionBox.SelectedItem == null) Ui.Select(ToastPositionBox, "bottomRight");
        Ui.Select(ToastStyleBox, S.ToastStyle);
        if (ToastStyleBox.SelectedItem == null) Ui.Select(ToastStyleBox, "system");
        ToastBackgroundBox.Text = S.ToastBackground;
        ToastTextColorBox.Text = S.ToastTextColor;
        ToastTextSizeSlider.Value = Math.Clamp(S.ToastTextSize, Settings.MinToastTextSize, Settings.MaxToastTextSize);
        ToastSecondsSlider.Value = Math.Clamp(S.ToastSeconds, Settings.MinToastSeconds, Settings.MaxToastSeconds);
        VoiceSwitch.IsOn = S.VoiceEnabled;
        VoiceFixSwitch.IsOn = S.VoiceFixGrammar;
        UpdateLook();
    }

    private void UpdateLook()
    {
        RestartBar.IsOpen = S.Theme != Look.AppliedTheme || S.ThemeMode != Look.AppliedMode;
        ToastCustomColors.Visibility = S.ToastStyle == "custom" ? Visibility.Visible : Visibility.Collapsed;
        ToastTextSizeSlider.Header = $"Text size: {S.ToastTextSize} px";
        ToastSecondsSlider.Header = $"Time on screen: {S.ToastSeconds} s";

        MessagePreviewText.FontSize = S.ToastTextSize;
        if (Look.Message(ToastKind.Success, S) is { } look)
        {
            MessagePreview.Background = new SolidColorBrush(look.Background);
            MessagePreviewText.Foreground = new SolidColorBrush(look.Text);
            MessagePreviewIcon.Foreground = new SolidColorBrush(look.Icon);
        }
        else
        {
            MessagePreview.Background = Ui.Brush("SolidBackgroundFillColorBaseBrush");
            MessagePreviewText.Foreground = Ui.Brush("TextFillColorPrimaryBrush");
            MessagePreviewIcon.Foreground = Ui.Brush("SystemFillColorSuccessBrush");
        }

        var shortcut = S.GetHotkey(Catalog.HotkeyVoice);
        var model = string.IsNullOrEmpty(S.GeminiModel) ? Catalog.DefaultGeminiModel : S.GeminiModel;
        VoiceNote.Text = $"Press {(shortcut.Length > 0 ? shortcut : "the voice shortcut (set one below)")} and speak, then press it again. " +
                         $"The recording is sent to Gemini ({model}) with your API key, written down and typed at the cursor. " +
                         $"Up to {VoiceRecorder.MaxSeconds / 60} minutes at a time. It is kept in memory only and never saved. " +
                         $"{Catalog.CancelHotkey} cancels.";
        VoiceKeyWarning.Visibility = S.VoiceEnabled && string.IsNullOrWhiteSpace(S.GeminiApiKey) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveLook()
    {
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        UpdateLook();
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.Theme = Ui.TagOf(ThemeBox);
        S.ThemeMode = Ui.TagOf(ThemeModeBox);
        SaveLook();
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => App.Restart();

    private void Message_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.ToastPosition = Ui.TagOf(ToastPositionBox);
        S.ToastStyle = Ui.TagOf(ToastStyleBox);
        SaveLook();
    }

    private void MessageColor_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.ToastBackground = ToastBackgroundBox.Text.Trim();
        S.ToastTextColor = ToastTextColorBox.Text.Trim();
        SaveLook();
    }

    private void MessageSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        S.ToastTextSize = (int)Math.Round(ToastTextSizeSlider.Value);
        S.ToastSeconds = (int)Math.Round(ToastSecondsSlider.Value);
        SaveLook();
    }

    private void ShowMessage_Click(object sender, RoutedEventArgs e) => App.Runner.ShowSampleMessage();

    private void Voice_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.VoiceEnabled = VoiceSwitch.IsOn;
        S.VoiceFixGrammar = VoiceFixSwitch.IsOn;
        SaveLook();
        // The voice shortcut is registered only while voice input is on.
        App.ApplyHotkeys();
    }
}
