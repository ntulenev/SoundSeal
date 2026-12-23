namespace MeetingRecorder.Domain;

/// <summary>The fully qualified path of a published or recoverable recording.</summary>
public sealed record RecordingFile
{
    /// <summary>Creates an absolute file path with a final filename component.</summary>
    /// <param name="value">The path to a recording file, if present.</param>
    public RecordingFile(string value)
    {
        DomainValues.RequireFullPath(value, nameof(value));
        var fileName = Path.GetFileName(value);
        if (string.IsNullOrWhiteSpace(fileName) || DomainValues.IsRelativeDirectoryEntry(fileName))
        {
            throw new ArgumentException("A recording path must end with a file name.", nameof(value));
        }

        Value = value;
    }

    /// <summary>
    /// The fully qualified path of a published or recoverable recording.
    /// </summary>
    public string Value { get; }

    /// <summary>Filename shown in the list of saved recording parts.</summary>
    public string Name => Path.GetFileName(Value);

    /// <summary>Converts an optional value and preserves absence.</summary>
    /// <param name="value">The path to a recording file, if present.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    public static RecordingFile? FromString(string? value) => value is null ? null : new(value);

    /// <inheritdoc/>
    public override string ToString() => Value;

    /// <summary>Converts an optional value and preserves absence.</summary>
    /// <param name="value">The path to a recording file, if present.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    public static implicit operator RecordingFile?(string? value) => FromString(value);
}
