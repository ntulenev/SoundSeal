using MeetingRecorder.Domain;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// Maps a device clock to the shared timeline and resamples one post-gain track.
/// </summary>
internal sealed class SourceTrack
{
    /// <summary>Starts a resampled track at the shared interval origin.</summary>
    /// <param name="origin">
    /// The shared timestamp at the start of this capture interval.
    /// </param>
    /// <param name="continueWithoutMicrophone">
    /// Whether computer audio may continue while the microphone recovers.
    /// </param>
    internal SourceTrack(long origin, bool continueWithoutMicrophone = false)
    {
        _origin = origin;
        _continueWithoutMicrophone = continueWithoutMicrophone;
    }

    /// <summary>
    /// Warn after one second of the meeting timeline without located microphone audio.
    /// </summary>
    /// <param name="end">The exclusive output-frame boundary.</param>
    internal bool IsRecoveringAt(long end) =>
        _continueWithoutMicrophone && end - _lastTimedOutputEnd > RecordingFormat.SampleRate;

    /// <summary>Aligns the packet against previously written output frames.</summary>
    /// <param name="packet">The native audio packet to align and resample.</param>
    /// <param name="written">
    /// The count of output frames already committed to the destination.
    /// </param>
    internal void Add(AudioPacket packet, long written)
    {
        ArgumentNullException.ThrowIfNull(packet);
        var initial = _rate == 0;
        var nominal = packet.Format.Rate;
        // A shared-mode loopback client can deliver 48 kHz PCM while its endpoint
        // position advances at the 16 kHz Bluetooth transport rate.
        var atExpectedPosition = packet.Position == _expectedPosition;
        var positionGap = packet.Loopback
            ? _positionCountsMixFrames && packet.Position > _expectedPosition
            : !atExpectedPosition;
        var recovering = _waitingForMicrophoneTimestamp;
        if (packet.Qpc.HasValue)
        {
            if (_continueWithoutMicrophone && !initial && packet.Qpc <= _lastValidTimestamp)
            {
                _waitingForMicrophoneTimestamp = true;
                return;
            }
            if (!packet.Loopback && _untimedFrames > 0 && (positionGap || _nextOutput < written))
            {
                recovering = true;
            }
            // After the mixer filled a gap with silence, trim the returning packet
            // at the written boundary. A fresh timestamp also locates a reset counter.
            if (_continueWithoutMicrophone && (_nextOutput < written || packet.Position < _lastPosition))
            {
                recovering = true;
            }
            _untimedFrames = 0;
        }
        else if (!CanExtrapolate(packet, initial || positionGap || packet.Discontinuity, written))
        {
            _waitingForMicrophoneTimestamp = true;
            return;
        }

        if (initial)
        {
            _rate = nominal;
            ConfigureFilter(nominal);
        }

        var time = packet.Qpc ?? _nextTime;
        var offset = time - _nextTime;
        var restart = initial || recovering || positionGap || packet.Discontinuity || Math.Abs(offset) > MAX_TIMESTAMP_JUMP;
        // The device may lose frames or reset its counter after a scheduling gap.
        // A fresh QPC timestamp still locates the next packet on the meeting timeline.
        if (!initial && restart && time <= _lastValidTimestamp)
        {
            throw new RecordingException($"{packet.SourceName} reported a discontinuity without an advancing timestamp.");
        }

        if (!initial && !recovering && packet.Position < _lastPosition && !packet.Discontinuity)
        {
            throw new RecordingException($"{packet.SourceName} reported a discontinuity with a backward device position.");
        }

        if (restart)
        {
            _framesSinceAnchor = 0;
            _anchorTime = time;
            _s1 = _s2 = _s3 = _s4 = 0;
            _previous = 0;
            // A valid discontinuity can overlap the previous packet by a few samples.
            // Only append output beyond the end of the already aligned segment.
            var firstFrame = (long)Math.Ceiling((time - _origin) / RecordingFormat.TicksPerFrame);
            _nextOutput = Math.Max(_nextOutput, firstFrame);
            if (recovering)
            {
                _nextOutput = Math.Max(_nextOutput, written);
            }
        }
        else
        {
            if (packet.Qpc.HasValue && time - _anchorTime >= TimeSpan.TicksPerSecond)
            {
                var measured = _framesSinceAnchor * (double)TimeSpan.TicksPerSecond
                    / (time - _anchorTime);
                if (Math.Abs((measured / nominal) - 1) > MAX_CLOCK_RATE_DEVIATION)
                {
                    if (_continueWithoutMicrophone)
                    {
                        _waitingForMicrophoneTimestamp = true;
                        return;
                    }
                    throw new RecordingException($"{packet.SourceName} could not be synchronized to the recording clock.");
                }

                _rate += (measured - _rate) * CLOCK_RATE_ADJUSTMENT_WEIGHT;
                _framesSinceAnchor = 0;
                _anchorTime = time;
            }

            // Follow reliable QPC readings without jumping at each packet boundary.
            time = _nextTime + Math.Clamp(offset * TIMESTAMP_CORRECTION_WEIGHT,
                -MAX_TIMESTAMP_CORRECTION_TICKS, MAX_TIMESTAMP_CORRECTION_TICKS);
        }

        _lastValidTimestamp = packet.Qpc ?? _lastValidTimestamp;
        _positionCountsMixFrames = !initial && atExpectedPosition;
        _lastPosition = packet.Position;
        _expectedPosition = packet.Position + packet.Frames;
        _framesSinceAnchor += packet.Frames;
        var step = TimeSpan.TicksPerSecond / _rate;
        _nextTime = time + (packet.Frames * step);
        var end = (long)Math.Ceiling((_nextTime - _origin) / RecordingFormat.TicksPerFrame);
        var start = _nextOutput;
        _waitingForMicrophoneTimestamp = recovering && end <= start;
        if (end <= start)
        {
            return;
        }

        _nextOutput = end;
        if (start < written)
        {
            throw new RecordingException($"{packet.SourceName} packets arrived too late to synchronize the recording.");
        }

        if (packet.Qpc.HasValue)
        {
            _lastTimedOutputEnd = end;
        }

        if (packet.Data.Length == 0 && Math.Abs(_previous) < SILENCE_EPSILON
            && Math.Abs(_s1) + Math.Abs(_s2) + Math.Abs(_s3) + Math.Abs(_s4) < SILENCE_EPSILON)
        {
            _previous = 0;
            _s1 = _s2 = _s3 = _s4 = 0;
            return;
        }

        var samples = new float[end - start];
        var output = start;
        for (var i = 0; i < packet.Frames; i++)
        {
            var sampleTime = time + (i * step);
            if (sampleTime < _origin)
            {
                continue;
            }

            var value = packet.Data.Length == 0 ? 0 :
                packet.Format.Decode(packet.Data.AsSpan(i * packet.Format.Stride));
            var filtered = Filter(value);
            var next = sampleTime + step;
            while (output < end)
            {
                var outputTime = _origin + (output * RecordingFormat.TicksPerFrame);
                if (outputTime >= next)
                {
                    break;
                }

                var fraction = (float)Math.Clamp((outputTime - sampleTime) / step, 0, 1);
                samples[output - start] = _previous + ((filtered - _previous) * fraction);
                output++;
            }

            _previous = filtered;
        }

        _segments.Enqueue((start, samples));
    }

