using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FixErrors.Core;
using Xunit;

namespace FixErrors.Core.Tests;

public sealed class VoiceEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fix-errors-voice-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private sealed class FakeServer(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add(url);
            return Task.FromResult(files.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static readonly byte[] First = [1, 2, 3, 4], Second = [5, 6];

    private static VoiceFile File(string name, byte[] bytes) =>
        new(name, "https://example.test/" + name, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));

    private static readonly VoiceEngine Sample = new("sample", "Sample", "", [File("a.bin", First), File("b.bin", Second)]);

    private (VoiceModels Models, FakeServer Server) Make(byte[]? second = null)
    {
        var server = new FakeServer(new() { ["https://example.test/a.bin"] = First, ["https://example.test/b.bin"] = second ?? Second });
        return (new VoiceModels(_dir, new HttpClient(server)), server);
    }

    private sealed class Reports : IProgress<long>
    {
        public List<long> Values { get; } = new();
        public void Report(long value) => Values.Add(value);
    }

    [Fact]
    public async Task DownloadsEveryFileAndReportsProgress()
    {
        var (models, _) = Make();
        var progress = new Reports();
        Assert.False(models.IsInstalled(Sample));
        await models.DownloadAsync(Sample, progress, CancellationToken.None);
        Assert.True(models.IsInstalled(Sample));
        Assert.Equal(First, System.IO.File.ReadAllBytes(models.PathOf(Sample, "a.bin")));
        Assert.Equal(Sample.DownloadSize, progress.Values[^1]);
        Assert.Equal(progress.Values.Order(), progress.Values);

        models.Delete(Sample);
        Assert.False(models.IsInstalled(Sample));
    }

    [Theory]
    [InlineData(new byte[] { 5, 7 })] // same size, other contents
    [InlineData(new byte[] { 5 })]
    [InlineData(new byte[] { 5, 6, 7 })]
    public async Task ADamagedFileIsRefusedAndTheGoodOneKept(byte[] damaged)
    {
        var (models, _) = Make(damaged);
        await Assert.ThrowsAsync<InvalidDataException>(() => models.DownloadAsync(Sample, null, CancellationToken.None));
        Assert.False(models.IsInstalled(Sample));
        Assert.Equal(["a.bin"], Directory.GetFiles(models.Folder(Sample)).Select(Path.GetFileName));

        var (again, server) = Make();
        await again.DownloadAsync(Sample, null, CancellationToken.None);
        Assert.True(again.IsInstalled(Sample));
        Assert.Equal(["https://example.test/b.bin"], server.Requests);
    }

    [Fact]
    public async Task AMissingFileOnTheServerSaysSo()
    {
        var models = new VoiceModels(_dir, new HttpClient(new FakeServer(new())));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => models.DownloadAsync(Sample, null, CancellationToken.None));
        Assert.Contains("404", error.Message);
    }

    // ── Using a model ───────────────────────────────────────────────────────

    private sealed class FakeModel(string name, List<string> log) : ISpeechModel
    {
        public string Recognize(float[] samples, string language) => $" {name} {language} {samples.Length} ";
        public void Dispose() => log.Add("free " + name);
    }

    private LocalVoice Voice(List<string> log, TimeSpan? idle = null) => new(new VoiceModels(_dir), (engine, pack) =>
    {
        log.Add($"load {engine.Id} {pack}".Trim());
        return new FakeModel(engine.Id, log);
    }, idle);

    [Fact]
    public async Task LoadsTheModelForTheLanguageOnce()
    {
        var log = new List<string>();
        using var voice = Voice(log);
        var tiny = VoiceEngines.Get(VoiceEngines.TinyAsr);
        await voice.PrepareAsync(tiny, "uk");
        Assert.Equal("tinyasr uk 2", (await voice.TranscribeAsync(tiny, "uk", new byte[4], CancellationToken.None)).Text);
        await voice.TranscribeAsync(tiny, "en", new byte[4], CancellationToken.None);
        await voice.TranscribeAsync(tiny, "pl", new byte[4], CancellationToken.None);
        await voice.TranscribeAsync(VoiceEngines.Get(VoiceEngines.Parakeet), "pl", new byte[4], CancellationToken.None);
        Assert.Equal(["load tinyasr en-ru-uk.tzf.gz", "load tinyasr pl-cs-sk.tzf.gz", "load parakeet"], log);
    }

    [Fact]
    public async Task UnusedModelsAreFreed()
    {
        var log = new List<string>();
        using var voice = Voice(log, TimeSpan.FromMilliseconds(30));
        await voice.PrepareAsync(VoiceEngines.Get(VoiceEngines.Parakeet), "uk");
        for (var i = 0; i < 100 && log.Count < 2; i++) await Task.Delay(20);
        Assert.Equal(["load parakeet", "free parakeet"], log);
    }

    [Fact]
    public async Task AFailedLoadCanBeTriedAgain()
    {
        var failures = 1;
        using var voice = new LocalVoice(new VoiceModels(_dir), (engine, _) =>
            failures-- > 0 ? throw new InvalidOperationException("no") : new FakeModel(engine.Id, []));
        var engine = VoiceEngines.Get(VoiceEngines.Parakeet);
        await Assert.ThrowsAsync<InvalidOperationException>(() => voice.PrepareAsync(engine, "uk"));
        Assert.Equal("parakeet uk 0", (await voice.TranscribeAsync(engine, "uk", [], CancellationToken.None)).Text);
    }

    [Fact]
    public void AnEngineWithoutItsFilesIsNotReady()
    {
        using var voice = new LocalVoice(new VoiceModels(_dir));
        Assert.All(VoiceEngines.All, engine => Assert.False(voice.IsReady(engine)));
    }

    [Fact]
    public void SamplesAreScaledToOne()
    {
        Assert.Equal([0f, 0.5f, -1f], LocalVoice.ToSamples([0, 0, 0, 0x40, 0, 0x80]));
    }

    [Fact]
    public void ALongRecordingIsCutInItsPauses()
    {
        const int second = AudioFeed.SampleRate;
        var samples = Enumerable.Range(0, 60 * second).Select(i => i % 2 == 0 ? 0.3f : -0.3f).ToArray();
        // Pauses at 20-20.5 s and 38-38.5 s.
        foreach (var pause in new[] { 20, 38 }) Array.Clear(samples, pause * second, second / 2);
        var pieces = SpeechPieces.Split(samples, 25);
        Assert.Equal(3, pieces.Count);
        Assert.InRange(pieces[0].End.Value, 20 * second, 20.5 * second);
        Assert.InRange(pieces[1].End.Value, 38 * second, 38.5 * second);
        Assert.Equal(pieces[0].End, pieces[1].Start);
        Assert.Equal(samples.Length, pieces[2].End.Value);

        // Without any pause it is still cut, and nothing is lost.
        var noisy = SpeechPieces.Split(Enumerable.Repeat(0.3f, 60 * second).ToArray(), 25);
        Assert.All(noisy, piece => Assert.InRange(piece.End.Value - piece.Start.Value, 1, 25 * second));
        Assert.Equal(60 * second, noisy.Sum(piece => piece.End.Value - piece.Start.Value));
        Assert.Equal([new Range(0, 100)], SpeechPieces.Split(new float[100], 25));
    }

    [Fact]
    public void ReadsTinyAsrWords()
    {
        var words = new List<string>();
        TinyAsrModel.AddWords("""[{"text":"Привіт,","start":0.1,"end":0.5},{"text":" ","start":0.5,"end":0.5},{"text":"світ.","start":0.6,"end":1}]""", words);
        Assert.Equal("Привіт, світ.", string.Join(' ', words));
    }

    [Fact]
    public void UnknownChoicesFallBack()
    {
        Assert.Equal(VoiceEngines.Gemini, VoiceEngines.Get("other").Id);
        Assert.Equal("uk", VoiceEngines.Language("xx"));
        Assert.Equal(["pl", "en", "uk"], new[] { "uk", "pl", "en" }.Select(VoiceEngines.NextLanguage));
        Assert.Equal(VoiceEngines.Gemini, new Settings().VoiceEngine);
    }

    [Fact]
    public void HistoryNamesTheEngineOnlyForDictation()
    {
        Assert.DoesNotContain("voiceEngine", JsonSerializer.Serialize(new HistoryEntry(), AppStore.Json));
        Assert.Contains("\"voiceEngine\": \"tinyasr\"", JsonSerializer.Serialize(new HistoryEntry { VoiceEngine = "tinyasr" }, AppStore.Json));
    }
}
