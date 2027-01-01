namespace FixErrors.Core;

/// <summary>
/// Where the microphone's 16-bit mono samples go. Between recordings only the last
/// <c>prerollSeconds</c> are kept, so a word started together with the trigger is not
/// cut; during a recording everything is kept, up to a length limit. Written by the
/// capture thread, read by the app.
/// </summary>
public sealed class AudioFeed
{
    public const int SampleRate = 16000;
    private const int BytesPerSecond = SampleRate * 2;

    // Windows adds noise of one or two steps when it converts a silent signal, so a muted
    // microphone is not exactly zero. Speech is hundreds of times louder.
    private const int SilentPeak = 4;

    private readonly object _gate = new();
    private readonly byte[] _preroll;
    private readonly int _maxBytes;
    private int _prerollStart, _prerollCount;
    private MemoryStream? _recording;
    private bool _heardSomething;
    private readonly SilenceDetector _silence = new();
    private float _level;

    public AudioFeed(double prerollSeconds = 0.5, int maxSeconds = 120)
    {
        // Whole samples only, so a sample is never split at the ring's seam.
        _preroll = new byte[(int)(prerollSeconds * SampleRate) * 2];
        _maxBytes = maxSeconds * BytesPerSecond + _preroll.Length;
    }

    public bool IsRecording
    {
        get { lock (_gate) return _recording != null; }
    }

    /// <summary>Loudness of the latest block during a recording, from 0 (silence) to 1.</summary>
    public float Level
    {
        get { lock (_gate) return _recording != null ? _level : 0; }
    }

    /// <summary>Whether the speaker has been quiet for <paramref name="afterMs"/> in the running recording.</summary>
    public SilenceVerdict Silence(int afterMs)
    {
        lock (_gate) return _recording != null ? _silence.Verdict(afterMs) : SilenceVerdict.Listening;
    }

    /// <summary>Bytes of pre-roll held right now.</summary>
    public int PrerollBytes
    {
        get { lock (_gate) return _prerollCount; }
    }

    /// <summary>Takes a block of 16-bit little-endian mono samples.</summary>
    public void Write(ReadOnlySpan<byte> pcm)
    {
        pcm = pcm[..(pcm.Length & ~1)];
        if (pcm.IsEmpty) return;
        var level = LevelOf(pcm);
        var sound = HasSound(pcm);
        lock (_gate)
        {
            _level = level;
            if (_recording != null)
            {
                _heardSomething |= sound;
                _silence.Write(pcm);
                var room = _maxBytes - (int)_recording.Length;
                if (room > 0) _recording.Write(pcm[..Math.Min(room, pcm.Length)]);
                return;
            }
            KeepPreroll(pcm);
        }
    }

    private void KeepPreroll(ReadOnlySpan<byte> pcm)
    {
        var size = _preroll.Length;
        if (size == 0) return;
        if (pcm.Length >= size)
        {
            pcm[^size..].CopyTo(_preroll);
            _prerollStart = 0;
            _prerollCount = size;
            return;
        }
        var end = (_prerollStart + _prerollCount) % size;
        var first = Math.Min(pcm.Length, size - end);
        pcm[..first].CopyTo(_preroll.AsSpan(end));
        pcm[first..].CopyTo(_preroll);
        var total = _prerollCount + pcm.Length;
        if (total > size)
        {
            _prerollStart = (_prerollStart + total - size) % size;
            total = size;
        }
        _prerollCount = total;
    }

    /// <summary>Starts a recording that begins with the pre-roll kept so far.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            _recording = new MemoryStream();
            var size = _preroll.Length;
            var first = Math.Min(_prerollCount, size - _prerollStart);
            _recording.Write(_preroll, _prerollStart, first);
            _recording.Write(_preroll, 0, _prerollCount - first);
            _heardSomething = HasSound(_recording.GetBuffer().AsSpan(0, (int)_recording.Length));
            _silence.Reset();
            // A word started together with the trigger counts.
            _silence.Write(_recording.GetBuffer().AsSpan(0, (int)_recording.Length));
            DropPreroll();
        }
    }

    /// <summary>
    /// Ends the recording and returns its samples (empty when none was running).
    /// <paramref name="silent"/> is true when the microphone sent nothing but silence,
    /// which is what Windows gives when it blocks the microphone.
    /// </summary>
    public byte[] End(out bool silent)
    {
        lock (_gate)
        {
            var bytes = _recording?.ToArray() ?? [];
            silent = !_heardSomething;
            _recording = null;
            _level = 0;
            // What was said before belongs to this recording, not the next one's pre-roll.
            DropPreroll();
            return bytes;
        }
    }

    /// <summary>Forgets the pre-roll, e.g. when the microphone is closed.</summary>
    public void Clear()
    {
        lock (_gate) DropPreroll();
    }

    private void DropPreroll()
    {
        _prerollStart = 0;
        _prerollCount = 0;
    }

    private static bool HasSound(ReadOnlySpan<byte> pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2)
            if (Math.Abs((int)(short)(pcm[i] | pcm[i + 1] << 8)) > SilentPeak) return true;
        return false;
    }

    public static TimeSpan Duration(int bytes) => TimeSpan.FromSeconds(bytes / (double)BytesPerSecond);

    /// <summary>Loudness from 0 to 1: the RMS level mapped from -60 dBFS (0) to -10 dBFS (1).</summary>
    public static float LevelOf(ReadOnlySpan<byte> pcm)
    {
        var samples = pcm.Length / 2;
        if (samples == 0) return 0;
        double sum = 0;
        for (var i = 0; i < samples; i++)
        {
            double sample = (short)(pcm[2 * i] | pcm[2 * i + 1] << 8);
            sum += sample * sample;
        }
        var rms = Math.Sqrt(sum / samples) / 32768.0;
        if (rms <= 0) return 0;
        var db = 20 * Math.Log10(rms);
        return (float)Math.Clamp((db + 60) / 50, 0, 1);
    }
}

public static class Wav
{
    /// <summary>A WAV file around 16-bit PCM samples.</summary>
    public static byte[] FromPcm16(ReadOnlySpan<byte> pcm, int sampleRate = AudioFeed.SampleRate, short channels = 1)
    {
        var bytes = new byte[44 + pcm.Length];
        using var stream = new MemoryStream(bytes);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + pcm.Length);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(pcm.Length);
        writer.Write(pcm);
        return bytes;
    }
}
