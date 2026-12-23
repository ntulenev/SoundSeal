namespace MeetingRecorder.Domain;

/// <summary>Shared construction checks for immutable domain values.</summary>
internal static class DomainValues
{
    internal static bool IsRelativeDirectoryEntry(string name) =>
        name is CURRENT_DIRECTORY_ENTRY or PARENT_DIRECTORY_ENTRY;

    /// <summary>Requires an absolute path accepted by the platform path parser.</summary>
    /// <param name="path">The absolute path to validate.</param>
    /// <param name="parameter">
    /// The caller parameter name used in validation failures.
    /// </param>
    internal static void RequireFullPath(string? path, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameter);
        _ = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("A fully qualified path is required.", parameter);
        }

        if (OperatingSystem.IsWindows())
        {
            ValidateWindowsComponents(path, parameter);
        }
    }

    private static void ValidateWindowsComponents(string path, string parameter)
    {
        // The drive colon and the question mark in an extended prefix are syntax.
        // GetFullPath accepts wildcard characters even where Windows cannot create a file.
        var components = path.AsSpan();
        if (components.StartsWith(EXTENDED_PREFIX, StringComparison.Ordinal))
        {
            components = components[EXTENDED_PREFIX.Length..];
        }
        if (components.Length >= DRIVE_PREFIX_LENGTH && components[1] == Path.VolumeSeparatorChar
            && char.IsAsciiLetter(components[0]))
        {
            components = components[DRIVE_PREFIX_LENGTH..];
        }
        if (components.ContainsAny(_invalidComponentCharacters))
        {
            throw new ArgumentException("The path contains an invalid Windows name.", parameter);
        }
    }

    /// <summary>
    /// Copies a collection and rejects missing entries before exposing it.
    /// </summary>
    /// <param name="source">The items to copy into the immutable snapshot.</param>
    /// <param name="parameter">
    /// The caller parameter name used in validation failures.
    /// </param>
    internal static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> source, string parameter)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source, parameter);
        var copy = source.ToArray();
        if (Array.IndexOf(copy, null) >= 0)
        {
            throw new ArgumentException("A snapshot cannot contain null entries.", parameter);
        }

        return Array.AsReadOnly(copy);
    }

    private const string CURRENT_DIRECTORY_ENTRY = ".";
    private const string PARENT_DIRECTORY_ENTRY = "..";
    private const string EXTENDED_PREFIX = @"\\?\";
    private const int DRIVE_PREFIX_LENGTH = 2;
    private static readonly System.Buffers.SearchValues<char> _invalidComponentCharacters =
        System.Buffers.SearchValues.Create(Path.GetInvalidFileNameChars()
            .Where(c => c != Path.DirectorySeparatorChar && c != Path.AltDirectorySeparatorChar).ToArray());
}
