using System.Buffers.Binary;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Storage;

/// <summary>Reduces samples into equal-duration bins in constant space.</summary>
internal sealed class AudioEnvelope
{
    internal void Append(Pcm16Block block)
    {
        var bytes = block.Bytes;
        while (!bytes.IsEmpty)
        {
            if (_index == CAPACITY)
            {
                Compact();
            }

            var frames = (int)Math.Min(_width - _pending, bytes.Length / sizeof(short));
            var length = frames * sizeof(short);
            if (block.SourcePeaks is not { Microphone.Value: 0, Computer.Value: 0 })
            {
                _totals[_index] += SumMagnitude(bytes[..length]);
            }
            bytes = bytes[length..];
            _pending += frames;
            if (_pending == _width)
            {
                _index++;
                _pending = 0;
            }
        }
    }

    internal AudioOverview Finish(long? size)
    {
        var levels = new SignalPeak[_pending == 0 ? _index : _index + 1];
        for (var i = 0; i < levels.Length; i++)
        {
            var samples = i == _index ? _pending : _width;
            levels[i] = (float)(_totals[i] / (samples * FULL_SCALE));
        }
        return new AudioOverview(size, levels);
    }

    private static double SumMagnitude(ReadOnlySpan<byte> bytes)
    {
        var sum = 0d;
        while (!bytes.IsEmpty)
        {
            sum += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(bytes));
            bytes = bytes[sizeof(short)..];
        }
        return sum;
    }

    private void Compact()
    {
        _index = CAPACITY / GROUP;
        for (var i = 0; i < _index; i++)
        {
            _totals[i] = _totals[i * GROUP] + _totals[(i * GROUP) + 1];
        }
        Array.Clear(_totals, _index, CAPACITY - _index);
        _width *= GROUP;
    }

    private const int CAPACITY = 256;
    private const int GROUP = 2;
    private const int BINS_PER_SECOND = 50;
    private const double FULL_SCALE = short.MaxValue + 1d;
    private readonly double[] _totals = new double[CAPACITY];
    private long _width = RecordingFormat.SampleRate / BINS_PER_SECOND;
    private int _index;
    private long _pending;
}
