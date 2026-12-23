namespace MeetingRecorder.Domain;

/// <summary>Outcome of file publication.</summary>
public sealed record RecordingResult
{
    /// <summary>Creates a validated outcome of file publication.</summary>
    /// <param name="path">
    /// Location of the published file or a retained partial file.
    /// </param>
    /// <param name="frames">Number of complete mono frames written.</param>
    /// <param name="problem">Interruption or storage error to show to the user.</param>
    /// <param name="published">Whether the final filename was published.</param>
    public RecordingResult(RecordingFile? path, FrameCount frames, RecordingProblem? problem, bool published)
        : this(path, frames, problem, published, null)
    { }

    private RecordingResult(RecordingFile? path, FrameCount frames, RecordingProblem? problem,
        bool published, IReadOnlyList<PublishedPart>? parts)
    {
        if (published)
        {
            ArgumentNullException.ThrowIfNull(path);
        }

        if (!published && (path is not null || frames.Value != 0))
        {
            ArgumentNullException.ThrowIfNull(problem);
        }

        Path = path;
        Frames = frames;
        Problem = problem;
        Published = published;
        PublishedParts = parts ?? (published ? [new PublishedPart(path!, frames)] : []);
        PublishedFiles = [.. PublishedParts.Select(part => part.File)];
        PublishedDurations = [.. PublishedParts.Select(part => part.Duration)];
    }

    /// <summary>Location of the published file or a retained partial file.</summary>
    public RecordingFile? Path { get; }

    /// <summary>Number of complete mono frames written.</summary>
    public FrameCount Frames { get; }

    /// <summary>Interruption or storage error to show to the user.</summary>
    public RecordingProblem? Problem { get; private init; }

    /// <summary>Whether the file was published without any interruption.</summary>
    public bool IsSuccessful => Published && Problem is null;

    /// <summary>Whether the final filename was published.</summary>
    public bool Published { get; }

    /// <summary>Playable parts in capture order, excluding retained partials.</summary>
    public IReadOnlyList<PublishedPart> PublishedParts { get; }

    /// <summary>All independently playable audio files, in recording order.</summary>
    public IReadOnlyList<RecordingFile> PublishedFiles { get; }

    /// <summary>Captured durations in publication order.</summary>
    public IReadOnlyList<RecordingDuration> PublishedDurations { get; }

    /// <summary>Compares the session outcome and ordered file links by value.</summary>
    /// <param name="other">The recording result to compare by value.</param>
    public bool Equals(RecordingResult? other) => other is not null && Path == other.Path
        && Frames == other.Frames && Problem == other.Problem && Published == other.Published
        && PublishedParts.SequenceEqual(other.PublishedParts);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Path);
        hash.Add(Frames);
        hash.Add(Problem);
        hash.Add(Published);
        foreach (var part in PublishedParts)
        {
            hash.Add(part);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Combines the committed frames, playable files and any recovery path of successive
    /// parts.
    /// </summary>
    /// <param name="parts">The completed part results in recording order.</param>
    /// <param name="problem">
    /// An earlier interruption to include in the result, if present.
    /// </param>
    public static RecordingResult CombineParts(IReadOnlyList<RecordingResult> parts, RecordingProblem? problem)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var frames = 0L;
        var playable = new List<PublishedPart>();
        RecordingResult? lastFile = null;
        RecordingProblem? failure = null;
        foreach (var part in parts)
        {
            ArgumentNullException.ThrowIfNull(part);
            frames = checked(frames + part.Frames.Value);
            playable.AddRange(part.PublishedParts);
            if (part.Path is not null)
            {
                lastFile = part;
            }

            failure = RecordingProblem.Combine(failure, part.Problem);
        }

        return new RecordingResult(lastFile?.Path, frames, RecordingProblem.Combine(problem, failure),
            lastFile?.Published ?? false, playable.AsReadOnly());
    }

    /// <summary>
    /// Includes an earlier capture failure while preserving the file and its publication
    /// outcome.
    /// </summary>
    /// <param name="problem">
    /// An earlier interruption to include in the result, if present.
    /// </param>
    public RecordingResult WithCaptureProblem(RecordingProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        var detail = RecordingProblem.Combine(problem, Problem);
        return detail == Problem ? this : this with { Problem = detail };
    }

    /// <summary>Appends a cleanup failure without losing published files.</summary>
    /// <param name="problem">The failure reported when releasing resources.</param>
    public RecordingResult WithCleanupProblem(RecordingProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        var detail = RecordingProblem.Combine(Problem, problem);
        return detail == Problem ? this : this with { Problem = detail };
    }
}
