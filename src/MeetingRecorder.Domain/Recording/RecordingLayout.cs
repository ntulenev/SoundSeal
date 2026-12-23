namespace MeetingRecorder.Domain;

/// <summary>Publication schedule for a recording session.</summary>
public enum RecordingLayout
{
    /// <summary>Publish one file when the session finishes.</summary>
    SingleFile,

    /// <summary>Target fifteen minutes of captured audio per file.</summary>
    QuarterHourParts,

    /// <summary>Target ten minutes of captured audio per file.</summary>
    TenMinuteParts,

    /// <summary>Target thirty minutes of captured audio per file.</summary>
    HalfHourParts,

    /// <summary>Target sixty minutes of captured audio per file.</summary>
    HourlyParts
}
