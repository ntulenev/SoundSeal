using MeetingRecorder.Domain;

namespace MeetingRecorder.Abstractions;

/// <summary>
/// Reserves unique recording destinations and owns the filesystem scheduling boundary.
/// </summary>
public interface IRecordingStore
{
    /// <summary>
    /// Creates a temporary audio file under the selected absolute folder.
    /// </summary>
    /// <param name="settings">
    /// The selected endpoints, destination, and recording options.
    /// </param>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    Task<IRecordingDestination> CreateAsync(RecordingSettings settings, CancellationToken cancellationToken);

    /// <summary>Renames published files without overwriting other files.</summary>
    /// <param name="result">The original published session.</param>
    /// <param name="name">The new file stem.</param>
    /// <param name="cancellationToken">Cancels before the first move.</param>
    Task<RecordingResult> RenameAsync(RecordingResult result, RecordingName name, CancellationToken cancellationToken);
}
