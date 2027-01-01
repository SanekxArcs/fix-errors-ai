using System.Net;
using System.Text;
using System.Text.Json;
using FixErrors.Core;
using Xunit;

namespace FixErrors.Core.Tests;

public class TranslitTests
{
    [Theory]
    [InlineData("ghbdsn", "привіт")]
    [InlineData("привіт", "ghbdsn")]
    [InlineData("Руддщб цщкдв", "Hello, world")]
    [InlineData("12345 !?", "12345 !?")]
    // х ї ж є б ю are typed with the punctuation keys of the English layout.
    [InlineData("[ks,", "хліб")]
    [InlineData("k.,k.", "люблю")]
    [InlineData("]] ghbdsn", "її привіт")]
    [InlineData("'lyscnm {fhrsd", "єдність Харків")]
    [InlineData("dj;t yt vj;yf", "воже не можна")]
    [InlineData("lzre.!", "дякую!")]
    // The same keys as punctuation.
    [InlineData("ghbdsn, zr cghfdb?", "привіт, як справи?")]
    [InlineData("(ghbdsn) \"ghbdsn\"", "(привіт) \"привіт\"")]
    [InlineData("ghbdsn\r\n  zr", "привіт\r\n  як")]
    public void ConvertsBetweenLayouts(string input, string expected) =>
        Assert.Equal(expected, Translit.Convert(input));
}

public class KeepWordsTests
{
    [Fact]
    public void ReadsLinesAndCommas()
    {
        Assert.Equal(["GitHub", "Łódź", "Luma"], KeepWords.Parse(" GitHub\r\nŁódź, Luma,,\n GitHub "));
        Assert.Equal("", KeepWords.Instruction(" \n , "));
        Assert.Contains("GitHub, Łódź.", KeepWords.Instruction("GitHub\nŁódź"));
    }
}

public class UpdatesTests
{
    private static string Release(string tag, string draft = "false", string prerelease = "false") =>
        $"{{\"tag_name\":\"{tag}\",\"draft\":{draft},\"prerelease\":{prerelease}}}";

    [Fact]
    public void FindsTheNewestWindowsReleaseOnly()
    {
        var newest = Updates.Newest("[" + string.Join(",",
            Release("v9.0.0"), Release("windows-v1.9.0"), Release("windows-v1.10.0"), Release("extension-v5.0.0"),
            Release("windows-v2.0.0", draft: "true"), Release("windows-v2.1.0", prerelease: "true"), Release("windows-v3")) + "]");
        Assert.Equal(new Version(1, 10, 0), newest?.Version);
        Assert.Equal("https://github.com/SanekxArcs/fix-errors-ai/releases/tag/windows-v1.10.0", newest?.PageUrl);
        Assert.Null(Updates.Newest("[]"));
    }
}

public class LearningTests
{
    [Fact]
    public void TokensJoinBackToTheText()
    {
        const string text = "Don't  stop, it's well-known… 😀 ok";
        Assert.Equal(text, string.Concat(Learning.Tokenize(text)));
    }

    [Fact]
    public void FindsSpellingAndPunctuation()
    {
        var result = Learning.ExtractCorrections("I recieve teh letter today", "I receive the letter, today")!;
        Assert.Contains(result.Corrections, c => c is { Kind: "spelling", From: "recieve", To: "receive" });
        Assert.Contains(result.Corrections, c => c is { Kind: "spelling", From: "teh", To: "the" });
        Assert.Contains(result.Corrections, c => c is { Kind: "punctuation", From: "", To: "," });
        Assert.True(result.Similarity >= Learning.MinSimilarity);
    }

    [Theory]
    [InlineData("hello", "Hello", "capitalization")]
    [InlineData("", "the", "missing")]
    [InlineData("the", "", "extra")]
    [InlineData("in", "on", "wording")]
    [InlineData("walk", "walked", "wording")]
    [InlineData("freind", "friend", "spelling")]
    public void ClassifiesWordChanges(string from, string to, string kind) =>
        Assert.Equal(kind, Learning.ClassifyWordChange(from, to));

