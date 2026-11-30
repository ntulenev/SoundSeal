using System.IO;
using System.Runtime.InteropServices;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Platform;

/// <summary>Copies a local or network recording path as an escaped file URI.</summary>
internal sealed class RecordingLinkClipboard
{
    /// <summary>Creates a clipboard writer for escaped file links.</summary>
    /// <param name="setText">The action that writes text to the clipboard.</param>
    internal RecordingLinkClipboard(Action<string> setText)
    {
        ArgumentNullException.ThrowIfNull(setText);
        _setText = setText;
    }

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

        try
        {
            _setText(uri.AbsoluteUri);
        }
        catch (ExternalException ex)
        {
            throw new RecordingException("Could not access the clipboard. Try copying the link again.", ex);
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
}
