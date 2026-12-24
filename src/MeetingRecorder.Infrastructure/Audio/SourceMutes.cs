using System.Collections.Concurrent;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Infrastructure.Audio;

/// <summary>Applies source mutes by capture time even with a mixer backlog.</summary>
internal sealed class SourceMutes
{
    internal void Set(CaptureTimestamp at, bool microphone, bool playback) =>
        _changes.Enqueue((at.Ticks, microphone, playback));

    internal void Apply(long start, Span<float> microphone, Span<float> playback)
    {
        var offset = 0;
        var step = RecordingFormat.TicksPerFrame;
        while (_changes.TryPeek(out var change) && change.At < start + (microphone.Length * step))
        {
            var boundary = (int)Math.Max(offset, (change.At - start + step - 1) / step);
            Silence(microphone[offset..boundary], playback[offset..boundary]);
            _ = _changes.TryDequeue(out _current);
            offset = boundary;
        }

        Silence(microphone[offset..], playback[offset..]);
    }

    private void Silence(Span<float> microphone, Span<float> playback)
    {
        if (_current.Microphone)
        {
            microphone.Clear();
        }
        if (_current.Playback)
        {
            playback.Clear();
        }
    }

    private readonly ConcurrentQueue<(long At, bool Microphone, bool Playback)> _changes = new();
    private (long At, bool Microphone, bool Playback) _current;
}
