namespace MeetingRecorder.Domain;

/// <summary>A nonblank explanation of an interruption or publication failure.</summary>
public sealed record RecordingProblem
{
    /// <summary>
    /// Preserves a nonblank message for display and recovery reporting.
    /// </summary>
    /// <param name="value">The user-facing failure message, if present.</param>
    public RecordingProblem(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        _messages = [value];
        Message = value;
    }

    private RecordingProblem(string[] messages)
    {
        _messages = messages;
        Message = string.Join(" ", messages);
    }

    /// <summary>
    /// A nonblank explanation of an interruption or publication failure.
    /// </summary>
    public string Message { get; }

    /// <summary>Preserves distinct failures in occurrence order.</summary>
    /// <param name="earlier">An earlier failure, if any.</param>
    /// <param name="later">The failure reported by the next step, if any.</param>
    public static RecordingProblem? Combine(RecordingProblem? earlier, RecordingProblem? later)
    {
        if (earlier is null || earlier == later)
        {
            return later;
        }
        if (later is null)
        {
            return earlier;
        }

        // A destination may already include the capture failure in its own outcome.
        var messages = earlier._messages.Union(later._messages, StringComparer.Ordinal);
        return new RecordingProblem([.. messages]);
    }

    /// <summary>Compares the individual causes in the order they occurred.</summary>
    /// <param name="other">A problem to compare with this one.</param>
    public bool Equals(RecordingProblem? other) => other is not null
        && _messages.SequenceEqual(other._messages, StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var message in _messages)
        {
            hash.Add(message, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }

    /// <summary>Converts an optional value and preserves absence.</summary>
    /// <param name="value">The user-facing failure message, if present.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    public static RecordingProblem? FromString(string? value) => value is null ? null : new(value);

    /// <inheritdoc/>
    public override string ToString() => Message;

    /// <summary>Converts an optional value and preserves absence.</summary>
    /// <param name="value">The user-facing failure message, if present.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    public static implicit operator RecordingProblem?(string? value) => FromString(value);

    private readonly string[] _messages;
}
