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
    public int RequestTimeoutSeconds { get; set; } = Catalog.DefaultRequestTimeoutSeconds;

    public Dictionary<string, string> CustomPrompts { get; set; } = new();
    public Dictionary<string, ModelLimitProfile> ModelLimits { get; set; } = new();
    public bool? ModelLimitsEnabled { get; set; }

    /// <summary>Only shortcuts the user changed. An empty value turns a shortcut off.</summary>
    public Dictionary<string, string> Hotkeys { get; set; } = new();
    public bool AutoStart { get; set; }

    public string GetHotkey(string id)
    {
        if (Hotkeys.TryGetValue(id, out var value)) return value ?? "";
        foreach (var hotkey in Catalog.Hotkeys)
            if (hotkey.Id == id) return hotkey.Default;
        return "";
    }

    public string PromptFor(string action)
    {
        if (CustomPrompts.TryGetValue(action, out var custom) && !string.IsNullOrWhiteSpace(custom)) return custom;
        if (Catalog.DefaultPrompts.TryGetValue(action, out var prompt) && prompt != null) return prompt;
        return Catalog.DefaultPrompts[Catalog.FixGrammar]!;
    }

    public TimeSpan RequestTimeout =>
        TimeSpan.FromSeconds(RequestTimeoutSeconds >= 1 ? Math.Min(RequestTimeoutSeconds, 300) : Catalog.DefaultRequestTimeoutSeconds);
}