    [Fact]
    public void SummaryNamesTheFixes()
    {
        Assert.Equal("Nothing needed fixing", Learning.FixSummaryMessage("same", "same"));
        Assert.Equal("1 fix: teh → the", Learning.FixSummaryMessage("teh cat sat", "the cat sat"));
        Assert.Equal("Text replaced", Learning.FixSummaryMessage("one two three four", "completely different words here now"));
    }

    [Fact]
    public void DictionaryCountsRepeatedMistakes()
    {
        var mistakes = new Mistakes();
        Learning.AddEdit(mistakes, "teh cat sat", "the cat sat", "2026-01-01T00:00:00Z");
        Learning.AddEdit(mistakes, "teh dog ran", "the dog ran", "2026-01-02T00:00:00Z");
        var top = Assert.Single(Learning.Top(mistakes));
        Assert.Equal(2, top.Count);
        Assert.Equal(2, mistakes.Analyzed);
        Assert.Equal("2026-01-02T00:00:00Z", top.Last);
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Alt+Shift+F", "Alt+Shift+F")]
    [InlineData("shift + alt + l", "Alt+Shift+L")]
    [InlineData("Ctrl+Alt+F12", "Ctrl+Alt+F12")]
    [InlineData("Alt+Shift+Escape", "Alt+Shift+Esc")]
    [InlineData("Ctrl+Win+;", "Ctrl+Win+;")]
    public void ParsesAndFormats(string input, string expected)
    {
        Assert.True(Hotkey.TryParse(input, out var hotkey));
        Assert.Equal(expected, hotkey.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("F")]
    [InlineData("Alt+Shift")]
    [InlineData("Alt+F+G")]
    [InlineData("Alt+Nope")]
    public void RejectsUnusableShortcuts(string input) => Assert.False(Hotkey.TryParse(input, out _));
}

public sealed class StoreFixture : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "fix-errors-tests-" + Guid.NewGuid().ToString("N"));
    public AppStore Store { get; }
    // A small limit: every edit writes the whole file.
    public const int HistoryLimit = 50;
    public StoreFixture() => Store = new AppStore(Dir, HistoryLimit);
    public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
}

public class StoreTests
{
    private static HistoryEntry Entry(int i) => new()
    {
        Timestamp = DateTimeOffset.UnixEpoch.AddMinutes(i).ToString("o"),
        Original = "teh text " + i, Fixed = "the text " + i, Action = "fixGrammar",
        Tokens = new TokenUsage { Total = 10 }, ResponseTimeMs = 100
    };

