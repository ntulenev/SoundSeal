namespace MeetingRecorder.Domain;

/// <summary>A borrowed block of whole little-endian mono PCM16 samples.</summary>
public readonly ref struct Pcm16Block
{
    /// <summary>Rejects a trailing byte that would split a sample.</summary>
    /// <param name="bytes">The interleaved PCM16 bytes forming complete samples.</param>
    public Pcm16Block(ReadOnlySpan<byte> bytes)
        : this(bytes, null) { }

    /// <summary>Attaches pre-mix source levels for quiet boundary detection.</summary>
    /// <param name="bytes">Whole mono PCM16 samples in playback order.</param>
    /// <param name="sourcePeaks">Input peaks, if known for this block.</param>
    public Pcm16Block(ReadOnlySpan<byte> bytes, Levels? sourcePeaks)
    {
        if (bytes.Length % sizeof(short) != 0)
        {
            throw new ArgumentException("PCM16 blocks must contain complete samples.", nameof(bytes));
        }

        Bytes = bytes;
        SourcePeaks = sourcePeaks;
    }

    /// <summary>Unmixed levels before any cancellation between sources.</summary>
    public Levels? SourcePeaks { get; }

    /// <summary>Sample data valid for the duration of the synchronous write.</summary>
    public ReadOnlySpan<byte> Bytes { get; }

    /// <summary>The number of whole output frames in this block.</summary>
    public FrameCount Frames => Bytes.Length / sizeof(short);
}
