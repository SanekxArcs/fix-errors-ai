using FixErrors.Core;
using Xunit;

namespace FixErrors.Core.Tests;

public class VoiceControlTests
{
    private sealed class FakeParts : IVoiceParts
    {
        public bool CanStart { get; set; } = true;
        public int Starts { get; private set; }
        public List<VoiceStop> Stops { get; } = new();
        public int CancelledFinishing { get; private set; }

        public bool StartRecording()
        {
            if (CanStart) Starts++;
            return CanStart;
        }

        public void StopRecording(VoiceStop how) => Stops.Add(how);
        public void CancelFinishing() => CancelledFinishing++;
    }

    private static (VoiceControl Control, FakeParts Parts) Make()
    {
        var parts = new FakeParts();
        return (new VoiceControl(parts), parts);
    }

    [Fact]
    public void HoldingIsPushToTalk()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 10.0);
        Assert.Equal(VoiceState.Recording, control.State);
        control.Input(VoiceInput.Release, 12.0);
        Assert.Equal(VoiceState.Finishing, control.State);
        Assert.Equal([VoiceStop.Keep], parts.Stops);
        control.Finished();
        Assert.Equal(VoiceState.Idle, control.State);
    }

    [Fact]
    public void ShortClickLatchesUntilTheNextClick()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 1.0);
        control.Input(VoiceInput.Release, 1.1);
        Assert.Equal(VoiceState.Recording, control.State);
        Assert.True(control.Latched);
        Assert.Empty(parts.Stops);

        control.Input(VoiceInput.Press, 5.0);
        Assert.Equal(VoiceState.Finishing, control.State);
        Assert.Equal([VoiceStop.Keep], parts.Stops);
        // The release of the stopping click changes nothing.
        control.Input(VoiceInput.Release, 5.1);
        Assert.Equal(VoiceState.Finishing, control.State);
        Assert.Single(parts.Stops);
    }

    [Fact]
    public void PressesWhileFinishingAreIgnored()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 0);
        control.Input(VoiceInput.Release, 2);
        control.Input(VoiceInput.Press, 2.5);
        control.Input(VoiceInput.Release, 3);
        control.Input(VoiceInput.Stop, 3.2);
        Assert.Equal(1, parts.Starts);
        Assert.Single(parts.Stops);
        Assert.Equal(VoiceState.Finishing, control.State);

        control.Finished();
        control.Input(VoiceInput.Press, 4);
        Assert.Equal(2, parts.Starts);
        Assert.Equal(VoiceState.Recording, control.State);
    }

    [Fact]
    public void CancelWhileRecordingStopsWithoutTyping()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 0);
        control.Input(VoiceInput.Cancel, 1);
        Assert.Equal(VoiceState.Idle, control.State);
        Assert.Equal([VoiceStop.Cancel], parts.Stops);
        // The trigger let go after Esc: nothing happens.
        control.Input(VoiceInput.Release, 1.5);
        Assert.Equal(VoiceState.Idle, control.State);
        Assert.Single(parts.Stops);
    }

    [Fact]
    public void CancelWhileFinishingStopsTheTranscription()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 0);
        control.Input(VoiceInput.Release, 1);
        control.Input(VoiceInput.Cancel, 1.5);
        Assert.Equal(1, parts.CancelledFinishing);
        Assert.Equal(VoiceState.Finishing, control.State);
    }

    [Theory]
    [InlineData(0.35)] // held past the click limit, but too short for a word
    [InlineData(0.1)]
    public void TooShortRecordingsAreNothingHeard(double heldFor)
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 0);
        if (heldFor >= VoiceControl.HoldSeconds) control.Input(VoiceInput.Release, heldFor);
        else
        {
            // A double click: start and stop almost at once.
            control.Input(VoiceInput.Release, heldFor / 2);
            control.Input(VoiceInput.Press, heldFor);
        }
        Assert.Equal([VoiceStop.TooShort], parts.Stops);
        Assert.Equal(VoiceState.Idle, control.State);
    }

    [Fact]
    public void StopButtonEndsALatchedOrHeldRecording()
    {
        var (control, parts) = Make();
        control.Input(VoiceInput.Press, 0);
        control.Input(VoiceInput.Stop, 3);
        Assert.Equal([VoiceStop.Keep], parts.Stops);
        // The held trigger let go later: nothing.
        control.Input(VoiceInput.Release, 4);
        Assert.Single(parts.Stops);
    }

    [Fact]
    public void AFailedStartStaysIdle()
    {
        var (control, parts) = Make();
        parts.CanStart = false;
        control.Input(VoiceInput.Press, 0);
        control.Input(VoiceInput.Release, 1);
        Assert.Equal(VoiceState.Idle, control.State);
        Assert.Empty(parts.Stops);
    }

    [Fact]
    public void AMicrophoneFailureEndsTheRecording()
    {
        var (control, _) = Make();
        control.Input(VoiceInput.Press, 0);
        control.Failed();
        Assert.Equal(VoiceState.Idle, control.State);
        control.Finished(); // not finishing: ignored
        Assert.Equal(VoiceState.Idle, control.State);
    }
}

