using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FixErrors.Core;

/// <param name="Added">Edits that were not known yet.</param>
/// <param name="Known">Edits that are in the history already, or were once.</param>
public sealed record ImportResult(int Added, int Known);

// Adds an export of the browser extension (or of this app on another PC) to what is here.
// The same file, or a newer one from the same place, can be imported again: only new edits count.
public sealed partial class AppStore
{
    private const int FoldedLimit = 20000;

    private sealed class ExportFile
    {
        public int ExportVersion { get; set; }
        public string? ExportedAt { get; set; }
        public LifetimeStats? LifetimeStats { get; set; }
        public Mistakes? Mistakes { get; set; }
        public List<HistoryEntry?>? History { get; set; }
    }

    /// <summary>JavaScript has one kind of number, so a time can be 812.4 there.</summary>
    private sealed class RoundedLong : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TryGetInt64(out var whole) ? whole : (long)Math.Round(reader.GetDouble());
        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }

    private static readonly JsonSerializerOptions ImportJson = new(Json) { Converters = { new RoundedLong() } };

    private static long? TimeOf(string? timestamp) =>
        DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time.ToUnixTimeMilliseconds() : null;

    private static long? TimeOf(HistoryEntry entry) => TimeOf(entry.Timestamp);

    /// <exception cref="FormatException">The text is not an export this version can read.</exception>
    public ImportResult Import(string json)
    {
        ExportFile? file;
        try { file = JsonSerializer.Deserialize<ExportFile>(json, ImportJson); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { file = null; }
        if (file is not { ExportVersion: > 0, History: not null }) throw new FormatException("This is not a Fix Errors AI export.");
        if (file.ExportVersion > 1) throw new FormatException("This export was made by a newer version. Update this app first.");

        // An entry without a time cannot be put in order or recognised later.
        var entries = file.History.OfType<HistoryEntry>().Where(entry => TimeOf(entry) != null && (entry.Original ?? entry.Fixed) != null).ToList();
        foreach (var entry in entries)
        {
            entry.Original ??= "";
            entry.Fixed ??= "";
            // The extension's name for dictation.
            if (entry.Action == "voiceCleanup") entry.Action = Catalog.Voice;
        }

        ImportResult result;
        lock (_gate)
        {
            var known = _history.History.Select(TimeOf).OfType<long>().Concat(_history.Folded).ToHashSet();
            var added = entries.Where(entry => !known.Contains(TimeOf(entry)!.Value)).OrderByDescending(entry => TimeOf(entry)).ToList();
            var exportedAt = TimeOf(file.ExportedAt);
            // Totals and mistakes are sums, so they are only taken over whole the first time.
            var firstTime = added.Count == entries.Count && (exportedAt == null || !known.Contains(exportedAt.Value));
            result = new ImportResult(added.Count, entries.Count - added.Count);
            if (!firstTime && added.Count == 0) return result;

            // Before the new edits are in the history it may be built from.
            var mistakes = EnsureMistakes();
            if (firstTime && file.Mistakes is { Items: not null, Totals: not null } theirs) Learning.Merge(mistakes, theirs);
            else
            {
                foreach (var entry in Enumerable.Reverse(added))
                    if (Learning.IsLearningAction(entry.Action)) Learning.AddEdit(mistakes, entry.Original, entry.Fixed, entry.Timestamp);
            }
            if (firstTime && file.LifetimeStats is { } lifetime)
            {
                _history.LifetimeStats.Count += lifetime.Count;
                _history.LifetimeStats.TotalTimeMs += lifetime.TotalTimeMs;
                _history.LifetimeStats.TotalTokens += lifetime.TotalTokens;
            }
            // Recognises an export that has totals but no edits.
            if (exportedAt != null) RememberFolded(exportedAt.Value);

            _history.History = _history.History.Concat(added).OrderByDescending(entry => TimeOf(entry) ?? long.MaxValue).ToList();
            FoldOverLimit();
            Save("history.json", _history);
            Save("mistakes.json", _mistakes);
        }
        DataChanged?.Invoke();
        return result;
    }
}
