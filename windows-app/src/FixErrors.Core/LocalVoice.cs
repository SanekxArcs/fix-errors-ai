using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SherpaOnnx;

namespace FixErrors.Core;

/// <summary>A loaded speech model. Not thread-safe.</summary>
public interface ISpeechModel : IDisposable
{
    string Recognize(float[] samples, string language);
}

public sealed record LocalTranscript(string Text, long Milliseconds);

/// <summary>
/// Writes speech down on this device. Models are loaded when first needed (or ahead of
/// time with <see cref="Prepare"/>), used one at a time, and unloaded after a while
/// without use, because they take up to a gigabyte of memory.
/// </summary>
public sealed class LocalVoice : IDisposable
{
    private readonly VoiceModels _models;
    private readonly Func<VoiceEngine, string, ISpeechModel> _load;
    private readonly TimeSpan _idle;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, ISpeechModel> _loaded = new();
    private readonly Timer _unload;

    public LocalVoice(VoiceModels models, Func<VoiceEngine, string, ISpeechModel>? load = null, TimeSpan? idle = null)
    {
        _models = models;
        _load = load ?? Load;
        _idle = idle ?? TimeSpan.FromMinutes(5);
        _unload = new Timer(_ => UnloadIfFree());
    }

    // TinyASR has one model for English and Ukrainian and another for Polish.
    private static string PackFor(VoiceEngine engine, string language) =>
        engine.Id != VoiceEngines.TinyAsr ? "" : language == "pl" ? VoiceEngines.TinyAsrPlCsSk : VoiceEngines.TinyAsrEnRuUk;

    private ISpeechModel Load(VoiceEngine engine, string pack) => engine.Id switch
    {
        VoiceEngines.TinyAsr => new TinyAsrModel(TinyAsrLibrary.Find(_models.Folder(engine))
                ?? throw new InvalidOperationException("This copy of the app does not have the TinyASR library."),
            _models.PathOf(engine, pack), _models.PathOf(engine, VoiceEngines.TinyAsrVad)),
        VoiceEngines.Parakeet => new ParakeetModel(_models.Folder(engine)),
        _ => throw new InvalidOperationException($"{engine.Label} does not run on this device.")
    };

    /// <summary>False for TinyASR in a copy of the app without its library, which is not part of the app.</summary>
    public bool IsSupported(VoiceEngine engine) => engine.Id switch
    {
        VoiceEngines.TinyAsr => TinyAsrLibrary.Find(_models.Folder(engine)) != null,
        VoiceEngines.Parakeet => ParakeetModel.IsSupported,
        _ => true
    };

    public bool IsReady(VoiceEngine engine) => engine.IsLocal && IsSupported(engine) && _models.IsInstalled(engine);

    private ISpeechModel Model(VoiceEngine engine, string language)
    {
        var pack = PackFor(engine, language);
        var key = engine.Id + "/" + pack;
        if (!_loaded.TryGetValue(key, out var model)) _loaded[key] = model = _load(engine, pack);
        return model;
    }

