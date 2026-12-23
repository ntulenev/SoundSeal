using System.Globalization;
using System.IO;

using MeetingRecorder.Domain;

namespace MeetingRecorder.ViewModels;

/// <summary>One playable part in the saved recording list.</summary>
/// <param name="Number">One-based position in recording order.</param>
/// <param name="File">The published file used for copying and dragging.</param>
internal sealed record SavedPart(int Number, RecordingFile File);

/// <summary>
/// English feedback and action availability derived from one recorder snapshot.
/// </summary>
/// <param name="State">The current recorder state.</param>
/// <param name="Elapsed">The formatted active recording time.</param>
/// <param name="Peaks">The current microphone and computer-audio levels.</param>
/// <param name="File">
/// The current published or recoverable recording file, if available.
/// </param>
/// <param name="Detail">The notice displayed beside the recorder state.</param>
/// <param name="CanCopyLink">Whether the current file can be copied as a link.</param>
/// <param name="Files">The published files in recording order.</param>
internal sealed record RecorderDisplay(RecorderState State, string Elapsed, Levels Peaks,
    RecordingFile? File, string Detail, bool CanCopyLink, IReadOnlyList<RecordingFile> Files)
{
    /// <summary>Whether a chronological list is needed for the published files.</summary>
    public bool ShowParts => Files.Count > 1 || (Files.Count > 0 && !CanCopyLink);

    /// <summary>Ordered rows with visible part numbers for long sessions.</summary>
    public IReadOnlyList<SavedPart> Parts => ShowParts
        ? [.. Files.Select((file, index) => new SavedPart(index + 1, file))] : [];

    /// <summary>Whether a recording or a recovery path is available.</summary>
    public bool HasResult => File is not null || Files.Count > 0;

    /// <summary>Whether one filename or recovery path should be shown.</summary>
    public bool ShowSingleFile => File is not null && !ShowParts;

    /// <summary>The actual location of this recording on disk.</summary>
    public string? ResultFolder => Path.GetDirectoryName(Files.Count > 0 ? Files[0].Value : File?.Value);

    /// <summary>File heading with a count for split recordings.</summary>
    public string ResultHeading => ShowParts ? $"Saved files ({Files.Count})"
        : CanCopyLink ? "Saved recording" : "Unfinished recording";

    /// <summary>Whether the user can change recording settings.</summary>
    public bool CanEdit => State is RecorderState.Ready or RecorderState.Saved or RecorderState.Error;

    /// <summary>Whether the current recording can be paused.</summary>
    public bool CanPause => State == RecorderState.Recording;

    /// <summary>Whether the paused session can accept new audio.</summary>
    public bool CanResume => State == RecorderState.Paused;

    /// <summary>Whether the current session can be finalized.</summary>
    public bool CanFinish => CanPause || CanResume;

    /// <summary>Whether the saved recording can be cleared from the window.</summary>
    public bool CanClear => State == RecorderState.Saved;

    /// <summary>Caption for the shared pause and resume control.</summary>
    public string PauseLabel => CanResume || State == RecorderState.Resuming ? "Resume" : "Pause";

    /// <summary>Window title for the current recorder state.</summary>
    public string Title => CanFinish ? $"{Status} · SoundSeal" : "SoundSeal";

    /// <summary>Taskbar and tray artwork for the current state.</summary>
    public string IconPath => CanPause ? "/SoundSeal;component/Assets/SoundSeal-Recording.ico"
        : CanResume ? "/SoundSeal;component/Assets/SoundSeal-Paused.ico"
        : "/SoundSeal;component/Assets/SoundSeal.ico";

    /// <summary>English status text for the current recorder state.</summary>
    public string Status => State switch
    {
        RecorderState.Starting or RecorderState.Resuming => "Connecting to audio devices…",
        RecorderState.Pausing => "Pausing…",
        RecorderState.Saving => "Saving recording…",
        RecorderState.Recording when Peaks.MicrophoneRecovering => "Recovering microphone…",
        RecorderState.Ready or RecorderState.Recording or RecorderState.Paused
            or RecorderState.Saved or RecorderState.Error => State.ToString(),
        _ => "Unknown"
    };

    /// <summary>Color used by the status indicator.</summary>
    public string StatusColor => State switch
    {
        RecorderState.Recording or RecorderState.Error => "#FF7975",
        RecorderState.Paused or RecorderState.Pausing => "#F5C768",
        RecorderState.Ready or RecorderState.Starting or RecorderState.Resuming
            or RecorderState.Saving or RecorderState.Saved => "#36DED1",
        _ => "#CBD4D0"
    };

    /// <summary>Accessible text for the microphone meter.</summary>
    public string MicrophoneSignal => Signal(Peaks.Microphone.Value);

    /// <summary>Accessible text for the playback meter.</summary>
    public string ComputerSignal => Signal(Peaks.Computer.Value);

    /// <summary>Logarithmically scaled microphone meter position.</summary>
    public double MicrophoneLevel => Meter(Peaks.Microphone.Value);

    /// <summary>Logarithmically scaled playback meter position.</summary>
    public double ComputerLevel => Meter(Peaks.Computer.Value);

    /// <summary>
    /// Builds one display update from the current timeline, meters and any user notice.
    /// </summary>
    /// <param name="snapshot">
    /// The coordinator state captured for this display update.
    /// </param>
    /// <param name="elapsed">The elapsed active recording time.</param>
    /// <param name="peaks">The latest microphone and computer-audio peak levels.</param>
    /// <param name="notice">An explicit notice to show in the display.</param>
    internal static RecorderDisplay From(RecorderSnapshot snapshot, RecordingDuration elapsed,
        Levels peaks, string notice)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(notice);
        var result = snapshot.Result;
        var detail = notice;
        if (notice.Length == 0 && result?.Problem is not null)
        {
            var outcome = result.Path is null ? "No recording file was saved."
                : result.Published ? "Recording interrupted. Available audio saved."
                : "Unfinished file retained. " + result.Path.Value;
            detail = result.Problem + " " + outcome;
        }

        return new(snapshot.State, string.Create(CultureInfo.InvariantCulture,
            $"{(int)elapsed.Value.TotalHours:00}:{elapsed.Value.Minutes:00}:{elapsed.Value.Seconds:00}"),
            snapshot.State == RecorderState.Recording ? peaks : default, result?.Path, detail,
            result is { Published: true, Path: not null }, result?.PublishedFiles ?? []);
    }

    internal static double ScalePeak(float peak) => peak > 0
        ? Math.Clamp(1 + (AMPLITUDE_TO_DECIBELS * Math.Log10(peak) / METER_DECIBEL_RANGE), 0, 1) : 0;

    internal static string DescribePeak(float peak) => peak >= SIGNAL_DETECTION_THRESHOLD ? "Signal detected" : "Silent";

    private double Meter(float peak) => State == RecorderState.Recording ? ScalePeak(peak) : 0;

    private string Signal(float peak)
    {
        if (State is RecorderState.Paused or RecorderState.Pausing)
        {
            return "Paused";
        }

        if (State == RecorderState.Recording)
        {
            return DescribePeak(peak);
        }

        return "Idle";
    }

    private const int AMPLITUDE_TO_DECIBELS = 20;
    private const int METER_DECIBEL_RANGE = 60;
    private const float SIGNAL_DETECTION_THRESHOLD = 0.001f;
}
