using System.Buffers.Binary;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Storage;

/// <summary>Finds bounded quiet cuts without buffering or removing audio.</summary>
internal sealed class SmartSplitDetector
{
    /// <summary>Starts a detector for successive parts of one recording.</summary>
    /// <param name="target">Nominal length of each part in audio frames.</param>
    internal SmartSplitDetector(FrameCount target)
    {
        var tolerance = RecordingFormat.SplitTolerance.Ticks / RecordingFormat.TicksPerFrame;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(target.Value, tolerance);
        _earliest = target.Value - tolerance;
        _latest = target.Value + tolerance;
    }

    /// <summary>Consumes up to the first quiet cut or the hard deadline.</summary>
    /// <param name="bytes">Remaining whole PCM16 frames in the write.</param>
    /// <param name="peaks">Original source levels from the mixer, if available.</param>
    /// <param name="written">Frames already written to the current file.</param>
    /// <param name="split">Whether to publish after the returned frames.</param>
    internal int Scan(ReadOnlySpan<byte> bytes, Levels? peaks, long written, out bool split)
    {
        var available = (int)Math.Min(bytes.Length / sizeof(short), _latest - written);
        var consumed = 0;
        split = false;
        while (consumed < available)
        {
            var count = Math.Min(available - consumed, _windowFrames - _pending);
            if (peaks is { } sources)
            {
                _micPeak = Math.Max(_micPeak, sources.Microphone.Value);
                _outputPeak = Math.Max(_outputPeak, sources.Computer.Value);
            }
            else
            {
                var samples = bytes.Slice(consumed * sizeof(short), count * sizeof(short));
                _micPeak = Math.Max(_micPeak, Peak(samples));
            }
            consumed += count;
            _pending += count;
            if (_pending == _windowFrames)
            {
                // Both noise estimates must advance even when one source is loud.
                var micQuiet = IsQuiet(_micPeak, ref _micFloor);
                var outputQuiet = IsQuiet(_outputPeak, ref _outputFloor);
                _quietWindows = micQuiet && outputQuiet ? _quietWindows + 1 : 0;
                ResetWindow();
            }

            var position = written + consumed;
            if (position == _latest || (position >= _earliest && _quietWindows >= QUIET_WINDOWS))
            {
                split = true;
                _quietWindows = 0;
                ResetWindow();
                break;
            }
        }
        return consumed;
    }

    private static bool IsQuiet(float peak, ref float floor)
    {
        // Follow a falling noise floor quickly. Limit the effect of sustained speech.
        var threshold = Math.Clamp(floor * NOISE_MARGIN, MIN_THRESHOLD, MAX_THRESHOLD);
        var weight = peak < floor ? FALL_WEIGHT : RISE_WEIGHT;
        floor += weight * (Math.Min(peak, MAX_THRESHOLD / NOISE_MARGIN) - floor);
        return peak <= threshold;
    }

    private static float Peak(ReadOnlySpan<byte> samples)
    {
        var peak = 0;
        while (!samples.IsEmpty)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(samples);
            peak = Math.Max(peak, Math.Abs((int)sample));
            samples = samples[sizeof(short)..];
        }
        const float fullScale = short.MaxValue + 1f;
        return peak / fullScale;
    }

    private void ResetWindow()
    {
        _pending = 0;
        _micPeak = 0;
        _outputPeak = 0;
    }

    private const int WINDOW_MS = 20;
    private const int QUIET_MS = 700;
    private const int QUIET_WINDOWS = QUIET_MS / WINDOW_MS;
    private const float MIN_THRESHOLD = 0.0015f;
    private const float MAX_THRESHOLD = 0.012f;
    private const float NOISE_MARGIN = 2.5f;
    private const float FALL_WEIGHT = 0.2f;
    private const float RISE_WEIGHT = 0.005f;
    private static readonly int _windowFrames = (int)(RecordingFormat.SampleRate * WINDOW_MS / TimeSpan.MillisecondsPerSecond);
    private readonly long _earliest;
    private readonly long _latest;
    private int _pending;
    private int _quietWindows;
    private float _micPeak;
    private float _outputPeak;
    private float _micFloor;
    private float _outputFloor;
}
