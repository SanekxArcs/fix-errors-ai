using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace FixErrorsAI.Services;

/// <summary>
/// Records the microphone into memory as 16 kHz mono WAV, the smallest format
/// Gemini reads without an encoder. Nothing is written to disk.
/// </summary>
internal sealed class VoiceRecorder
{
    private const int BytesPerSecond = 16000 * 2;
    public const int MaxSeconds = 120;
    private const int WavHeaderBytes = 44;
    private const int MinBytes = BytesPerSecond * 3 / 10;

    private MediaCapture? _capture;
    private InMemoryRandomAccessStream? _stream;

    public bool IsRecording { get; private set; }

    /// <summary>Starts recording. Throws with a message for the user when the microphone cannot be used.</summary>
    public async Task StartAsync()
    {
        if (IsRecording) return;
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Audio,
                MediaCategory = MediaCategory.Speech
            });
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
            var stream = new InMemoryRandomAccessStream();
            await capture.StartRecordToStreamAsync(profile, stream);
            _capture = capture;
            _stream = stream;
            IsRecording = true;
        }
        catch (UnauthorizedAccessException)
        {
            capture.Dispose();
            throw new InvalidOperationException("Windows blocks the microphone. Open Windows Settings → Privacy & security → Microphone and let desktop apps use it.");
        }
        catch (Exception error)
        {
            capture.Dispose();
            throw new InvalidOperationException($"Could not start the microphone. Check that one is connected. ({error.Message})");
        }
    }

    /// <summary>Stops and returns the recording as a WAV file, or null when it is too short to hold speech.</summary>
    public async Task<byte[]?> StopAsync()
    {
        if (!IsRecording || _capture == null || _stream == null) return null;
        IsRecording = false;
        var capture = _capture;
        var stream = _stream;
        _capture = null;
        _stream = null;
        try
        {
            await capture.StopRecordAsync();
            var size = (uint)stream.Size;
            if (size < WavHeaderBytes + MinBytes) return null;
            var bytes = new byte[size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync(size);
            reader.ReadBytes(bytes);
            return bytes;
        }
        finally
        {
            capture.Dispose();
            stream.Dispose();
        }
    }

    public async Task DiscardAsync()
    {
        try { await StopAsync(); } catch (Exception) { }
    }
}
