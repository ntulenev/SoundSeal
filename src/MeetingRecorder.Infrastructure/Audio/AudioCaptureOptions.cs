using System.Collections.Frozen;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>
/// Validated capture limits shared by device negotiation and the packet queue.
/// </summary>
internal sealed class AudioCaptureOptions
{
    /// <summary>Defaults used when the host supplies no overrides.</summary>
    internal static AudioCaptureOptions Default { get; } = new();

    /// <summary>Sample encodings accepted during device negotiation.</summary>
    internal FrozenSet<SampleEncoding> AllowedEncodings { get; set; } = Enum.GetValues<SampleEncoding>().ToFrozenSet();

    /// <summary>Lowest accepted device rate in frames per second.</summary>
    internal int MinimumSampleRate { get; set; } = DEFAULT_MINIMUM_SAMPLE_RATE;

    /// <summary>Highest accepted device rate in frames per second.</summary>
    internal int MaximumSampleRate { get; set; } = DEFAULT_MAXIMUM_SAMPLE_RATE;

    /// <summary>Largest accepted native source channel count.</summary>
    internal int MaximumChannels { get; set; } = CHANNEL_MASK_BITS;

    /// <summary>
    /// Maximum number of queued capture batches before an overload is reported.
    /// </summary>
    internal int QueueCapacity { get; set; } = DEFAULT_QUEUE_CAPACITY;

    private const int DEFAULT_MINIMUM_SAMPLE_RATE = 8_000;
    private const int DEFAULT_MAXIMUM_SAMPLE_RATE = 384_000;
    internal const int DEFAULT_QUEUE_CAPACITY = 512;
    internal const int CHANNEL_MASK_BITS = sizeof(uint) * 8;
}
