using System.Buffers.Binary;
using System.Numerics;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// One endpoint's native sample layout and signed, normalized channel gains.
/// </summary>
internal sealed class InputFormat
{
    /// <summary>
    /// Negotiates a native sample layout against the configured limits.
    /// </summary>
    /// <param name="rate">The input sample rate in frames per second.</param>
    /// <param name="channels">The number of interleaved input channels.</param>
    /// <param name="bits">The bit depth of one native sample.</param>
    /// <param name="floating">Whether samples use floating-point encoding.</param>
    /// <param name="speakerMask">
    /// The native bit mask describing input channel positions.
    /// </param>
    /// <param name="options">
    /// The capture limits, or null to use the default limits.
    /// </param>
    internal InputFormat(int rate, int channels, int bits, bool floating, int speakerMask,
        AudioCaptureOptions? options = null)
    {
        var policy = options ?? AudioCaptureOptions.Default;
        _encoding = (floating, bits) switch
        {
            (false, PCM8_BITS) => SampleEncoding.Pcm8,
            (false, PCM16_BITS) => SampleEncoding.Pcm16,
            (false, PCM24_BITS) => SampleEncoding.Pcm24,
            (false, PCM32_BITS) => SampleEncoding.Pcm32,
            (true, FLOAT32_BITS) => SampleEncoding.Float32,
            (true, FLOAT64_BITS) => SampleEncoding.Float64,
            _ => throw new RecordingException("The selected device uses an unsupported audio format.")
        };
        if (rate < policy.MinimumSampleRate || rate > policy.MaximumSampleRate
            || channels < 1 || channels > policy.MaximumChannels ||
            !policy.AllowedEncodings.Contains(_encoding))
        {
            throw new RecordingException("The selected device uses an unsupported audio format.");
        }

        Rate = rate;
        _bytes = bits / BITS_PER_BYTE;
        Stride = channels * _bytes;
        _weights = new float[channels];
        var mask = (uint)speakerMask;
        for (var i = 0; i < channels; i++)
        {
            var role = BitOperations.TrailingZeroCount(mask);
            _weights[i] = role switch
            {
                LOW_FREQUENCY_SPEAKER_BIT => 0,
                FRONT_LEFT_SPEAKER_BIT or FRONT_RIGHT_SPEAKER_BIT or FRONT_CENTER_SPEAKER_BIT
                    or AudioCaptureOptions.CHANNEL_MASK_BITS => 1,
                _ => SURROUND_WEIGHT
            };
            mask &= mask - 1;
        }

        var total = Math.Max(1, _weights.Sum());
        for (var i = 0; i < channels; i++)
        {
            _weights[i] /= total;
        }
    }

    /// <summary>Native frames per second.</summary>
    internal int Rate { get; }

    /// <summary>Bytes occupied by a complete interleaved native frame.</summary>
    internal int Stride { get; }

    /// <summary>
    /// Decodes and downmixes the first native frame at the fixed track gain.
    /// </summary>
    /// <param name="frame">The bytes of one complete native frame.</param>
    internal float Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < Stride)
        {
            throw new ArgumentException("A complete source frame is required.", nameof(frame));
        }

        var mono = 0f;
        foreach (var weight in _weights)
        {
            var sample = _encoding switch
            {
                SampleEncoding.Float32 => BinaryPrimitives.ReadSingleLittleEndian(frame),
                SampleEncoding.Float64 => (float)BinaryPrimitives.ReadDoubleLittleEndian(frame),
                SampleEncoding.Pcm8 => (frame[0] - PCM8_MIDPOINT) / (float)PCM8_MIDPOINT,
                SampleEncoding.Pcm16 => BinaryPrimitives.ReadInt16LittleEndian(frame) / PCM16_AMPLITUDE,
                SampleEncoding.Pcm24 => ((frame[0] << SECOND_BYTE_SHIFT) | (frame[1] << THIRD_BYTE_SHIFT)
                    | (frame[LAST_PCM24_BYTE] << FOURTH_BYTE_SHIFT))
                    / PCM32_AMPLITUDE,
                SampleEncoding.Pcm32 => BinaryPrimitives.ReadInt32LittleEndian(frame) / PCM32_AMPLITUDE,
                _ => throw new InvalidOperationException("Unrecognized sample encoding.")
            };
            if (float.IsFinite(sample))
            {
                mono += weight * Math.Clamp(sample, -1, 1);
            }

            frame = frame[_bytes..];
        }

        return mono * TRACK_GAIN;
    }

    private const int BITS_PER_BYTE = 8;
    private const int PCM8_BITS = BITS_PER_BYTE;
    private const int PCM16_BITS = sizeof(short) * BITS_PER_BYTE;
    private const int PCM24_BITS = 24;
    private const int PCM32_BITS = sizeof(int) * BITS_PER_BYTE;
    private const int FLOAT32_BITS = sizeof(float) * BITS_PER_BYTE;
    private const int FLOAT64_BITS = sizeof(double) * BITS_PER_BYTE;
    private const int FRONT_LEFT_SPEAKER_BIT = 0;
    private const int FRONT_RIGHT_SPEAKER_BIT = 1;
    private const int FRONT_CENTER_SPEAKER_BIT = 2;
    private const int LOW_FREQUENCY_SPEAKER_BIT = 3;
    private const float SURROUND_WEIGHT = 0.7071f;
    private const int PCM8_MIDPOINT = 1 << (PCM8_BITS - 1);
    private const float PCM16_AMPLITUDE = 1 << (PCM16_BITS - 1);
    private const float PCM32_AMPLITUDE = 1L << (PCM32_BITS - 1);
    private const int SECOND_BYTE_SHIFT = BITS_PER_BYTE;
    private const int THIRD_BYTE_SHIFT = PCM16_BITS;
    private const int FOURTH_BYTE_SHIFT = PCM24_BITS;
    private const int LAST_PCM24_BYTE = 2;
    private const float TRACK_GAIN = 0.48f;
    private readonly float[] _weights;
    private readonly SampleEncoding _encoding;
    private readonly int _bytes;
}
