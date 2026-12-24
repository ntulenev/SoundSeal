using System.Buffers.Binary;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// Commits chronological blocks, filling missing samples on either track with zero.
/// </summary>
internal sealed class IntervalMixer
{
    /// <summary>
    /// Aligns both tracks to the same clock origin and writes sequential PCM blocks.
    /// </summary>
    /// <param name="start">The shared timestamp at the start of the interval.</param>
    /// <param name="file">The sink for consecutive mixed PCM blocks.</param>
    /// <param name="meter">Receives live peaks for both input streams.</param>
    /// <param name="continueWithoutMicrophone">
    /// Whether computer audio may continue while the microphone recovers.
    /// </param>
    /// <param name="mutes">Session mute transitions on the capture clock.</param>
    internal IntervalMixer(CaptureTimestamp start, IPcmSink file, Action<Levels> meter,
        bool continueWithoutMicrophone = false, SourceMutes? mutes = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(meter);
        _start = start.Ticks;
        _file = file;
        _meter = meter;
        _mutes = mutes;
        _mic = new(start.Ticks, continueWithoutMicrophone);
        _output = new(start.Ticks);
    }

    internal long WrittenFrames { get; private set; }

    /// <summary>Routes a device packet to its corresponding source timeline.</summary>
    /// <param name="packet">The native audio packet to align and resample.</param>
    internal void Add(AudioPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        (packet.Loopback ? _output : _mic).Add(packet, WrittenFrames);
    }

    /// <summary>
    /// Writes complete output frames up to the exclusive clock watermark.
    /// </summary>
    /// <param name="boundary">The exclusive shared-clock cutoff.</param>
    internal void Drain(long boundary)
    {
        var frames = new ActiveInterval(_start, Math.Max(_start, boundary)).Frames.Value;
        while (WrittenFrames < frames)
        {
            var count = (int)Math.Min(BLOCK, frames - WrittenFrames);
            var end = WrittenFrames + count;
            if (!_mic.HasSamplesBefore(end) && !_output.HasSamplesBefore(end))
            {
                var silence = new Levels(0, 0, _mic.IsRecoveringAt(end));
                _file.Append(new Pcm16Block(_silence.AsSpan(0, count * sizeof(short)), silence));
                _meter(silence);
                WrittenFrames = end;
                continue;
            }

            _mic.Read(WrittenFrames, _micBuffer.AsSpan(0, count));
            _output.Read(WrittenFrames, _outputBuffer.AsSpan(0, count));
            _mutes?.Apply(_start + (WrittenFrames * RecordingFormat.TicksPerFrame),
                _micBuffer.AsSpan(0, count), _outputBuffer.AsSpan(0, count));
            var micPeak = 0f;
            var outPeak = 0f;
            for (var i = 0; i < count; i++)
            {
                var mic = _micBuffer[i];
                var output = _outputBuffer[i];
                micPeak = Math.Max(micPeak, Math.Abs(mic));
                outPeak = Math.Max(outPeak, Math.Abs(output));
                var sample = (short)Math.Clamp(MathF.Round((mic + output) * PCM16_AMPLITUDE),
                    short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(_pcm.AsSpan(i * sizeof(short)), sample);
            }

            var peaks = new Levels(micPeak, outPeak, _mic.IsRecoveringAt(end));
            _file.Append(new Pcm16Block(_pcm.AsSpan(0, count * sizeof(short)), peaks));
            _meter(peaks);
            WrittenFrames += count;
        }
    }

    private const int PCM16_AMPLITUDE = short.MaxValue + 1;
    private const int BLOCK = 320;
    private static readonly byte[] _silence = new byte[BLOCK * sizeof(short)];
    private readonly float[] _micBuffer = new float[BLOCK];
    private readonly float[] _outputBuffer = new float[BLOCK];
    private readonly byte[] _pcm = new byte[BLOCK * 2];
    private readonly IPcmSink _file;
    private readonly Action<Levels> _meter;
    private readonly SourceTrack _mic;
    private readonly SourceTrack _output;
    private readonly long _start;
    private readonly SourceMutes? _mutes;
}
