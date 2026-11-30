namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// Owned copy of one capture packet. Position is the endpoint counter since the device
/// stream started and may use a different rate than the delivered PCM. Qpc identifies its
/// first frame in shared 100 ns ticks. A null timestamp denotes a driver error. Empty
/// data denotes digital silence. The producer transfers the array to the mixer and never
/// reuses it.
/// </summary>
/// <param name="Loopback">Whether the packet came from computer audio.</param>
/// <param name="Format">The native sample layout used by the packet.</param>
/// <param name="Position">The endpoint position in its device clock frames.</param>
/// <param name="Qpc">
/// The shared timestamp of the first frame, or null if unavailable.
/// </param>
/// <param name="Frames">The number of native frames represented by the packet.</param>
/// <param name="Data">The owned sample bytes, or an empty array for silence.</param>
/// <param name="Discontinuity">Whether the driver reported a gap in this stream.</param>
internal sealed record AudioPacket(bool Loopback, InputFormat Format, long Position,
    long? Qpc, int Frames, byte[] Data, bool Discontinuity = false)
{
    /// <summary>Identifies the affected input in recording errors.</summary>
    internal string SourceName => Loopback ? "Computer audio" : "Microphone";
}