public class VoiceTriggerTests
{
    [Theory]
    [InlineData("Alt+Shift+V", "Alt+Shift+V")]
    [InlineData("shift+alt+v", "Alt+Shift+V")]
    [InlineData("Mouse X2", "Mouse X2")]
    [InlineData("mousex1", "Mouse X1")]
    [InlineData("Ctrl+Mouse Middle", "Ctrl+Mouse Middle")]
    [InlineData("Mouse Middle", "Mouse Middle")]
    [InlineData("F13", "F13")]
    [InlineData("Win+Ctrl+Space", "Ctrl+Win+Space")]
    public void ParsesAndWritesBack(string text, string expected)
    {
        Assert.True(VoiceTrigger.TryParse(text, out var trigger));
        Assert.Equal(expected, trigger.ToString());
        Assert.True(VoiceTrigger.TryParse(trigger.ToString(), out var again));
        Assert.Equal(trigger, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("V")]                // a typing key alone
    [InlineData("F5")]               // F1-F12 alone would break apps
    [InlineData("Alt+Shift")]        // modifiers only
    [InlineData("Alt+Esc")]          // Esc cancels
    [InlineData("Alt+V+B")]          // two main parts
    [InlineData("Ctrl+Mouse X1+V")]
    [InlineData("Mouse Left")]
    [InlineData("Ctrl+Banana")]
    public void RejectsWhatCannotBeATrigger(string text) =>
        Assert.False(VoiceTrigger.TryParse(text, out _));

    [Fact]
    public void OldVoiceShortcutsStillParse()
    {
        // Saved by version 1.1 as a registered shortcut.
        Assert.True(Hotkey.TryParse("Alt+Shift+V", out var hotkey));
        Assert.True(VoiceTrigger.TryParse("Alt+Shift+V", out var trigger));
        Assert.True(trigger.SameAs(hotkey));
        Assert.False(VoiceTrigger.TryParse("Mouse X1", out var mouse) && mouse.SameAs(hotkey));
    }

    [Fact]
    public void HotkeysStillWriteTheSameWay()
    {
        Assert.True(Hotkey.TryParse("shift+ctrl+f", out var hotkey));
        Assert.Equal("Ctrl+Shift+F", hotkey.ToString());
    }
}

public class TriggerMatcherTests
{
    private static readonly InputPart V = InputPart.OfKey('V');
    private static readonly InputPart Esc = InputPart.OfKey(InputPart.Escape);
    private const HotkeyModifiers AltShift = HotkeyModifiers.Alt | HotkeyModifiers.Shift;

    private static TriggerMatcher Make(string trigger)
    {
        Assert.True(VoiceTrigger.TryParse(trigger, out var parsed));
        return new TriggerMatcher { Trigger = parsed };
    }