    private async Task<T> UseAsync<T>(Func<T> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        _unload.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        // The native code cannot be interrupted: a cancel stops the waiting, and the gate opens when the work ends.
        var running = Task.Run(() =>
        {
            try { return work(); }
            finally
            {
                _unload.Change(_idle, Timeout.InfiniteTimeSpan);
                _gate.Release();
            }
        }, CancellationToken.None);
        return await running.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Loads the model now, so the wait is over when the recording is.</summary>
    public Task PrepareAsync(VoiceEngine engine, string language, CancellationToken ct = default) =>
        UseAsync(() => { Model(engine, language); return true; }, ct);

    /// <summary>Writes down 16 kHz 16-bit mono samples. The time does not include loading the model.</summary>
    public Task<LocalTranscript> TranscribeAsync(VoiceEngine engine, string language, byte[] pcm, CancellationToken ct) =>
        UseAsync(() =>
        {
            var model = Model(engine, language);
            var watch = Stopwatch.StartNew();
            var text = model.Recognize(ToSamples(pcm), language).Trim();
            return new LocalTranscript(text, watch.ElapsedMilliseconds);
        }, ct);

    public static float[] ToSamples(ReadOnlySpan<byte> pcm)
    {
        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = (short)(pcm[2 * i] | pcm[2 * i + 1] << 8) / 32768f;
        return samples;
    }

    private void UnloadIfFree()
    {
        // Busy again: that use starts the countdown anew.
        if (!_gate.Wait(0)) return;
        try { DropModels(); }
        finally { _gate.Release(); }
    }

    /// <summary>Frees the models, e.g. before their files are deleted.</summary>
    public Task UnloadAsync() => UseAsync(() => { DropModels(); return true; }, CancellationToken.None);

    private void DropModels()
    {
        foreach (var model in _loaded.Values) model.Dispose();
        _loaded.Clear();
    }

    public void Dispose()
    {
        _unload.Dispose();
        // While a recognition is running its model must stay; the process is ending anyway.
        if (_gate.Wait(0)) DropModels();
    }
}

/// <summary>Where native speech libraries are looked for: the app's "voice" folder, apart from other DLLs of the same name.</summary>
internal static class VoiceLibraries
{
    public static string InApp(string file) => Path.Combine(AppContext.BaseDirectory, "voice", file);
}

/// <summary>Cuts a long recording into pieces, in the quietest moment near the end of each.</summary>
public static class SpeechPieces
{
    private const int Step = AudioFeed.SampleRate / 50, Window = 10; // 20 ms steps, a pause of 0.2 s

    public static List<Range> Split(float[] samples, int maxSeconds)
    {
        var max = maxSeconds * AudioFeed.SampleRate;
        var pieces = new List<Range>();
        var start = 0;
        while (samples.Length - start > max)
        {
            // Look for the pause in the last 40% of the piece.
            var cut = QuietestMoment(samples, start + max * 3 / 5, start + max);
            pieces.Add(start..cut);
            start = cut;
        }
        pieces.Add(start..samples.Length);
        return pieces;
    }

    private static int QuietestMoment(float[] samples, int from, int to)
    {
        var best = to;
        var quietest = double.MaxValue;
        for (var at = from; at + Window * Step <= to; at += Step)
        {
            double energy = 0;
            for (var i = at; i < at + Window * Step; i++) energy += samples[i] * samples[i];
            if (energy >= quietest) continue;
            quietest = energy;
            best = at + Window * Step / 2;
        }
        return best;
    }
}

// ── TinyASR ─────────────────────────────────────────────────────────────────

/// <summary>
/// tinyasr.dll (github.com/dkaraush/tinyasr) is GPL-licensed, so it is not part of this app:
/// it is used when the user has put it next to the models or in the app's "voice" folder.
/// </summary>
public static class TinyAsrLibrary
{
    public const string FileName = "tinyasr.dll";

    public static string? Find(string modelFolder) =>
        new[] { Path.Combine(modelFolder, FileName), VoiceLibraries.InApp(FileName) }.FirstOrDefault(File.Exists);
}

internal sealed class TinyAsrModel : ISpeechModel
{
    private const int ErrorSize = 512;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr LoadModels(byte[] asr, nuint asrLength, byte[] vad, nuint vadLength, byte[] error, nuint errorLength);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NewFile(IntPtr models, byte[] language, uint beam, byte[] error, nuint errorLength);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Push(IntPtr file, float[] samples, nuint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Next(IntPtr file);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Act(IntPtr handle);

    private readonly NewFile _new;
    private readonly Push _push;
    private readonly Next _next;
    private readonly Act _finish, _freeFile, _freeModels;
    private IntPtr _models;

    public TinyAsrModel(string library, string model, string vad)
    {
        // Loaded once per process; the same file gives the same handle.
        var handle = NativeLibrary.Load(library);
        T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));
        _new = Get<NewFile>("tinyasr_file_new");
        _push = Get<Push>("tinyasr_file_push");
        _next = Get<Next>("tinyasr_file_next");
        _finish = Get<Act>("tinyasr_file_finish");
        _freeFile = Get<Act>("tinyasr_file_free");
        _freeModels = Get<Act>("tinyasr_free");

