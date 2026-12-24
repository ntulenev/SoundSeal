namespace MeetingRecorder.Domain;

/// <summary>A session name without any directory or part suffix.</summary>
public sealed record RecordingName
{
    /// <summary>Validates an editable name before any files are moved.</summary>
    /// <param name="value">Name shared by all files of a session.</param>
    public RecordingName(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        value = value.Trim();
        if (value.EndsWith(DOT) || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || value.IndexOfAny([SLASH, BACKSLASH, COLON]) >= 0 || IsDevice(value.Split(DOT)[0].TrimEnd()))
        {
            throw new ArgumentException("Enter a valid file name without a path.", nameof(value));
        }

        Value = value;
    }

    /// <summary>Validated text for the file name.</summary>
    public string Value { get; }

    /// <summary>Returns the editable name of a session's first file.</summary>
    /// <param name="first">First file in recording order.</param>
    public static string Stem(RecordingFile first)
    {
        ArgumentNullException.ThrowIfNull(first);
        var stem = Path.GetFileNameWithoutExtension(first.Name);
        return stem.EndsWith(FIRST_PART_SUFFIX, StringComparison.Ordinal)
            ? stem[..^FIRST_PART_SUFFIX.Length] : stem;
    }

    /// <summary>Builds a sibling path, preserving the original file extension.</summary>
    /// <param name="file">The original recording.</param>
    /// <param name="part">One-based part number, or null for a single file.</param>
    public RecordingFile Destination(RecordingFile file, int? part)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (part is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(part));
        }

        if (part is null && Path.GetFileNameWithoutExtension(file.Name).EndsWith(FIRST_PART_SUFFIX, StringComparison.Ordinal))
        {
            part = 1;
        }
        var suffix = part is null ? string.Empty : FormattableString.Invariant($"-Part-{part:D4}");
        var extension = Path.GetExtension(file.Name);
        var stem = Value.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && extension.Length > 0
            ? Value[..^extension.Length] : Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(stem);
        return new RecordingFile(Path.Combine(Path.GetDirectoryName(file.Value)!, stem + suffix + extension));
    }

    private static bool IsDevice(string stem)
    {
        var normalized = stem.ToUpperInvariant();
        return normalized is "CON" or "NUL" or "AUX" or "PRN" ||
            (normalized.Length == PORT_NAME_LENGTH && normalized[^1] is >= FIRST_PORT and <= LAST_PORT
             && (normalized.StartsWith("COM", StringComparison.Ordinal) || normalized.StartsWith("LPT", StringComparison.Ordinal)));
    }

    private const string FIRST_PART_SUFFIX = "-Part-0001";
    private const int PORT_NAME_LENGTH = 4;
    private const char FIRST_PORT = '1';
    private const char LAST_PORT = '9';
    private const char DOT = '.';
    private const char SLASH = '/';
    private const char BACKSLASH = '\\';
    private const char COLON = ':';
}
