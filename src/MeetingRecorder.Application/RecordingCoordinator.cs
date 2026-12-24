using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Application;

/// <summary>
/// Owns transitions, active time and exactly one finalization per recording.
/// </summary>
public sealed partial class RecordingCoordinator : IRecorder, IDisposable
{
    /// <summary>
    /// Creates the session coordinator with its capture factory and shared clock.
    /// </summary>
    /// <param name="factory">
    /// Creates the capture sessions and recording destinations.
    /// </param>
    /// <param name="clock">The shared monotonic clock used to align capture.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    /// <param name="store">Updates names of the published files.</param>
    public RecordingCoordinator(ICaptureFactory factory, IRecordingClock clock, ILogger<RecordingCoordinator> logger,
        IRecordingStore store)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _factory = factory;
        _clock = clock;
        _logger = logger;
    }

    /// <inheritdoc/>
    public RecorderSnapshot Snapshot => _snapshot;

    /// <inheritdoc/>
    public RecordingDuration Elapsed => _snapshot.Elapsed(_clock.Now);

    /// <inheritdoc/>
    public ActivePart? CurrentPart => _session?.CurrentPart;

    /// <inheritdoc/>
    public async Task RenameAsync(RecordingName name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var requested = _snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(requested, _snapshot) && requested.State == RecorderState.Saved)
            {
                var result = await _store.RenameAsync(requested.Result!, name, cancellationToken).ConfigureAwait(false);
                _snapshot = new(result.IsSuccessful ? RecorderState.Saved : RecorderState.Error, result: result);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <inheritdoc/>
    public void SetMuted(bool microphone, bool playback)
    {
        var owner = _session;
        if (_snapshot.State is RecorderState.Recording or RecorderState.Paused)
        {
            owner?.SetMuted(microphone, playback);
        }
    }

    /// <inheritdoc/>
    public Levels Levels => _snapshot.State == RecorderState.Recording
        ? _session?.Levels ?? default : default;

    /// <summary>
    /// Creates a fresh file and enters Recording after the selected devices start.
    /// </summary>
    /// <param name="settings">
    /// The selected endpoints, destination, and recording options.
    /// </param>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    public async Task StartAsync(RecordingSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var requested = _snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(requested, _snapshot) ||
                requested.State is not (RecorderState.Ready or RecorderState.Saved
                    or RecorderState.Error))
            {
                return;
            }

            _ = Interlocked.Increment(ref _generation);
            _recordingContext = new()
            {
                ["RecordingId"] = Guid.NewGuid(),
                ["Mode"] = settings.Mode,
                ["FileFormat"] = settings.Format,
                ["Layout"] = settings.Layout,
                ["SmartSplit"] = settings.SmartSplit,
                ["MicrophoneId"] = settings.MicrophoneId?.Value,
                ["OutputId"] = settings.OutputId?.Value,
                ["RecordingFolder"] = settings.Folder.Value
            };
            using var scope = _logger.BeginScope(_recordingContext);
            _snapshot = new(RecorderState.Starting);
            try
            {
                _session = await _factory.OpenAsync(settings, cancellationToken).ConfigureAwait(false);
                _session.Interrupted += OnInterrupted;
                var start = await _session.BeginIntervalAsync(cancellationToken).ConfigureAwait(false);
                _snapshot = new(RecorderState.Recording, started: start);
            }
            catch (OperationCanceledException)
            {
                await PublishAsync("Recording canceled.", EmptyRecordingPolicy.Discard, _lifetime.Token, canceled: true).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (RecordingException ex)
            {
                LogStartFailure(_logger, ex, _snapshot.State);
                await PublishAsync(ex.Message, EmptyRecordingPolicy.Discard, _lifetime.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Closes the current interval at the instant of the pause request.
    /// </summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        var boundary = _clock.Now;
        var requested = _snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(requested, _snapshot) || requested.State != RecorderState.Recording)
            {
                return;
            }

            using var scope = _logger.BeginScope(_recordingContext);
            var problem = await EndAsync(boundary, RecorderState.Pausing, _lifetime.Token).ConfigureAwait(false);
            if (problem is not null)
            {
                await PublishAsync(problem, EmptyRecordingPolicy.Keep, _lifetime.Token).ConfigureAwait(false);
            }
            else
            {
                _snapshot = new(RecorderState.Paused, _snapshot.ActiveTime);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Reopens the pinned endpoints and appends a new interval.</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    public async Task ResumeAsync(CancellationToken cancellationToken)
    {
        var requested = _snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(requested, _snapshot) || requested.State != RecorderState.Paused)
            {
                return;
            }

            using var scope = _logger.BeginScope(_recordingContext);
            _snapshot = new(RecorderState.Resuming, requested.ActiveTime);
            try
            {
                var start = await _session!.BeginIntervalAsync(cancellationToken).ConfigureAwait(false);
                _snapshot = new(RecorderState.Recording, requested.ActiveTime, start);
            }
            catch (OperationCanceledException)
            {
                await PublishAsync("Recording canceled.", EmptyRecordingPolicy.Keep, _lifetime.Token, canceled: true).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (RecordingException ex)
            {
                LogStartFailure(_logger, ex, _snapshot.State);
                await PublishAsync(ex.Message, EmptyRecordingPolicy.Keep, _lifetime.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Drains an open interval and awaits publication or a recovery result.
    /// </summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    public Task FinishAsync(CancellationToken cancellationToken) =>
        FinishSessionAsync(Volatile.Read(ref _generation), _clock.Now, null, cancellationToken);

    /// <inheritdoc/>
    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        var requested = _snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(requested, _snapshot) && requested.State == RecorderState.Saved)
            {
                _snapshot = new(RecorderState.Ready);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Waits for any active recording to finalize, then releases the command gate.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                FinishAsync(_lifetime.Token).GetAwaiter().GetResult();
            }
            finally
            {
                _lifetime.Cancel();
                _lifetime.Dispose();
                _gate.Dispose();
            }
        }
    }

    private void OnInterrupted(object? sender, EventArgs e)
    {
        if (sender is ICaptureSession session)
        {
            _ = FinishSessionAsync(Volatile.Read(ref _generation), _clock.Now, session, _lifetime.Token);
        }
    }

    private async Task FinishSessionAsync(long generation, CaptureTimestamp end, ICaptureSession? interrupted, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_session is not { } owner || generation != _generation ||
                (interrupted is not null && !ReferenceEquals(interrupted, owner)))
            {
                return;
            }

            using var scope = _logger.BeginScope(_recordingContext);
            var problem = _snapshot.Started.HasValue
                ? await EndAsync(end, RecorderState.Saving, _lifetime.Token).ConfigureAwait(false)
                : owner.Problem;
            await PublishAsync(problem, EmptyRecordingPolicy.Keep, _lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    private async Task<RecordingProblem?> EndAsync(CaptureTimestamp end, RecorderState transition,
        CancellationToken cancellationToken)
    {
        _snapshot = new(transition, _snapshot.Elapsed(end));
        var session = _session!;
        try
        {
            await session.EndIntervalAsync(end, cancellationToken).ConfigureAwait(false);
            return session.Problem;
        }
        catch (RecordingException ex)
        {
            LogCompletionFailure(_logger, ex, transition);
            return RecordingProblem.Combine(session.Problem, ex.Message);
        }
    }

    private async Task PublishAsync(RecordingProblem? problem, EmptyRecordingPolicy emptyPolicy, CancellationToken cancellationToken,
        bool canceled = false)
    {
        _snapshot = new(RecorderState.Saving, _snapshot.ActiveTime);
        var result = new RecordingResult(null, 0, problem, false);
        if (_session is { } session)
        {
            session.Interrupted -= OnInterrupted;
            try
            {
                result = await session.CompleteAsync(emptyPolicy, cancellationToken).ConfigureAwait(false);
            }
            catch (RecordingException ex)
            {
                LogCompletionFailure(_logger, ex, RecorderState.Saving);
                result = new RecordingResult(null, 0, ex.Message, false);
            }
            finally
            {
                _session = null;
                try
                {
                    session.Dispose();
                }
                catch (RecordingException ex)
                {
                    LogCompletionFailure(_logger, ex, RecorderState.Saving);
                    result = result.WithCleanupProblem(ex.Message);
                }
            }
            if (problem is not null)
            {
                result = result.WithCaptureProblem(problem);
            }
            if (!result.Published && result.Problem is null)
            {
                result = result.WithCaptureProblem("The recorder did not publish a file.");
            }
            if (result.Problem is { } failure && (!canceled || failure != problem))
            {
                LogFileOutcome(_logger, failure.Message, result.Published, result.Path?.Value,
                    result.Frames.Value, result.PublishedFiles.Count);
            }
        }

        _snapshot = new(result.IsSuccessful
            ? RecorderState.Saved : RecorderState.Error,
            result: result);
    }

    [LoggerMessage(1, LogLevel.Error, "Recording failed during {State}.")]
    private static partial void LogStartFailure(ILogger logger, Exception exception, RecorderState state);

    [LoggerMessage(3, LogLevel.Error, "Could not finish the recording during {State}.")]
    private static partial void LogCompletionFailure(ILogger logger, Exception exception, RecorderState state);

    [LoggerMessage(2, LogLevel.Error, "Recording ended with {Problem}. Published={Published}, file={FilePath}, saved frames={SavedFrames}, published parts={PublishedParts}.")]
    private static partial void LogFileOutcome(ILogger logger, string problem, bool published, string? filePath,
        long savedFrames, int publishedParts);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly ICaptureFactory _factory;
    private readonly IRecordingStore _store;
    private readonly IRecordingClock _clock;
    private readonly ILogger<RecordingCoordinator> _logger;
    private Dictionary<string, object?> _recordingContext = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile RecorderSnapshot _snapshot = new(RecorderState.Ready);
    private volatile ICaptureSession? _session;
    private long _generation;
    private int _disposed;
}
