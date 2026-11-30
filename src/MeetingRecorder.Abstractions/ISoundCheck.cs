using MeetingRecorder.Domain;

namespace MeetingRecorder.Abstractions;

/// <summary>
/// Checks the selected capture sources using a short in-memory mono PCM16 sample.
/// </summary>
public interface ISoundCheck
{
    /// <summary>
    /// Captures five seconds, playing a test tone on the selected loopback device and
    /// reporting peak levels.
    /// </summary>
    /// <param name="microphone">The selected microphone, or null if omitted.</param>
    /// <param name="output">The selected loopback endpoint, or null if omitted.</param>
    /// <param name="peaks">Receives the peak levels measured during capture.</param>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    Task<byte[]> CaptureAsync(EndpointId? microphone, EndpointId? output, IProgress<Levels> peaks,
        CancellationToken cancellationToken);

    /// <summary>
    /// Plays the captured mix on the selected output, or the Windows default for a
    /// microphone-only check.
    /// </summary>
    /// <param name="output">
    /// The selected render endpoint, or null for the Windows default.
    /// </param>
    /// <param name="sample">The recorded mono PCM16 bytes to play.</param>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    Task PlayAsync(EndpointId? output, byte[] sample, CancellationToken cancellationToken);
}
