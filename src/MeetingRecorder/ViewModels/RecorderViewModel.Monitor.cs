using System.Globalization;
using System.Windows;

using MeetingRecorder.Domain;

namespace MeetingRecorder.ViewModels;

/// <summary>Source controls, part position and recent signal history.</summary>
internal sealed partial class RecorderViewModel
{
    /// <summary>Normalized peak history for the last six seconds of capture.</summary>
    public double[] History { get; private set; } = new double[HISTORY_LENGTH];

    /// <summary>Current microphone mute, scoped to this recording.</summary>
    public bool MicrophoneMuted {
        get => _microphoneMuted;
        set
        {
            if (Display.CanFinish && UsesMicrophone && SetProperty(ref _microphoneMuted, value))
            {
                ApplyMutes();
            }
        }
    }

    /// <summary>Current playback mute, scoped to this recording.</summary>
    public bool OutputMuted {
        get => _outputMuted;
        set
        {
            if (Display.CanFinish && UsesOutput && SetProperty(ref _outputMuted, value))
            {
                ApplyMutes();
            }
        }
    }

    /// <summary>Whether the selected mode has no audible input by choice.</summary>
    public bool AllMuted => (!UsesMicrophone || MicrophoneMuted) && (!UsesOutput || OutputMuted);

    /// <summary>Summary shown when the destination controls are collapsed.</summary>
    public string SettingsSummary {
        get
        {
            var format = Format == RecordingFileFormat.Mp3 ? "MP3 · 48 kbps" : "WAV · PCM";
            var length = RecordingFormat.TargetDuration(Layout);
            var parts = length is null ? "Single file" : $"{length.Value.TotalMinutes:0} min";
            return $"{format}    ·    {parts}{(SmartSplit ? "    ·    Smart split" : string.Empty)}";
        }
    }

    /// <summary>Whether to display editable recording preferences.</summary>
    public bool SettingsExpanded {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ShowOptions));
            }
        }
    }

    /// <summary>Whether the output controls are visible.</summary>
    public bool ShowOptions => ShowSetup && Display.CanEdit && SettingsExpanded;

    private void ResetMonitor()
    {
        _ = SetProperty(ref _microphoneMuted, false, nameof(MicrophoneMuted));
        _ = SetProperty(ref _outputMuted, false, nameof(OutputMuted));
        OnPropertyChanged(nameof(AllMuted));
        History = new double[HISTORY_LENGTH];
        OnPropertyChanged(nameof(History));
    }

    private void ApplyMutes()
    {
        _recorder.SetMuted(MicrophoneMuted, OutputMuted);
        OnPropertyChanged(nameof(AllMuted));
        Refresh();
    }

    private void UpdateHistory()
    {
        if (!Display.CanPause || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var next = new double[HISTORY_LENGTH];
        Array.Copy(History, 1, next, 0, HISTORY_LENGTH - 1);
        next[^1] = Math.Max(Display.MicrophoneLevel, Display.ComputerLevel);
        History = next;
        OnPropertyChanged(nameof(History));
    }

    private void UpdatePosition(TimeSpan elapsed, ActivePart? part)
    {
        var target = RecordingFormat.TargetDuration(Layout);
        if (target is null)
        {
            PartFraction = QuietWindow = 0;
            return;
        }
        var start = part is null ? TimeSpan.Zero : RecordingFormat.Duration(part.Start).Value;
        var extra = SmartSplit ? RecordingFormat.SplitTolerance : TimeSpan.Zero;
        var maximum = target.Value + extra;
        PartFraction = Math.Clamp((elapsed - start) / maximum, 0, 1);
        QuietWindow = (extra + extra) / maximum;
        var published = (part?.Number ?? 1) - 1;
        PartCaption = published == 0 ? (SmartSplit ? "Smart split" : "Fixed intervals")
            : string.Create(CultureInfo.InvariantCulture, $"Part {published} saved");
    }

    /// <summary>Position within this part including the Smart split allowance.</summary>
    public double PartFraction { get; private set => SetProperty(ref field, value); }

    /// <summary>Proportion of the current timeline reserved for a quiet cut.</summary>
    public double QuietWindow { get; private set => SetProperty(ref field, value); }

    /// <summary>Last committed part or boundary mode for the first file.</summary>
    public string PartCaption { get; private set => SetProperty(ref field, value); } = string.Empty;

    private const int HISTORY_LENGTH = 60;
    private bool _microphoneMuted;
    private bool _outputMuted;
}
