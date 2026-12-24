using MeetingRecorder.Domain;
using MeetingRecorder.Infrastructure.Audio;
using MeetingRecorder.Storage;
using MeetingRecorder.TestSupport;

namespace MeetingRecorder.Infrastructure.Tests;

/// <summary>Guards the captured audio and the saved session's file links.</summary>
public sealed class RecorderPreviewTests : IDisposable
{
    [Fact]
    public void MutesUseCaptureTimestampsAndPersistAcrossAnIntervalGap()
    {
        var clock = RecordingFormat.TicksPerFrame;
        var switches = new SourceMutes();
        switches.Set(clock, true, false);
        switches.Set(3 * clock, false, true);
        switches.Set(5 * clock, true, true);
        float[] mic = [1, 1, 1, 1, 1];
        float[] speaker = [1, 1, 1, 1, 1];
        switches.Apply(0, mic, speaker);
        Assert.Equal([1f, 0, 0, 1, 1], mic);
        Assert.Equal([1f, 1, 1, 0, 0], speaker);
        switches.Apply(TimeSpan.TicksPerHour, mic, speaker);
        Assert.All(mic, sample => Assert.Equal(0, sample));
        Assert.All(speaker, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void PeakBinsRemainBoundedAndKeepThePartialTail()
    {
        var envelope = new AudioEnvelope();
        var data = new byte[320 * sizeof(short)];
        for (var i = 0; i < 512; i++)
        {
            envelope.Append(new Pcm16Block(data));
        }
        envelope.Append(new Pcm16Block([0, 128]));
        var overview = envelope.Finish(1024);
        Assert.Equal(129, overview.Levels.Count);
        Assert.Equal(0, overview.Levels[0].Value);
        Assert.Equal(1, overview.Levels[^1].Value);
        Assert.Equal(1024, overview.Bytes);
    }

    [Fact]
    public Task RenamingPreservesFilesDurationsAndPreviewData() => TestDeadline.Run(async token =>
    {
        using var destination = new SegmentedFileDestination(_folder.FullName, RecordingMode.Meeting,
            DateTime.Now, 2, new TestLogger<WaveRecordingStore>());
        destination.Append(new Pcm16Block([1, 0, 2, 0, 3, 0]));
        var result = await destination.CompleteAsync(EmptyRecordingPolicy.Keep, null, token);
        var collision = Path.Combine(_folder.FullName, "Planning-Part-0002.wav");
        await File.WriteAllTextAsync(collision, "occupied", token);
        var name = new RecordingName("Planning");
        await Assert.ThrowsAsync<RecordingException>(() => _store.RenameAsync(result, name, token));
        Assert.Equal("occupied", await File.ReadAllTextAsync(collision, token));
        Assert.All(result.PublishedFiles, file => Assert.True(File.Exists(file.Value)));
        var renamed = await _store.RenameAsync(result, new RecordingName("Team sync"), token);
        Assert.Equal(["Team sync-Part-0001.wav", "Team sync-Part-0002.wav"], renamed.PublishedFiles.Select(f => f.Name));
        Assert.Equal(result.PublishedDurations, renamed.PublishedDurations);
        Assert.Equal(result.PublishedParts[0].Overview, renamed.PublishedParts[0].Overview);
        Assert.All(renamed.PublishedParts, part => Assert.Equal(new FileInfo(part.File.Value).Length, part.Overview!.Bytes));
        Assert.All(result.PublishedFiles, file => Assert.False(File.Exists(file.Value)));
    });

    [Fact]
    public Task AFailedLaterMoveRestoresEarlierNames() => TestDeadline.Run(async token =>
    {
        var first = Path.Combine(_folder.FullName, "one.wav");
        var missing = Path.Combine(_folder.FullName, "missing.wav");
        await File.WriteAllTextAsync(first, "audio", token);
        var result = RecordingResult.CombineParts([new(first, 1, null, true), new(missing, 1, null, true)], null);
        await Assert.ThrowsAsync<RecordingException>(() => _store.RenameAsync(result, new RecordingName("New"), token));
        Assert.Equal("audio", await File.ReadAllTextAsync(first, token));
        Assert.Single(_folder.GetFiles());
    });

    [Theory]
    [InlineData("Meeting-Part-0001.mp3", "Project-Part-0001.mp3")]
    [InlineData("Meeting.mp3", "Project.mp3")]
    public void RenameKeepsTheOriginalFileLayout(string original, string expected)
    {
        var source = new RecordingFile(Path.Combine(_folder.FullName, original));
        Assert.Equal("Meeting", RecordingName.Stem(source));
        Assert.Equal(expected, new RecordingName("Project.mp3").Destination(source, null).Name);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"..\other")]
    [InlineData("file:name")]
    [InlineData("AUX.wav")]
    [InlineData("LPT2")]
    public void UnsafeFileNamesAreRejected(string name) =>
        Assert.Throws<ArgumentException>(() => new RecordingName(name));

    public void Dispose() => _folder.Delete(true);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly WaveRecordingStore _store = new(new TestLogger<WaveRecordingStore>());
}
