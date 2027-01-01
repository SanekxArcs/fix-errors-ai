using System.Text.Json.Serialization;

namespace FixErrors.Core;

public sealed class TokenUsage
{
    public long? Input { get; set; }
    public long? Output { get; set; }
    public long? Total { get; set; }
}

/// <summary>One edit. The JSON shape matches the browser extension's history entries.</summary>
public sealed class HistoryEntry
{
    public string Timestamp { get; set; } = "";
    public string Original { get; set; } = "";
    public string Fixed { get; set; } = "";
    public string? Action { get; set; }
    /// <summary>False when the result could not be put back into the app; null when there was nothing to replace (Compose).</summary>
    public bool? Applied { get; set; }
    public string? ApplyError { get; set; }
    public TokenUsage? Tokens { get; set; }
    public long ResponseTimeMs { get; set; }
    /// <summary>What wrote a dictation down (<see cref="VoiceEngines"/>). Left out for everything else.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? VoiceEngine { get; set; }
}

public sealed class LifetimeStats
{
    public long Count { get; set; }
    public long TotalTimeMs { get; set; }
    public long TotalTokens { get; set; }
}

public sealed class CorrectionExample
{
    public string Before { get; set; } = "";
    public string Del { get; set; } = "";
    public string Ins { get; set; } = "";
    public string After { get; set; } = "";
}

public sealed class MistakeItem
{
    public string Kind { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public int Count { get; set; }
    public string? First { get; set; }
    public string? Last { get; set; }
    public CorrectionExample? Example { get; set; }
}

public sealed class Mistakes
{
    public int Version { get; set; } = 1;
    public int Analyzed { get; set; }
    public Dictionary<string, int> Totals { get; set; } = new();
    public Dictionary<string, MistakeItem> Items { get; set; } = new();
}

public sealed class MistakesSummary
{
    public string Text { get; set; } = "";
    public string At { get; set; } = "";
    public int Analyzed { get; set; }
}

public sealed class ModelLimitProfile
{
    public long Rpm { get; set; }
    public long Tpm { get; set; }
    public long Rpd { get; set; }
    /// <summary>Daily input tokens; 0 or null turns the cap off.</summary>
    public long? Tpd { get; set; }
    public long MaxInputTokens { get; set; }
    public long MaxOutputTokens { get; set; }
}

public sealed class UsageEntry
{
    public long At { get; set; }
    public long Tokens { get; set; }
}

public sealed class ModelUsageRecord
{
    public string Day { get; set; } = "";
    public long RequestsDay { get; set; }
    public long TokensDay { get; set; }
    public List<UsageEntry> Entries { get; set; } = new();
    public long CooldownUntil { get; set; }
}

/// <summary>One entry of the action list: its name in the menus and the instruction sent to the AI.</summary>
public sealed class ActionDef
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Prompt { get; set; } = "";
}

/// <summary>An action in a menu, or a submenu when it has children.</summary>
public sealed record ActionMenuItem(string Title, string? Id = null, IReadOnlyList<ActionMenuItem>? Children = null);

public sealed class Settings
{
    public string AiProvider { get; set; } = "gemini";

    /// <summary>Kept in memory only; saved encrypted in <see cref="GeminiApiKeyProtected"/>.</summary>
    [JsonIgnore] public string GeminiApiKey { get; set; } = "";
    public string? GeminiApiKeyProtected { get; set; }

    public string GeminiModel { get; set; } = Catalog.DefaultGeminiModel;
    public string GeminiFallbackModel { get; set; } = "";
    public string FallbackProvider { get; set; } = "none";
    public string FallbackLmStudioUrl { get; set; } = Catalog.DefaultLmStudioUrl;
    public string FallbackLmStudioModel { get; set; } = "";
    public string LmStudioUrl { get; set; } = Catalog.DefaultLmStudioUrl;
    public string LmStudioModel { get; set; } = "";

    /// <summary>When nothing is selected, the main fix shortcut selects the whole focused field first.</summary>
    public bool AutoSelectAll { get; set; }
    /// <summary>A second space in a row fixes the words before it when they were typed in the wrong layout.</summary>
    public bool LayoutDoubleSpace { get; set; }
    public int RequestTimeoutSeconds { get; set; } = Catalog.DefaultRequestTimeoutSeconds;

    /// <summary>Version 1.0 kept only the edited prompts of a fixed list. Read once to build <see cref="Actions"/>.</summary>
    public Dictionary<string, string> CustomPrompts { get; set; } = new();

    /// <summary>The user's own action list in menu order. Null until it is first changed.</summary>
    public List<ActionDef>? Actions { get; set; }

    /// <summary>Names and terms the AI must not change, one per line.</summary>
    public string KeepWords { get; set; } = "";

    // Look of the app: a colour set ("system", "brand", "mono", "violet") and "system", "light" or "dark".
    public string Theme { get; set; } = "system";
    public string ThemeMode { get; set; } = "system";

    // Look of the message shown while an action runs and when it is done.
    public string ToastPosition { get; set; } = "bottomRight";
    public string ToastStyle { get; set; } = "system";
    public string ToastBackground { get; set; } = "";
    public string ToastTextColor { get; set; } = "";
    public int ToastTextSize { get; set; } = 14;
    public int ToastSeconds { get; set; } = 5;

