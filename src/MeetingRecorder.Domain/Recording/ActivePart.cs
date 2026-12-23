namespace MeetingRecorder.Domain;

/// <summary>One atomic snapshot of the current file's actual start.</summary>
public sealed record ActivePart
{
    /// <summary>Marks a part boundary in the captured audio timeline.</summary>
    /// <param name="number">One-based file number in this recording.</param>
    /// <param name="start">Total frames published before this part.</param>
    public ActivePart(int number, FrameCount start)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        Number = number;
        Start = start;
    }

    /// <summary>One-based file number in the recording.</summary>
    public int Number { get; }

    /// <summary>Frames published in all preceding parts.</summary>
    public FrameCount Start { get; }
}
