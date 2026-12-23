using MeetingRecorder.Domain;

namespace MeetingRecorder.Abstractions;

/// <summary>Queries recorded files and space at their destination.</summary>
public interface IRecordingStorageInfo
{
    /// <summary>Checks whether a published file is available.</summary>
    /// <param name="file">The published recording.</param>
    bool Exists(RecordingFile file);

    /// <summary>Reads free space in bytes, or null if unknown.</summary>
    /// <param name="folder">The active recording destination.</param>
    /// <param name="cancellationToken">Cancels a pending check.</param>
    Task<long?> AvailableBytesAsync(RecordingFolder folder, CancellationToken cancellationToken);
}
