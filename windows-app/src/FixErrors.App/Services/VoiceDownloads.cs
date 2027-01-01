using FixErrors.Core;

namespace FixErrorsAI.Services;

/// <summary>
/// The model downloads in progress. They go on while Settings is closed. Used on the UI
/// thread only, where <see cref="Changed"/> is raised too.
/// </summary>
internal sealed class VoiceDownloads(VoiceModels models, LocalVoice voice)
{
    private sealed class Download
    {
        public CancellationTokenSource Cancel { get; } = new();
        public long Received { get; set; }
    }

    private readonly Dictionary<string, Download> _running = new();
    private readonly Dictionary<string, string> _errors = new();

    public event Action? Changed;

    /// <summary>The share downloaded so far (0 to 1), or null when nothing is running.</summary>
    public double? Progress(VoiceEngine engine) =>
        _running.TryGetValue(engine.Id, out var download) ? download.Received / (double)engine.DownloadSize : null;

    public string? Error(VoiceEngine engine) => _errors.GetValueOrDefault(engine.Id);

    public async Task StartAsync(VoiceEngine engine)
    {
        if (_running.ContainsKey(engine.Id)) return;
        var download = _running[engine.Id] = new Download();
        _errors.Remove(engine.Id);
        Changed?.Invoke();
        var shown = 0L;
        var progress = new Progress<long>(received =>
        {
            download.Received = received;
            // Enough for a smooth percentage, without redrawing for every block.
            if (received - shown < engine.DownloadSize / 200) return;
            shown = received;
            Changed?.Invoke();
        });
        try
        {
            // Off the UI thread: hundreds of megabytes are hashed and written.
            await Task.Run(() => models.DownloadAsync(engine, progress, download.Cancel.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            App.Log(error);
            _errors[engine.Id] = error is HttpRequestException { InnerException: not null } ? "Could not reach the download server. Check your connection." : error.Message;
        }
        _running.Remove(engine.Id);
        download.Cancel.Dispose();
        Changed?.Invoke();
    }

    public void Cancel(VoiceEngine engine)
    {
        if (_running.TryGetValue(engine.Id, out var download)) download.Cancel.Cancel();
    }

    public async Task DeleteAsync(VoiceEngine engine)
    {
        _errors.Remove(engine.Id);
        try
        {
            await voice.UnloadAsync();
            models.Delete(engine);
        }
        catch (Exception error)
        {
            App.Log(error);
            _errors[engine.Id] = "Could not delete the model: " + error.Message;
        }
        Changed?.Invoke();
    }
}
