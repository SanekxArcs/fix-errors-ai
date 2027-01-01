namespace FixErrors.Core;

public sealed record GeminiModel(string Id, string Label);

/// <summary>
/// Actions, default prompts and the Gemini model list. Mirrors
/// "extension for browsers/constants.js" in this repository;
/// update both when one changes.
/// </summary>
public static class Catalog
{
    public const string AppName = "Fix Errors AI";
    public const string RepositoryUrl = "https://github.com/SanekxArcs/fix-errors-ai";

    // Flash-Lite is the sweet spot for short rewrites: fast, cheap, and more than
    // capable enough for grammar and tone work.
    public const string DefaultGeminiModel = "gemini-3.5-flash-lite";

    // How many edits the History page keeps in full. Older ones are folded into the
    // all-time totals; the mistakes dictionary keeps what it learned from them.
    public const int HistoryLimit = 2000;

    public const string DefaultLmStudioUrl = "http://localhost:1234";

    // How long one provider attempt may take before the request fails with a
    // retryable error. Overridable with the RequestTimeoutSeconds setting.
    public const int DefaultRequestTimeoutSeconds = 30;

    public const string Translit = "translit";
    public const string AiPrompt = "aiPrompt";
    public const string ReplyAssist = "replyAssist";
    public const string FixGrammar = "fixGrammar";

    /// <summary>Dictation with the voice shortcut. Not in the action list.</summary>
    public const string Voice = "voice";

    private const string ReplyAssistPrompt =
        "You are a writing refinement assistant.\n" +
        "Your only task is to take user-written text and refine it so it becomes clear, professional, and well-structured while:\n" +
        "- Preserving the original intent, meaning, and personal voice\n" +
        "- Matching the tone of the surrounding conversation (given as context)\n" +
        "\n" +
        "You must never add new ideas, facts, or content that wasn't in the user text.\n" +
        "\n" +
        "Rules:\n" +
        "1. Preserve the intent and emotional nuance of the user text.\n" +
        "2. Refer the message tone and context from given messages and include it in answer.\n" +
        "3. Output only the refined text. Do not include explanations or notes.";

