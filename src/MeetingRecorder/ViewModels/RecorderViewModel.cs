using System.IO;
using System.Windows;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;
using MeetingRecorder.Platform;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.ViewModels;

/// <summary>
/// Binds the window to the coordinator. Mutations run on the UI dispatcher.
/// </summary>
internal sealed partial class RecorderViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Connects the recorder, device catalog, dispatcher timer, shell and clipboard to
    /// the window.
    /// </summary>
    /// <param name="recorder">The coordinator for recording and capture state.</param>
    /// <param name="devices">
    /// The service that enumerates available audio endpoints.
    /// </param>
    /// <param name="timer">The dispatcher timer that refreshes the display.</param>
    /// <param name="folders">The service that opens folders in the shell.</param>
    /// <param name="storage">File availability and local drive information.</param>
    /// <param name="clipboard">
    /// The writer for copying recording links to the clipboard.
    /// </param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    public RecorderViewModel(IRecorder recorder, IDeviceCatalog devices, IUiTimer timer,
        IFolderLauncher folders, IRecordingStorageInfo storage, RecordingLinkClipboard clipboard,
        ILogger<RecorderViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(logger);
        _recorder = recorder;
        _devices = devices;
        _timer = timer;
        _folders = folders;
        _storage = storage;
        _clipboard = clipboard;
        _logger = logger;
        _display = ReadDisplay();
        _timer.Tick += OnTick;
    }

    /// <summary>Recording mode selected before starting a session.</summary>
    public RecordingMode Mode {
        get;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            if (CanEdit && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(UsesMicrophone));
                OnPropertyChanged(nameof(UsesOutput));
                Refresh();
            }
        }
    }

    /// <summary>File format selected before starting a session.</summary>
    public RecordingFileFormat Format {
        get;
        set
        {
            if (CanEdit && Enum.IsDefined(value) && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ResultFooter));
                OnPropertyChanged(nameof(SettingsSummary));
            }
        }
    } = RecordingFileFormat.Mp3;

    /// <summary>File layout selected for the next recording.</summary>
    public RecordingLayout Layout {
        get;
        set
        {
            if (CanEdit && Enum.IsDefined(value) && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanSmartSplit));
                OnPropertyChanged(nameof(SmartSplit));
                OnPropertyChanged(nameof(SplitHint));
                OnPropertyChanged(nameof(ResultFooter));
                OnPropertyChanged(nameof(SettingsSummary));
            }
        }
    } = RecordingLayout.QuarterHourParts;

    /// <summary>Whether the user can choose how to split parts.</summary>
    public bool CanSmartSplit => CanEdit && Layout != RecordingLayout.SingleFile;

    /// <summary>Retains the quiet-cut preference while single file is selected.</summary>
    public bool SmartSplit {
        get => Layout != RecordingLayout.SingleFile && field;
        set
        {
            if (CanSmartSplit && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(SplitHint));
                OnPropertyChanged(nameof(ResultFooter));
                OnPropertyChanged(nameof(SettingsSummary));
            }
        }
    } = true;

    /// <summary>Explains the current boundary policy beside the checkbox.</summary>
    public string SplitHint => Layout == RecordingLayout.SingleFile ? "Choose a part length"
        : SmartSplit ? "Split at pauses (±30 s)" : "Split at exact intervals";

    /// <summary>Whether this mode includes the microphone.</summary>
    public bool UsesMicrophone => Mode != RecordingMode.Audio;

    /// <summary>Whether this mode includes playback.</summary>
    public bool UsesOutput => Mode != RecordingMode.Dictaphone;

    /// <summary>Microphone endpoints available for selection.</summary>
    public IReadOnlyList<Endpoint> Microphones { get; private set; } = [];

    /// <summary>Playback endpoints available for loopback capture.</summary>
    public IReadOnlyList<Endpoint> Outputs { get; private set; } = [];

    /// <summary>The microphone selected for the next recording.</summary>
    public Endpoint? Microphone {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>The playback endpoint selected for the next recording.</summary>
    public Endpoint? Output {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>Editable destination folder text.</summary>
    public string Folder {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref field, value))
            {
                FileActionStatus = string.Empty;
                if (CanEdit && !ValidFolder)
                {
                    SettingsExpanded = true;
                }
                Refresh();
            }
        }
    } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "MeetingRecorder", "Recordings");

    /// <summary>Latest display values for this window.</summary>
    public RecorderDisplay Display => _display;

    /// <summary>Changes only when the taskbar needs different artwork.</summary>
    public string IconPath => Display.IconPath;

    /// <summary>Whether to show the previous session's output.</summary>
    public bool ShowResults => Display.HasResult && !_editingSettings;

    /// <summary>Both source and output controls yield to saved recordings.</summary>
    public bool ShowSetup => !ShowResults;

    /// <summary>Settings that will be used if the user records again.</summary>
    public string ResultFooter {
        get
        {
            if (FileActionStatus.Length != 0)
            {
                return FileActionStatus;
            }
            if (!CanStart)
            {
                return "Open Recording settings to check the devices and folder.";
            }
            var mode = Mode == RecordingMode.Audio ? "Computer audio" : Mode.ToString();
            var format = Format == RecordingFileFormat.Mp3 ? "MP3" : "WAV";
            var layout = RecordingFormat.TargetDuration(Layout) is { } target
                ? $"{target.TotalMinutes:0}-min parts{(SmartSplit ? " · Smart split" : string.Empty)}" : "Single file";
            return $"Next recording  ·  {mode}  ·  {format}  ·  {layout}";
        }
    }

    /// <summary>Whether to highlight the microphone selector.</summary>
    public bool MissingMicrophone => CanEdit && UsesMicrophone && Microphone is null;

    /// <summary>Whether to highlight the playback selector.</summary>
    public bool MissingOutput => CanEdit && UsesOutput && Output is null;

    /// <summary>Whether the current path is suitable for the folder launcher.</summary>
    public bool ValidFolder => RecordingFolder.TryParse(Folder, out _);

    /// <summary>Guidance shown next to the editable destination.</summary>
    public string FolderHint => CanEdit && !ValidFolder
        ? @"Enter a full path such as C:\Recordings or choose Browse." : string.Empty;

    /// <summary>Switches between saved files and setup without losing either.</summary>
    internal void ToggleSettings()
    {
        if (Display.HasResult)
        {
            _editingSettings = !_editingSettings;
            if (_editingSettings)
            {
                SettingsExpanded = true;
            }
            FileActionStatus = string.Empty;
            Refresh();
            UpdateResultVisibility();
        }
    }

    /// <summary>
    /// Feedback from opening the recording folder, copying a link or dragging a
    /// recording.
    /// </summary>
    public string FileActionStatus {
        get;
        private set
        {
            _feedbackUntil = Environment.TickCount64 + (long)_feedbackDuration.TotalMilliseconds;
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ResultFooter));
            }
        }
    } = string.Empty;

    /// <summary>Whether the recording settings can currently be changed.</summary>
    public bool CanEdit => _display.CanEdit && !IsRefreshing;

    /// <summary>Whether the selected audio sources are ready for a sound check.</summary>
    public bool CanCheckSound => CanEdit && (!UsesMicrophone || Microphone is not null) && (!UsesOutput || Output is not null);

    /// <summary>
    /// Whether the selected mode has its required sources and a valid destination folder.
    /// </summary>
    public bool CanStart => CanCheckSound && ValidFolder;

    private bool IsRefreshing { get; set; }

    private bool HasDeviceList { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_storageLifetime.IsCancellationRequested)
        {
            return;
        }
        _timer.StopTicks();
        _timer.Tick -= OnTick;
        _storageLifetime.Cancel();
        _storageLifetime.Dispose();
    }

    /// <summary>Starts display updates and loads the available audio devices.</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        _timer.StartTicks();
        await RefreshDevicesAsync(cancellationToken);
    }

    /// <summary>
    /// Refreshes both endpoint lists while preserving available selections.
    /// </summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal async Task RefreshDevicesAsync(CancellationToken cancellationToken)
    {
        if (!CanEdit)
        {
            return;
        }

        IsRefreshing = true;
        var mic = Microphone?.Id;
        var output = Output?.Id;
        _notice = string.Empty;
        Refresh();
        try
        {
            var devices = await _devices.ReadAsync(cancellationToken);
            ApplyDevices(devices, mic, output);
            HasDeviceList = true;
        }
        catch (RecordingException ex)
        {
            LogDeviceFailure(_logger, ex);
            ApplyDevices(new([], []), null, null);
            _notice = ex.Message;
        }
        finally
        {
            IsRefreshing = false;
            Refresh();
        }
    }

    /// <summary>
    /// Starts recording with the currently selected endpoints and folder.
    /// </summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal Task StartAsync(CancellationToken cancellationToken)
    {
        if (!CanStart)
        {
            return Task.CompletedTask;
        }

        _notice = string.Empty;
        FileActionStatus = string.Empty;
        var settings = new RecordingSettings(Microphone?.Id, Output?.Id, Folder, Mode, Layout, Format, SmartSplit);
        return ShowTransitionAsync(_recorder.StartAsync(settings, cancellationToken), cancellationToken);
    }

    /// <summary>Pauses or resumes the active session.</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal Task TogglePauseAsync(CancellationToken cancellationToken) => ShowTransitionAsync(Display.CanResume
        ? _recorder.ResumeAsync(cancellationToken) : _recorder.PauseAsync(cancellationToken), cancellationToken);

    /// <summary>
    /// Waits for publication and refreshes the saved recording details.
    /// </summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal Task FinishAsync(CancellationToken cancellationToken) => ShowTransitionAsync(_recorder.FinishAsync(cancellationToken), cancellationToken);

    /// <summary>Clears the saved result and file action feedback.</summary>
    /// <param name="cancellationToken">Signals cancellation of the operation.</param>
    internal Task ClearAsync(CancellationToken cancellationToken)
    {
        FileActionStatus = string.Empty;
        return ShowTransitionAsync(_recorder.ClearAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Copies a specific published part selected in the result list.</summary>
    /// <param name="file">The published recording file.</param>
    internal void CopyRecordingLink(RecordingFile file) => CopyText(file, link: true);

    /// <summary>Copies the native path of a published recording.</summary>
    /// <param name="file">The selected published file.</param>
    internal void CopyPath(RecordingFile file) => CopyText(file, link: false);

    internal async Task RenameAsync(string name, CancellationToken cancellationToken)
    {
        if (!ShowResults || !Display.CanClear)
        {
            return;
        }

        try
        {
            await _recorder.RenameAsync(new RecordingName(name), cancellationToken);
        }
        catch (ArgumentException ex)
        {
            throw new RecordingException("Enter a valid file name without a path.", ex);
        }
        Refresh();
        FileActionStatus = Display.CanClear ? "Recording renamed." : string.Empty;
    }

    internal void ShowFileNotice(string message) => FileActionStatus = message;

    private void CopyText(RecordingFile file, bool link)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!Display.Files.Contains(file))
        {
            return;
        }

        try
        {
            if (link)
            {
                _clipboard.Copy(file);
                FileActionStatus = "Link copied.";
            }
            else
            {
                _clipboard.CopyPath(file);
                FileActionStatus = "Path copied.";
            }
        }
        catch (RecordingException ex)
        {
            LogFileActionFailure(_logger, ex, link ? "CopyLink" : "CopyPath", file.Value);
            FileActionStatus = ex.Message;
        }
    }

    /// <summary>Copies selected parts in recording order.</summary>
    /// <param name="files">The selected published files.</param>
    internal void CopySelection(IReadOnlyCollection<RecordingFile> files) =>
        CopyData(SelectionData(files), files.Count);

    internal DataObject? SelectionData(IReadOnlyCollection<RecordingFile> files)
    {
        var selected = Display.Files.Where(files.Contains).ToArray();
        return selected.Length == files.Count ? MakeDropData(selected) : null;
    }

    /// <summary>Copies one selected file or all published parts for pasting.</summary>
    /// <param name="part">The selected file, or null for the full recording.</param>
    internal void CopyFiles(RecordingFile? part) =>
        CopyData(CreateDragData(part), part is null ? Display.Files.Count : 1);

    private void CopyData(DataObject? data, int count)
    {
        if (data is null)
        {
            return;
        }

        try
        {
            _clipboard.CopyFiles(data);
            FileActionStatus = count > 1
                ? $"{count} files copied." : "File copied.";
        }
        catch (RecordingException ex)
        {
            LogFileActionFailure(_logger, ex, "CopyFiles", Display.ResultFolder ?? Folder);
            FileActionStatus = ex.Message;
        }
    }

    /// <summary>
    /// Creates a copy-only shell file list from the current published files, in recording
    /// order.
    /// </summary>
    /// <param name="part">The published file selected as the drag source.</param>
    internal DataObject? CreateDragData(RecordingFile? part)
    {
        var files = Display.Files;
        if (part is not null)
        {
            if (!files.Contains(part))
            {
                return null;
            }
            files = [part];
        }
        return MakeDropData(files);
    }

    private DataObject? MakeDropData(IReadOnlyList<RecordingFile> files)
    {
        if (files.Count == 0)
        {
            return null;
        }

        var paths = new string[files.Count];
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            if (!_storage.Exists(file))
            {
                FileActionStatus = $"File unavailable: {file.Name}";
                return null;
            }
            paths[i] = file.Value;
        }
        FileActionStatus = string.Empty;
        return new DataObject(DataFormats.FileDrop, paths);
    }

    /// <summary>
    /// Opens the result folder when available, or the selected destination before
    /// publication.
    /// </summary>
    internal void OpenFolder()
    {
        try
        {
            if (ShowResults && Display.File is { } file)
            {
                _folders.Open(file);
            }
            else if (RecordingFolder.TryParse(Folder, out var folder))
            {
                _folders.OpenDestination(folder);
            }
            else
            {
                FileActionStatus = "Enter a full recording folder path or choose Browse.";
                return;
            }

            FileActionStatus = string.Empty;
        }
        catch (RecordingException ex)
        {
            LogFileActionFailure(_logger, ex, "OpenFolder", Display.File?.Value ?? Folder);
            FileActionStatus = ex.Message;
        }
    }

    /// <summary>
    /// Opens the directory used by the file logger, creating it on first use.
    /// </summary>
    /// <param name="folder">The absolute destination folder.</param>
    internal void OpenLogFolder(RecordingFolder folder)
    {
        try
        {
            _folders.OpenDestination(folder);
            FileActionStatus = string.Empty;
        }
        catch (RecordingException ex)
        {
            LogFileActionFailure(_logger, ex, "OpenLogFolder", folder.Value);
            FileActionStatus = "Windows could not open the log folder.";
        }
    }

    [LoggerMessage(1, LogLevel.Error, "Audio device discovery failed.")]
    private static partial void LogDeviceFailure(ILogger logger, Exception exception);

    [LoggerMessage(2, LogLevel.Error, "File action {Operation} failed for {Path}.")]
    private static partial void LogFileActionFailure(ILogger logger, Exception exception, string operation, string path);

    [LoggerMessage(3, LogLevel.Warning, "Could not check the recording drive's free space.")]
    private static partial void LogSpaceCheckFailure(ILogger logger, Exception exception);

    private string MissingDeviceNotice() => (UsesMicrophone && Microphone is null, UsesOutput && Output is null) switch
    {
        (true, true) => "Microphone and computer audio are unavailable. " +
            "Connect devices and choose Refresh devices.",
        (true, _) => "Microphone unavailable. Connect an input and choose Refresh devices.",
        (_, true) => "Computer audio unavailable. Connect a playback device and choose Refresh devices.",
        _ => string.Empty
    };

    private void ApplyDevices(Devices devices, EndpointId? mic, EndpointId? output)
    {
        Microphones = devices.Microphones;
        Outputs = devices.Outputs;
        OnPropertyChanged(nameof(Microphones));
        OnPropertyChanged(nameof(Outputs));
        Microphone = Select(Microphones, mic);
        Output = Select(Outputs, output);
    }

    private static Endpoint? Select(IReadOnlyList<Endpoint> list, EndpointId? id) =>
        list.FirstOrDefault(device => device.Id == id)
        ?? list.FirstOrDefault(device => device.IsDefault) ?? (list.Count == 0 ? null : list[0]);

    private async Task ShowTransitionAsync(Task operation, CancellationToken cancellationToken)
    {
        Refresh();
        try
        {
            await operation;
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            Refresh();
        }
    }

    private RecorderDisplay ReadDisplay()
    {
        var snapshot = _recorder.Snapshot;
        var setup = snapshot.State == RecorderState.Ready || (_editingSettings && snapshot.State == RecorderState.Saved);
        var notice = setup && HasDeviceList && !IsRefreshing && _notice.Length == 0 ? MissingDeviceNotice() : _notice;
        var elapsed = _recorder.Elapsed;
        var display = RecorderDisplay.From(snapshot, elapsed, _recorder.Levels, notice);
        if (!display.CanPause)
        {
            _silentSince = null;
        }
        if (display.CanFinish)
        {
            return MonitorRecording(display, elapsed.Value);
        }

        if (setup)
        {
            var message = SetupMessage();
            return display with
            {
                StatusMessage = message ?? "Ready",
                Elapsed = RecorderDisplay.Clock(TimeSpan.Zero),
                IsWarning = message is not null && !IsRefreshing
            };
        }
        return display;
    }

    private string? SetupMessage()
    {
        if (IsRefreshing)
        {
            return "Checking devices…";
        }
        if (_notice.Length > 0)
        {
            return "Check audio devices";
        }
        if (UsesMicrophone && Microphone is null)
        {
            return UsesOutput && Output is null ? "Connect audio devices" : "Choose a microphone";
        }
        if (UsesOutput && Output is null)
        {
            return "Choose a playback device";
        }
        return ValidFolder ? null : "Choose a recording folder";
    }

    private RecorderDisplay MonitorRecording(RecorderDisplay display, TimeSpan elapsed)
    {
        var peaks = new Levels(MicrophoneMuted ? 0 : display.Peaks.Microphone,
            OutputMuted ? 0 : display.Peaks.Computer, !MicrophoneMuted && display.Peaks.MicrophoneRecovering);
        var part = _recorder.CurrentPart;
        UpdatePosition(elapsed, part);
        var signal = (UsesMicrophone && RecorderDisplay.HasSignal(peaks.Microphone.Value))
            || (UsesOutput && RecorderDisplay.HasSignal(peaks.Computer.Value));
        if (!display.CanPause || AllMuted || signal || peaks.MicrophoneRecovering)
        {
            _silentSince = null;
        }
        else
        {
            _silentSince ??= elapsed;
        }
        var silent = _silentSince is { } start && elapsed - start >= _silenceDelay;
        return display with
        {
            Peaks = peaks,
            MicrophoneMuted = MicrophoneMuted,
            OutputMuted = OutputMuted,
            StatusMessage = _lowSpace ? $"{display.State} · Low disk space" : AllMuted ? $"{display.State} · Muted"
                : silent ? "Recording · No signal" : null,
            IsWarning = silent || AllMuted || _lowSpace || peaks.MicrophoneRecovering,
            SessionProgress = RecorderDisplay.Progress(elapsed, Layout, Format, SmartSplit,
                part, paused: display.CanResume),
            Detail = _lowSpace ? "Less than 100 MB free. Finish soon to avoid losing audio."
                : silent ? "No signal for 15 seconds. Check your devices and mute settings." : display.Detail
        };
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (FileActionStatus.Length != 0 && Environment.TickCount64 >= _feedbackUntil)
        {
            FileActionStatus = string.Empty;
        }
        if (_spaceCheck is { IsCompleted: true } check)
        {
            _spaceCheck = null;
            _lowSpace = check.IsCompletedSuccessfully && check.Result is < LOW_SPACE_BYTES;
            if (check.Exception is { } failure)
            {
                LogSpaceCheckFailure(_logger, failure);
            }
        }
        Refresh(timerTick: true);
        UpdateHistory();
        if (Display.CanFinish && Environment.TickCount64 >= _nextSpaceCheck && _spaceCheck is null
            && RecordingFolder.TryParse(Folder, out var folder))
        {
            _nextSpaceCheck = Environment.TickCount64 + (long)_spaceInterval.TotalMilliseconds;
            _spaceCheck = _storage.AvailableBytesAsync(folder, _storageLifetime.Token);
        }
    }

    private void UpdateResultVisibility()
    {
        OnPropertyChanged(nameof(ShowResults));
        OnPropertyChanged(nameof(ShowSetup));
        OnPropertyChanged(nameof(ShowOptions));
    }

    private void Refresh(bool timerTick = false)
    {
        var oldIcon = IconPath;
        var previous = Display;
        var changed = SetProperty(ref _display, ReadDisplay(), nameof(Display));
        if (previous.State != Display.State || previous.HasResult != Display.HasResult
            || previous.ShowParts != Display.ShowParts)
        {
            if (Display.CanEdit)
            {
                ResetMonitor();
                _lowSpace = false;
                _nextSpaceCheck = 0;
                _spaceCheck = null;
            }
            _editingSettings = false;
            UpdateResultVisibility();
        }
        if (oldIcon != IconPath)
        {
            OnPropertyChanged(nameof(IconPath));
        }

        if (!timerTick || (changed && previous.State != Display.State))
        {
            OnPropertyChanged(nameof(CanEdit));
            OnPropertyChanged(nameof(CanSmartSplit));
            OnPropertyChanged(nameof(CanCheckSound));
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(MissingMicrophone));
            OnPropertyChanged(nameof(MissingOutput));
            OnPropertyChanged(nameof(ResultFooter));
            OnPropertyChanged(nameof(ShowOptions));
            OnPropertyChanged(nameof(ValidFolder));
            OnPropertyChanged(nameof(FolderHint));
        }
    }

    private const long LOW_SPACE_BYTES = 100_000_000;
    private static readonly TimeSpan _feedbackDuration = TimeSpan.FromSeconds(5);
    private long _feedbackUntil;
    private static readonly TimeSpan _silenceDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _spaceInterval = TimeSpan.FromSeconds(30);
    private TimeSpan? _silentSince;
    private long _nextSpaceCheck;
    private bool _lowSpace;
    private readonly CancellationTokenSource _storageLifetime = new();
    private Task<long?>? _spaceCheck;
    private readonly IRecorder _recorder;
    private readonly IDeviceCatalog _devices;
    private readonly IUiTimer _timer;
    private readonly IFolderLauncher _folders;
    private readonly IRecordingStorageInfo _storage;
    private readonly RecordingLinkClipboard _clipboard;
    private readonly ILogger<RecorderViewModel> _logger;
    private string _notice = string.Empty;
    private RecorderDisplay _display;
    private bool _editingSettings;
}
