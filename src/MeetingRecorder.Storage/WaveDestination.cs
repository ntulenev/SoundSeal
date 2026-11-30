using System.Buffers.Binary;

using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Storage;

/// <summary>Streams mono PCM to a RIFF WAVE file.</summary>
internal sealed class WaveDestination : FileDestination
{
    /// <summary>Creates a writer for an open RIFF WAVE stream.</summary>
    /// <param name="stream">The writable stream for the temporary WAV file.</param>
    /// <param name="temporary">The path to the unfinished recording.</param>
    /// <param name="final">The path to publish when writing completes.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    internal WaveDestination(Stream stream, RecordingFile temporary, RecordingFile final, ILogger logger)
        : base(temporary, final, logger)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <summary>
    /// Verifies that both RIFF length fields can represent the next block.
    /// </summary>
    /// <param name="frames">The number of frames already accepted.</param>
    /// <param name="additional">The number of frames in the next block.</param>
    internal static void CheckCapacity(FrameCount frames, FrameCount additional)
    {
        if (additional.Value > MAX_FRAMES - frames.Value)
        {
            throw new RecordingException("The WAV file reached the RIFF size limit.");
        }
    }

    internal void WriteHeader()
    {
        ReadOnlySpan<byte> riffChunkId = "RIFF"u8;
        ReadOnlySpan<byte> waveTypeAndFormatChunkId = "WAVEfmt "u8;
        ReadOnlySpan<byte> dataChunkId = "data"u8;
        var dataBytes = (uint)(Frames.Value * BYTES_PER_FRAME);

        Span<byte> header = stackalloc byte[HEADER_BYTES];
        riffChunkId.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[RIFF_CHUNK_SIZE_OFFSET..], RIFF_CHUNK_OVERHEAD_BYTES + dataBytes);
        waveTypeAndFormatChunkId.CopyTo(header[WAVE_FORMAT_OFFSET..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[FORMAT_CHUNK_SIZE_OFFSET..], PCM_FORMAT_CHUNK_BYTES);
        BinaryPrimitives.WriteInt16LittleEndian(header[FORMAT_TAG_OFFSET..], PCM_FORMAT_TAG);
        BinaryPrimitives.WriteInt16LittleEndian(header[CHANNEL_COUNT_OFFSET..], RecordingFormat.ChannelCount);
        BinaryPrimitives.WriteInt32LittleEndian(header[SAMPLE_RATE_OFFSET..], RecordingFormat.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[BYTE_RATE_OFFSET..], RecordingFormat.SampleRate * BYTES_PER_FRAME);
        BinaryPrimitives.WriteInt16LittleEndian(header[BLOCK_ALIGN_OFFSET..], BYTES_PER_FRAME);
        BinaryPrimitives.WriteInt16LittleEndian(header[BITS_PER_SAMPLE_OFFSET..], RecordingFormat.BitsPerSample);
        dataChunkId.CopyTo(header[DATA_CHUNK_ID_OFFSET..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[DATA_CHUNK_SIZE_OFFSET..], dataBytes);
        _stream.Write(header);
    }

    protected override void WriteBlock(Pcm16Block block)
    {
        CheckCapacity(Frames, block.Frames);
        _stream.Write(block.Bytes);
    }

    protected override void FinishFile()
    {
        _stream.SetLength(HEADER_BYTES + (Frames.Value * BYTES_PER_FRAME));
        _stream.Position = 0;
        WriteHeader();
        if (_stream is FileStream file)
        {
            file.Flush(flushToDisk: true);
        }
        else
        {
            _stream.Flush();
        }
    }

    protected override void CloseFile() => _stream.Dispose();

    private const int HEADER_BYTES = 44;
    private const int RIFF_CHUNK_SIZE_OFFSET = 4;
    private const int WAVE_FORMAT_OFFSET = 8;
    private const int FORMAT_CHUNK_SIZE_OFFSET = 16;
    private const int FORMAT_TAG_OFFSET = 20;
    private const int CHANNEL_COUNT_OFFSET = 22;
    private const int SAMPLE_RATE_OFFSET = 24;
    private const int BYTE_RATE_OFFSET = 28;
    private const int BLOCK_ALIGN_OFFSET = 32;
    private const int BITS_PER_SAMPLE_OFFSET = 34;
    private const int DATA_CHUNK_ID_OFFSET = 36;
    private const int DATA_CHUNK_SIZE_OFFSET = 40;
    private const int RIFF_CHUNK_OVERHEAD_BYTES = HEADER_BYTES - WAVE_FORMAT_OFFSET;
    private const int PCM_FORMAT_CHUNK_BYTES = 16;
    private const short PCM_FORMAT_TAG = 1;
    private const short BYTES_PER_FRAME = sizeof(short);
    private const long MAX_FRAMES = (uint.MaxValue - RIFF_CHUNK_OVERHEAD_BYTES) / BYTES_PER_FRAME;
    private readonly Stream _stream;
}
