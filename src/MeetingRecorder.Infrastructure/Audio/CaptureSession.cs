using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// Owns the recording destination across pauses and resets the independent peak holds.
/// </summary>
internal sealed class CaptureSession : ICaptureSession
{
    /// <summary>
    /// Pins the device selection and destination across pause and resume.
    /// </summary>
    /// <param name="settings">
    /// The selected endpoints, destination, and recording options.
    /// </param>
    /// <param name="clock">The shared monotonic clock used to align capture.</param>
    /// <param name="file">The destination kept open across recording intervals.</param>
    /// <param name="open">
    /// Opens the selected native endpoint in capture or loopback mode.
    /// </param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    /// <param name="capacity">The maximum number of queued capture batches.</param>
    internal CaptureSession(RecordingSettings settings, IRecordingClock clock,
        IRecordingDestination file, Func<EndpointId, bool, IInputEndpoint> open,
        ILogger<CaptureInterval> logger, int capacity = AudioCaptureOptions.DEFAULT_QUEUE_CAPACITY)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentNullException.ThrowIfNull(logger);
        _capacity = capacity;
        _logger = logger;
        _settings = settings;
        _clock = clock;
        _file = file;
        _open = open;
    }

    /// <inheritdoc/>
    public event EventHandler? Interrupted;

    /// <inheritdoc/>
    public RecordingProblem? Problem => Volatile.Read(ref _problem);

    /// <inheritdoc/>
    public ActivePart? CurrentPart => _file.CurrentPart;

    /// <inheritdoc/>
    public void SetMuted(bool microphone, bool playback) =>
        _mutes.Set(_clock.Now, microphone, playback);

    /// <inheritdoc/>
    public Levels Levels {
        get
        {
            lock (_levelsLock)
            {
                var now = _clock.Now.Ticks;
                return new(now < _micUntil ? _micPeak : 0,
                    now < _outputUntil ? _outputPeak : 0, _microphoneRecovering);
            }
        }
    }

    /// <inheritdoc/>
    public Task<CaptureTimestamp> BeginIntervalAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_completed, this);
        if (_interval is not null)
        {
            throw new InvalidOperationException("A capture interval is already active.");
        }

        _interval = new CaptureInterval(_settings.MicrophoneId, _settings.OutputId, _clock, _open, _file, Update, Fail,
            _capacity, _logger, _lifetime.Token, continueWithoutMicrophone: _settings.Mode == RecordingMode.Meeting,
            mutes: _mutes);
        return _interval.Started.WaitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task EndIntervalAsync(CaptureTimestamp boundary, CancellationToken cancellationToken)
    {
        if (_interval is not null)
        {
            await _interval.StopAsync(boundary, cancellationToken).ConfigureAwait(false);
            _interval = null;
        }

        lock (_levelsLock)
        {
            _micUntil = _outputUntil = 0;
            _microphoneRecovering = false;
        }
    }

    /// <inheritdoc/>
    public async Task<RecordingResult> CompleteAsync(EmptyRecordingPolicy emptyPolicy, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(emptyPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(emptyPolicy));
        }

        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_completed, this);
        await EndIntervalAsync(_clock.Now, _lifetime.Token).ConfigureAwait(false);
        var result = await _file.CompleteAsync(emptyPolicy, Problem, _lifetime.Token)
            .ConfigureAwait(false);
        _completed = true;
        return result;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_completed)
            {
                // Also release the selected devices if an owner exits before normal publication.
                _ = CompleteAsync(EmptyRecordingPolicy.Discard, _lifetime.Token).GetAwaiter().GetResult();
            }
        }
        finally
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _file.Dispose();
        }
    }

    private void Fail(RecordingProblem message)
    {
        if (Interlocked.CompareExchange(ref _problem, message, null) is null)
        {
            Interrupted?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Update(Levels peaks)
    {
        lock (_levelsLock)
        {
            var now = _clock.Now.Ticks;
            Hold(peaks.Microphone.Value, now, ref _micPeak, ref _micUntil);
            Hold(peaks.Computer.Value, now, ref _outputPeak, ref _outputUntil);
            _microphoneRecovering = peaks.MicrophoneRecovering;
        }
    }

    private static void Hold(float value, long now, ref float peak, ref long until)
    {
        if (value >= peak || now >= until)
        {
            peak = value;
            until = now + HOLD;
        }
    }

    private const long HOLD = TimeSpan.TicksPerMillisecond * 180;

    private readonly CancellationTokenSource _lifetime = new();
    private readonly RecordingSettings _settings;
    private readonly IRecordingClock _clock;
    private readonly IRecordingDestination _file;
    private readonly SourceMutes _mutes = new();
    private readonly Func<EndpointId, bool, IInputEndpoint> _open;
    private readonly int _capacity;
    private readonly ILogger<CaptureInterval> _logger;
    private readonly Lock _levelsLock = new();
    private float _micPeak, _outputPeak;
    private long _micUntil, _outputUntil;
    private bool _microphoneRecovering;
    private CaptureInterval? _interval;
    private RecordingProblem? _problem;
    private bool _completed;
    private bool _disposed;
}
