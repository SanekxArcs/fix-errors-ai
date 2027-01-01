using FixErrors.Core;
using FixErrorsAI.Native;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

internal sealed partial class SettingsPage : UserControl, IRefreshable
{
    private readonly Dictionary<string, TextBlock> _hotkeyWarnings = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _loading = true;
    private bool _keyTouched, _keyTyped, _keyHadValue;
    private int _limitsLoadId;

    private static Settings S => App.Store.Settings;

    public SettingsPage()
    {
        InitializeComponent();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        Unloaded += (_, _) => { if (_saveTimer.IsEnabled) { _saveTimer.Stop(); Save(); } };
        App.HotkeysApplied += UpdateHotkeyWarnings;
        _hotkeyWarnings[Catalog.HotkeyVoice] = VoiceTriggerWarning;

        ProviderBox.Items.Add(Ui.Item("Google Gemini", "gemini"));
        ProviderBox.Items.Add(Ui.Item("LM Studio (Local)", "lmstudio"));
        FallbackProviderBox.Items.Add(Ui.Item("None", "none"));
        FallbackProviderBox.Items.Add(Ui.Item("Google Gemini", "gemini"));
        FallbackProviderBox.Items.Add(Ui.Item("LM Studio (Local)", "lmstudio"));
        BuildLook();
        BuildHotkeys();
        AboutVersion.Text = $"Fix Errors AI {App.Version}";
        DataRow.Description = $"Settings, history and mistakes stay on this device, in {App.Store.Directory}";
        BuildSections();
        Load();
        // Set once: keep enabled budgets visible so the "requests are blocked" warning is not hidden.
        LimitsExpander.IsExpanded = ModelLimiter.BudgetsEnabled(S);
        // Without a key nothing works yet: start where it goes.
        OpenSection(S.AiProvider == "gemini" && string.IsNullOrWhiteSpace(S.GeminiApiKey) ? "provider" : "");
    }

    public void Refresh()
    {
        // The action list is the user's own and may have changed on the Prompts page.
        BuildActionHotkeys();
        RenderApps();
        UpdateLook();
        UpdateLayoutSpace();
        UpdateVoice();
        RenderLimits();
        UpdateHotkeyWarnings();
    }

    // ── Loading ─────────────────────────────────────────────────────────────

    private static void FillModels(ComboBox box, string? saved)
    {
        box.Items.Clear();
        foreach (var model in Catalog.GeminiModels) box.Items.Add(Ui.Item(model.Label, model.Id));
        // A model saved by an older version stays selectable.
        if (!string.IsNullOrEmpty(saved) && Catalog.GeminiModels.All(model => model.Id != saved)) box.Items.Add(Ui.Item($"{saved} (saved)", saved));
        Ui.Select(box, string.IsNullOrEmpty(saved) ? Catalog.DefaultGeminiModel : saved);
    }

    private void Load()
    {
        _loading = true;
        Ui.Select(ProviderBox, S.AiProvider == "lmstudio" ? "lmstudio" : "gemini");
        ApiKeyBox.Password = S.GeminiApiKey;
        _keyHadValue = S.GeminiApiKey.Length > 0;
        FillModels(ModelBox, S.GeminiModel);
        FillModels(FallbackModelBox, S.GeminiFallbackModel);
        Ui.Select(FallbackProviderBox, S.FallbackProvider is "gemini" or "lmstudio" ? S.FallbackProvider : "none");
        LmUrlBox.Text = S.LmStudioUrl;
        LmModelBox.Text = S.LmStudioModel;
        FallbackLmUrlBox.Text = S.FallbackLmStudioUrl;
        FallbackLmModelBox.Text = S.FallbackLmStudioModel;
        AutoSelectSwitch.IsOn = S.AutoSelectAll;
        LayoutSpaceSwitch.IsOn = S.LayoutDoubleSpace;
        AutoStartSwitch.IsOn = S.AutoStart;
        TimeoutBox.Value = S.RequestTimeoutSeconds;
        UpdateAutoSelectLabel();
        UpdateLayoutSpace();
        LoadLook();
        LoadVoice();
        _loading = false;
        ApplyProviderUi();
        PopulateLimitModels();
    }

