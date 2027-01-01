using System.Text.RegularExpressions;

namespace FixErrors.Core;

public enum DiffType { Eq, Del, Ins }

public readonly record struct DiffOp(DiffType Type, string Token);

public sealed record Correction(string Kind, string From, string To, CorrectionExample Example);

public sealed record CorrectionResult(IReadOnlyList<DiffOp> Ops, double Similarity, IReadOnlyList<Correction> Corrections);

/// <summary>
/// Learning from corrections: a local word-level diff between the text you wrote
/// and the fixed text, plus a running dictionary of the corrections it finds.
/// Everything here runs on the device; no request is sent anywhere.
/// Port of "extension for browsers/learning.js".
/// </summary>
public static partial class Learning
{
    public static readonly IReadOnlyDictionary<string, string> KindLabels = new Dictionary<string, string>
    {
        ["spelling"] = "Spelling",
        ["punctuation"] = "Punctuation",
        ["capitalization"] = "Capitalization",
        ["missing"] = "Missing word",
        ["extra"] = "Extra word",
        ["wording"] = "Grammar & wording",
        ["spacing"] = "Spacing"
    };

    /// <summary>Kinds in the order above; spacing has no words to list.</summary>
    public static readonly IReadOnlyList<string> KindOrder =
        ["spelling", "punctuation", "capitalization", "missing", "extra", "wording", "spacing"];

    // Below this share of unchanged words the model rewrote the text rather than
    // corrected it, and the word pairs the diff finds are noise.
    public const double MinSimilarity = 0.5;
    private const int MistakeItemLimit = 1500;
    private const int MistakeTextLimit = 60;
    private const int MistakeWordLimit = 4;
    private const int ExampleContextChars = 24;
    // Largest changed region (original tokens x fixed tokens) the diff will align.
    private const long DiffCellLimit = 2_000_000;