    [Fact]
    public void ApiKeyIsNotStoredInPlainText()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "secret-key-123";
        fixture.Store.SaveSettings();
        Assert.DoesNotContain("secret-key-123", File.ReadAllText(Path.Combine(fixture.Dir, "settings.json")));
        Assert.Equal("secret-key-123", new AppStore(fixture.Dir).Settings.GeminiApiKey);
    }

    [Fact]
    public void WaitsForAFileHeldByAnotherProgram()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "secret-key-123";
        fixture.Store.SaveSettings();
        var held = new FileStream(Path.Combine(fixture.Dir, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var release = new Thread(() => { Thread.Sleep(60); held.Dispose(); });
        release.Start();
        var loaded = new AppStore(fixture.Dir);
        release.Join();
        Assert.Equal("secret-key-123", loaded.Settings.GeminiApiKey);
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]
    public void AFileThatStaysHeldIsNotLost(FileShare share)
    {
        using var fixture = new StoreFixture();
        fixture.Store.AddHistoryEntry(Entry(1));
        var path = Path.Combine(fixture.Dir, "history.json");
        var before = File.ReadAllText(path);
        AppStore loaded;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, share)) loaded = new AppStore(fixture.Dir);
        Assert.Empty(loaded.GetHistory());
        // Left in place, so the next start finds it again.
        Assert.Equal(before, File.ReadAllText(path));

        loaded.AddHistoryEntry(Entry(2));
        loaded.AddHistoryEntry(Entry(3));
        Assert.Equal(before, File.ReadAllText(Assert.Single(Directory.GetFiles(fixture.Dir, "history.json.unread-*"))));
        Assert.Equal(2, new AppStore(fixture.Dir).GetHistory().Count);
    }

    [Fact]
    public void OldEditsFoldIntoLifetimeStats()
    {
        using var fixture = new StoreFixture();
        for (var i = 0; i < StoreFixture.HistoryLimit + 3; i++) fixture.Store.AddHistoryEntry(Entry(i));
        Assert.Equal(StoreFixture.HistoryLimit, fixture.Store.GetHistory().Count);
        var stats = fixture.Store.GetLifetimeStats();
        Assert.Equal(3, stats.Count);
        Assert.Equal(30, stats.TotalTokens);
        Assert.Equal(StoreFixture.HistoryLimit + 3, fixture.Store.GetMistakes().Analyzed);

        fixture.Store.ClearHistory();
        Assert.Empty(fixture.Store.GetHistory());
        Assert.Equal(StoreFixture.HistoryLimit + 3, fixture.Store.GetLifetimeStats().Count);
        // Reloading from disk gives the same state.
        Assert.Equal(StoreFixture.HistoryLimit + 3, new AppStore(fixture.Dir).GetLifetimeStats().Count);
    }
}

public class DisabledAppsTests
{
    [Theory]
    [InlineData("chrome", true)]
    [InlineData("Chrome.EXE", true)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true)]
    [InlineData("chromium", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ProgramsAreMatchedByNameWhateverTheSpelling(string? name, bool expected)
    {
        var settings = new Settings { DisabledApps = ["chrome", " Slack.exe "] };
        Assert.Equal(expected, settings.IsAppDisabled(name));
        Assert.True(settings.IsAppDisabled("slack"));
    }
}

public class ActionListTests
{
    [Fact]
    public void DefaultsStartWithTheMainFixAndKeepOldCustomPrompts()
    {
        var settings = new Settings();
        settings.CustomPrompts["addPolish"] = "My polish prompt";
        var list = settings.ActionList();
        Assert.Equal(Catalog.Actions.Count, list.Count);
        Assert.Equal(Catalog.FixGrammar, list[0].Id);
        Assert.Equal("My polish prompt", settings.PromptFor("addPolish"));
        Assert.Equal(Catalog.DefaultPrompts[Catalog.FixGrammar], settings.PromptFor(Catalog.FixGrammar));
    }

    [Fact]
    public void OwnListReplacesTheDefaults()
    {
        var settings = new Settings
        {
            Actions =
            [
                new ActionDef { Id = "custom_1", Label = "Explain", Prompt = "Explain this." },
                new ActionDef { Id = "custom_1", Label = "Duplicate", Prompt = "x" },
                new ActionDef { Id = Catalog.FixGrammar, Label = "  ", Prompt = "" }
            ]
        };
        Assert.Equal(["custom_1", Catalog.FixGrammar], settings.ActionList().Select(action => action.Id));
        Assert.Equal("Explain", settings.ActionLabel("custom_1"));
        Assert.Equal("Explain this.", settings.PromptFor("custom_1"));
        Assert.Equal("Untitled action", settings.ActionLabel(Catalog.FixGrammar));
        // An emptied prompt falls back to the original one.
        Assert.Equal(Catalog.DefaultPrompts[Catalog.FixGrammar], settings.PromptFor(Catalog.FixGrammar));
        // A deleted default action still resolves, so an old shortcut or history row keeps working.
        Assert.NotNull(settings.FindAction("addPolish"));
        Assert.Null(settings.FindAction("custom_gone"));
        Assert.Equal("Deleted action", settings.ActionLabel("custom_gone"));
        Assert.Equal("Voice input", settings.ActionLabel(Catalog.Voice));
    }

    [Fact]
    public void MenuFoldsNamesThatShareTheirBeginning()
    {
        string[] labels = ["Tone → Casual", "R&D", "Translate → Polish", "Tone → Formal", "Solo → One", " → odd", "Odd → ", "A→B", "A→C", " "];
        var settings = new Settings { Actions = labels.Select((label, i) => new ActionDef { Id = $"a{i}", Label = label, Prompt = "x" }).ToList() };
        var menu = settings.ActionMenu();
        // Members of a group need not be neighbours; the submenu sits where the first one is.
        Assert.Equal(["Tone", "R&D", "Translate → Polish", "Solo → One", " → odd", "Odd → ", "A→B", "A→C", "Untitled action"], menu.Select(item => item.Title));
        Assert.Equal([null, "a1", "a2", "a4", "a5", "a6", "a7", "a8", "a9"], menu.Select(item => item.Id));
        Assert.Equal([new ActionMenuItem("Casual", "a0"), new ActionMenuItem("Formal", "a3")], menu[0].Children);
        Assert.All(menu.Skip(1), item => Assert.Null(item.Children));
    }

    [Fact]
    public void OwnListSurvivesSaving()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.Actions = [new ActionDef { Id = "custom_2", Label = "Translate → German", Prompt = Catalog.TranslatePrompt("German") }];
        fixture.Store.Settings.Theme = "violet";
        fixture.Store.SaveSettings();
        var loaded = new AppStore(fixture.Dir).Settings;
        Assert.Equal("violet", loaded.Theme);
        Assert.Contains("German", Assert.Single(loaded.ActionList()).Prompt);
    }
}

