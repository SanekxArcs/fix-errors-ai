using FixErrors.Core;
using Xunit;

namespace FixErrors.Core.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fixerrors-import-" + Guid.NewGuid().ToString("N"));
    private AppStore Open(int limit = 50) => new(_dir, limit);
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static string Edit(int minute, string action = "fixGrammar") => $$"""
        {"timestamp":"2026-11-01T10:{{minute:00}}:00.123Z","original":"teh cat number {{minute}}","fixed":"the cat number {{minute}}","action":"{{action}}","applied":true,"applyError":null,"tokens":{"input":5,"output":null,"total":10},"responseTimeMs":812.4}
        """;

    // As popup.js writes it.
    private static string File(string exportedAt, params string[] edits) => $$"""
        {"app":"Fix Errors AI","appVersion":"2.3.0","exportVersion":1,"exportedAt":"{{exportedAt}}",
         "lifetimeStats":{"count":100,"totalTimeMs":5000,"totalTokens":900},
         "mistakes":{"version":1,"analyzed":102,"totals":{"spelling":102},"items":{"spelling|teh|the":{"kind":"spelling","from":"teh","to":"the","count":102,"first":"2026-01-01T00:00:00.000Z","last":"2026-11-01T10:20:00.123Z","example":{"before":"","del":"teh","ins":"the","after":" cat"} } } },
         "mistakesSummary":null,"history":[{{string.Join(",", edits)}}]}
        """;

    private static HistoryEntry Own(string time) => new() { Timestamp = time, Original = "teh dog barks", Fixed = "the dog barks", Action = "fixGrammar" };

    [Fact]
    public void AddsEditsInOrderWithTotalsAndMistakes()
    {
        var store = Open();
        store.AddHistoryEntry(Own("2026-11-01T10:15:00.000Z"));
        Assert.Equal(new ImportResult(2, 0), store.Import(File("2026-11-02T00:00:00.000Z", Edit(20, "voiceCleanup"), Edit(10))));

        var loaded = Open();
        Assert.Equal(["the cat number 20", "the dog barks", "the cat number 10"], loaded.GetHistory().Select(entry => entry.Fixed));
        Assert.Equal(Catalog.Voice, loaded.GetHistory()[0].Action);
        Assert.Equal(812, loaded.GetHistory()[0].ResponseTimeMs);
        Assert.Equal(100, loaded.GetLifetimeStats().Count);
        Assert.Equal(103, loaded.GetMistakes().Analyzed);
        var item = loaded.GetMistakes().Items["spelling|teh|the"];
        Assert.Equal((103, "2026-01-01T00:00:00.000Z"), (item.Count, item.First));
    }

    [Fact]
    public void ANewerExportAddsOnlyWhatIsNew()
    {
        var store = Open();
        store.Import(File("2026-11-02T00:00:00.000Z", Edit(20), Edit(10)));
        Assert.Equal(new ImportResult(0, 2), store.Import(File("2026-11-02T00:00:00.000Z", Edit(20), Edit(10))));
        Assert.Equal(new ImportResult(1, 2), store.Import(File("2026-11-03T00:00:00.000Z", Edit(30), Edit(20), Edit(10))));
        Assert.Equal(3, store.GetHistory().Count);
        Assert.Equal(100, store.GetLifetimeStats().Count);
        Assert.Equal(103, store.GetMistakes().Analyzed);
    }

    [Fact]
    public void EditsOverTheLimitOrClearedAreNotCountedAgain()
    {
        var file = File("2026-11-02T00:00:00.000Z", Edit(30), Edit(20), Edit(10));
        var store = Open(limit: 2);
        store.Import(file);
        Assert.Equal((2, 101L), (store.GetHistory().Count, store.GetLifetimeStats().Count));
        store.ClearHistory();
        Assert.Equal(new ImportResult(0, 3), Open(limit: 2).Import(file));
        Assert.Equal(103, Open().GetLifetimeStats().Count);
    }

    [Fact]
    public void TotalsWithoutEditsAreTakenOnce()
    {
        var store = Open();
        store.Import(File("2026-11-02T00:00:00.000Z"));
        store.Import(File("2026-11-02T00:00:00.000Z"));
        Assert.Equal((100L, 102), (store.GetLifetimeStats().Count, store.GetMistakes().Analyzed));
    }

    [Fact]
    public void ReadsItsOwnExport()
    {
        var store = Open();
        store.AddHistoryEntry(Own("2026-11-01T10:15:00.000Z"));
        var json = store.BuildExport("1", DateTimeOffset.UtcNow, out _, out _);
        Assert.Equal(new ImportResult(0, 1), store.Import(json));
        Assert.Single(store.GetHistory());
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"history\":[]}")]
    [InlineData("{\"exportVersion\":2,\"history\":[]}")]
    [InlineData("{\"exportVersion\":1,\"history\":\"no\"}")]
    public void OtherFilesChangeNothing(string json)
    {
        var store = Open();
        store.AddHistoryEntry(Own("2026-11-01T10:15:00.000Z"));
        Assert.Throws<FormatException>(() => store.Import(json));
        Assert.Single(store.GetHistory());
    }
}