    // Words (with inner apostrophes and hyphens), whitespace runs, and single
    // punctuation marks. Joining the tokens gives the text back exactly.
    [GeneratedRegex(@"[\p{L}\p{N}\p{M}]+(?:['’ʼ-][\p{L}\p{N}\p{M}]+)*|\s+|[\uD800-\uDBFF][\uDC00-\uDFFF]|[^\s\p{L}\p{N}\p{M}]")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"[\p{L}\p{N}]")]
    private static partial Regex WordPattern();

    private static bool IsWordToken(string token) => WordPattern().IsMatch(token);
    private static bool IsSpaceToken(string token) => token.Length > 0 && token.All(char.IsWhiteSpace);

    /// <summary>Only "Fix spelling &amp; grammar" results describe mistakes; the other actions rewrite on purpose.</summary>
    public static bool IsLearningAction(string? action) => action is null or Catalog.FixGrammar;

    public static List<string> Tokenize(string? text)
    {
        var tokens = new List<string>();
        foreach (Match match in TokenPattern().Matches(text ?? "")) tokens.Add(match.Value);
        return tokens;
    }

    /// <summary>Token-level diff. Returns null when the changed region is too large to align.</summary>
    public static List<DiffOp>? Diff(string? original, string? fixedText)
    {
        var a = Tokenize(original);
        var b = Tokenize(fixedText);
        var start = 0;
        while (start < a.Count && start < b.Count && a[start] == b[start]) start++;
        int endA = a.Count, endB = b.Count;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }
        int n = endA - start, m = endB - start;
        if ((long)n * m > DiffCellLimit) return null;

        // Longest common subsequence over the changed middle.
        var width = m + 1;
        var table = new ushort[(n + 1) * width];
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                table[i * width + j] = a[start + i - 1] == b[start + j - 1]
                    ? (ushort)(table[(i - 1) * width + j - 1] + 1)
                    : Math.Max(table[(i - 1) * width + j], table[i * width + j - 1]);
            }
        }
        var middle = new List<DiffOp>();
        int x = n, y = m;
        while (x > 0 || y > 0)
        {
            if (x > 0 && y > 0 && a[start + x - 1] == b[start + y - 1])
            {
                middle.Add(new DiffOp(DiffType.Eq, a[start + x - 1])); x--; y--;
            }
            else if (y > 0 && (x == 0 || table[x * width + y - 1] >= table[(x - 1) * width + y]))
            {
                middle.Add(new DiffOp(DiffType.Ins, b[start + y - 1])); y--;
            }
            else
            {
                middle.Add(new DiffOp(DiffType.Del, a[start + x - 1])); x--;
            }
        }
        middle.Reverse();

        var ops = new List<DiffOp>(a.Count + middle.Count);
        for (var i = 0; i < start; i++) ops.Add(new DiffOp(DiffType.Eq, a[i]));
        ops.AddRange(middle);
        for (var i = endA; i < a.Count; i++) ops.Add(new DiffOp(DiffType.Eq, a[i]));
        return ops;
    }

    // Share of the words that survived the fix (0..1). A corrected typo or capital
    // letter still counts as the same word, so a text full of typos stays "similar"
    // while a rewrite does not. Punctuation is ignored.
    private static double Similarity(List<DiffOp> ops, List<Correction> corrections)
    {
        int kept = 0, originalWords = 0, fixedWords = 0;
        foreach (var op in ops)
        {
            if (!IsWordToken(op.Token)) continue;
            if (op.Type != DiffType.Ins) originalWords++;
            if (op.Type != DiffType.Del) fixedWords++;
            if (op.Type == DiffType.Eq) kept++;
        }
        kept += corrections.Count(c => c.Kind is "spelling" or "capitalization");
        var words = Math.Max(originalWords, fixedWords);
        return words > 0 ? Math.Min(1, (double)kept / words) : 1;
    }

    /// <summary>Edit distance where swapping two neighbouring letters counts as one edit.</summary>
    public static int EditDistance(string a, string b)
    {
        int rows = a.Length + 1, cols = b.Length + 1;
        var d = new int[rows, cols];
        for (var r = 0; r < rows; r++) d[r, 0] = r;
        for (var c = 0; c < cols; c++) d[0, c] = c;
        for (var r = 1; r < rows; r++)
        {
            for (var c = 1; c < cols; c++)
            {
                var cost = a[r - 1] == b[c - 1] ? 0 : 1;
                d[r, c] = Math.Min(Math.Min(d[r - 1, c] + 1, d[r, c - 1] + 1), d[r - 1, c - 1] + cost);
                if (r > 1 && c > 1 && a[r - 1] == b[c - 2] && a[r - 2] == b[c - 1])
                    d[r, c] = Math.Min(d[r, c], d[r - 2, c - 2] + 1);
            }
        }
        return d[rows - 1, cols - 1];
    }

    public static string ClassifyWordChange(string from, string to)
    {
        if (from.Length == 0) return "missing";
        if (to.Length == 0) return "extra";
        string lowerFrom = from.ToLowerInvariant(), lowerTo = to.ToLowerInvariant();
        if (lowerFrom == lowerTo) return "capitalization";
        if (from.Any(char.IsWhiteSpace) || to.Any(char.IsWhiteSpace)) return "wording";
        // Very short words differ by one letter all the time ("in"/"on", "a"/"an"),
        // and a pure ending change ("walk"/"walked") is grammar, not a typo.
        if (Math.Min(lowerFrom.Length, lowerTo.Length) < 3) return "wording";
        if (lowerTo.StartsWith(lowerFrom, StringComparison.Ordinal) || lowerFrom.StartsWith(lowerTo, StringComparison.Ordinal)) return "wording";
        var longest = Math.Max(lowerFrom.Length, lowerTo.Length);
        return EditDistance(lowerFrom, lowerTo) <= Math.Max(1, longest / 3) ? "spelling" : "wording";
    }

    /// <summary>
    /// Compares the two texts and lists what changed. Returns null when the texts
    /// are too large to compare.
    /// </summary>
    public static CorrectionResult? ExtractCorrections(string? original, string? fixedText)
    {
        original ??= "";
        fixedText ??= "";
        var ops = Diff(original, fixedText);
        if (ops == null) return null;
        var corrections = new List<Correction>();
        var position = 0; // offset in the original text
        var runStart = -1;
        var del = new List<string>();
        var ins = new List<string>();

        void Flush()
        {
            if (runStart < 0) return;
            var start = runStart;
            runStart = -1;
            var contextStart = Math.Max(0, start - ExampleContextChars);
            var example = new CorrectionExample
            {
                Before = original.Substring(contextStart, start - contextStart),
                Del = string.Concat(del),
                Ins = string.Concat(ins),
                After = original.Substring(position, Math.Min(ExampleContextChars, original.Length - position))
            };
            var fromWords = string.Join(" ", del.Where(IsWordToken));
            var toWords = string.Join(" ", ins.Where(IsWordToken));
            var fromMarks = string.Concat(del.Where(t => !IsWordToken(t) && !IsSpaceToken(t)));
            var toMarks = string.Concat(ins.Where(t => !IsWordToken(t) && !IsSpaceToken(t)));
            del.Clear();
            ins.Clear();
            var found = false;
            if (fromWords != toWords)
            {
                var kind = ClassifyWordChange(fromWords, toWords);
                var keepCase = kind == "capitalization";
                corrections.Add(new Correction(kind,
                    keepCase ? fromWords : fromWords.ToLowerInvariant(),
                    keepCase ? toWords : toWords.ToLowerInvariant(), example));
                found = true;
            }
            if (fromMarks != toMarks)
            {
                corrections.Add(new Correction("punctuation", fromMarks, toMarks, example));
                found = true;
            }
            if (!found) corrections.Add(new Correction("spacing", "", "", example));
        }

        foreach (var op in ops)
        {
            if (op.Type == DiffType.Eq) { Flush(); position += op.Token.Length; continue; }
            if (runStart < 0) runStart = position;
            if (op.Type == DiffType.Del) { del.Add(op.Token); position += op.Token.Length; }
            else ins.Add(op.Token);
        }
        Flush();
        return new CorrectionResult(ops, Similarity(ops, corrections), corrections);
    }

    /// <summary>Short plain-text form: <c>teh → the</c>, <c>add ","</c>, <c>remove "the"</c>.</summary>
    public static string CorrectionText(string kind, string from, string to)
    {
        if (kind == "spacing") return "spacing";
        if (from.Length == 0) return $"add \"{to}\"";
        if (to.Length == 0) return $"remove \"{from}\"";
        return kind == "punctuation" ? $"\"{from}\" → \"{to}\"" : $"{from} → {to}";
    }

    /// <summary>One line after a grammar fix, e.g. "2 fixes: teh → the, recieve → receive".</summary>
    public static string FixSummaryMessage(string original, string fixedText)
    {
        var (title, detail) = FixSummary(original, fixedText);
        return detail.Length == 0 ? title : $"{title}: {detail}";
    }

    /// <summary>The message after a grammar fix: how many fixes, and what was wrong, so the fix teaches.</summary>
    public static (string Title, string Detail) FixSummary(string original, string fixedText)
    {
        if (original == fixedText) return ("Nothing needed fixing", "");
        var result = ExtractCorrections(original, fixedText);
        if (result == null || result.Similarity < MinSimilarity) return ("Text replaced", "");
        var list = result.Corrections.Where(c => c.Kind != "spacing").ToList();
        if (list.Count == 0) return ("Text replaced", "");
        var shown = list.Select(c => CorrectionText(c.Kind, c.From, c.To)).Where(t => t.Length <= 30).Take(2).ToList();
        var rest = list.Count - shown.Count;
        var title = $"{list.Count} {(list.Count == 1 ? "fix" : "fixes")}";
        if (shown.Count == 0) return (title, "");
        return (title, $"{string.Join(", ", shown)}{(rest > 0 ? $", +{rest} more" : "")}");
    }

    private static bool IsStorable(Correction c)
    {
        if (c.Kind == "spacing") return false;
        return new[] { c.From, c.To }.All(text => text.Length <= MistakeTextLimit && text.Split(' ').Length <= MistakeWordLimit);
    }

    /// <summary>Adds one original/fixed pair to the dictionary (mutates and returns it).</summary>
    public static Mistakes AddEdit(Mistakes mistakes, string? original, string? fixedText, string? timestamp)
    {
        var result = ExtractCorrections(original, fixedText);
        if (result == null || result.Similarity < MinSimilarity) return mistakes;
        mistakes.Analyzed += 1;
        foreach (var correction in result.Corrections)
        {
            mistakes.Totals[correction.Kind] = mistakes.Totals.GetValueOrDefault(correction.Kind) + 1;
            if (!IsStorable(correction)) continue;
            var key = $"{correction.Kind}|{correction.From}|{correction.To}";
            if (!mistakes.Items.TryGetValue(key, out var item))
            {
                item = new MistakeItem { Kind = correction.Kind, From = correction.From, To = correction.To, Count = 0, First = timestamp };
                mistakes.Items[key] = item;
            }
            item.Count += 1;
            item.Last = timestamp;
            item.Example = correction.Example;
        }
        Trim(mistakes);
        return mistakes;
    }

    private static void Trim(Mistakes mistakes)
    {
        if (mistakes.Items.Count <= MistakeItemLimit) return;
        // Drop the rarest, then the oldest, leaving some room before the next trim.
        var keys = mistakes.Items.Keys
            .OrderBy(k => mistakes.Items[k].Count)
            .ThenBy(k => mistakes.Items[k].Last ?? "", StringComparer.Ordinal)
            .ToList();
        foreach (var key in keys.Take(keys.Count - (int)(MistakeItemLimit * 0.9))) mistakes.Items.Remove(key);
    }

    /// <summary>Adds the counts of another dictionary to this one.</summary>
    public static void Merge(Mistakes mistakes, Mistakes other)
    {
        mistakes.Analyzed += other.Analyzed;
        foreach (var (kind, count) in other.Totals) mistakes.Totals[kind] = mistakes.Totals.GetValueOrDefault(kind) + count;
        foreach (var (key, theirs) in other.Items)
        {
            if (!mistakes.Items.TryGetValue(key, out var item))
            {
                mistakes.Items[key] = theirs;
                continue;
            }
            item.Count += theirs.Count;
            if (theirs.First != null && (item.First == null || string.CompareOrdinal(theirs.First, item.First) < 0)) item.First = theirs.First;
            if (string.CompareOrdinal(theirs.Last, item.Last) > 0) (item.Last, item.Example) = (theirs.Last, theirs.Example ?? item.Example);
        }
        Trim(mistakes);
    }

    public static Mistakes BuildFromHistory(IEnumerable<HistoryEntry> history)
    {
        var mistakes = new Mistakes();
        // History is stored newest first; learn in the order the edits happened.
        foreach (var entry in history.Reverse())
            if (IsLearningAction(entry.Action)) AddEdit(mistakes, entry.Original, entry.Fixed, entry.Timestamp);
        return mistakes;
    }

    /// <summary>Most frequent first, then most recent. kind is optional.</summary>
    public static List<MistakeItem> Top(Mistakes? mistakes, int limit = 50, string kind = "")
    {
        if (mistakes == null) return [];
        return mistakes.Items.Values
            .Where(item => kind.Length == 0 || item.Kind == kind)
            .OrderByDescending(item => item.Count)
            .ThenByDescending(item => item.Last ?? "", StringComparer.Ordinal)
            .Take(limit)
            .ToList();
    }
}
