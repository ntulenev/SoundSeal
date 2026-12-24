using System.Globalization;
using System.IO;

using MeetingRecorder.Domain;

namespace MeetingRecorder.ViewModels;

/// <summary>One playable part in the saved recording list.</summary>
/// <param name="Number">One-based position in recording order.</param>
/// <param name="File">The published file used for copying and dragging.</param>
/// <param name="Start">Position in the session, excluding pauses.</param>
/// <param name="Length">Actual captured duration of the part.</param>
internal sealed record SavedPart(int Number, RecordingFile File, TimeSpan Start, TimeSpan Length)
{
    internal AudioOverview? Overview { get; init; }

    /// <summary>Amplitude envelope of this part for the file list.</summary>
    public double[]? Waveform => RecorderDisplay.Wave(Overview);

    /// <summary>Measured file size for this part.</summary>
    public string Size => RecorderDisplay.Size(Overview?.Bytes);

    /// <summary>Start and end on the captured audio timeline.</summary>
    public string Range => $"{RecorderDisplay.Clock(Start)}  –  {RecorderDisplay.Clock(Start + Length)}";

    /// <summary>Length of this part in minutes and seconds.</summary>
    public string Duration => RecorderDisplay.PartClock(Length);
}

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
    public IReadOnlyList<SavedPart> Parts {
        get
        {
            if (!ShowParts)
            {
                return [];
            }

            var start = TimeSpan.Zero;
            var rows = new SavedPart[PublishedParts.Count];
            for (var index = 0; index < PublishedParts.Count; index++)
            {
                var part = PublishedParts[index];
                rows[index] = new SavedPart(index + 1, part.File, start, part.Duration.Value) { Overview = part.Overview };
                start += part.Duration.Value;
            }
            return rows;
        }
    }

    private IReadOnlyList<PublishedPart> PublishedParts { get; init; } = [];

    /// <summary>Amplitude envelope for the single-file preview.</summary>
    public double[]? Waveform => PublishedParts.Count == 1 ? Wave(PublishedParts[0].Overview) : null;

    internal static double[]? Wave(AudioOverview? overview)
    {
        if (overview is not { Levels.Count: > 0 })
        {
            return null;
        }
        var maximum = overview.Levels.Max(level => level.Value);
        return [.. overview.Levels.Select(level => maximum == 0 ? 0 : Math.Sqrt(level.Value / maximum))];
    }

    internal static string Size(long? bytes)
    {
        const double bytesPerMb = 1_000_000;
        const double bytesPerKb = 1_000;
        return bytes is null ? string.Empty : bytes < bytesPerMb
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes.Value / bytesPerKb:0.#} KB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes.Value / bytesPerMb:0.#} MB");
    }

    /// <summary>Combined size of the playable files, when measured.</summary>
    public string TotalSize => PublishedParts.Count > 0 && PublishedParts.All(p => p.Overview?.Bytes is not null)
        ? Size(PublishedParts.Sum(p => p.Overview!.Bytes!.Value)) : string.Empty;

    internal string RecordingStem => Files.Count > 0 ? RecordingName.Stem(Files[0]) : string.Empty;

    /// <summary>Readable session identity from the original output filename.</summary>
    public string SessionHeading {
        get
        {
            var name = Files.Count > 0 ? Files[0].Name : null;
            const string timestamp = "yyyy-MM-dd_HH-mm-ss";
            const char modeSeparator = '-';
            var separator = name?.IndexOf(modeSeparator, StringComparison.Ordinal) ?? -1;
            var start = separator + 1;
            if (name is null || separator <= 0 || name.Length < start + timestamp.Length
                || !DateTime.TryParseExact(name.AsSpan(start, timestamp.Length), timestamp,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                return name is null ? ResultHeading : RecordingStem;
            }

            var mode = name[..separator] == nameof(RecordingMode.Audio) ? "Computer audio" : name[..separator];
            return string.Create(CultureInfo.InvariantCulture, $"{mode} · {time:dd MMM yyyy, HH:mm}");
        }
    }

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
    public string Status => StatusMessage ?? State switch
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
    public string StatusColor => IsWarning ? "#F5C768" : State switch
    {
        RecorderState.Recording or RecorderState.Error => "#FF7975",
        RecorderState.Paused or RecorderState.Pausing => "#F5C768",
        RecorderState.Ready or RecorderState.Starting or RecorderState.Resuming
            or RecorderState.Saving or RecorderState.Saved => "#36DED1",
        _ => "#CBD4D0"
    };

    /// <summary>Accessible text for the microphone meter.</summary>
    public string MicrophoneSignal => MicrophoneMuted ? "Muted" : Signal(Peaks.Microphone.Value);

    /// <summary>Accessible text for the playback meter.</summary>
    public string ComputerSignal => OutputMuted ? "Muted" : Signal(Peaks.Computer.Value);

    internal bool MicrophoneMuted { get; init; }

    internal bool OutputMuted { get; init; }

    /// <summary>Logarithmically scaled microphone meter position.</summary>
    public double MicrophoneLevel => Meter(Peaks.Microphone.Value);

    /// <summary>Logarithmically scaled playback meter position.</summary>
    public double ComputerLevel => Meter(Peaks.Computer.Value);

    /// <summary>Highest active source drives the earcup when motion is enabled.</summary>
    public double PeakLevel => Math.Max(MicrophoneLevel, ComputerLevel);

    /// <summary>Left bar height in the original earcup artwork coordinates.</summary>
    public double LeftBarHeight => BAR_BASE + (SIDE_BAR_RANGE * MicrophoneLevel);

    /// <summary>Tallest bar follows the louder channel.</summary>
    public double CenterBarHeight => BAR_BASE + (CENTER_BAR_RANGE * PeakLevel);

    /// <summary>Right bar follows the computer audio meter.</summary>
    public double RightBarHeight => BAR_BASE + (SIDE_BAR_RANGE * ComputerLevel);

    /// <summary>Message with priority over the default recorder state.</summary>
    internal string? StatusMessage { get; init; }

    /// <summary>Whether the current message needs the user's attention.</summary>
    public bool IsWarning { get; init; }

    /// <summary>Current part position and approximate total session size.</summary>
    public string SessionProgress { get; init; } = string.Empty;

    internal static string Progress(TimeSpan elapsed, RecordingLayout layout, RecordingFileFormat format,
        bool smartSplit, ActivePart? part, bool paused = false)
    {
        const int bitsPerByte = 8;
        const int bytesPerMegabyte = 1_000_000;
        const string approximateTime = "~";
        var bits = format == RecordingFileFormat.Mp3 ? RecordingFormat.Mp3BitsPerSecond
            : RecordingFormat.SampleRate * RecordingFormat.BitsPerSample * RecordingFormat.ChannelCount;
        var size = elapsed.TotalSeconds * bits / bitsPerByte / bytesPerMegabyte;
        var estimate = string.Create(CultureInfo.InvariantCulture, $"≈ {size:0.0} MB");
        if (RecordingFormat.TargetDuration(layout) is not { } target)
        {
            return $"Single file  ·  {estimate}";
        }

        var number = part?.Number ?? 1;
        var start = part is null ? TimeSpan.Zero : RecordingFormat.Duration(part.Start).Value;
        var position = elapsed > start ? elapsed - start : TimeSpan.Zero;
        var clock = PartClock(position);
        var limit = PartClock(target);
        var progress = smartSplit && !paused && position >= target - RecordingFormat.SplitTolerance
            ? $"{clock}  ·  Waiting for a pause"
            : $"{clock} / {(smartSplit ? approximateTime : string.Empty)}{limit}";
        return $"Part {number}  ·  {progress}  ·  {estimate}";
    }

    internal static string PartClock(TimeSpan time) => string.Create(CultureInfo.InvariantCulture,
        $"{(int)time.TotalMinutes:00}:{time.Seconds:00}");

    internal static string Clock(TimeSpan time) => string.Create(CultureInfo.InvariantCulture,
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}");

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

        return new(snapshot.State, Clock(elapsed.Value),
            snapshot.State == RecorderState.Recording ? peaks : default, result?.Path, detail,
            result is { Published: true, Path: not null }, result?.PublishedFiles ?? [])
        {
            PublishedParts = result?.PublishedParts ?? []
        };
    }

    internal static double ScalePeak(float peak) => peak > 0
        ? Math.Clamp(1 + (AMPLITUDE_TO_DECIBELS * Math.Log10(peak) / METER_DECIBEL_RANGE), 0, 1) : 0;

    internal static bool HasSignal(float peak) => peak >= SIGNAL_DETECTION_THRESHOLD;

    internal static string DescribePeak(float peak) => HasSignal(peak) ? "Signal detected" : "Silent";

    /// <summary>Post-mute microphone peak relative to digital full scale.</summary>
    public string MicrophoneDb => Decibels(Peaks.Microphone.Value);

    /// <summary>Post-mute computer peak relative to digital full scale.</summary>
    public string ComputerDb => Decibels(Peaks.Computer.Value);

    private static string Decibels(float level) => level > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{AMPLITUDE_TO_DECIBELS * Math.Log10(level):0} dB")
        : "−∞ dB";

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

    private const int BAR_BASE = 52;
    private const int SIDE_BAR_RANGE = 125;
    private const int CENTER_BAR_RANGE = 186;
    private const int AMPLITUDE_TO_DECIBELS = 20;
    private const int METER_DECIBEL_RANGE = 60;
    private const float SIGNAL_DETECTION_THRESHOLD = 0.001f;
}
