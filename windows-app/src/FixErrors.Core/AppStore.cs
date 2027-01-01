using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FixErrors.Core;

/// <summary>
/// Everything the app remembers, as JSON files in one folder on this device:
/// settings, edit history, the mistakes dictionary and model usage counters.
/// </summary>
public sealed partial class AppStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed class HistoryFile
    {
        public List<HistoryEntry> History { get; set; } = new();
        public LifetimeStats LifetimeStats { get; set; } = new();
        /// <summary>Times (Unix ms) of edits that are only in the totals now, so an import does not count them again.</summary>
        public List<long> Folded { get; set; } = new();
    }

    private sealed class MistakesFile
    {
        public Mistakes? Mistakes { get; set; }
        public MistakesSummary? MistakesSummary { get; set; }
    }

    private readonly object _gate = new();
    private readonly string _dir;
    private readonly int _historyLimit;
    // Files that exist but could not be loaded; Save sets them aside instead of overwriting them.
    private readonly HashSet<string> _unread = new();
    private HistoryFile _history;
    private MistakesFile _mistakes;
    private Dictionary<string, ModelUsageRecord> _usage;

    public Settings Settings { get; }
    public string Directory => _dir;

    /// <summary>Raised after history or mistakes change. May fire on any thread.</summary>
    public event Action? DataChanged;
    public event Action? SettingsChanged;

    /// <summary>Set to run a separate copy with its own data, e.g. to try a new build next to the installed app.</summary>
    public const string DirectoryVariable = "FIXERRORS_DATA";

    public static bool IsSeparateCopy => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable));

    public static string DefaultDirectory => IsSeparateCopy
        ? Path.GetFullPath(Environment.GetEnvironmentVariable(DirectoryVariable)!)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FixErrorsAI");

    public AppStore(string? directory = null, int historyLimit = Catalog.HistoryLimit)
    {
        _historyLimit = historyLimit;
        _dir = directory ?? DefaultDirectory;
        System.IO.Directory.CreateDirectory(_dir);
        Settings = Load<Settings>("settings.json") ?? new Settings();
        Settings.GeminiApiKey = Unprotect(Settings.GeminiApiKeyProtected);
        _history = Load<HistoryFile>("history.json") ?? new HistoryFile();
        _mistakes = Load<MistakesFile>("mistakes.json") ?? new MistakesFile();
        _usage = Load<Dictionary<string, ModelUsageRecord>>("usage.json") ?? new();
    }

    // ── Files ───────────────────────────────────────────────────────────────

    private T? Load<T>(string name) where T : class
    {
        var path = Path.Combine(_dir, name);
        if (!File.Exists(path)) return null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Held by another program (antivirus, backup): the file itself is fine, so leave it in place.
                if (attempt == 5) { _unread.Add(name); return null; }
                Thread.Sleep(20 * (attempt + 1));
            }
            catch (Exception)
            {
                // Keep the unreadable file for the user instead of silently overwriting it.
                try { File.Move(path, path + ".corrupt", true); } catch { _unread.Add(name); }
                return null;
            }
        }
    }

    private void Save<T>(string name, T value)
    {
        var path = Path.Combine(_dir, name);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        // An antivirus or the search indexer can hold the file for a moment right after a write.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (_unread.Contains(name))
                {
                    // A name of its own, so an earlier copy is never replaced.
                    if (File.Exists(path)) File.Move(path, $"{path}.unread-{DateTime.Now:yyyyMMdd-HHmmssfff}");
                    _unread.Remove(name);
                }
                File.Move(temp, path, true);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(20 * (attempt + 1));
            }
        }
    }

    // ── Settings ────────────────────────────────────────────────────────────

    public void SaveSettings()
    {
        lock (_gate)
        {
            Settings.GeminiApiKeyProtected = Protect(Settings.GeminiApiKey);
            Save("settings.json", Settings);
        }
        SettingsChanged?.Invoke();
    }

    // The API key is encrypted for the current Windows user, so the settings file
    // is useless when copied to another account or machine.
    private static string? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return null;
        var bytes = Encoding.UTF8.GetBytes(secret);
        if (OperatingSystem.IsWindows()) bytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            var bytes = Convert.FromBase64String(stored);
            if (OperatingSystem.IsWindows()) bytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return "";
        }
    }

    // ── History ─────────────────────────────────────────────────────────────

    public List<HistoryEntry> GetHistory()
    {
        lock (_gate) return [.. _history.History];
    }

    public LifetimeStats GetLifetimeStats()
    {
        lock (_gate) return new LifetimeStats
        {
            Count = _history.LifetimeStats.Count,
            TotalTimeMs = _history.LifetimeStats.TotalTimeMs,
            TotalTokens = _history.LifetimeStats.TotalTokens
        };
    }

    private void Fold(IEnumerable<HistoryEntry> entries)
    {
        foreach (var item in entries)
        {
            _history.LifetimeStats.Count += 1;
            _history.LifetimeStats.TotalTimeMs += item.ResponseTimeMs;
            _history.LifetimeStats.TotalTokens += item.Tokens?.Total ?? 0;
            if (TimeOf(item) is { } time) RememberFolded(time);
        }
    }

    private void RememberFolded(long time)
    {
        _history.Folded.Add(time);
        if (_history.Folded.Count > FoldedLimit) _history.Folded.RemoveRange(0, _history.Folded.Count - FoldedLimit);
    }

    private void FoldOverLimit()
    {
        if (_history.History.Count <= _historyLimit) return;
        Fold(_history.History.Skip(_historyLimit));
        _history.History.RemoveRange(_historyLimit, _history.History.Count - _historyLimit);
    }

    // Detailed history only keeps the most recent entries, up to the limit. Anything
    // older is folded into the lifetime stats so aggregate totals survive forever.
    public void AddHistoryEntry(HistoryEntry entry)
    {
        lock (_gate)
        {
            _history.History.Insert(0, entry);
            FoldOverLimit();
            Save("history.json", _history);
            // The mistakes dictionary is a bonus; a failure there must not lose the edit.
            try { Learn(entry); } catch (Exception) { }
        }
        DataChanged?.Invoke();
    }

    /// <summary>Clears the detailed history; the entries are folded into the all-time totals first.</summary>
    public void ClearHistory()
    {
        lock (_gate)
        {
            // Build the dictionary before the entries it would be built from are gone.
            EnsureMistakes();
            Fold(_history.History);
            _history.History.Clear();
            Save("history.json", _history);
        }
        DataChanged?.Invoke();
    }

    // ── Mistakes ────────────────────────────────────────────────────────────

    private Mistakes EnsureMistakes()
    {
        if (_mistakes.Mistakes != null) return _mistakes.Mistakes;
        _mistakes.Mistakes = Learning.BuildFromHistory(_history.History);
        Save("mistakes.json", _mistakes);
        return _mistakes.Mistakes;
    }

    private void Learn(HistoryEntry entry)
    {
        if (!Learning.IsLearningAction(entry.Action)) return;
        // With no dictionary yet, EnsureMistakes builds it from history, this entry included.
        if (_mistakes.Mistakes == null) { EnsureMistakes(); return; }
        Learning.AddEdit(_mistakes.Mistakes, entry.Original, entry.Fixed, entry.Timestamp);
        Save("mistakes.json", _mistakes);
    }

    /// <summary>Reads the dictionary; the first time it is built from the saved history.</summary>
    public Mistakes GetMistakes()
    {
        lock (_gate) return EnsureMistakes();
    }

    public MistakesSummary? GetMistakesSummary()
    {
        lock (_gate) return _mistakes.MistakesSummary;
    }

    public void SetMistakesSummary(MistakesSummary? summary)
    {
        lock (_gate)
        {
            _mistakes.MistakesSummary = summary;
            Save("mistakes.json", _mistakes);
        }
        DataChanged?.Invoke();
    }

    public void ResetMistakes()
    {
        lock (_gate)
        {
            // An empty dictionary (rather than none) stops it being rebuilt from history.
            _mistakes.Mistakes = new Mistakes();
            _mistakes.MistakesSummary = null;
            Save("mistakes.json", _mistakes);
        }
        DataChanged?.Invoke();
    }

    // ── Model usage ─────────────────────────────────────────────────────────

    public ModelUsageRecord? GetUsage(string key)
    {
        lock (_gate) return _usage.GetValueOrDefault(key);
    }

    public void SetUsage(string key, ModelUsageRecord record)
    {
        lock (_gate)
        {
            _usage[key] = record;
            Save("usage.json", _usage);
        }
    }

    // ── Export ──────────────────────────────────────────────────────────────

    /// <summary>
    /// One JSON document with the edit history, the all-time totals and the mistakes
    /// dictionary, in the same shape as the browser extension's export. Settings and
    /// the API key are never part of it.
    /// </summary>
    public string BuildExport(string appVersion, DateTimeOffset now, out int edits, out int mistakeCount)
    {
        lock (_gate)
        {
            var mistakes = EnsureMistakes();
            edits = _history.History.Count;
            mistakeCount = mistakes.Items.Count;
            return JsonSerializer.Serialize(new
            {
                app = Catalog.AppName,
                appVersion,
                exportVersion = 1,
                exportedAt = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                lifetimeStats = _history.LifetimeStats,
                mistakes,
                mistakesSummary = _mistakes.MistakesSummary,
                history = _history.History
            }, Json);
        }
    }
}