    /// <summary>
    /// Whether a buffered segment starts before the exclusive output-frame boundary.
    /// </summary>
    /// <param name="end">The exclusive output-frame boundary.</param>
    internal bool HasSamplesBefore(long end) => _segments.TryPeek(out var segment) && segment.Start < end;

    /// <summary>
    /// Fills the requested output slice with aligned samples and silence where needed.
    /// </summary>
    /// <param name="start">The first output-frame index to read.</param>
    /// <param name="target">The output span to fill with samples.</param>
    internal void Read(long start, Span<float> target)
    {
        target.Clear();
        var end = start + target.Length;
        while (_segments.TryPeek(out var segment) && segment.Start < end)
        {
            var from = Math.Max(start, segment.Start);
            var through = Math.Min(end, segment.Start + segment.Samples.Length);
            if (through > from)
            {
                segment.Samples.AsSpan((int)(from - segment.Start), (int)(through - from))
                    .CopyTo(target[(int)(from - start)..]);
            }

            if (segment.Start + segment.Samples.Length > end)
            {
                break;
            }

            _ = _segments.Dequeue();
        }
    }

    private bool CanExtrapolate(AudioPacket packet, bool ambiguous, long written)
    {
        var previousTimestampMissing = _untimedFrames > 0;
        _untimedFrames += packet.Frames;
        if (packet.Loopback)
        {
            if (ambiguous || previousTimestampMissing || packet.Position <= _lastPosition)
            {
                throw new RecordingException($"{packet.SourceName} stopped providing reliable audio timestamps.");
            }
            return true;
        }

        // Beyond one second, wait for an anchor instead of extrapolating further.
        if (_untimedFrames > packet.Format.Rate)
        {
            if (_continueWithoutMicrophone)
            {
                return false;
            }
            throw new RecordingException("Microphone stopped providing reliable audio timestamps for over one second of audio.");
        }
        return !ambiguous && !_waitingForMicrophoneTimestamp && _nextOutput >= written;
    }

