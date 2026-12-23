namespace MeetingRecorder.Domain;

/// <summary>One playable file and the exact samples committed to it.</summary>
public sealed record PublishedPart
{
    /// <summary>Pairs a published file with its own frame count.</summary>
    /// <param name="file">The published path.</param>
    /// <param name="frames">Captured frames, excluding encoder padding.</param>
    internal PublishedPart(RecordingFile file, FrameCount frames)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = file;
        Frames = frames;
    }

    /// <summary>The playable file on disk.</summary>
    public RecordingFile File { get; }

    /// <summary>The number of captured frames belonging to this file.</summary>
    public FrameCount Frames { get; }

    /// <summary>Duration of the captured audio, excluding encoder padding.</summary>
    public RecordingDuration Duration => RecordingFormat.Duration(Frames);
}