    // Dictation with the voice shortcut.
    public bool VoiceEnabled { get; set; }
    /// <summary>What writes the speech down: an id from <see cref="VoiceEngines"/>.</summary>
    public string VoiceEngine { get; set; } = VoiceEngines.Gemini;
    /// <summary>The spoken language, for an engine that has to be told.</summary>
    public string VoiceLanguage { get; set; } = "uk";
    public bool VoiceFixGrammar { get; set; } = true;
    /// <summary>Keep the microphone open while voice input is on, so the half second before the trigger is kept.</summary>
    public bool VoiceKeepMicReady { get; set; }
    public bool VoiceEscCancels { get; set; } = true;
    public bool VoiceBeep { get; set; }
    public bool VoiceTrailingSpace { get; set; }
    /// <summary>A clicked recording ends by itself after this much silence; 0 turns that off.</summary>
    public int VoiceSilenceMs { get; set; }
    public static readonly int[] VoiceSilencesMs = [0, 1000, 1500, 2000, 3000, 5000, 10000];

    public const int MinToastTextSize = 11, MaxToastTextSize = 24, MinToastSeconds = 1, MaxToastSeconds = 15;

    public Dictionary<string, ModelLimitProfile> ModelLimits { get; set; } = new();
    public bool? ModelLimitsEnabled { get; set; }

    /// <summary>Only shortcuts the user changed. An empty value turns a shortcut off.</summary>
    public Dictionary<string, string> Hotkeys { get; set; } = new();
    public bool AutoStart { get; set; }

    /// <summary>Programs where the shortcuts are switched off, as lower-case program names without ".exe".</summary>
    public List<string> DisabledApps { get; set; } = new();

    /// <summary>"C:\Apps\Chrome.exe", "chrome.exe" and " Chrome " all name the program "chrome".</summary>
    public static string AppKey(string? name)
    {
        var key = (name ?? "").Trim().Trim('"');
        var slash = key.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) key = key[(slash + 1)..];
        if (key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) key = key[..^4];
        return key.Trim().ToLowerInvariant();
    }

    public bool IsAppDisabled(string? name)
    {
        var key = AppKey(name);
        return key.Length > 0 && DisabledApps.Any(app => AppKey(app) == key);
    }

    public string GetHotkey(string id)
    {
        if (Hotkeys.TryGetValue(id, out var value)) return value ?? "";
        foreach (var hotkey in Catalog.Hotkeys)
            if (hotkey.Id == id) return hotkey.Default;
        return "";
    }

    /// <summary>The action list as the menus show it: the user's own, or the defaults.</summary>
    public IReadOnlyList<ActionDef> ActionList()
    {
        if (Actions == null) return Catalog.DefaultActions(CustomPrompts);
        var seen = new HashSet<string>();
        return Actions.Where(action => !string.IsNullOrEmpty(action.Id) && seen.Add(action.Id)).ToList();
    }

    /// <summary>A deleted default action still works where something refers to it, like a shortcut.</summary>
    public ActionDef? FindAction(string? id) =>
        ActionList().FirstOrDefault(action => action.Id == id) ?? Catalog.DefaultAction(id);

    public string ActionLabel(string? id)
    {
        if (id == null) return ActionLabel(Catalog.FixGrammar);
        if (id == Catalog.Voice) return "Voice input";
        var action = FindAction(id);
        if (action == null) return "Deleted action";
        return string.IsNullOrWhiteSpace(action.Label) ? "Untitled action" : action.Label;
    }

    /// <summary>
    /// The action list for a menu. Names like "Translate → Polish" that share the
    /// part before the arrow are folded into one submenu.
    /// </summary>
    public IReadOnlyList<ActionMenuItem> ActionMenu()
    {
        const string arrow = " → ";
        var actions = ActionList().Select(action =>
        {
            var label = ActionLabel(action.Id);
            var at = label.IndexOf(arrow, StringComparison.Ordinal);
            var split = at > 0 && at + arrow.Length < label.Length;
            return (action.Id, Label: label, Group: split ? label[..at] : null, Name: split ? label[(at + arrow.Length)..] : label);
        }).ToList();

        var menu = new List<ActionMenuItem>();
        var done = new HashSet<string>();
        foreach (var action in actions)
        {
            var group = action.Group == null ? [] : actions.Where(other => other.Group == action.Group).ToList();
            if (group.Count < 2) menu.Add(new ActionMenuItem(action.Label, action.Id));
            else if (done.Add(action.Group!))
                menu.Add(new ActionMenuItem(action.Group!, Children: group.Select(item => new ActionMenuItem(item.Name, item.Id)).ToList()));
        }
        return menu;
    }

    public string PromptFor(string action)
    {
        if (FindAction(action)?.Prompt is { } prompt && !string.IsNullOrWhiteSpace(prompt)) return prompt;
        if (Catalog.DefaultPrompts.TryGetValue(action, out var original) && !string.IsNullOrWhiteSpace(original)) return original;
        return Catalog.DefaultPrompts[Catalog.FixGrammar]!;
    }

    [JsonIgnore] public int ToastDurationMs => Math.Clamp(ToastSeconds, MinToastSeconds, MaxToastSeconds) * 1000;

    [JsonIgnore] public TimeSpan RequestTimeout =>
        TimeSpan.FromSeconds(RequestTimeoutSeconds >= 1 ? Math.Min(RequestTimeoutSeconds, 300) : Catalog.DefaultRequestTimeoutSeconds);
}
