namespace FixErrors.Core;

public enum SilenceVerdict { Listening, Finished, NothingHeard }

/// <summary>
/// Tells when someone who was speaking has gone quiet. It compares each short piece of
/// sound with the background noise of the last seconds, so it works in a loud room too.
/// Time is counted in recorded sound. The Android app has the same rules in SilenceDetector.kt.
/// </summary>
public sealed class SilenceDetector
{
    /// <summary>How long to wait for the first word, whatever the setting is.</summary>
    public const int FirstWordMs = 8000;
    private const int WindowMs = 50;
    private const int WindowSamples = AudioFeed.SampleRate * WindowMs / 1000;
    private const int NoiseWindows = 3000 / WindowMs;
    /// <summary>A word is at least this long; a click or the start beep is shorter.</summary>
    private const int WordWindows = 4;

    private readonly double[] _recent = new double[NoiseWindows];
    private int _windows, _count, _loudRun, _loudTotal, _lastLoud;
    private double _sum, _peak = -100;

    public void Reset()
    {
        _windows = _count = _loudRun = _loudTotal = _lastLoud = 0;
        _sum = 0;
        _peak = -100;
    }

    /// <summary>Takes 16 kHz mono 16-bit little-endian samples.</summary>
    public void Write(ReadOnlySpan<byte> pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = (short)(pcm[i] | pcm[i + 1] << 8) / 32768.0;
            _sum += sample * sample;
            if (++_count < WindowSamples) continue;
            Window(20 * Math.Log10(Math.Max(Math.Sqrt(_sum / _count), 1e-5)));
            _sum = 0;
            _count = 0;
        }
    }

    private void Window(double level)
    {
        _recent[_windows % NoiseWindows] = level;
        _windows++;
        var noise = level;
        for (var i = 0; i < Math.Min(_windows, NoiseWindows); i++) noise = Math.Min(noise, _recent[i]);
        // Speech is clearly louder than the noise, and not much quieter than the speech before it.
        _peak = Math.Max(level, _peak - 0.15);
        var loud = level > Math.Max(Math.Clamp(noise, -65, -35) + 10, _peak - 25);
        _loudRun = loud ? _loudRun + 1 : 0;
        if (loud) _loudTotal++;
        // One loud piece alone is a click.
        if (_loudRun >= 2) _lastLoud = _windows;
    }

    /// <param name="afterMs">The pause that ends a recording.</param>
    public SilenceVerdict Verdict(int afterMs)
    {
        if (_loudTotal < WordWindows)
            return _windows * WindowMs >= Math.Max(afterMs, FirstWordMs) ? SilenceVerdict.NothingHeard : SilenceVerdict.Listening;
        return (_windows - _lastLoud) * WindowMs >= afterMs ? SilenceVerdict.Finished : SilenceVerdict.Listening;
    }
}
