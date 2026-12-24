using System.Globalization;
using System.Runtime.InteropServices;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Storage;

/// <summary>
/// Reserves a unique path, counts captured frames and publishes a completed file.
/// </summary>
internal abstract partial class FileDestination : IRecordingDestination
{
    /// <summary>Initializes the temporary path and the final publication path.</summary>
    /// <param name="temporary">The path to the unfinished recording.</param>
    /// <param name="final">The path to publish when writing completes.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    protected FileDestination(RecordingFile temporary, RecordingFile final, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(temporary);
        ArgumentNullException.ThrowIfNull(final);
        ArgumentNullException.ThrowIfNull(logger);
        _temporary = temporary;
        _final = final;
        _logger = logger;
    }

    internal FrameCount Frames { get; private set; }

    /// <inheritdoc/>
    public ActivePart? CurrentPart => null;

    /// <inheritdoc/>
    public void Append(Pcm16Block block)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_writeFailed)
        {
            throw new RecordingException("Writing stopped after a disk or encoding error.");
        }

        try
        {
            WriteBlock(block);
            _envelope.Append(block);
            Frames = Frames.Value + block.Frames.Value;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            _writeFailed = true;
            throw new RecordingException("Writing stopped. Check the disk space and recording folder.", ex);
        }
    }

    /// <inheritdoc/>
    public Task<RecordingResult> CompleteAsync(EmptyRecordingPolicy emptyPolicy, RecordingProblem? problem, CancellationToken cancellationToken) =>
        Task.Run(() => Complete(emptyPolicy, problem), cancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        _closed = true;
        CloseFile();
        GC.SuppressFinalize(this);
    }

    /// <summary>Reserves the file for a single recording.</summary>
    /// <param name="folder">The absolute destination folder.</param>
    /// <param name="localTime">The local time used in the recording name.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    /// <param name="mode">The recording mode used in the filename.</param>
    /// <param name="format">The audio encoding of the destination.</param>
    internal static FileDestination Create(RecordingFolder folder, DateTime localTime, ILogger logger,
        RecordingMode mode = RecordingMode.Meeting, RecordingFileFormat format = RecordingFileFormat.Wav)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(logger);
        var name = mode + RECORDING_NAME_SEPARATOR + localTime.ToString(RECORDING_TIMESTAMP_FORMAT, CultureInfo.InvariantCulture);
        return Reserve(folder, name, format, logger);
    }

    /// <summary>
    /// Reserves a unique sibling for a storage-generated filename stem.
    /// </summary>
    /// <param name="folder">The absolute destination folder.</param>
    /// <param name="name">The filename stem without its extension.</param>
    /// <param name="format">The audio encoding of the destination.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    internal static FileDestination Reserve(RecordingFolder folder, string name, RecordingFileFormat format, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            _ = Directory.CreateDirectory(folder.Value);
            for (var suffix = 0; ; suffix++)
            {
                var stem = suffix == 0 ? name : FormattableString.Invariant($"{name}-{suffix}");
                var final = Path.Combine(folder.Value, stem + (format == RecordingFileFormat.Mp3 ? MP3_EXTENSION : WAV_EXTENSION));
                var temp = final + PARTIAL_EXTENSION;
                if (File.Exists(final) || File.Exists(temp))
                {
                    continue;
                }

                FileStream stream;
                try
                {
                    stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                        FileShare.None);
                }
                catch (IOException) when (File.Exists(temp))
                {
                    continue;
                }

                try
                {
                    // Another instance can publish between our name check and CreateNew.
                    if (File.Exists(final))
                    {
                        stream.Dispose();
                        File.Delete(temp);
                        continue;
                    }

                    if (format == RecordingFileFormat.Mp3)
                    {
                        if (!OperatingSystem.IsWindows())
                        {
                            throw new RecordingException("MP3 recording requires Windows media features.");
                        }

                        // Media Foundation opens the reserved path using its own file handle.
                        stream.Dispose();
                        return new Mp3Destination(temp, final, logger);
                    }

                    var destination = new WaveDestination(stream, temp, final, logger);
                    destination.WriteHeader();
                    return destination;
                }
                catch
                {
                    stream.Dispose();
                    File.Delete(temp);
                    throw;
                }
            }
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw new RecordingException("Cannot create the recording file. " +
                "Check the folder, write permission and available disk space.", ex);
        }
    }

    /// <summary>
    /// Finalizes and publishes the recording or returns the surviving recovery path.
    /// </summary>
    /// <param name="emptyPolicy">Controls whether an empty recording is retained.</param>
    /// <param name="problem">
    /// An earlier interruption to include in the result, if present.
    /// </param>
    internal RecordingResult Complete(EmptyRecordingPolicy emptyPolicy, RecordingProblem? problem)
    {
        if (!Enum.IsDefined(emptyPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(emptyPolicy));
        }

        ObjectDisposedException.ThrowIf(_closed, this);
        _closed = true;
        try
        {
            if (emptyPolicy == EmptyRecordingPolicy.Discard && Frames.Value == 0)
            {
                CloseFile();
                File.Delete(_temporary.Value);
                return new(null, 0, problem, false);
            }

            FinishFile();
            CloseFile();
            File.Move(_temporary.Value, _final.Value);
            return RecordingResult.PublishedFile(_final, Frames, problem, _envelope.Finish(EncodedSize()));
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            // Dispose can itself fail while flushing a full or disconnected disk.
            LogFileFailure(_logger, ex, "Finalize", _temporary.Value, _final.Value, Frames.Value);
            try
            {
                CloseFile();
            }
            catch (Exception closeError) when (IsFileError(closeError))
            {
                LogFileFailure(_logger, closeError, "Close", _temporary.Value, _final.Value, Frames.Value);
            }

            return new(File.Exists(_temporary.Value) ? _temporary : null, Frames,
                RecordingProblem.Combine(problem, "The recording could not be finalized or published."), false);
        }
    }

    [LoggerMessage(1, LogLevel.Error, "File operation {Operation} failed. Temporary file={TemporaryPath}, target={FinalPath}, accepted frames={Frames}.")]
    private static partial void LogFileFailure(ILogger logger, Exception exception, string operation,
        string temporaryPath, string finalPath, long frames);

    private long? EncodedSize()
    {
        try
        {
            return new FileInfo(_final.Value).Length;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            // Metadata can become unavailable after a successful publish.
            return null;
        }
    }

    protected abstract void WriteBlock(Pcm16Block block);

    protected abstract void FinishFile();

    protected abstract void CloseFile();

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException or COMException;

    private const string RECORDING_NAME_SEPARATOR = "-";
    private const string RECORDING_TIMESTAMP_FORMAT = "yyyy-MM-dd_HH-mm-ss";
    private const string MP3_EXTENSION = ".mp3";
    private const string WAV_EXTENSION = ".wav";
    private const string PARTIAL_EXTENSION = ".partial";

    private readonly RecordingFile _temporary;
    private readonly AudioEnvelope _envelope = new();
    private readonly RecordingFile _final;
    private readonly ILogger _logger;
    private bool _writeFailed;
    private bool _closed;
}
