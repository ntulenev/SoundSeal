using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

using MeetingRecorder.Abstractions;
using MeetingRecorder.DependencyInjection;
using MeetingRecorder.Domain;
using MeetingRecorder.TestSupport;
using MeetingRecorder.ViewModels;
using MeetingRecorder.Views;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace MeetingRecorder.Tests;

public sealed partial class RecorderViewModelTests
{
    /// <summary>The floating recorder controls the same session and restores the original window before saving completes.</summary>
    [Trait("Category", "Integration")]
    [Theory(DisplayName = "Compact controls pin the recording and Finish immediately restores its full window")]
    [InlineData(false)]
    [InlineData(true)]
    public Task CompactViewShouldRestoreTheRecorder(bool maximized) =>
        TestDeadline.Run(token => OnDispatcherAsync(ct => CheckCompactViewAsync(maximized, ct), token));

    private static async Task CheckCompactViewAsync(bool maximized, CancellationToken cancellationToken)
    {
        var state = RecorderState.Ready;
        var elapsed = TimeSpan.FromSeconds(38);
        var files = new[] { @"C:\Recordings\Part-0001.wav", @"C:\Recordings\Part-0002.wav" };
        var saved = RecordingResult.CombineParts([.. files.Select(file => new RecordingResult(file, 16000, null, true))], null);
        var recorder = ReadyRecorder();
        recorder.SetupGet(r => r.Snapshot).Returns(() => TestSnapshot(state, saved));
        recorder.SetupGet(r => r.Elapsed).Returns(() => elapsed);
        recorder.SetupGet(r => r.Levels).Returns(new Levels(0.12f, 0.035f));
        recorder.Setup(r => r.PauseAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)))
            .Callback(() => state = RecorderState.Paused).Returns(Task.CompletedTask);
        recorder.Setup(r => r.ResumeAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)))
            .Callback(() => state = RecorderState.Recording).Returns(Task.CompletedTask);
        var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.Setup(r => r.FinishAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)))
            .Callback(() => state = RecorderState.Saving).Returns(publication.Task);
        var catalog = new Mock<IDeviceCatalog>();
        catalog.Setup(c => c.ReadAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).ReturnsAsync(new Devices([], []));
        var folders = new Mock<IFolderLauncher>(MockBehavior.Strict);
        folders.Setup(f => f.OpenDestination(It.IsAny<RecordingFolder>()));
        folders.Setup(f => f.Open(new RecordingFile(files[1])));
        var timer = new TestTimer();
        var logFolder = new RecordingFolder(@"C:\SoundSeal logs");
        using var services = new ServiceCollection().AddLogging().AddMeetingRecorderPresentation(logFolder)
            .AddSingleton(Mock.Of<ISoundCheck>()).AddSingleton(folders.Object)
            .AddSingleton(recorder.Object).AddSingleton(catalog.Object).AddSingleton<IUiTimer>(timer).BuildServiceProvider();
        var window = services.GetRequiredService<MainWindow>();
        var model = services.GetRequiredService<RecorderViewModel>();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        if (maximized)
        {
            window.Opacity = 0;
        }

        window.Show();
        try
        {
            if (maximized)
            {
                window.WindowState = WindowState.Maximized;
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var originalState = window.WindowState;
            var bounds = window.RestoreBounds;
            var controls = Descendants(window).OfType<Button>().ToArray();
            Button Button(string label)
            {
                return controls.Single(b => b.IsVisible && Equals(b.Content, label));
            }

            void Click(string label)
            {
                var button = Button(label);
                Assert.True(button.IsVisible && button.IsEnabled, label);
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
            }

            var openFolder = Button("Open folder");
            PressLogShortcut(openFolder);
            folders.Verify(f => f.OpenDestination(logFolder), Times.Once);
            PressShortcut(openFolder, Key.O);
            folders.Verify(f => f.OpenDestination(new RecordingFolder(model.Folder)), Times.Once);
            Assert.False(window.CompactButton.IsVisible);
            state = RecorderState.Recording;
            var sample = 0;
            recorder.SetupGet(r => r.Levels).Returns(() => new Levels(
                (float)(0.002 + (0.25 * Math.Pow(Math.Sin(sample * 0.53), 6))), 0.002f));
            for (; sample < model.History.Length; sample++)
            {
                timer.Pulse();
            }
            recorder.SetupGet(r => r.Levels).Returns(new Levels(0.12f, 0.035f));
            timer.Pulse();
            Click("Open folder");
            PressShortcut(window.CompactButton, Key.M);
            window.UpdateLayout();
            Assert.True(window.Topmost);
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.True(window.ActualWidth < 400 && window.ActualHeight < 130);
            Assert.False(window.RecorderSurface.IsVisible);
            PressLogShortcut(Button("Full view"));
            folders.Verify(f => f.OpenDestination(logFolder), Times.Exactly(2));
            Assert.Equal(["Pause", "Finish & save", "Full view"], controls.Where(b => b.IsVisible).Select(b => b.Content));
            var compactHeight = window.Height;
            window.SetCompactDetails(true);
            window.UpdateLayout();
            Assert.True(window.Height > compactHeight);
            Assert.True(window.CompactMicrophone.IsVisible);
            Assert.True(window.CompactMicrophone.Value > window.CompactOutput.Value);
            Assert.True(window.CompactOutput.Value > 0);
            Assert.Contains(Descendants(window.CompactSurface).OfType<TextBlock>(), text => text.Text == "00:00:38");
            if (!maximized)
            {
                SaveScreenshot(window, "compact-expanded");
            }
            window.SetCompactDetails(false);
            window.UpdateLayout();
            Assert.Equal(compactHeight, window.Height);
            if (!maximized)
            {
                SaveScreenshot(window, "compact");
            }
            var icon = window.Icon;
            elapsed += TimeSpan.FromSeconds(2);
            timer.Pulse();
            Assert.Same(icon, window.Icon);
            Assert.Contains(Descendants(window.CompactSurface).OfType<TextBlock>(), text => text.Text == "00:00:40");
            PressShortcut(Button("Pause"), Key.P);
            window.UpdateLayout();
            Assert.Equal(0, window.CompactMicrophone.Value);
            Assert.Equal(0, window.CompactOutput.Value);
            Assert.Equal(RecorderState.Paused, state);
            Assert.False(openFolder.IsVisible);
            Click("Full view");
            Click("Open folder");
            folders.Verify(f => f.OpenDestination(new RecordingFolder(model.Folder)), Times.Exactly(3));
            Click("Compact view");
            Assert.True(Button("Resume").IsEnabled);
            Assert.Contains(Descendants(window.CompactSurface).OfType<TextBlock>(), text => text.Text == "Paused");
            Click("Resume");
            Assert.Equal(RecorderState.Recording, state);
            window.Left += 40;
            Click("Full view");
            Assert.False(window.Topmost);
            Assert.Equal(originalState, window.WindowState);
            Assert.Equal(bounds, window.RestoreBounds);
            Assert.True(window.RecorderSurface.IsVisible);
            recorder.Verify(r => r.FinishAsync(It.IsAny<CancellationToken>()), Times.Never);
            recorder.Verify(r => r.StartAsync(It.IsAny<RecordingSettings>(), It.IsAny<CancellationToken>()), Times.Never);

            Click("Compact view");
            window.Close();
            Assert.True(window.ExitPanel.IsVisible && window.RecorderSurface.IsVisible);
            Assert.False(window.Topmost);
            Click("Return to recorder");
            Click("Compact view");
            state = RecorderState.Error;
            timer.Pulse();
            Assert.False(window.Topmost);
            Assert.True(window.RecorderSurface.IsVisible);

            state = maximized ? RecorderState.Paused : RecorderState.Recording;
            timer.Pulse();
            Click("Compact view");
            PressShortcut(Button("Finish & save"), Key.S, shift: true);
            window.UpdateLayout();
            Assert.Equal(RecorderState.Saving, model.Display.State);
            Assert.False(window.Topmost);
            Assert.True(window.RecorderSurface.IsVisible);
            Assert.Equal(originalState, window.WindowState);
            Assert.Equal(bounds, window.RestoreBounds);
            state = RecorderState.Saved;
            publication.SetResult();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(RecorderState.Saved, model.Display.State);
            Click("Open folder");
            folders.Verify(f => f.Open(new RecordingFile(files[1])), Times.Once);
            Assert.True(window.SavedParts.IsVisible);
            Assert.Equal(2, window.SavedParts.Items.Count);
            recorder.Verify(r => r.FinishAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)), Times.Once);
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            state = RecorderState.Ready;
            publication.TrySetResult();
            timer.Pulse();
            window.Close();
        }
    }

    private static void PressLogShortcut(UIElement source) => PressShortcut(source, Key.L);

    private static void PressShortcut(UIElement source, Key letter, bool shift = false, bool handled = true)
    {
        // Creating extra KeyboardDevices registers competing text composition handlers.
        var host = Window.GetWindow(source);
        var recorder = Assert.IsType<MainWindow>(host.Owner ?? host);
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), Environment.TickCount, letter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
            Source = source
        };
        recorder.HandleShortcut(host, key, shift ? ModifierKeys.Control | ModifierKeys.Shift : ModifierKeys.Control);
        Assert.Equal(handled, key.Handled);
    }
}
