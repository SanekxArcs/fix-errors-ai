namespace FixErrors.Core;

public enum VoiceState
{
    Idle,
    Recording,
    /// <summary>The recording is being written down and typed; trigger presses are ignored until it is done.</summary>
    Finishing
}

public enum VoiceInput
{
    /// <summary>The trigger went down.</summary>
    Press,
    /// <summary>The trigger went up.</summary>
    Release,
    /// <summary>End the recording and type it, whatever the trigger does (Done button, length limit).</summary>
    Stop,
    /// <summary>Nobody spoke: end the recording without writing it down.</summary>
    NothingHeard,
    /// <summary>End the recording without typing anything (Esc, Cancel button).</summary>
    Cancel
}

public enum VoiceStop
{
    /// <summary>Write it down and type it, then call <see cref="VoiceControl.Finished"/>.</summary>
    Keep,
    Cancel,
    NothingHeard,
    /// <summary>Shorter than <see cref="VoiceControl.MinSeconds"/>: nothing could have been said.</summary>
    TooShort
}

/// <summary>What <see cref="VoiceControl"/> asks the app to do: microphone, recognition, paste, what the user sees.</summary>
public interface IVoiceParts
{
    /// <summary>Starts a recording. False when it could not start (the app says why).</summary>
    bool StartRecording();

    void StopRecording(VoiceStop how);

    /// <summary>Stops writing down the recording that is being finished; nothing is typed.</summary>
    void CancelFinishing();
}

/// <summary>
/// The rules of the voice trigger, one recording at a time:
/// held longer than <see cref="HoldSeconds"/> it is push-to-talk (letting go stops);
/// a shorter click starts a recording that goes on until the next click.
/// While a recording is being written down, presses are ignored.
/// Times are in seconds from any fixed point.
/// </summary>
public sealed class VoiceControl(IVoiceParts parts)
{
    public const double HoldSeconds = 0.3;
    public const double MinSeconds = 0.4;

    private bool _triggerDown;
    private double _startedAt;

    public VoiceState State { get; private set; }

    /// <summary>The recording was started with a click and goes on until the next one.</summary>
    public bool Latched { get; private set; }

    public void Input(VoiceInput input, double time)
    {
        switch (State)
        {
            case VoiceState.Idle:
                // A release here belongs to a press that stopped or cancelled a recording.
                if (input != VoiceInput.Press || !parts.StartRecording()) return;
                State = VoiceState.Recording;
                _startedAt = time;
                _triggerDown = true;
                Latched = false;
                return;

            case VoiceState.Recording:
                switch (input)
                {
                    case VoiceInput.Press:
                        // The click that ends a clicked recording. (A press with the trigger
                        // still down means its release was lost; stopping is the safe answer.)
                        _triggerDown = true;
                        Stop(time, VoiceStop.Keep);
                        return;
                    case VoiceInput.Release:
                        if (!_triggerDown) return;
                        _triggerDown = false;
                        if (time - _startedAt >= HoldSeconds) Stop(time, VoiceStop.Keep);
                        else Latched = true;
                        return;
                    case VoiceInput.Stop:
                        Stop(time, VoiceStop.Keep);
                        return;
                    case VoiceInput.NothingHeard:
                        Stop(time, VoiceStop.NothingHeard);
                        return;
                    case VoiceInput.Cancel:
                        Stop(time, VoiceStop.Cancel);
                        return;
                }
                return;

            case VoiceState.Finishing:
                if (input == VoiceInput.Cancel) parts.CancelFinishing();
                return;
        }
    }

    /// <summary>The recording that was being finished has been typed, failed or was cancelled.</summary>
    public void Finished()
    {
        if (State == VoiceState.Finishing) State = VoiceState.Idle;
    }

    /// <summary>The recording ended by itself (the microphone stopped working); the app already said why.</summary>
    public void Failed()
    {
        if (State != VoiceState.Recording) return;
        State = VoiceState.Idle;
        Latched = false;
    }

    private void Stop(double time, VoiceStop how)
    {
        if (how == VoiceStop.Keep && time - _startedAt < MinSeconds) how = VoiceStop.TooShort;
        State = how == VoiceStop.Keep ? VoiceState.Finishing : VoiceState.Idle;
        Latched = false;
        parts.StopRecording(how);
    }
}
