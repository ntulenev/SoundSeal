using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Storage;

/// <summary>
/// Seals each full part on the mixer worker while native capture continues feeding its
/// queue.
/// </summary>
internal sealed class SegmentedFileDestination : IRecordingDestination
{
    /// <summary>
    /// Reserves the first part so folder and write errors are reported before device
    /// startup.
    /// </summary>
    /// <param name="folder">The absolute destination folder.</param>
    /// <param name="mode">The recording mode used in the filename.</param>
    /// <param name="start">The local time used to name the first recording part.</param>
    /// <param name="limit">The target number of frames in each part.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    /// <param name="format">The audio encoding of the destination.</param>
    /// <param name="smartSplit">Prefer quiet boundaries near each target.</param>
    internal SegmentedFileDestination(RecordingFolder folder, RecordingMode mode, DateTime start, FrameCount limit,
        ILogger logger, RecordingFileFormat format = RecordingFileFormat.Wav, bool smartSplit = false)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentOutOfRangeException.ThrowIfZero(limit.Value);
        ArgumentNullException.ThrowIfNull(logger);
        _folder = folder;
        _limit = limit;
        _detector = smartSplit ? new SmartSplitDetector(limit) : null;
        _format = format;
        _logger = logger;
        const string guidWithoutHyphens = "N";
        const int sessionIdLength = 10;
        var session = Guid.NewGuid().ToString(guidWithoutHyphens)[..sessionIdLength];
        _stem = FormattableString.Invariant($"{mode}-{start:yyyy-MM-dd_HH-mm-ss}-{session}");
        _current = OpenNextPart();
    }

    /// <inheritdoc/>
    public ActivePart CurrentPart => _activePart;

    /// <inheritdoc/>
    public void Append(Pcm16Block block)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_failure is not null)
        {
            throw new RecordingException(_failure.Message);
        }

        var bytes = block.Bytes;
        try
        {
            while (!bytes.IsEmpty)
            {
                _current ??= OpenNextPart();
                var written = _current.Frames.Value;
                var frames = FramesToWrite(bytes, block.SourcePeaks, written, out var split);
                var length = frames * sizeof(short);
                _current.Append(new Pcm16Block(bytes[..length], block.SourcePeaks));
                bytes = bytes[length..];
                if (split)
                {
                    var part = SealCurrent(EmptyRecordingPolicy.Keep);
                    if (part.Problem is { } problem)
                    {
                        throw new RecordingException(problem.Message);
                    }

                    _activePart = new ActivePart(_parts.Count + 1, _activePart.Start.Value + part.Frames.Value);
                }
            }
        }
        catch (RecordingException ex)
        {
            // The mixer can retry a drain after an interruption. Never replay a partially written block.
            _failure = new RecordingProblem(ex.Message);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task<RecordingResult> CompleteAsync(EmptyRecordingPolicy emptyPolicy, RecordingProblem? problem,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (!Enum.IsDefined(emptyPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(emptyPolicy));
        }

        return Task.Run(() =>
        {
            _closed = true;
            if (_current is not null)
            {
                _ = SealCurrent(emptyPolicy);
            }

            var result = RecordingResult.CombineParts(_parts, _failure);
            return problem is null ? result : result.WithCaptureProblem(problem);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _closed = true;
        _current?.Dispose();
    }

    private int FramesToWrite(ReadOnlySpan<byte> bytes, Levels? peaks, long written, out bool split)
    {
        if (_detector is not null)
        {
            return _detector.Scan(bytes, peaks, written, out split);
        }

        var frames = (int)Math.Min(_limit.Value - written, bytes.Length / sizeof(short));
        split = written + frames == _limit.Value;
        return frames;
    }

    private FileDestination OpenNextPart() => FileDestination.Reserve(_folder,
        FormattableString.Invariant($"{_stem}-Part-{_parts.Count + 1:D4}"), _format, _logger);

    private RecordingResult SealCurrent(EmptyRecordingPolicy policy)
    {
        var part = _current!.Complete(policy, null);
        _parts.Add(part);
        _current = null;
        return part;
    }

    private readonly RecordingFolder _folder;
    private readonly string _stem;
    private readonly FrameCount _limit;
    private readonly SmartSplitDetector? _detector;
    private volatile ActivePart _activePart = new(1, 0);
    private readonly RecordingFileFormat _format;
    private readonly ILogger _logger;
    private readonly List<RecordingResult> _parts = [];
    private FileDestination? _current;
    private RecordingProblem? _failure;
    private bool _closed;
}