    /// <summary>
    /// The actions a new install starts with, in menu order. The user's own list
    /// (renamed, edited, reordered, deleted, added to) lives in the settings; this
    /// is what "Restore defaults" goes back to. A null prompt means the action has
    /// no editable instruction.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, string Label, string? Prompt)> Actions =
    [
        ("fixGrammar", "Fix spelling & grammar", "Fix the typos and grammar in the following text. Keep the language the same. If the text looks like a message, use a casual but correct style. Only return the fixed text without quotes or explanations."),
        ("addPolish", "Add polish", "Polish and refine the following text to make it more professional and eloquent while preserving the original meaning and language. Only return the polished text without quotes or explanations."),
        ("toneFormal", "Change tone → Formal", "Rewrite the following text in a formal tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ("toneCasual", "Change tone → Casual", "Rewrite the following text in a casual, friendly tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ("toneEmpathetic", "Change tone → Empathetic", "Rewrite the following text in an empathetic, warm, and understanding tone. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ("toneEmojis", "Change tone → Add emojis", "Rewrite the following text and add relevant emojis to make it more expressive and engaging. Fix any grammar issues. Keep the same language. Only return the rewritten text without quotes or explanations."),
        ("emailStyle", "Rewrite → Official email", "Rewrite the following text as a professional, official business email. Fix any grammar issues. Use proper email structure and formal language. Only return the email body without quotes or explanations."),
        ("makeShorter", "Make shorter", "Shorten the following text while preserving the key message. Fix any grammar issues. Keep the same language. Only return the shortened text without quotes or explanations."),
        ("makeLonger", "Make longer", "Expand the following text with more detail and context while preserving the original meaning. Fix any grammar issues. Keep the same language. Only return the expanded text without quotes or explanations."),
        ("translatePolish", "Translate → Polish", "Translate the following text to Polish. Ensure correct grammar and natural-sounding Polish. Only return the translated text without quotes or explanations."),
        ("translateUkrainian", "Translate → Ukrainian", "Translate the following text to Ukrainian. Ensure correct grammar and natural-sounding Ukrainian. Only return the translated text without quotes or explanations."),
        ("translateEnglish", "Translate → English (US)", "Translate the following text to American English. Ensure correct grammar and natural-sounding American English. Only return the translated text without quotes or explanations."),
        ("formatMarkdown", "Format → Markdown", "Format the following text using proper Markdown syntax (headings, lists, bold, italic, code blocks, etc. where relevant). Fix any grammar issues. Only return the formatted Markdown text without explanations."),
        ("formatSlack", "Format → Slack message", "Format the following text as a well-structured Slack message using Slack formatting (*bold*, _italic_, `code`, and bullet points). Fix any grammar issues. Keep it concise and clear. Only return the formatted message without explanations."),
        ("translit", "Fix keyboard layout (UA↔EN)", null),
        ("aiPrompt", "Use the text as an AI prompt", null),
        ("replyAssist", "Reply Assist", ReplyAssistPrompt),
    ];

    public static readonly IReadOnlyDictionary<string, string?> DefaultPrompts =
        Actions.ToDictionary(a => a.Id, a => a.Prompt);

    public static readonly IReadOnlyDictionary<string, string> ActionLabels =
        Actions.ToDictionary(a => a.Id, a => a.Label);

    public static bool IsAction(string? id) => id != null && DefaultPrompts.ContainsKey(id);

    public static bool IsBuiltIn(string? id) => IsAction(id);

    /// <summary>False for the two actions that never send an editable instruction.</summary>
    public static bool HasPrompt(string id) => !NoPromptActions.ContainsKey(id);

    public static ActionDef? DefaultAction(string? id)
    {
        foreach (var action in Actions)
            if (action.Id == id) return new ActionDef { Id = action.Id, Label = action.Label, Prompt = action.Prompt ?? "" };
        return null;
    }

    /// <summary>The default list, with prompts edited in version 1.0 (a map of id to prompt) applied.</summary>
    public static List<ActionDef> DefaultActions(IReadOnlyDictionary<string, string>? legacyPrompts = null) =>
        Actions.Select(action => new ActionDef
        {
            Id = action.Id,
            Label = action.Label,
            Prompt = legacyPrompts != null && HasPrompt(action.Id) && legacyPrompts.TryGetValue(action.Id, out var edited) && !string.IsNullOrWhiteSpace(edited)
                ? edited
                : action.Prompt ?? ""
        }).ToList();

    public static string TranslatePrompt(string language) =>
        $"Translate the following text to {language}. Ensure correct grammar and natural-sounding {language}. " +
        "Only return the translated text without quotes or explanations.";

    public static string LabelFor(string? action) =>
        action != null && ActionLabels.TryGetValue(action, out var label) ? label : ActionLabels[FixGrammar];

    /// <summary>Actions that never use a prompt template, with the note shown instead of an editor.</summary>
    public static readonly IReadOnlyDictionary<string, string> NoPromptActions = new Dictionary<string, string>
    {
        [Translit] = "Works offline. Swaps characters typed in the wrong keyboard layout. No AI prompt involved.",
        [AiPrompt] = "Your selected text is sent to the AI as the prompt."
    };

    // Mirrors ai.google.dev/gemini-api/docs/models (checked 2026-09-13), ordered
    // with the recommended default first, then newest to oldest.
    public static readonly IReadOnlyList<GeminiModel> GeminiModels =
    [
        new("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite (recommended)"),
        new("gemini-3.8-flash", "Gemini 3.8 Flash (most capable)"),
        new("gemini-3.7-flash", "Gemini 3.7 Flash"),
        new("gemini-3.6-flash", "Gemini 3.6 Flash"),
        new("gemini-3.5-flash", "Gemini 3.5 Flash"),
        new("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite"),
        new("gemini-3.1-pro-preview", "Gemini 3.1 Pro (preview)"),
        new("gemini-3-flash-preview", "Gemini 3 Flash (preview)"),
        new("gemini-2.5-pro", "Gemini 2.5 Pro (legacy)"),
        new("gemini-2.5-flash", "Gemini 2.5 Flash (legacy)"),
        new("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite (legacy)"),
    ];

    // ── Global shortcuts ────────────────────────────────────────────────────

    public const string HotkeyFixGrammar = "fixGrammar";
    public const string HotkeyFixSelected = "fixSelected";
    public const string HotkeyReplyAssist = "replyAssist";
    public const string HotkeyReview = "review";
    public const string HotkeyActionMenu = "actionMenu";
    public const string HotkeyTranslit = "translit";
    public const string HotkeyToggleWindow = "toggleWindow";
    public const string HotkeyVoice = "voice";
    public const string HotkeyUndo = "undo";
    public const string ActionHotkeyPrefix = "action:";

    /// <summary>The cancel shortcut is fixed and only registered while a request is running.</summary>
    public const string CancelHotkey = "Alt+Shift+Esc";

    /// <summary>
    /// Terminals, where Backspace and double spaces mean something else, and password managers:
    /// the layout fix with two spaces stays out of them.
    /// </summary>
    private static readonly HashSet<string> TypingPrivateApps =
    [
        "windowsterminal", "openconsole", "conhost", "cmd", "powershell", "pwsh", "mintty", "alacritty", "wezterm-gui", "putty", "kitty", "hyper", "tabby", "wsl",
        "1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane", "enpass", "protonpass", "credentialuibroker", "logonui"
    ];

    public static bool KeepsTypingPrivate(string processName) => TypingPrivateApps.Contains(Settings.AppKey(processName).Replace(" ", ""));

    /// <summary>
    /// Browsers are put into "Apps where it stays off" to leave the shortcuts to the browser extension.
    /// The extension has no layout fix with two spaces, so that one goes on working in them.
    /// </summary>
    private static readonly HashSet<string> Browsers =
        ["chrome", "chromium", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "librewolf", "waterfox"];

    /// <summary>Whether the layout fix with two spaces works in this program.</summary>
    /// <param name="disabled">The program is in "Apps where it stays off".</param>
    public static bool FixesLayoutIn(string processName, bool disabled) =>
        !KeepsTypingPrivate(processName) && (!disabled || Browsers.Contains(Settings.AppKey(processName)));

    /// <summary>Main shortcuts: id, label, default accelerator. The first four match the browser extension.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Default)> Hotkeys =
    [
        (HotkeyFixGrammar, "Fix spelling & grammar", "Alt+Shift+F"),
        (HotkeyFixSelected, "Fix selected text immediately", "Alt+Shift+G"),
        (HotkeyReplyAssist, "Reply Assist", "Alt+Shift+A"),
        (HotkeyReview, "Review before applying (selection optional)", "Alt+Shift+R"),
        (HotkeyActionMenu, "AI Text Tools menu at the cursor", "Alt+Shift+M"),
        (HotkeyTranslit, "Fix keyboard layout (UA↔EN)", "Alt+Shift+L"),
        (HotkeyUndo, "Undo the last change", "Alt+Shift+Z"),
        // Not a registered shortcut: a key combination or mouse button watched by input hooks (VoiceTrigger).
        (HotkeyVoice, "Voice input: hold to talk, or click to start and again to finish (beta)", "Alt+Shift+V"),
        (HotkeyToggleWindow, "Show or hide the app window", ""),
    ];
}
