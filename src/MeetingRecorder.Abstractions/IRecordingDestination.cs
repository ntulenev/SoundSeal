using MeetingRecorder.Domain;

namespace MeetingRecorder.Abstractions;

/// <summary>A session-owned sink for mono PCM16 samples.</summary>
public interface IRecordingDestination : IPcmSink, IDisposable
{
    /// <summary>Latest part boundary, or null for a single file.</summary>
    ActivePart? CurrentPart { get; }

    /// <summary>Closes the file and reports the published or recoverable path.</summary>
    /// <param name="emptyPolicy">Controls whether an empty recording is retained.</param>
    /// <param name="problem">
    /// An earlier interruption to include in the result, if present.
    /// </param>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    Task<RecordingResult> CompleteAsync(EmptyRecordingPolicy emptyPolicy, RecordingProblem? problem, CancellationToken cancellationToken);
}
