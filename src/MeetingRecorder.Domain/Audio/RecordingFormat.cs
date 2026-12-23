namespace MeetingRecorder.Domain;

/// <summary>The mixer output is little-endian signed mono PCM16.</summary>
public static class RecordingFormat
{
    /// <summary>Length of one complete split recording file.</summary>
    public static TimeSpan PartDuration { get; } = TimeSpan.FromMinutes(PART_MINUTES);

    /// <summary>Target encoder bit rate used for MP3 size estimates.</summary>
    public static int Mp3BitsPerSecond => MP3_BIT_RATE;

    /// <summary>Length of the test sample and its on-screen countdown.</summary>
    public static int SoundCheckSeconds => SOUND_CHECK_SECONDS;

    /// <summary>Number of channels in the mono output.</summary>
    public static short ChannelCount => CHANNEL_COUNT;

    /// <summary>Number of bits in a signed PCM16 output sample.</summary>
    public static short BitsPerSample => BITS_PER_SAMPLE;

    /// <summary>Output frames per second for mono PCM16.</summary>
    public static int SampleRate => OUTPUT_SAMPLE_RATE;

    /// <summary>100 ns clock ticks occupied by one output frame.</summary>
    public static long TicksPerFrame => TimeSpan.TicksPerSecond / SampleRate;

    /// <summary>Converts complete mono frames to their exact playing time.</summary>
    /// <param name="frames">
    /// Number of complete 16 kHz PCM frames in the data chunk.
    /// </param>
    /// <returns>The playing time of the captured samples.</returns>
    public static RecordingDuration Duration(FrameCount frames) => TimeSpan.FromTicks(checked(frames.Value * TicksPerFrame));

    private const int PART_MINUTES = 15;
    private const int SOUND_CHECK_SECONDS = 5;
    private const int MP3_BIT_RATE = 48_000;
    private const int OUTPUT_SAMPLE_RATE = 16_000;
    private const short CHANNEL_COUNT = 1;
    private const short BITS_PER_SAMPLE = 16;
}
