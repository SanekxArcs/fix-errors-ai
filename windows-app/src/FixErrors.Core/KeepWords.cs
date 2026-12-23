namespace FixErrors.Core;

/// <summary>The user's own names and terms, which the AI has to leave as they are. The same rules as the Android app.</summary>
public static class KeepWords
{
    private const int MaxWords = 200;

    /// <summary>One per line or separated by commas, as typed on the Prompts page.</summary>
    public static IReadOnlyList<string> Parse(string? text) =>
        (text ?? "").Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct().Take(MaxWords).ToList();

    /// <summary>The sentence added to a prompt, or "" when there are no words.</summary>
    public static string Instruction(string? text)
    {
        var words = Parse(text);
        return words.Count == 0 ? "" : $"Spell these names and terms exactly as written here, and never correct, translate or replace them: {string.Join(", ", words)}.";
    }
}