public class LimiterTests
{
    [Fact]
    public async Task BudgetsAreOffByDefaultAndEnforcedWhenSet()
    {
        using var fixture = new StoreFixture();
        var limiter = new ModelLimiter(fixture.Store);
        var key = ModelLimiter.Key("gemini", "m");
        Assert.False((await limiter.ReserveAsync(key, 100, default)).Enabled);

        fixture.Store.Settings.ModelLimitsEnabled = true;
        await Assert.ThrowsAsync<ModelLimitException>(() => limiter.ReserveAsync(key, 100, default));

        fixture.Store.Settings.ModelLimits[key] = new ModelLimitProfile { Rpm = 2, Tpm = 1000, Rpd = 100, MaxInputTokens = 500, MaxOutputTokens = 200 };
        var limits = await limiter.ReserveAsync(key, 100, default, new ModelCaps(400, 50));
        Assert.Equal(50, limits.MaxOutputTokens);
        await Assert.ThrowsAsync<ModelLimitException>(() => limiter.ReserveAsync(key, 600, default));
        // The first reservation above was made while budgets were off, so two fit in this minute.
        await Assert.ThrowsAsync<ModelLimitException>(() => limiter.ReserveAsync(key, 100, default));
    }

    [Fact]
    public void LocalKeysIncludeTheServer() =>
        Assert.Equal("lmstudio:http://localhost:1234:server-default", ModelLimiter.Key("lmstudio", "", "http://localhost:1234/"));
}

