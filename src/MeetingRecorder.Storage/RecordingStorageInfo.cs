using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

namespace MeetingRecorder.Storage;

/// <summary>Queries local drive space and recorded files.</summary>
public sealed class RecordingStorageInfo : IRecordingStorageInfo
{
    /// <inheritdoc/>
    public bool Exists(RecordingFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return File.Exists(file.Value);
    }

    /// <inheritdoc/>
    public Task<long?> AvailableBytesAsync(RecordingFolder folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Task.Run(() => AvailableBytes(folder), cancellationToken);
    }

    private static long? AvailableBytes(RecordingFolder folder)
    {
        try
        {
            const int driveRootLength = 3;
            if (Path.GetPathRoot(folder.Value) is not { Length: driveRootLength } root)
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.DriveType is DriveType.Fixed or DriveType.Removable
                ? drive.AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A missing estimate must not interrupt capture. Write failures are reported by the destination.
            return null;
        }
    }
}
