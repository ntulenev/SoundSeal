using MeetingRecorder.Domain;
using MeetingRecorder.Infrastructure.Audio;
using MeetingRecorder.Storage;
using MeetingRecorder.TestSupport;

namespace MeetingRecorder.Infrastructure.Tests;

/// <summary>Verifies smart boundaries using captured frames without a wall clock.</summary>
[Trait("Category", "Integration")]
public sealed class SmartSplitTests : IDisposable
{
    [Theory]
    [InlineData(RecordingLayout.QuarterHourParts, true, 870)]
    [InlineData(RecordingLayout.TenMinuteParts, true, 570)]
    [InlineData(RecordingLayout.TenMinuteParts, false, 600)]
    public Task ContinuousQuietCannotPublishBeforeTheSelectedWindow(
        RecordingLayout layout, bool smart, int firstPartSeconds) => TestDeadline.Run(async token =>
    {
        var settings = new RecordingSettings(null, "out", _folder.FullName, RecordingMode.Audio,
            layout, RecordingFileFormat.Wav, smart);
        using var writer = await new WaveRecordingStore(new TestLogger<WaveRecordingStore>()).CreateAsync(settings, token);
        var second = new byte[Rate * sizeof(short)];
        for (var i = 0; i < firstPartSeconds - 1; i++)
        {
            writer.Append(new Pcm16Block(second, new Levels(0, 0)));
        }

        Assert.Empty(_folder.GetFiles("*.wav"));
        Assert.Equal(new ActivePart(1, 0), writer.CurrentPart);
        writer.Append(new Pcm16Block(second, new Levels(0, 0)));
        Assert.Single(_folder.GetFiles("*.wav"));
        Assert.Equal(new ActivePart(2, firstPartSeconds * Rate), writer.CurrentPart);
        var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
        Assert.Equal(firstPartSeconds * Rate, Assert.Single(result.PublishedParts).Frames.Value);
        Assert.Empty(_folder.GetFiles("*.partial"));
    });

    [Theory]
    [InlineData(0.1f, 0)]
    [InlineData(0, 0.1f)]
    [InlineData(0.2f, 0.2f)]
    public Task EitherSourceBlocksTheCutEvenIfTheMixIsSilent(float mic, float output) =>
        TestDeadline.Run(async token =>
        {
            using var writer = OpenWriter();
            var second = new byte[Rate * sizeof(short)];
            var active = new Levels(mic, output);
            for (var i = 0; i < 61; i++)
            {
                writer.Append(new Pcm16Block(second, active));
            }

            Assert.Equal(new ActivePart(2, 61 * Rate), writer.CurrentPart);
            writer.Append(new Pcm16Block(second.AsSpan(0, 2), active));
            var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
            Assert.Equal([61L * Rate, 1L], result.PublishedParts.Select(p => p.Frames.Value));
        });

    [Fact]
    public Task OpposingSignalsRemainActiveBeforeMixing() => TestDeadline.Run(async token =>
    {
        using var writer = OpenWriter();
        var mixer = new IntervalMixer(0, writer, _ => { });
        var format = new InputFormat(Rate, 1, 16, false, 0);
        var positive = new byte[320 * sizeof(short)];
        var negative = new byte[positive.Length];
        for (var index = 1; index < positive.Length; index += 2)
        {
            positive[index] = 32;
            negative[index] = 224;
        }

        for (var offset = 0; offset < Rate * 2; offset += 320)
        {
            var ticks = offset * RecordingFormat.TicksPerFrame;
            mixer.Add(new(false, format, offset, ticks, 320, positive));
            mixer.Add(new(true, format, offset, ticks, 320, negative));
            mixer.Drain(ticks + (320 * RecordingFormat.TicksPerFrame));
        }
        Assert.Empty(_folder.GetFiles("*.wav"));
        mixer.Drain(TimeSpan.FromSeconds(3).Ticks);
        var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
        Assert.Equal([43200L, 4800L], result.PublishedParts.Select(part => part.Frames.Value));
    });

    [Fact]
    public Task AShortGapDoesNotCountTowardTheNextPause() => TestDeadline.Run(async token =>
    {
        using var writer = OpenWriter();
        var second = new byte[Rate * sizeof(short)];
        writer.Append(new Pcm16Block(second, new Levels(0.2f, 0)));
        var shortGap = 680 * Rate / 1000;
        writer.Append(new Pcm16Block(second.AsSpan(0, shortGap * sizeof(short))));
        writer.Append(new Pcm16Block(second.AsSpan(0, 320 * sizeof(short)), new Levels(0, 0.15f)));
        var quiet = 700 * Rate / 1000;
        writer.Append(new Pcm16Block(second.AsSpan(0, (quiet - 1) * sizeof(short))));
        Assert.Empty(_folder.GetFiles("*.wav"));
        writer.Append(new Pcm16Block([0, 0]));
        var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
        Assert.Equal(Rate + shortGap + 320 + quiet, Assert.Single(result.PublishedParts).Frames.Value);
    });

    [Fact]
    public Task SteadyBackgroundNoiseCanBecomeQuietWithoutMaskingTheOtherSource() =>
        TestDeadline.Run(async token =>
        {
            using var writer = OpenWriter();
            var second = new byte[Rate * sizeof(short)];
            for (var i = 0; i < 8; i++)
            {
                writer.Append(new Pcm16Block(second, new Levels(0.006f, 0.2f)));
            }
            Assert.Empty(_folder.GetFiles("*.wav"));
            writer.Append(new Pcm16Block(second, new Levels(0.006f, 0)));
            var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
            Assert.Equal([139200L, 4800L], result.PublishedParts.Select(p => p.Frames.Value));
        });

    [Theory]
    [InlineData(197)]
    [InlineData(320)]
    [InlineData(100000)]
    public Task SmartPartsConcatenateExactlyAcrossArbitraryWrites(int blockFrames) =>
        TestDeadline.Run(async token =>
        {
            using var writer = OpenWriter();
            var data = new byte[(4 * Rate * sizeof(short)) + sizeof(short)];
            Array.Fill(data, (byte)100, 0, Rate * sizeof(short));
            Array.Fill(data, (byte)50, 2 * Rate * sizeof(short), Rate * sizeof(short));
            data[^1] = 128;
            for (var offset = 0; offset < data.Length; offset += blockFrames * sizeof(short))
            {
                var count = Math.Min(blockFrames * sizeof(short), data.Length - offset);
                writer.Append(new Pcm16Block(data.AsSpan(offset, count)));
            }

            var result = await writer.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
            Assert.True(result.IsSuccessful);
            Assert.Equal([27200L, 32000L, 4801L], result.PublishedParts.Select(p => p.Frames.Value));
            var actual = new List<byte>();
            foreach (var file in result.PublishedFiles)
            {
                var bytes = await File.ReadAllBytesAsync(file.Value, token);
                actual.AddRange(bytes.Skip(44));
            }
            Assert.Equal(data, actual);
        });

    public void Dispose() => _folder.Delete(true);

    private SegmentedFileDestination OpenWriter() =>
        new(_folder.FullName, RecordingMode.Meeting, DateTime.Now, 31 * Rate,
            new TestLogger<WaveRecordingStore>(), smartSplit: true);

    private static readonly int Rate = RecordingFormat.SampleRate;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
}
