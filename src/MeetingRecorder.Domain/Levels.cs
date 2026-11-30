namespace MeetingRecorder.Domain;

/// <summary>
/// Live signal peaks and microphone timing status for the recorder meters.
/// </summary>
public readonly record struct Levels
{
    /// <summary>Creates a validated pair of normalized post-gain signal peaks.</summary>
    /// <param name="microphone">Microphone peak from zero through one.</param>
    /// <param name="computer">Computer audio peak from zero through one.</param>
    /// <param name="microphoneRecovering">
    /// Whether the meeting is waiting for reliable microphone timing.
    /// </param>
    public Levels(SignalPeak microphone, SignalPeak computer, bool microphoneRecovering = false)
    {
        Microphone = microphone;
        Computer = computer;
        MicrophoneRecovering = microphoneRecovering;
    }

    /// <summary>Microphone peak from zero through one.</summary>
    public SignalPeak Microphone { get; }

    /// <summary>Computer audio peak from zero through one.</summary>
    public SignalPeak Computer { get; }

    /// <summary>
    /// Whether the meeting is still recording while microphone timing recovers.
    /// </summary>
    public bool MicrophoneRecovering { get; }
}