    private void ConfigureFilter(int rate)
    {
        // Two cascaded low-pass biquads before rate conversion. Delay state spans packets.
        var omega = Math.Tau * Math.Min(MAX_FILTER_CUTOFF_HZ, rate * FILTER_CUTOFF_RATE_RATIO) / rate;
        var cos = Math.Cos(omega);
        var alpha = Math.Sin(omega) / _butterworthDamping;
        _b0 = (1 - cos) / (BIQUAD_SYMMETRIC_TAP_MULTIPLIER * (1 + alpha));
        _b1 = BIQUAD_SYMMETRIC_TAP_MULTIPLIER * _b0;
        _b2 = _b0;
        _a1 = -BIQUAD_SYMMETRIC_TAP_MULTIPLIER * cos / (1 + alpha);
        _a2 = (1 - alpha) / (1 + alpha);
    }

    private float Filter(float value)
    {
        var first = (_b0 * value) + _s1;
        _s1 = (_b1 * value) - (_a1 * first) + _s2;
        _s2 = (_b2 * value) - (_a2 * first);
        var second = (_b0 * first) + _s3;
        _s3 = (_b1 * first) - (_a1 * second) + _s4;
        _s4 = (_b2 * first) - (_a2 * second);
        return (float)second;
    }

    private const double MAX_CLOCK_RATE_DEVIATION = 0.02;
    private const double CLOCK_RATE_ADJUSTMENT_WEIGHT = 0.2;
    private const double TIMESTAMP_CORRECTION_WEIGHT = 0.08;
    private const double MAX_TIMESTAMP_CORRECTION_TICKS = 1000;
    private const double SILENCE_EPSILON = 1e-15;
    private const double MAX_FILTER_CUTOFF_HZ = 7000;
    private const double FILTER_CUTOFF_RATE_RATIO = 0.43;
    private const int BIQUAD_SYMMETRIC_TAP_MULTIPLIER = 2;
    private static readonly double _butterworthDamping = Math.Sqrt(2);

    private const long MAX_TIMESTAMP_JUMP = 30 * TimeSpan.TicksPerMillisecond;
    private readonly Queue<(long Start, float[] Samples)> _segments = new();
    private readonly long _origin;
    private readonly bool _continueWithoutMicrophone;
    private long _lastTimedOutputEnd;
    private long _expectedPosition;
    private long _lastPosition;
    private long _lastValidTimestamp;
    private bool _positionCountsMixFrames;
    private long _framesSinceAnchor;
    private double _anchorTime;
    private double _nextTime;
    private double _rate;
    private long _untimedFrames;
    private bool _waitingForMicrophoneTimestamp;
    private double _s1, _s2, _s3, _s4;
    private double _b0, _b1, _b2, _a1, _a2;
    private float _previous;
    private long _nextOutput;
}