    private void UpdateAutoSelectLabel()
    {
        var hotkey = S.GetHotkey(Catalog.HotkeyFixGrammar);
        AutoSelectRow.Header = $"Select the whole field ({(hotkey.Length > 0 ? hotkey : "shortcut not set")})";
    }

    private void ApplyProviderUi()
    {
        var local = Ui.TagOf(ProviderBox) == "lmstudio";
        var fallback = Ui.TagOf(FallbackProviderBox);
        // The key field stays reachable while Gemini is only the fallback.
        GeminiSection.Visibility = local && fallback != "gemini" ? Visibility.Collapsed : Visibility.Visible;
        ModelRow.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        LmSection.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        FallbackModelRow.Visibility = fallback == "gemini" ? Visibility.Visible : Visibility.Collapsed;
        FallbackLmSection.Visibility = fallback == "lmstudio" ? Visibility.Visible : Visibility.Collapsed;
        UpdateKeyWarning();
    }

    // First run shows a setup callout instead of an error; the red error only
    // appears once the user has used the field and left it empty.
    private void UpdateKeyWarning()
    {
        var needsKey = Ui.TagOf(ProviderBox) == "gemini" || Ui.TagOf(FallbackProviderBox) == "gemini";
        var empty = string.IsNullOrWhiteSpace(ApiKeyBox.Password);
        var showSetup = needsKey && empty && !_keyTouched;
        KeySetup.IsOpen = showSetup;
        KeySetup.Title = Ui.TagOf(ProviderBox) == "gemini" ? "Add your Gemini API key to get started" : "Your Gemini fallback needs an API key";
        KeyLink.Visibility = showSetup ? Visibility.Collapsed : Visibility.Visible; // avoid two links to the same page
        KeyWarning.Visibility = needsKey && empty && _keyTouched ? Visibility.Visible : Visibility.Collapsed;
        CopyKeyButton.IsEnabled = !empty;
    }

    // ── Saving ──────────────────────────────────────────────────────────────

    private void Save()
    {
        if (_loading) return;
        S.AiProvider = Ui.TagOf(ProviderBox);
        S.GeminiApiKey = ApiKeyBox.Password.Trim();
        S.GeminiModel = Ui.TagOf(ModelBox) is { Length: > 0 } model ? model : Catalog.DefaultGeminiModel;
        S.GeminiFallbackModel = Ui.TagOf(FallbackModelBox);
        S.FallbackProvider = Ui.TagOf(FallbackProviderBox);
        S.FallbackLmStudioUrl = FallbackLmUrlBox.Text.Trim() is { Length: > 0 } fallbackUrl ? fallbackUrl : Catalog.DefaultLmStudioUrl;
        S.FallbackLmStudioModel = FallbackLmModelBox.Text.Trim();
        S.LmStudioUrl = LmUrlBox.Text.Trim() is { Length: > 0 } url ? url : Catalog.DefaultLmStudioUrl;
        S.LmStudioModel = LmModelBox.Text.Trim();
        S.AutoSelectAll = AutoSelectSwitch.IsOn;
        App.Store.SaveSettings();
        UpdateKeyWarning();
        App.Main?.FlashSaved();
    }

