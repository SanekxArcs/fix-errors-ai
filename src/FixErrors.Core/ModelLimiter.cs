namespace FixErrors.Core;

public sealed class ModelLimitException(string message) : Exception(message);

public sealed record EffectiveLimits(bool Enabled, long Rpm, long Tpm, long Rpd, long Tpd, long MaxInputTokens, long MaxOutputTokens);

public sealed record ModelCaps(long InputTokenLimit, long OutputTokenLimit);

/// <summary>
/// Optional personal budgets per model: requests and input tokens per minute and
/// per day, plus per-request caps. Usage is reserved before a request is sent, so
/// retries and parallel requests cannot go past the budget.
/// Port of "extension for browsers/model-limits.js".
/// </summary>
public sealed class ModelLimiter(AppStore store)
{
    private readonly SemaphoreSlim _queue = new(1, 1);

    private static readonly TimeZoneInfo Pacific = FindPacific();

    private static TimeZoneInfo FindPacific()
    {
        foreach (var id in new[] { "America/Los_Angeles", "Pacific Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("Pacific", TimeSpan.FromHours(-8), "Pacific", "Pacific");
    }

    public static string Key(string provider, string? model, string endpoint = "") =>
        provider == "lmstudio"
            ? $"lmstudio:{endpoint.TrimEnd('/')}:{(string.IsNullOrEmpty(model) ? "server-default" : model)}"
            : $"gemini:{model}";

    public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Daily budgets reset at midnight Pacific time, like Google's own quotas.</summary>
    public static string QuotaDay(long atMs) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(atMs), Pacific).ToString("yyyy-MM-dd");

    // New setups work without budgets; budgets saved before the switch existed stay on.
    public static bool BudgetsEnabled(Settings settings) =>
        settings.ModelLimitsEnabled ?? settings.ModelLimits.Count > 0;

    public EffectiveLimits GetProfile(string key)
    {
        var settings = store.Settings;
        if (!BudgetsEnabled(settings))
            return new EffectiveLimits(false, long.MaxValue, long.MaxValue, long.MaxValue, 0, long.MaxValue, long.MaxValue);
        if (!settings.ModelLimits.TryGetValue(key, out var limits) ||
            new[] { limits.Rpm, limits.Tpm, limits.Rpd, limits.MaxInputTokens, limits.MaxOutputTokens }.Any(value => value <= 0))
            throw new ModelLimitException("Set this model's limits in Settings → Model limits before processing text.");
        if (limits.Tpd is < 0)
            throw new ModelLimitException("The model's daily token limit is invalid. Check Settings → Model limits.");
        return new EffectiveLimits(true, limits.Rpm, limits.Tpm, limits.Rpd, limits.Tpd ?? 0, limits.MaxInputTokens, limits.MaxOutputTokens);
    }

    public static ModelUsageRecord CurrentUsage(ModelUsageRecord? record, long nowMs)
    {
        var day = QuotaDay(nowMs);
        var sameDay = record?.Day == day;
        return new ModelUsageRecord
        {
            Day = day,
            RequestsDay = sameDay ? record!.RequestsDay : 0,
            TokensDay = sameDay ? record!.TokensDay : 0,
            Entries = (record?.Entries ?? []).Where(entry => entry.At > nowMs - 60000).ToList(),
            CooldownUntil = record?.CooldownUntil ?? 0
        };
    }

    public static void CheckBudget(EffectiveLimits limits, ModelUsageRecord usage, long inputTokens, long nowMs)
    {
        if (usage.CooldownUntil > nowMs)
            throw new ModelLimitException($"This model is cooling down. Try again in {Math.Ceiling((usage.CooldownUntil - nowMs) / 1000.0)} seconds.");
        if (usage.RequestsDay >= limits.Rpd)
            throw new ModelLimitException("Daily request limit reached for this model. It resets at midnight Pacific time.");
        if (limits.Tpd > 0 && usage.TokensDay + inputTokens > limits.Tpd)
            throw new ModelLimitException("Daily input-token limit reached for this model. It resets at midnight Pacific time.");
        if (usage.Entries.Count >= limits.Rpm)
        {
            var wait = Math.Max(1, (long)Math.Ceiling((usage.Entries[0].At + 60000 - nowMs) / 1000.0));
            throw new ModelLimitException($"Requests-per-minute limit reached for this model. Try again in {wait} seconds.");
        }
        if (inputTokens > limits.MaxInputTokens)
            throw new ModelLimitException($"This text needs {inputTokens:N0} input tokens; this model's configured input limit is {limits.MaxInputTokens:N0}. Shorten the text or included context.");
        if (inputTokens > limits.Tpm)
            throw new ModelLimitException("This request alone exceeds the model's input tokens per minute. Shorten the text or included context.");
        if (usage.Entries.Sum(entry => entry.Tokens) + inputTokens > limits.Tpm)
            throw new ModelLimitException("Input-token limit per minute reached for this model. Wait up to 60 seconds or shorten the text.");
    }

    public EffectiveLimits CheckAvailability(string key)
    {
        var limits = GetProfile(key);
        var now = NowMs;
        CheckBudget(limits, CurrentUsage(store.GetUsage(key), now), 0, now);
        return limits;
    }

    public async Task<EffectiveLimits> ReserveAsync(string key, long inputTokens, CancellationToken ct, ModelCaps? caps = null)
    {
        await _queue.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (inputTokens < 0)
                throw new ModelLimitException("Could not determine this request's token count. No text-generation request was sent.");
            var limits = GetProfile(key);
            if (caps != null)
            {
                limits = limits with
                {
                    MaxInputTokens = Math.Min(limits.MaxInputTokens, caps.InputTokenLimit),
                    MaxOutputTokens = Math.Min(limits.MaxOutputTokens, caps.OutputTokenLimit)
                };
            }
            var now = NowMs;
            var usage = CurrentUsage(store.GetUsage(key), now);
            CheckBudget(limits, usage, inputTokens, now);
            usage.Entries.Add(new UsageEntry { At = now, Tokens = inputTokens });
            usage.RequestsDay += 1;
            usage.TokensDay += inputTokens;
            // Reserve before sending. Failed or cancelled attempts retain their reservation.
            store.SetUsage(key, usage);
            return limits;
        }
        finally
        {
            _queue.Release();
        }
    }

    public async Task RememberCooldownAsync(string key, double seconds)
    {
        await _queue.WaitAsync();
        try
        {
            var now = NowMs;
            var usage = CurrentUsage(store.GetUsage(key), now);
            usage.CooldownUntil = Math.Max(usage.CooldownUntil, now + (long)(Math.Max(60, seconds > 0 ? seconds : 60) * 1000));
            store.SetUsage(key, usage);
        }
        finally
        {
            _queue.Release();
        }
    }
}
