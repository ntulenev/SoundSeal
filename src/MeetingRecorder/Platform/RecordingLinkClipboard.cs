using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Platform;

/// <summary>Writes Windows file lists, paths and escaped recording links.</summary>
internal sealed class RecordingLinkClipboard
{
    /// <summary>Creates a clipboard writer for escaped file links.</summary>
    /// <param name="setText">The action that writes text to the clipboard.</param>
    internal RecordingLinkClipboard(Action<string> setText)
        : this(setText, data => Clipboard.SetDataObject(data, copy: true))
    { }

    /// <summary>Connects both text and file clipboard writers.</summary>
    /// <param name="setText">Writes links and paths.</param>
    /// <param name="setFiles">Writes a Windows file drop list.</param>
    internal RecordingLinkClipboard(Action<string> setText, Action<DataObject> setFiles)
    {
        ArgumentNullException.ThrowIfNull(setText);
        ArgumentNullException.ThrowIfNull(setFiles);
        _setText = setText;
        _setFiles = setFiles;
    }

    /// <summary>Places published audio files on the clipboard for pasting.</summary>
    /// <param name="files">The same ordered payload used by drag and drop.</param>
    internal void CopyFiles(DataObject files) =>
        Write(() => _setFiles(files), "Could not access the clipboard. Try copying the files again.");

    /// <summary>Copies an unescaped Windows path as text.</summary>
    /// <param name="file">The published recording.</param>
    internal void CopyPath(RecordingFile file) =>
        Write(() => _setText(file.Value), "Could not access the clipboard. Try copying the path again.");

    /// <summary>Writes the published recording as an absolute file URI.</summary>
    /// <param name="file">The published recording file.</param>
    internal void Copy(RecordingFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var path = Path.GetFullPath(file.Value);
        if (path.StartsWith(EXTENDED_UNC_PATH_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            path = UNC_PATH_PREFIX + path[EXTENDED_UNC_PATH_PREFIX.Length..];
        }
        else if (path.StartsWith(EXTENDED_PATH_PREFIX, StringComparison.Ordinal))
        {
            path = path[EXTENDED_PATH_PREFIX.Length..];
        }

        var fileUri = GetFileUriPrefix(path) + EscapeFileUriPath(path);
        if (!Uri.TryCreate(fileUri, UriKind.Absolute, out var uri))
        {
            throw new RecordingException("Could not create a file link for this recording path.");
        }

        Write(() => _setText(uri.AbsoluteUri), "Could not access the clipboard. Try copying the link again.");
    }

    private static void Write(Action write, string failure)
    {
        try
        {
            write();
        }
        catch (ExternalException ex)
        {
            throw new RecordingException(failure, ex);
        }
    }

    private static string GetFileUriPrefix(string path) =>
        path.StartsWith(UNC_PATH_PREFIX, StringComparison.Ordinal)
            ? UNC_FILE_URI_PREFIX : LOCAL_FILE_URI_PREFIX;

    private static string EscapeFileUriPath(string path) =>
        path.Replace(WINDOWS_PATH_SEPARATOR, URI_PATH_SEPARATOR)
            .Replace(URI_ESCAPE_MARKER, ESCAPED_URI_ESCAPE_MARKER, StringComparison.Ordinal)
            .Replace(URI_FRAGMENT_MARKER, ESCAPED_URI_FRAGMENT_MARKER, StringComparison.Ordinal);

    private const string UNC_PATH_PREFIX = @"\\";
    private const string EXTENDED_UNC_PATH_PREFIX = @"\\?\UNC\";
    private const string EXTENDED_PATH_PREFIX = @"\\?\";
    private const string UNC_FILE_URI_PREFIX = "file:";
    private const string LOCAL_FILE_URI_PREFIX = "file:///";
    private const char WINDOWS_PATH_SEPARATOR = '\\';
    private const char URI_PATH_SEPARATOR = '/';
    private const string URI_ESCAPE_MARKER = "%";
    private const string ESCAPED_URI_ESCAPE_MARKER = "%25";
    private const string URI_FRAGMENT_MARKER = "#";
    private const string ESCAPED_URI_FRAGMENT_MARKER = "%23";

    private readonly Action<string> _setText;
    private readonly Action<DataObject> _setFiles;
}