    [Fact]
    public void FiresOnlyWithExactlyItsModifiers()
    {
        var matcher = Make("Alt+Shift+V");
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, true, HotkeyModifiers.Alt));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, false, HotkeyModifiers.Alt));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, true, AltShift | HotkeyModifiers.Ctrl));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, false, AltShift | HotkeyModifiers.Ctrl));

        Assert.Equal((true, TriggerEdge.Press), matcher.Feed(V, true, AltShift));
        Assert.Equal((true, TriggerEdge.None), matcher.Feed(V, true, AltShift)); // auto-repeat
        // Released after the modifiers: still the trigger's release.
        Assert.Equal((true, TriggerEdge.Release), matcher.Feed(V, false, HotkeyModifiers.None));
    }

    [Fact]
    public void MouseButtonTrigger()
    {
        var matcher = Make("Mouse X2");
        var x2 = InputPart.OfMouse(MouseButton.X2);
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(InputPart.OfMouse(MouseButton.X1), true, HotkeyModifiers.None));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(x2, true, HotkeyModifiers.Ctrl));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(x2, false, HotkeyModifiers.Ctrl));
        Assert.Equal((true, TriggerEdge.Press), matcher.Feed(x2, true, HotkeyModifiers.None));
        Assert.Equal((true, TriggerEdge.Release), matcher.Feed(x2, false, HotkeyModifiers.None));
    }

    [Fact]
    public void BlockedPassesEverythingThrough()
    {
        var matcher = Make("Alt+Shift+V");
        matcher.Blocked = true;
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, true, AltShift));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(V, false, AltShift));
    }

    [Fact]
    public void EscCancelsOnlyWhileRecording()
    {
        var matcher = Make("Mouse X1");
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(Esc, true, HotkeyModifiers.None));
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(Esc, false, HotkeyModifiers.None));

        matcher.Recording = true;
        Assert.Equal((true, TriggerEdge.Cancel), matcher.Feed(Esc, true, HotkeyModifiers.None));
        matcher.Recording = false; // the recording ended; Esc's up is still ours
        Assert.Equal((true, TriggerEdge.None), matcher.Feed(Esc, false, HotkeyModifiers.None));

        matcher.Recording = true;
        matcher.EscCancels = false;
        Assert.Equal((false, TriggerEdge.None), matcher.Feed(Esc, true, HotkeyModifiers.None));
    }
}

public class TriggerLearnerTests
{
    private static readonly InputPart Ctrl = InputPart.OfKey(0xA2); // left Ctrl
    private static readonly InputPart D = InputPart.OfKey('D');
    private static readonly InputPart X1 = InputPart.OfMouse(MouseButton.X1);

    private static LearnStep? Press(TriggerLearner learner, params InputPart[] parts)
    {
        foreach (var part in parts) Assert.Null(learner.Feed(part, true));
        LearnStep? step = null;
        foreach (var part in Enumerable.Reverse(parts)) step = learner.Feed(part, false) ?? step;
        return step;
    }

    [Fact]
    public void LearnsAComboPressedTwice()
    {
        var learner = new TriggerLearner();
        var first = Press(learner, Ctrl, D)!;
        Assert.Equal(LearnStatus.Pressed, first.Status);
        Assert.Equal(1, first.Count);
        var second = Press(learner, Ctrl, D)!;
        Assert.Equal(LearnStatus.Done, second.Status);
        Assert.Equal("Ctrl+D", second.Trigger.ToString());
    }

    [Fact]
    public void ADifferentSecondPressStartsOver()
    {
        var learner = new TriggerLearner();
        Press(learner, Ctrl, D);
        var other = Press(learner, X1)!;
        Assert.Equal(LearnStatus.Pressed, other.Status);
        Assert.Equal(1, other.Count);
        Assert.Equal(LearnStatus.Done, Press(learner, X1)!.Status);
    }

    [Fact]
    public void RejectsTypingKeysAloneAndModifiersOnly()
    {
        var learner = new TriggerLearner();
        Assert.Equal(LearnStatus.Rejected, Press(learner, D)!.Status);
        Assert.Equal(LearnStatus.Rejected, Press(learner, Ctrl)!.Status);
        Assert.Equal(LearnStatus.Rejected, Press(learner, Ctrl, D, X1)!.Status);
    }

    [Fact]
    public void EscAloneCancels()
    {
        var learner = new TriggerLearner();
        Press(learner, X1);
        Assert.Equal(LearnStatus.Cancelled, learner.Feed(InputPart.OfKey(InputPart.Escape), true)!.Status);
    }

    [Fact]
    public void IgnoresReleasesOfKeysHeldBeforeLearning()
    {
        var learner = new TriggerLearner();
        Assert.Null(learner.Feed(Ctrl, false));
    }
}

public class AudioFeedTests
{
    private static byte[] Samples(int count, short value)
    {
        var bytes = new byte[count * 2];
        for (var i = 0; i < count; i++) { bytes[2 * i] = (byte)value; bytes[2 * i + 1] = (byte)(value >> 8); }
        return bytes;
    }