public class AiServiceTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add($"{request.Method} {request.RequestUri}");
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Gemini(HttpRequestMessage request, string answerJson)
    {
        var url = request.RequestUri!.ToString();
        if (url.EndsWith(":countTokens")) return Json("""{"totalTokens":12}""");
        if (url.EndsWith(":generateContent")) return Json(answerJson);
        return Json("""{"inputTokenLimit":1000,"outputTokenLimit":500}""");
    }

    [Fact]
    public async Task GeminiAnswerSkipsThoughtsAndQuotes()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "key";
        string? sentPrompt = null;
        var handler = new FakeHandler((request, body) =>
        {
            if (request.RequestUri!.ToString().EndsWith(":generateContent")) sentPrompt = body;
            Assert.Equal("key", request.Headers.GetValues("x-goog-api-key").Single());
            return Gemini(request, """
                {"candidates":[{"content":{"parts":[{"text":"thinking","thought":true},{"text":"\"The cat.\""}]}}],
                 "usageMetadata":{"promptTokenCount":12,"candidatesTokenCount":3,"totalTokenCount":15}}
                """);
        });
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(handler));
        var result = await ai.CallConfiguredAsync("teh cat", "fixGrammar", default);
        Assert.Equal("The cat.", result.Text);
        Assert.Equal(15, result.Tokens.Total);
        Assert.Contains("Fix the typos and grammar", sentPrompt);
        Assert.DoesNotContain("key=", string.Join("\n", handler.Requests));
    }

    // Answers both providers with the same text; the finish reason is left out when null.
    private static AiService Answering(AppStore store, string text, string? geminiFinish = null, string? lmStudioFinish = null)
    {
        var content = JsonSerializer.Serialize(text);
        var handler = new FakeHandler((request, _) => request.RequestUri!.ToString().Contains("localhost:1234")
            ? Json($$"""{"choices":[{"message":{"content":{{content}}},"finish_reason":{{JsonSerializer.Serialize(lmStudioFinish)}}}]}""")
            : Gemini(request, $$"""{"candidates":[{"content":{"parts":[{"text":{{content}}}]},"finishReason":{{JsonSerializer.Serialize(geminiFinish)}}}]}"""));
        return new AiService(store, new ModelLimiter(store), new HttpClient(handler));
    }

    [Theory]
    [InlineData("gemini", "I will recei", "MAX_TOKENS", "cut off")]
    [InlineData("gemini", "I will recei", "SAFETY", "SAFETY")]
    [InlineData("lmstudio", "I will recei", "length", "cut off")]
    [InlineData("lmstudio", "<Think>The user wants", null, "cut off")]
    public async Task PartialAnswerIsAnError(string provider, string answer, string? finish, string expected)
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.AiProvider = provider;
        fixture.Store.Settings.GeminiApiKey = "key";
        var ai = Answering(fixture.Store, answer, finish, finish);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ai.CallConfiguredAsync("I will recieve it", "fixGrammar", default));
        Assert.Contains(expected, error.Message);
        if (provider == "gemini")
            await Assert.ThrowsAsync<InvalidOperationException>(() => ai.TranscribeAsync([1], true, default));
    }

    [Fact]
    public async Task PartialAnswerRunsTheFallback()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "key";
        fixture.Store.Settings.FallbackProvider = "lmstudio";
        var ai = Answering(fixture.Store, "Answer", "MAX_TOKENS", "stop");
        AiTarget? usedFallback = null;
        Assert.Equal("Answer", (await ai.CallConfiguredAsync("text", "fixGrammar", default, onFallback: target => usedFallback = target)).Text);
        Assert.Equal("lmstudio", usedFallback?.Provider);
    }

    [Theory]
    [InlineData("teh cat", "\"The cat.\"", "The cat.")]
    [InlineData(" \"teh cat\"\n", "\"The cat.\"", "\"The cat.\"")]
    [InlineData("yes or no", "\"Yes\" or \"No\"", "\"Yes\" or \"No\"")]
    public async Task OnlyAddedQuotesAreRemoved(string original, string answer, string expected)
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "key";
        var ai = Answering(fixture.Store, answer, "STOP", "stop");
        Assert.Equal(expected, (await ai.CallConfiguredAsync(original, "fixGrammar", default)).Text);
        fixture.Store.Settings.AiProvider = "lmstudio";
        Assert.Equal(expected, (await ai.CallConfiguredAsync(original, "fixGrammar", default)).Text);
    }

    [Fact]
    public async Task FallsBackToLmStudioWhenGeminiFails()
    {
        using var fixture = new StoreFixture();
        var settings = fixture.Store.Settings;
        settings.GeminiApiKey = "key";
        settings.FallbackProvider = "lmstudio";
        AiTarget? usedFallback = null;
        var handler = new FakeHandler((request, _) =>
        {
            var url = request.RequestUri!.ToString();
            if (url.Contains("localhost:1234"))
                return Json("""{"choices":[{"message":{"content":"<think>hm</think>Local answer"}}],"usage":{"total_tokens":7}}""");
            return Gemini(request, """{"error":{"message":"The model is overloaded."}}""") is var ok && url.EndsWith(":generateContent")
                ? Json("""{"error":{"message":"The model is overloaded."}}""", HttpStatusCode.ServiceUnavailable) : ok;
        });
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(handler));
        var result = await ai.CallConfiguredAsync("text", "addPolish", default, onFallback: target => usedFallback = target);
        Assert.Equal("Local answer", result.Text);
        Assert.Equal("lmstudio", usedFallback?.Provider);
    }

    // The service whose request to one endpoint fails; the other endpoints answer normally.
    private static AiService FailingAt(AppStore store, string endpoint, Func<HttpResponseMessage> failure)
    {
        store.Settings.GeminiApiKey = "key";
        store.Settings.AiProvider = endpoint == "lmstudio" ? "lmstudio" : "gemini";
        var handler = new FakeHandler((request, _) =>
        {
            var method = request.RequestUri!.Segments[^1].Split(':');
            var called = request.RequestUri.IsLoopback ? "lmstudio" : method.Length > 1 ? method[1] : "caps";
            return called == endpoint ? failure() : Gemini(request, "{}");
        });
        return new AiService(store, new ModelLimiter(store), new HttpClient(handler));
    }

    private static long CooldownUntil(AppStore store, string endpoint) => store.GetUsage(endpoint == "lmstudio"
        ? ModelLimiter.Key("lmstudio", "", Catalog.DefaultLmStudioUrl)
        : ModelLimiter.Key("gemini", Catalog.DefaultGeminiModel))?.CooldownUntil ?? 0;

    [Theory]
    [InlineData("caps", 500, "Could not check this model's token limits. No text-generation request was sent.")]
    [InlineData("countTokens", 500, "Could not count tokens. No text-generation request was sent.")]
    [InlineData("generateContent", 500, "Internal Server Error")]
    [InlineData("generateContent", 599, "Gemini request failed")]
    [InlineData("lmstudio", 500, "LM Studio error: Internal Server Error")]
    [InlineData("lmstudio", 599, "LM Studio error: ")]
    public async Task FailureWithoutAMessageGetsADefaultOne(string endpoint, int status, string expected)
    {
        using var fixture = new StoreFixture();
        var ai = FailingAt(fixture.Store, endpoint, () => Json("not json", (HttpStatusCode)status));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ai.CallConfiguredAsync("text", "fixGrammar", default));
        Assert.Equal(expected, error.Message);
        Assert.Equal(0, CooldownUntil(fixture.Store, endpoint));
    }

    [Theory]
    [InlineData("caps")]
    [InlineData("countTokens")]
    [InlineData("generateContent")]
    [InlineData("lmstudio")]
    public async Task TooManyRequestsStartsACooldown(string endpoint)
    {
        using var fixture = new StoreFixture();
        var ai = FailingAt(fixture.Store, endpoint, () =>
            Json("""{"error":{"message":"Quota exceeded.","details":[{"retryDelay":"300s"}]}}""", HttpStatusCode.TooManyRequests));
        var before = ModelLimiter.NowMs;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ai.CallConfiguredAsync("text", "fixGrammar", default));
        Assert.Equal("Quota exceeded.", error.Message);
        Assert.InRange(CooldownUntil(fixture.Store, endpoint), before + 300_000, ModelLimiter.NowMs + 300_000);
        await Assert.ThrowsAsync<ModelLimitException>(() => ai.CallConfiguredAsync("text", "fixGrammar", default));
    }

    [Theory]
    [InlineData("gemini", """{"candidates":[{"content":{"parts":[{"text":"A"}]}}],"usageMetadata":{"promptTokenCount":12,"candidatesTokenCount":3,"totalTokenCount":15}}""", 12L, 3L, 15L)]
    [InlineData("gemini", """{"candidates":[{"content":{"parts":[{"text":"A"}]}}]}""", null, null, null)]
    [InlineData("lmstudio", """{"choices":[{"message":{"content":"A"}}],"usage":{"prompt_tokens":12,"completion_tokens":3,"total_tokens":15}}""", 12L, 3L, 15L)]
    [InlineData("lmstudio", """{"choices":[{"message":{"content":"A"}}]}""", null, null, null)]
    public async Task ReportsTokenUsage(string provider, string answerJson, long? input, long? output, long? total)
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.AiProvider = provider;
        fixture.Store.Settings.GeminiApiKey = "key";
        var handler = new FakeHandler((request, _) => provider == "lmstudio" ? Json(answerJson) : Gemini(request, answerJson));
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(handler));
        var tokens = (await ai.CallConfiguredAsync("text", "fixGrammar", default)).Tokens;
        Assert.Equal((input, output, total), (tokens.Input, tokens.Output, tokens.Total));
    }

    [Fact]
    public async Task SlowProviderBecomesRetryableTimeout()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.AiProvider = "lmstudio";
        fixture.Store.Settings.RequestTimeoutSeconds = 1;
        var handler = new SlowHandler();
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(handler));
        var error = await Assert.ThrowsAsync<RequestTimeoutException>(() => ai.CallConfiguredAsync("text", "fixGrammar", default));
        Assert.True(AiService.IsRetryable(error));

        using var cancel = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ai.CallConfiguredAsync("text", "fixGrammar", cancel.Token));
    }

    [Fact]
    public async Task VoiceRecordingGoesToGeminiAsWav()
    {
        using var fixture = new StoreFixture();
        // Voice input uses Gemini also when the provider for text is LM Studio.
        fixture.Store.Settings.AiProvider = "lmstudio";
        fixture.Store.Settings.GeminiApiKey = "key";
        string? sent = null;
        var answer = "Hello there.";
        var handler = new FakeHandler((request, body) =>
        {
            if (request.RequestUri!.ToString().EndsWith(":generateContent")) sent = body;
            return Gemini(request, """{"candidates":[{"content":{"parts":[{"text":"ANSWER"}]}}]}""".Replace("ANSWER", answer));
        });
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(handler));

        var result = await ai.TranscribeAsync([1, 2, 3], cleanUp: true, default);
        Assert.Equal("Hello there.", result.Text);
        Assert.Contains("\"mime_type\":\"audio/wav\"", sent);
        Assert.Contains(Convert.ToBase64String([1, 2, 3]), sent);
        Assert.Contains("Fix the grammar", sent);
        Assert.Contains("Ukrainian, Polish or English", sent);
        Assert.DoesNotContain("localhost:1234", string.Join("\n", handler.Requests));

        await ai.TranscribeAsync([1, 2, 3], cleanUp: false, default);
        Assert.Contains("exactly as they are said", sent);

        answer = "[[NO_SPEECH]]";
        Assert.Equal("", (await ai.TranscribeAsync([1, 2, 3], cleanUp: true, default)).Text);

        fixture.Store.Settings.GeminiApiKey = "";
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ai.TranscribeAsync([1], true, default));
        Assert.Contains("Gemini API key", error.Message);
    }

    [Fact]
    public async Task SlowTranscriptionTimesOut()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Settings.GeminiApiKey = "key";
        fixture.Store.Settings.RequestTimeoutSeconds = 1;
        var ai = new AiService(fixture.Store, new ModelLimiter(fixture.Store), new HttpClient(new SlowHandler()));
        await Assert.ThrowsAsync<RequestTimeoutException>(() => ai.TranscribeAsync([1], true, default));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Theory]
    [InlineData("word ", "Word", "Word ")]
    [InlineData("  two lines\n", "Two lines.", "  Two lines.\n")]
    [InlineData("plain", " Plain ", "Plain")]
    public void KeepsEdgeWhitespace(string original, string fixedText, string expected) =>
        Assert.Equal(expected, AiService.MatchEdgeWhitespace(original, fixedText));
}
