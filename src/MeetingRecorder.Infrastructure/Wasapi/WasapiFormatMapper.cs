using System.Runtime.InteropServices;

using MeetingRecorder.Domain;
using MeetingRecorder.Infrastructure.Audio;

using NAudio.Wave;

namespace MeetingRecorder.Infrastructure.Wasapi;

/// <summary>
/// Validates the WASAPI mix format before either endpoint enters capture.
/// </summary>
internal static class WasapiFormatMapper
{
    /// <summary>
    /// Maps a native WAVEFORMAT descriptor to a validated decoder layout.
    /// </summary>
    /// <param name="wave">The native format descriptor returned by WASAPI.</param>
    /// <param name="options">The capture format limits, or null for the defaults.</param>
    internal static InputFormat FromMixFormat(WaveFormat wave, AudioCaptureOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(wave);
        var encoding = wave.Encoding;
        var mask = 0;
        if (wave is WaveFormatExtensible extended)
        {
            var pointer = WaveFormat.MarshalToPtr(extended);
            try
            {
                mask = Marshal.ReadInt32(pointer, CHANNEL_MASK_OFFSET);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }

            encoding = extended.SubFormat == _pcmSubformat ? WaveFormatEncoding.Pcm
                : extended.SubFormat == _ieeeFloatSubformat ? WaveFormatEncoding.IeeeFloat
                : WaveFormatEncoding.Unknown;
        }

        if (encoding is not (WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat)
            || wave.BlockAlign != wave.Channels * (wave.BitsPerSample / BITS_PER_BYTE))
        {
            throw new RecordingException("The selected device uses an unsupported audio format.");
        }

        return new(wave.SampleRate, wave.Channels, wave.BitsPerSample,
            encoding == WaveFormatEncoding.IeeeFloat, mask, options);
    }

    private const int CHANNEL_MASK_OFFSET = 20;
    private const int BITS_PER_BYTE = 8;
    private static readonly Guid _pcmSubformat = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid _ieeeFloatSubformat = new("00000003-0000-0010-8000-00aa00389b71");
}
