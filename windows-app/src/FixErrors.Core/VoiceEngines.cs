using System.Security.Cryptography;

namespace FixErrors.Core;

/// <summary>One file of a speech model, pinned by size and SHA-256.</summary>
public sealed record VoiceFile(string Name, string Url, long Size, string Sha256);

/// <summary>What can turn speech into text. An engine with files runs on this device, without the internet.</summary>
public sealed record VoiceEngine(string Id, string Label, string Description, IReadOnlyList<VoiceFile> Files)
{
    public bool IsLocal => Files.Count > 0;
    public long DownloadSize => Files.Sum(file => file.Size);
}

public static class VoiceEngines
{
    public const string Gemini = "gemini", TinyAsr = "tinyasr", Parakeet = "parakeet";

    private const string TinyAsrBase = "https://raw.githubusercontent.com/dkaraush/tinyasr/39021c5372df3d311c9968583c60331e03ab097b/models/";
    private const string ParakeetBase = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0/";

    public const string TinyAsrEnRuUk = "en-ru-uk.tzf.gz", TinyAsrPlCsSk = "pl-cs-sk.tzf.gz", TinyAsrVad = "silero_vad.onnx.gz";
    public const string ParakeetEncoder = "encoder.int8.onnx", ParakeetDecoder = "decoder.int8.onnx", ParakeetJoiner = "joiner.int8.onnx", ParakeetTokens = "tokens.txt";

    public static readonly IReadOnlyList<VoiceEngine> All =
    [
        new(Gemini, "Gemini", "Online, with your API key", []),
        new(TinyAsr, "TinyASR (used by Telegram)", "Offline, small and fast. You choose the language",
        [
            new(TinyAsrEnRuUk, TinyAsrBase + TinyAsrEnRuUk, 33400935, "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53"),
            new(TinyAsrPlCsSk, TinyAsrBase + TinyAsrPlCsSk, 31813790, "571550b959e5214de3d8426db75cf108eda63bb532795200c32f0838fbb91849"),
            new(TinyAsrVad, TinyAsrBase + TinyAsrVad, 1936861, "4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13")
        ]),
        new(Parakeet, "Parakeet v3 (NVIDIA)", "Offline, recognises the language itself. Uses 1 to 2 GB of memory",
        [
            new(ParakeetEncoder, ParakeetBase + ParakeetEncoder, 653312901, "75746d7d8c3c386eb12e4a853f97bc821c577f2635aba078777ed3466c5dfd2f"),
            new(ParakeetDecoder, ParakeetBase + ParakeetDecoder, 11845274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
            new(ParakeetJoiner, ParakeetBase + ParakeetJoiner, 6355277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
            new(ParakeetTokens, ParakeetBase + ParakeetTokens, 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d")
        ])
    ];

    /// <summary>The languages offered for an engine that has to be told which one is spoken.</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> Languages = [("uk", "Ukrainian"), ("pl", "Polish"), ("en", "English")];

    /// <summary>
    /// For Gemini, which recognises the language itself: without this it took short Ukrainian
    /// phrases for Czech or Slovak and wrote them in Latin letters.
    /// </summary>
    public static readonly string LanguageHint =
        $"The speaker most likely uses {string.Join(", ", Languages.SkipLast(1).Select(language => language.Label))} or {Languages[^1].Label}, sometimes mixed. A short phrase is easy to take for a similar language: " +
        "choose the most likely of these, and another one only when it is clearly spoken. " +
        "Write every language in its own alphabet, so Ukrainian in Cyrillic and never in Latin letters. ";

    /// <summary>The engine with this id; Gemini for an unknown one.</summary>
    public static VoiceEngine Get(string? id) => All.FirstOrDefault(engine => engine.Id == id) ?? All[0];

    public static string Language(string? code) => Languages.Any(language => language.Code == code) ? code! : Languages[0].Code;

    public static string LanguageLabel(string? code) => Languages.First(language => language.Code == Language(code)).Label;

    /// <summary>The language after this one, for a button that steps through them.</summary>
    public static string NextLanguage(string? code)
    {
        var at = Languages.ToList().FindIndex(language => language.Code == Language(code));
        return Languages[(at + 1) % Languages.Count].Code;
    }
}

/// <summary>The downloaded speech models, one folder per engine.</summary>
public sealed class VoiceModels(string directory, HttpClient? http = null)
{
    private const int StallSeconds = 60;
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

    public string Folder(VoiceEngine engine) => Path.Combine(directory, engine.Id);

    public string PathOf(VoiceEngine engine, string file) => Path.Combine(Folder(engine), file);

    // The contents were checked when the file was downloaded.
    private bool Has(VoiceEngine engine, VoiceFile file) =>
        new FileInfo(PathOf(engine, file.Name)) is { Exists: true } info && info.Length == file.Size;

    public bool IsInstalled(VoiceEngine engine) => engine.Files.All(file => Has(engine, file));

    /// <summary>Downloads what is missing. Files finished before a failure or cancel are kept for the next try.</summary>
    /// <param name="progress">Bytes present so far, out of <see cref="VoiceEngine.DownloadSize"/>.</param>
    public async Task DownloadAsync(VoiceEngine engine, IProgress<long>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder(engine));
        long done = 0;
        foreach (var file in engine.Files)
        {
            if (!Has(engine, file)) await DownloadAsync(file, PathOf(engine, file.Name), done, progress, ct);
            done += file.Size;
            progress?.Report(done);
        }
    }

    private async Task DownloadAsync(VoiceFile file, string path, long before, IProgress<long>? progress, CancellationToken ct)
    {
        var part = path + ".part";
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
        try
        {
            using var response = await _http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"The download server answered {(int)response.StatusCode} for {file.Name}.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(stall.Token))
            await using (var target = File.Create(part))
            {
                var buffer = new byte[1 << 17];
                int read;
                while ((read = await source.ReadAsync(buffer, stall.Token)) > 0)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                    received += read;
                    if (received > file.Size) break;
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), stall.Token);
                    progress?.Report(before + received);
                }
            }
            if (received != file.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{file.Name} did not arrive correctly. Try the download again.");
            File.Move(part, path, true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The download stopped sending data. Check your connection and try again.");
        }
        finally
        {
            try { File.Delete(part); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Deletes the engine's model files; anything else in the folder stays.</summary>
    public void Delete(VoiceEngine engine)
    {
        foreach (var file in engine.Files) File.Delete(PathOf(engine, file.Name));
    }
}
