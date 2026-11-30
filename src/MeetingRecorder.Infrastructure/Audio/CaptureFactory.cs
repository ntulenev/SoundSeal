using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;
using MeetingRecorder.Infrastructure.Wasapi;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>Composes the file and the pinned device streams for one session.</summary>
internal sealed class CaptureFactory : ICaptureFactory
{
    /// <summary>
    /// Combines the recording store with the shared performance clock and device policy.
    /// </summary>
    /// <param name="clock">The shared monotonic clock used to align capture.</param>
    /// <param name="store">Reserves recording destinations for new sessions.</param>
    /// <param name="options">The audio format and capture limits.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    public CaptureFactory(IRecordingClock clock, IRecordingStore store, IOptions<AudioCaptureOptions> options,
        ILogger<CaptureInterval> logger)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _clock = clock;
        _store = store;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<ICaptureSession> OpenAsync(RecordingSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var file = await _store.CreateAsync(settings, cancellationToken).ConfigureAwait(false);
        return new CaptureSession(settings, _clock, file,
            (id, loopback) => WasapiEndpoint.Open(id, loopback, _options), _logger, _options.QueueCapacity);
    }

    private readonly IRecordingClock _clock;
    private readonly IRecordingStore _store;
    private readonly AudioCaptureOptions _options;
    private readonly ILogger<CaptureInterval> _logger;
}
