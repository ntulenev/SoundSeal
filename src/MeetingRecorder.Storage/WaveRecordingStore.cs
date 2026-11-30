using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Storage;

/// <summary>
/// Reserves the selected audio file and its temporary sibling on a filesystem worker.
/// </summary>
public sealed class WaveRecordingStore : IRecordingStore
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

        return Task.Run<IRecordingDestination>(() => settings.Layout == RecordingLayout.QuarterHourParts
            ? new SegmentedFileDestination(settings.Folder, settings.Mode, DateTime.Now,
                new FrameCount((long)_partDuration.TotalSeconds * RecordingFormat.SampleRate), _logger, settings.Format)
            : FileDestination.Create(settings.Folder, DateTime.Now, _logger, settings.Mode, settings.Format), cancellationToken);
    }

    private readonly ILogger<WaveRecordingStore> _logger;
    private static readonly TimeSpan _partDuration = TimeSpan.FromMinutes(15);
}