    // Dropdowns and switches commit at once; text fields settle briefly first.
    private void SaveSoon()
    {
        if (_loading) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save();
        PopulateLimitModels();
    }

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplyProviderUi();
        Save();
        PopulateLimitModels();
    }

    private void Text_Changed(object sender, TextChangedEventArgs e) => SaveSoon();

    private void ApiKey_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _keyTyped = true;
        if (!string.IsNullOrWhiteSpace(ApiKeyBox.Password)) _keyHadValue = true;
        else if (_keyHadValue) _keyTouched = true;
        UpdateKeyWarning();
        SaveSoon();
    }

    private void ApiKey_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_keyTyped) _keyTouched = true;
        UpdateKeyWarning();
        if (_saveTimer.IsEnabled) { _saveTimer.Stop(); Save(); }
        _ = LoadAutomaticLimitsAsync(Ui.TagOf(LimitsModelBox), _limitsLoadId);
    }

    private async void CopyKey_Click(object sender, RoutedEventArgs e)
    {
        if (!Ui.Copy(ApiKeyBox.Password.Trim())) return;
        CopyKeyButton.Content = "Copied";
        await Task.Delay(1500);
        CopyKeyButton.Content = "Copy";
    }

    private void UpdateLayoutSpace()
    {
        var undo = S.GetHotkey(Catalog.HotkeyUndo);
        LayoutSpaceRow.Description = !Native.KeyboardLayouts.Installed().HasBoth
            ? "Needs a Ukrainian and an English keyboard in Windows Settings → Time & language"
            : "ghbdsn and two spaces become привіт, and the layout changes. " +
              (undo.Length > 0 ? $"{undo} takes it back. " : "") + "What you type is followed in memory only and never saved";
    }

    private void LayoutSpace_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.LayoutDoubleSpace = LayoutSpaceSwitch.IsOn;
        App.Store.SaveSettings();
        App.ApplyHotkeys();
        App.Main?.FlashSaved();
    }

    private void AutoStart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (!App.ApplyAutoStart(AutoStartSwitch.IsOn))
        {
            _loading = true;
            AutoStartSwitch.IsOn = S.AutoStart;
            _loading = false;
            return;
        }
        S.AutoStart = AutoStartSwitch.IsOn;
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
    }

    private void Timeout_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        if (double.IsNaN(sender.Value))
        {
            sender.Value = S.RequestTimeoutSeconds;
            return;
        }
        S.RequestTimeoutSeconds = (int)Math.Clamp(Math.Round(sender.Value), 1, 300);
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
    }

    // ── Shortcuts ───────────────────────────────────────────────────────────

    private void BuildHotkeys()
    {
        // The voice trigger has its own row under Voice input: it can be a mouse button too.
        foreach (var hotkey in Catalog.Hotkeys.Where(hotkey => hotkey.Id != Catalog.HotkeyVoice))
            HotkeyList.Children.Add(HotkeyRow(hotkey.Id, hotkey.Label));
        BuildActionHotkeys();
    }

    private void BuildActionHotkeys()
    {
        foreach (var key in _hotkeyWarnings.Keys.Where(key => key.StartsWith(Catalog.ActionHotkeyPrefix, StringComparison.Ordinal)).ToList())
            _hotkeyWarnings.Remove(key);
        ActionHotkeyList.Children.Clear();
        foreach (var action in S.ActionList())
            ActionHotkeyList.Children.Add(HotkeyRow(Catalog.ActionHotkeyPrefix + action.Id, S.ActionLabel(action.Id)));
    }

    private FrameworkElement HotkeyRow(string id, string label)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        var warning = new TextBlock
        {
            Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Brush("SystemFillColorCriticalBrush"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
        };
        _hotkeyWarnings[id] = warning;
        text.Children.Add(warning);
        grid.Children.Add(text);

        var box = Ui.HotkeyBox(S.GetHotkey(id), value =>
        {
            S.Hotkeys[id] = value;
            App.Store.SaveSettings();
            App.Main?.FlashSaved();
            if (id == Catalog.HotkeyFixGrammar) UpdateAutoSelectLabel();
        });
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        return grid;
    }

    private void UpdateHotkeyWarnings()
    {
        foreach (var (id, warning) in _hotkeyWarnings)
        {
            var problem = App.HotkeyProblems.TryGetValue(id, out var status) ? status : HotkeyStatus.Ok;
            warning.Text = problem switch
            {
                HotkeyStatus.Taken => "Another app already uses this shortcut. Pick a different one.",
                HotkeyStatus.Duplicate => "Already used by another action here.",
                HotkeyStatus.Invalid => "Not a valid shortcut.",
                _ => ""
            };
            warning.Visibility = problem == HotkeyStatus.Ok ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // ── Model limits ────────────────────────────────────────────────────────

    private (TextBox Box, string Field)[] LimitBoxes =>
    [
        (LimitRpm, "rpm"), (LimitTpm, "tpm"), (LimitRpd, "rpd"), (LimitTpd, "tpd"),
        (LimitMaxInput, "maxInputTokens"), (LimitMaxOutput, "maxOutputTokens")
    ];

    private void PopulateLimitModels()
    {
        var previous = Ui.TagOf(LimitsModelBox);
        var wasLoading = _loading;
        _loading = true;
        LimitsModelBox.Items.Clear();
        var keys = new HashSet<string>();
        void Add(string label, string key) { if (keys.Add(key)) LimitsModelBox.Items.Add(Ui.Item(label, key)); }

        foreach (var box in new[] { ModelBox, FallbackModelBox })
            foreach (var item in box.Items.OfType<ComboBoxItem>())
                Add((string)item.Content, ModelLimiter.Key("gemini", (string)item.Tag));
        var local = Ui.TagOf(ProviderBox) == "lmstudio";
        var localUrl = LmUrlBox.Text.Trim() is { Length: > 0 } url ? url : Catalog.DefaultLmStudioUrl;
        if (local)
            Add($"LM Studio: {(LmModelBox.Text.Trim() is { Length: > 0 } m ? m : "server default")}", ModelLimiter.Key("lmstudio", LmModelBox.Text.Trim(), localUrl));
        if (Ui.TagOf(FallbackProviderBox) == "lmstudio")
        {
            var fallbackUrl = FallbackLmUrlBox.Text.Trim() is { Length: > 0 } f ? f : Catalog.DefaultLmStudioUrl;
            Add($"LM Studio fallback: {(FallbackLmModelBox.Text.Trim() is { Length: > 0 } fm ? fm : "server default")}", ModelLimiter.Key("lmstudio", FallbackLmModelBox.Text.Trim(), fallbackUrl));
        }
        var preferred = local ? ModelLimiter.Key("lmstudio", LmModelBox.Text.Trim(), localUrl) : ModelLimiter.Key("gemini", Ui.TagOf(ModelBox));
        Ui.Select(LimitsModelBox, keys.Contains(previous) ? previous : preferred);
        _loading = wasLoading;
        RenderLimits();
    }

    private void RenderLimits()
    {
        var loadId = ++_limitsLoadId;
        var key = Ui.TagOf(LimitsModelBox);
        if (key.Length == 0) return;
        var local = key.StartsWith("lmstudio:", StringComparison.Ordinal);
        LimitsGeminiHelp.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        LimitsLocalHelp.Visibility = local ? Visibility.Visible : Visibility.Collapsed;

        var enabled = ModelLimiter.BudgetsEnabled(S);
        var profile = S.ModelLimits.GetValueOrDefault(key);
        var wasLoading = _loading;
        _loading = true;
        LimitsSwitch.IsOn = enabled;
        _loading = wasLoading;
        LimitsFields.Visibility = SaveLimitsButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        LimitsSummary.Text = !enabled ? "Off" : profile != null ? "On" : "On · not set";
        LimitsSummary.Foreground = Ui.Brush(enabled && profile == null ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
        LimitRpm.Text = profile?.Rpm.ToString() ?? "";
        LimitTpm.Text = profile?.Tpm.ToString() ?? "";
        LimitRpd.Text = profile?.Rpd.ToString() ?? "";
        LimitTpd.Text = profile?.Tpd is > 0 ? profile.Tpd.ToString() : "";
        LimitMaxInput.Text = profile?.MaxInputTokens.ToString() ?? "";
        LimitMaxOutput.Text = profile?.MaxOutputTokens.ToString() ?? "";
        LimitsError.Visibility = Visibility.Collapsed;

        var now = ModelLimiter.NowMs;
        var usage = ModelLimiter.CurrentUsage(App.Store.GetUsage(key), now);
        var state = !enabled ? "Custom budgets off. No setup required."
            : profile != null ? "Budget saved."
            : "Budget not configured. Requests are blocked while enabled.";
        LimitsUsage.Text = $"{state} This minute: {usage.Entries.Count} requests · {usage.Entries.Sum(entry => entry.Tokens):N0} input tokens. " +
                           $"Today: {usage.RequestsDay} requests · {usage.TokensDay:N0} input tokens." +
                           (usage.CooldownUntil > now ? $" Cooling down for {Math.Ceiling((usage.CooldownUntil - now) / 1000.0)} seconds." : "");
        _ = LoadAutomaticLimitsAsync(key, loadId);
    }

    private async Task LoadAutomaticLimitsAsync(string key, int loadId)
    {
        if (key.Length == 0) return;
        if (!key.StartsWith("gemini:", StringComparison.Ordinal))
        {
            LimitsAutomatic.Text = "Local models use the context window configured in LM Studio.";
            return;
        }
        if (string.IsNullOrWhiteSpace(S.GeminiApiKey))
        {
            LimitsAutomatic.Text = "Add your Gemini API key to load model input/output limits automatically.";
            return;
        }
        // No network call while the section is closed; it loads when opened.
        if (!LimitsExpander.IsExpanded) { LimitsAutomatic.Text = ""; return; }
        LimitsAutomatic.Text = "Loading this model's input/output limits…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var caps = await App.Ai.GetGeminiModelCapsAsync(key["gemini:".Length..], timeout.Token);
            if (loadId != _limitsLoadId || key != Ui.TagOf(LimitsModelBox)) return;
            LimitsAutomatic.Text = $"Automatic model limits: {caps.InputTokenLimit:N0} input tokens · {caps.OutputTokenLimit:N0} output tokens.";
            if (LimitMaxInput.Text.Length == 0) LimitMaxInput.Text = caps.InputTokenLimit.ToString();
            if (LimitMaxOutput.Text.Length == 0) LimitMaxOutput.Text = caps.OutputTokenLimit.ToString();
        }
        catch (Exception error)
        {
            if (loadId == _limitsLoadId && key == Ui.TagOf(LimitsModelBox))
                LimitsAutomatic.Text = error is OperationCanceledException ? "Could not load model token limits." : error.Message;
        }
    }

    private void LimitsModel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) RenderLimits();
    }

    private void LimitsSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.ModelLimitsEnabled = LimitsSwitch.IsOn;
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        RenderLimits();
    }

    private void SaveLimits_Click(object sender, RoutedEventArgs e)
    {
        var key = Ui.TagOf(LimitsModelBox);
        if (key.Length == 0 || !LimitsSwitch.IsOn) return;
        var values = new Dictionary<string, long>();
        foreach (var (box, field) in LimitBoxes)
        {
            var text = box.Text.Trim().Replace(",", "").Replace(" ", "").Replace(" ", "");
            var optional = field == "tpd";
            long value = 0;
            if (!(optional && text.Length == 0) && (!long.TryParse(text, out value) || value < (optional ? 0 : 1)))
            {
                LimitsError.Text = "Enter positive whole numbers. Daily input tokens can be blank or zero.";
                LimitsError.Visibility = Visibility.Visible;
                box.Focus(FocusState.Programmatic);
                return;
            }
            values[field] = value;
        }
        S.ModelLimits[key] = new ModelLimitProfile
        {
            Rpm = values["rpm"], Tpm = values["tpm"], Rpd = values["rpd"], Tpd = values["tpd"],
            MaxInputTokens = values["maxInputTokens"], MaxOutputTokens = values["maxOutputTokens"]
        };
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        RenderLimits();
    }
}
