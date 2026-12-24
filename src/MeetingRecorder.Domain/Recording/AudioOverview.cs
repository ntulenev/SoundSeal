namespace MeetingRecorder.Domain;

/// <summary>Encoded size and a compact amplitude envelope of captured audio.</summary>
public sealed record AudioOverview
{
    /// <summary>Freezes the measured levels when the output file closes.</summary>
    /// <param name="bytes">Encoded file length if available.</param>
    /// <param name="levels">Normalized levels in chronological order.</param>
    public AudioOverview(long? bytes, IReadOnlyList<SignalPeak> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes.GetValueOrDefault());
        Bytes = bytes;
        Levels = [.. levels];
    }

    /// <summary>Encoded file length if measured.</summary>
    public long? Bytes { get; }

    /// <summary>Normalized amplitudes in chronological order.</summary>
    public IReadOnlyList<SignalPeak> Levels { get; }

    /// <summary>Compares size and the ordered envelope by value.</summary>
    /// <param name="other">The other audio overview.</param>
    public bool Equals(AudioOverview? other) => other is not null
        && Bytes == other.Bytes && Levels.SequenceEqual(other.Levels);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Bytes);
        foreach (var level in Levels)
        {
            hash.Add(level);
        }
        return hash.ToHashCode();
    }
}