    [Fact]
    public void KeepsOnlyTheLastHalfSecondBeforeARecording()
    {
        var feed = new AudioFeed(prerollSeconds: 0.5);
        for (var i = 0; i < 30; i++) feed.Write(Samples(800, (short)i)); // 30 blocks of 50 ms
        Assert.Equal(16000, feed.PrerollBytes); // 0.5 s of 16 kHz 16-bit

        feed.Begin();
        feed.Write(Samples(1600, 100));
        var pcm = feed.End(out var silent);
        Assert.False(silent);
        Assert.Equal(16000 + 3200, pcm.Length);
        // The pre-roll is the last 10 blocks, oldest first, then the recording.
        Assert.Equal(20, BitConverter.ToInt16(pcm, 0));
        Assert.Equal(29, BitConverter.ToInt16(pcm, 16000 - 2));
        Assert.Equal(100, BitConverter.ToInt16(pcm, 16000));
        Assert.Equal(0, feed.PrerollBytes);
    }

    [Fact]
    public void AWrappedRingComesOutInOrder()
    {
        var feed = new AudioFeed(prerollSeconds: 0.001); // 16 samples
        feed.Write(Samples(10, 1));
        feed.Write(Samples(10, 2));
        feed.Begin();
        var pcm = feed.End(out _);
        Assert.Equal(32, pcm.Length);
        Assert.Equal(1, BitConverter.ToInt16(pcm, 0));
        Assert.Equal(1, BitConverter.ToInt16(pcm, 10));
        Assert.Equal(2, BitConverter.ToInt16(pcm, 12));
        Assert.Equal(2, BitConverter.ToInt16(pcm, 30));
    }

    [Fact]
    public void ReportsAllZeroAudioAsSilent()
    {
        var feed = new AudioFeed();
        feed.Begin();
        feed.Write(Samples(1600, 0));
        feed.End(out var silent);
        Assert.True(silent);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(-2, true)]
    [InlineData(20, false)]
    [InlineData(-20, false)]
    public void ConversionNoiseCountsAsSilence(short value, bool expected)
    {
        var feed = new AudioFeed();
        feed.Begin();
        feed.Write(Samples(1600, value));
        feed.End(out var silent);
        Assert.Equal(expected, silent);
    }

    [Fact]
    public void StopsKeepingAtTheLengthLimit()
    {
        var feed = new AudioFeed(prerollSeconds: 0, maxSeconds: 1);
        feed.Begin();
        for (var i = 0; i < 30; i++) feed.Write(Samples(1600, 5));
        Assert.Equal(32000, feed.End(out _).Length);
    }

    private static void Hear(AudioFeed feed, int ms, int amplitude)
    {
        var random = new Random(1);
        for (var block = 0; block < ms / 20; block++)
        {
            var pcm = new byte[640];
            for (var i = 0; i < 320; i++) BitConverter.TryWriteBytes(pcm.AsSpan(2 * i), (short)((random.NextDouble() * 2 - 1) * amplitude));
            feed.Write(pcm);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(600)]
    public void SilenceEndsARecordingOnlyAfterSpeech(int noise)
    {
        var feed = new AudioFeed();
        feed.Begin();
        Hear(feed, 3000, noise);
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
        Hear(feed, 1500, 8000);
        Hear(feed, 800, noise);
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
        Hear(feed, 500, 8000);
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
        Hear(feed, 1100, noise);
        Assert.Equal(SilenceVerdict.Finished, feed.Silence(1000));
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(2000));
        feed.End(out _);
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
    }

    [Fact]
    public void AClickIsNotSpeech()
    {
        var feed = new AudioFeed();
        feed.Begin();
        Hear(feed, 1000, 30);
        Hear(feed, 60, 8000);
        Hear(feed, 6500, 30);
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
        Hear(feed, 1000, 30);
        Assert.Equal(SilenceVerdict.NothingHeard, feed.Silence(1000));
        feed.End(out _);
        feed.Begin();
        Assert.Equal(SilenceVerdict.Listening, feed.Silence(1000));
    }

    [Fact]
    public void LevelGoesFromSilenceToLoud()
    {
        Assert.Equal(0, AudioFeed.LevelOf(Samples(100, 0)));
        Assert.Equal(1, AudioFeed.LevelOf(Samples(100, 30000)));
        var quiet = AudioFeed.LevelOf(Samples(100, 100));
        Assert.InRange(quiet, 0.01f, 0.5f);
    }

    [Fact]
    public void WavHeaderDescribesTheSamples()
    {
        var wav = Wav.FromPcm16(Samples(16000, 1));
        Assert.Equal(44 + 32000, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(32000, BitConverter.ToInt32(wav, 40));
    }
}
