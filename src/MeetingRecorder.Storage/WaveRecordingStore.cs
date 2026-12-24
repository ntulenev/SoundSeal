using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Storage;

/// <summary>
/// Reserves the selected audio file and its temporary sibling on a filesystem worker.
/// </summary>
public sealed partial class WaveRecordingStore : IRecordingStore
{
    /// <summary>
    /// Creates a recording store that logs failures to the supplied logger.
    /// </summary>
    /// <param name="logger">The logger for failures reported by this component.</param>
    public WaveRecordingStore(ILogger<WaveRecordingStore> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc/>
    public Task<IRecordingDestination> CreateAsync(RecordingSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Task.Run<IRecordingDestination>(() => RecordingFormat.TargetDuration(settings.Layout) is { } target
            ? new SegmentedFileDestination(settings.Folder, settings.Mode, DateTime.Now,
                target.Ticks / RecordingFormat.TicksPerFrame, _logger, settings.Format, settings.SmartSplit)
            : FileDestination.Create(settings.Folder, DateTime.Now, _logger, settings.Mode, settings.Format), cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RecordingResult> RenameAsync(RecordingResult result, RecordingName name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(name);
        if (!result.IsSuccessful)
        {
            throw new RecordingException("Only a fully saved session can be renamed.");
        }

        return Task.Run(() => RenameFiles(result, name, cancellationToken), cancellationToken);
    }

    private RecordingResult RenameFiles(RecordingResult result, RecordingName name, CancellationToken cancellationToken)
    {
        var files = result.PublishedFiles;
        var current = files.ToArray();
        var destinations = files.Select((file, index) =>
            name.Destination(file, files.Count > 1 ? index + 1 : null)).ToArray();
        for (var i = 0; i < files.Count; i++)
        {
            if (destinations[i] != files[i] && (File.Exists(destinations[i].Value) || Directory.Exists(destinations[i].Value)))
            {
                throw new RecordingException("That name is already in use. Choose another.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        // After the first move, always finish the batch or try to roll it back.
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                if (destinations[i] != files[i])
                {
                    File.Move(files[i].Value, destinations[i].Value);
                    current[i] = destinations[i];
                }
            }
            return result.Renamed(current);
        }
        catch (Exception ex) when (IsRenameError(ex))
        {
            LogRenameFailure(_logger, ex);
            for (var i = files.Count - 1; i >= 0; i--)
            {
                if (current[i] == files[i])
                {
                    continue;
                }
                try
                {
                    File.Move(current[i].Value, files[i].Value);
                    current[i] = files[i];
                }
                catch (Exception rollback) when (IsRenameError(rollback))
                {
                    LogRenameFailure(_logger, rollback);
                }
            }

            if (!current.SequenceEqual(files))
            {
                return result.Renamed(current).WithCleanupProblem("Some file names changed. Check the recording folder.");
            }
            throw new RecordingException("Could not rename the recording. Check the files and folder.", ex);
        }
    }

    private static bool IsRenameError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    [LoggerMessage(1, LogLevel.Warning, "Could not move a saved recording file.")]
    private static partial void LogRenameFailure(ILogger logger, Exception exception);

    private readonly ILogger<WaveRecordingStore> _logger;
}
