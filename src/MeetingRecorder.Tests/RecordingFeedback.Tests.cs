using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;
using MeetingRecorder.Platform;
using MeetingRecorder.Storage;
using MeetingRecorder.TestSupport;
using MeetingRecorder.ViewModels;

using Moq;

namespace MeetingRecorder.Tests;

public sealed partial class RecorderViewModelTests
{
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(RecordingLayout.SingleFile, false)]
    [InlineData(RecordingLayout.TenMinuteParts, false)]
    [InlineData(RecordingLayout.HalfHourParts, true)]
    [InlineData(RecordingLayout.HourlyParts, true)]
    public Task StartPinsTheChosenLayoutAndSplitPolicy(RecordingLayout layout, bool smart) =>
        TestDeadline.Run(async token =>
        {
            var recorder = ReadyRecorder();
            using var model = new RecorderViewModel(recorder.Object, Mock.Of<IDeviceCatalog>(), new TestTimer(),
                new FolderLauncher(), Mock.Of<IRecordingStorageInfo>(), new RecordingLinkClipboard(_ => Assert.Fail()),
                new TestLogger<RecorderViewModel>())
            {
                Mode = RecordingMode.Dictaphone,
                Microphone = new Endpoint("mic", "USB microphone", true),
                Folder = @"C:\Recordings",
                Layout = layout,
                SmartSplit = smart
            };
            var expected = new RecordingSettings("mic", null, model.Folder, RecordingMode.Dictaphone,
                layout, RecordingFileFormat.Mp3, smart);
            recorder.Setup(r => r.StartAsync(expected, token)).Returns(Task.CompletedTask);
            await model.StartAsync(token);
            recorder.Verify(r => r.StartAsync(expected, token), Times.Once);
        });

    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(RecordingMode.Meeting, 0, 0)]
    [InlineData(RecordingMode.Audio, 0.6f, 0)]
    [InlineData(RecordingMode.Dictaphone, 0, 0.6f)]
    public void SilenceWarningUsesOnlySelectedSourcesAndResetsAfterPause(
        RecordingMode mode, float microphone, float playback)
    {
        var recorder = ReadyRecorder();
        var timer = new TestTimer();
        var state = RecorderState.Ready;
        var elapsed = TimeSpan.Zero;
        var quiet = new Levels(microphone, playback);
        var levels = quiet;
        recorder.SetupGet(r => r.Snapshot).Returns(() => TestSnapshot(state));
        recorder.SetupGet(r => r.Levels).Returns(() => levels);
        recorder.SetupGet(r => r.Elapsed).Returns(() => elapsed);
        using var model = new RecorderViewModel(recorder.Object, Mock.Of<IDeviceCatalog>(), timer,
            new FolderLauncher(), Mock.Of<IRecordingStorageInfo>(),
            new RecordingLinkClipboard(_ => Assert.Fail("Unexpected copy")),
            new TestLogger<RecorderViewModel>())
        {
            Mode = mode
        };
        state = RecorderState.Recording;
        timer.Pulse();
        elapsed = TimeSpan.FromSeconds(14);
        timer.Pulse();
        Assert.False(model.Display.IsWarning);
        elapsed += TimeSpan.FromSeconds(1);
        timer.Pulse();
        Assert.True(model.Display.IsWarning);
        Assert.Contains("No signal", model.Display.Status, StringComparison.Ordinal);
        Assert.True(model.Display.CanFinish);
        levels = mode == RecordingMode.Dictaphone ? new Levels(0.1f, 0) : new Levels(0, 0.1f);
        timer.Pulse();
        Assert.False(model.Display.IsWarning);
        Assert.Empty(model.Display.Detail);
        levels = quiet;
        timer.Pulse();
        elapsed += TimeSpan.FromSeconds(14);
        state = RecorderState.Paused;
        timer.Pulse();
        state = RecorderState.Recording;
        timer.Pulse();
        elapsed += TimeSpan.FromSeconds(2);
        timer.Pulse();
        Assert.False(model.Display.IsWarning);
    }

    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(0L, true)]
    [InlineData(99_999_999L, true)]
    [InlineData(100_000_000L, false)]
    [InlineData(null, false)]
    public void DiskWarningUsesKnownFreeSpaceAndResetsBetweenSessions(long? bytes, bool expected)
    {
        var recorder = ReadyRecorder();
        var timer = new TestTimer();
        var state = RecorderState.Ready;
        recorder.SetupGet(r => r.Snapshot).Returns(() => TestSnapshot(state));
        var folder = new RecordingFolder(@"C:\Recordings");
        var storage = new Mock<IRecordingStorageInfo>(MockBehavior.Strict);
        storage.Setup(s => s.AvailableBytesAsync(folder, It.Is<CancellationToken>(t => t.CanBeCanceled)))
            .ReturnsAsync(bytes);
        using var model = new RecorderViewModel(recorder.Object, Mock.Of<IDeviceCatalog>(), timer,
            new FolderLauncher(), storage.Object, new RecordingLinkClipboard(_ => Assert.Fail("Unexpected copy")),
            new TestLogger<RecorderViewModel>())
        {
            Folder = folder.Value
        };
        timer.Pulse();
        storage.VerifyNoOtherCalls();
        state = RecorderState.Recording;
        timer.Pulse();
        timer.Pulse();
        Assert.Equal(expected, model.Display.IsWarning);
        Assert.Equal(expected, model.Display.Status.Contains("Low disk space", StringComparison.Ordinal));
        Assert.True(model.Display.CanFinish);
        storage.Verify(s => s.AvailableBytesAsync(folder, It.IsAny<CancellationToken>()), Times.Once);
        state = RecorderState.Saved;
        timer.Pulse();
        Assert.False(model.Display.IsWarning);
        state = RecorderState.Recording;
        timer.Pulse();
        Assert.False(model.Display.IsWarning);
        storage.Verify(s => s.AvailableBytesAsync(folder, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void TimelineUsesPublishedSamplesAndExcludesRetainedFiles()
    {
        var parts = new RecordingResult[]
        {
            new(@"C:\Audio-2026-12-23_10-00-00-Part-0001.mp3", 900 * RecordingFormat.SampleRate, null, true),
            new(@"C:\Part-0002.mp3", 438 * RecordingFormat.SampleRate, null, true),
            new(@"C:\Part-0003.mp3.partial", 12000, "Disk full.", false)
        };
        var result = RecordingResult.CombineParts(parts, null);
        var display = RecorderDisplay.From(new RecorderSnapshot(RecorderState.Error, result: result),
            RecordingFormat.Duration(result.Frames), default, string.Empty);
        Assert.Equal("Computer audio · 23 Dec 2026, 10:00", display.SessionHeading);
        var rows = display.Parts;
        Assert.Equal(2, rows.Count);
        Assert.Equal("00:15:00  –  00:22:18", rows[1].Range);
        Assert.Equal("07:18", rows[1].Duration);
        Assert.Equal("60:14", new SavedPart(1, rows[0].File, TimeSpan.Zero, TimeSpan.FromSeconds(3614)).Duration);
        Assert.Contains("Part-0003.mp3.partial", display.Detail, StringComparison.Ordinal);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void SessionProgressUsesActiveTimeAndTheEncoderBitRate()
    {
        Assert.Equal("Part 2  ·  00:00 / 15:00  ·  ≈ 5.4 MB",
            RecorderDisplay.Progress(TimeSpan.FromMinutes(15), RecordingLayout.QuarterHourParts,
                RecordingFileFormat.Mp3, false, new ActivePart(2, 900 * RecordingFormat.SampleRate)));
        Assert.Equal("Single file  ·  ≈ 28.8 MB",
            RecorderDisplay.Progress(TimeSpan.FromMinutes(15), RecordingLayout.SingleFile,
                RecordingFileFormat.Wav, false, null));
        Assert.Equal("Part 2  ·  00:11 / ~15:00  ·  ≈ 5.4 MB",
            RecorderDisplay.Progress(TimeSpan.FromMinutes(15), RecordingLayout.QuarterHourParts,
                RecordingFileFormat.Mp3, true, new ActivePart(2, 889 * RecordingFormat.SampleRate)));
        Assert.Equal("Part 1  ·  60:14  ·  Waiting for a pause  ·  ≈ 21.7 MB",
            RecorderDisplay.Progress(TimeSpan.FromSeconds(3614), RecordingLayout.HourlyParts,
                RecordingFileFormat.Mp3, true, new ActivePart(1, 0)));
        Assert.Equal("Part 1  ·  60:14 / ~60:00  ·  ≈ 21.7 MB",
            RecorderDisplay.Progress(TimeSpan.FromSeconds(3614), RecordingLayout.HourlyParts,
                RecordingFileFormat.Mp3, true, new ActivePart(1, 0), paused: true));
        Assert.Contains("00:00 / 60:00", RecorderDisplay.Progress(TimeSpan.Zero, RecordingLayout.HourlyParts,
            RecordingFileFormat.Mp3, false, new ActivePart(1, 0)), StringComparison.Ordinal);
        Assert.Equal("25:10:00", RecorderDisplay.Clock(TimeSpan.FromMinutes(1510)));
    }
}