        var asrBytes = Unzip(model);
        var vadBytes = Unzip(vad);
        var error = new byte[ErrorSize];
        _models = Get<LoadModels>("tinyasr_load")(asrBytes, (nuint)asrBytes.Length, vadBytes, (nuint)vadBytes.Length, error, ErrorSize);
        if (_models == IntPtr.Zero) throw new InvalidOperationException("TinyASR could not load its model. " + Message(error));
    }

    private static byte[] Unzip(string path)
    {
        using var zip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        zip.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string Message(byte[] error)
    {
        var end = Array.IndexOf(error, (byte)0);
        return Encoding.UTF8.GetString(error, 0, end < 0 ? error.Length : end);
    }

    public string Recognize(float[] samples, string language)
    {
        var error = new byte[ErrorSize];
        var file = _new(_models, Encoding.UTF8.GetBytes(language + '\0'), 0, error, ErrorSize);
        if (file == IntPtr.Zero) throw new InvalidOperationException("TinyASR could not start. " + Message(error));
        try
        {
            var words = new List<string>();
            _push(file, samples, (nuint)samples.Length);
            Drain(file, words);
            _finish(file);
            Drain(file, words);
            return string.Join(' ', words);
        }
        finally { _freeFile(file); }
    }

    private void Drain(IntPtr file, List<string> words)
    {
        for (var piece = _next(file); piece != IntPtr.Zero; piece = _next(file)) AddWords(Marshal.PtrToStringUTF8(piece)!, words);
    }

    /// <summary>Reads one piece of the answer: a JSON array of {"text", "start", "end"}.</summary>
    internal static void AddWords(string json, List<string> words)
    {
        using var parsed = JsonDocument.Parse(json);
        foreach (var word in parsed.RootElement.EnumerateArray())
            if (word.GetProperty("text").GetString()?.Trim() is { Length: > 0 } text) words.Add(text);
    }

    public void Dispose()
    {
        if (_models != IntPtr.Zero) _freeModels(_models);
        _models = IntPtr.Zero;
    }
}

// ── Parakeet ────────────────────────────────────────────────────────────────

/// <summary>NVIDIA Parakeet TDT 0.6B v3 (25 European languages) through sherpa-onnx.</summary>
internal sealed class ParakeetModel : ISpeechModel
{
    private const string Library = "sherpa-onnx-c-api";
    private readonly OfflineRecognizer _recognizer;

    public static bool IsSupported => File.Exists(VoiceLibraries.InApp(Library + ".dll"));

    static ParakeetModel()
    {
        // The Windows App SDK ships an onnxruntime.dll of another version in the app's own folder.
        // Loaded by its full path, sherpa-onnx takes the one that lies next to it instead.
        NativeLibrary.SetDllImportResolver(typeof(OfflineRecognizer).Assembly, (name, _, _) =>
            name.StartsWith(Library, StringComparison.OrdinalIgnoreCase) ? NativeLibrary.Load(VoiceLibraries.InApp(Library + ".dll")) : IntPtr.Zero);
    }

    public ParakeetModel(string folder)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = AudioFeed.SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(folder, VoiceEngines.ParakeetEncoder);
        config.ModelConfig.Transducer.Decoder = Path.Combine(folder, VoiceEngines.ParakeetDecoder);
        config.ModelConfig.Transducer.Joiner = Path.Combine(folder, VoiceEngines.ParakeetJoiner);
        config.ModelConfig.Tokens = Path.Combine(folder, VoiceEngines.ParakeetTokens);
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
    }

    // Memory grows with the length of one piece: two minutes at once took over 3 GB.
    private const int MaxPieceSeconds = 25;

    public string Recognize(float[] samples, string language)
    {
        var texts = new List<string>();
        foreach (var piece in SpeechPieces.Split(samples, MaxPieceSeconds))
        {
            using var stream = _recognizer.CreateStream();
            stream.AcceptWaveform(AudioFeed.SampleRate, samples[piece]);
            _recognizer.Decode(stream);
            if (stream.Result.Text.Trim() is { Length: > 0 } text) texts.Add(text);
        }
        return string.Join(' ', texts);
    }

    public void Dispose() => _recognizer.Dispose();
}
