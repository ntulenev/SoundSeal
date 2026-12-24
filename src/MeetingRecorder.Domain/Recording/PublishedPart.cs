namespace MeetingRecorder.Domain;

/// <summary>One playable file and the exact samples committed to it.</summary>
public sealed record PublishedPart
{
    /// <summary>Pairs a published file with its own frame count.</summary>
    /// <param name="file">The published path.</param>
    /// <param name="frames">Captured frames, excluding encoder padding.</param>
    /// <param name="overview">Amplitude and size measurements when available.</param>
    internal PublishedPart(RecordingFile file, FrameCount frames, AudioOverview? overview = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = file;
        Frames = frames;
        Overview = overview;
    }

    /// <summary>The playable file on disk.</summary>
    public RecordingFile File { get; }

    /// <summary>The number of captured frames belonging to this file.</summary>
    public FrameCount Frames { get; }

    /// <summary>Measurements for previewing this file.</summary>
    public AudioOverview? Overview { get; }

    /// <summary>Duration of the captured audio, excluding encoder padding.</summary>
    public RecordingDuration Duration => RecordingFormat.Duration(Frames);
}
