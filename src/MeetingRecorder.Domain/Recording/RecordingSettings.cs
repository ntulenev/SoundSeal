namespace MeetingRecorder.Domain;

/// <summary>Selection pinned for a recording session.</summary>
public sealed record RecordingSettings
{
    /// <summary>Creates a validated selection pinned for a recording session.</summary>
    /// <param name="microphoneId">Selected capture endpoint ID.</param>
    /// <param name="outputId">Selected playback endpoint ID.</param>
    /// <param name="folder">Fully qualified destination directory.</param>
    /// <param name="mode">Sources required for this recording.</param>
    public RecordingSettings(EndpointId? microphoneId, EndpointId? outputId, RecordingFolder folder,
        RecordingMode mode = RecordingMode.Meeting)
        : this(microphoneId, outputId, folder, mode, RecordingLayout.SingleFile) { }

    /// <summary>
    /// Pins the audio sources and file publication schedule for this session.
    /// </summary>
    /// <param name="microphoneId">The microphone endpoint ID, or null if omitted.</param>
    /// <param name="outputId">
    /// The render endpoint ID, or null if loopback is omitted.
    /// </param>
    /// <param name="folder">The absolute destination folder.</param>
    /// <param name="mode">The recording mode used in the filename.</param>
    /// <param name="layout">Controls whether the recording is published in parts.</param>
    public RecordingSettings(EndpointId? microphoneId, EndpointId? outputId, RecordingFolder folder,
        RecordingMode mode, RecordingLayout layout)
        : this(microphoneId, outputId, folder, mode, layout, RecordingFileFormat.Wav) { }

    /// <summary>
    /// Pins the sources, publication schedule and file encoding for this session.
    /// </summary>
    /// <param name="microphoneId">The microphone endpoint ID, or null if omitted.</param>
    /// <param name="outputId">
    /// The render endpoint ID, or null if loopback is omitted.
    /// </param>
    /// <param name="folder">The absolute destination folder.</param>
    /// <param name="mode">The recording mode used in the filename.</param>
    /// <param name="layout">Controls whether the recording is published in parts.</param>
    /// <param name="format">The audio encoding of the destination.</param>
    public RecordingSettings(EndpointId? microphoneId, EndpointId? outputId, RecordingFolder folder,
        RecordingMode mode, RecordingLayout layout, RecordingFileFormat format)
        : this(microphoneId, outputId, folder, mode, layout, format, smartSplit: false) { }

    /// <summary>Pins the encoding and part boundary policy for the session.</summary>
    /// <param name="microphoneId">Selected capture endpoint ID.</param>
    /// <param name="outputId">Selected playback endpoint ID.</param>
    /// <param name="folder">Absolute destination directory.</param>
    /// <param name="mode">Sources to capture.</param>
    /// <param name="layout">The target part duration or a single file.</param>
    /// <param name="format">Encoding for all files.</param>
    /// <param name="smartSplit">Seek a quiet boundary near each target.</param>
    public RecordingSettings(EndpointId? microphoneId, EndpointId? outputId, RecordingFolder folder,
        RecordingMode mode, RecordingLayout layout, RecordingFileFormat format, bool smartSplit)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (mode != RecordingMode.Audio)
        {
            ArgumentNullException.ThrowIfNull(microphoneId);
        }

        if (mode != RecordingMode.Dictaphone)
        {
            ArgumentNullException.ThrowIfNull(outputId);
        }
        ArgumentNullException.ThrowIfNull(folder);

        if (!Enum.IsDefined(layout))
        {
            throw new ArgumentOutOfRangeException(nameof(layout));
        }

        if (!Enum.IsDefined(format))
        {
            throw new ArgumentOutOfRangeException(nameof(format));
        }

        if (smartSplit && layout == RecordingLayout.SingleFile)
        {
            throw new ArgumentException("Smart split requires a part duration.", nameof(smartSplit));
        }

        SmartSplit = smartSplit;
        Format = format;
        Layout = layout;
        Mode = mode;
        MicrophoneId = mode == RecordingMode.Audio ? null : microphoneId;
        OutputId = mode == RecordingMode.Dictaphone ? null : outputId;
        Folder = folder;
    }

    /// <summary>File encoding used for every part of this session.</summary>
    public RecordingFileFormat Format { get; }

    /// <summary>File publication schedule pinned across pauses.</summary>
    public RecordingLayout Layout { get; }

    /// <summary>Whether to seek a quiet boundary near the target duration.</summary>
    public bool SmartSplit { get; }

    /// <summary>Capture mode pinned across pauses.</summary>
    public RecordingMode Mode { get; }

    /// <summary>Selected capture endpoint ID.</summary>
    public EndpointId? MicrophoneId { get; }

    /// <summary>Selected playback endpoint ID.</summary>
    public EndpointId? OutputId { get; }

    /// <summary>Fully qualified destination directory.</summary>
    public RecordingFolder Folder { get; }
}
