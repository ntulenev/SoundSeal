using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

using FluentAssertions;

using MeetingRecorder.Abstractions;
using MeetingRecorder.DependencyInjection;
using MeetingRecorder.Domain;
using MeetingRecorder.Platform;
using MeetingRecorder.Storage;
using MeetingRecorder.TestSupport;
using MeetingRecorder.ViewModels;
using MeetingRecorder.Views;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace MeetingRecorder.Tests;

/// <summary>Tests the recorder window and presentation state.</summary>
public sealed partial class RecorderViewModelTests
{
    /// <summary>Endpoint selection, actions and timer follow one recording state.</summary>
    [Trait("Category", "Unit")]
    [Fact(DisplayName = "Endpoint selection, actions and timer follow one recording state")]
    public Task ViewModelShouldBindSelectedDevicesAndFeedback() =>
        TestDeadline.Run(async cancellationToken =>
        {
            var recorder = ReadyRecorder();
            var snapshot = new RecorderSnapshot(RecorderState.Ready);
            var elapsed = TimeSpan.Zero;
            var levels = new Levels();
            recorder.SetupGet(r => r.Snapshot).Returns(() => snapshot);
            recorder.SetupGet(r => r.Elapsed).Returns(() => elapsed);
            recorder.SetupGet(r => r.Levels).Returns(() => levels);
            var mic = new Endpoint("mic", "Microphone", true);
            var output = new Endpoint("out", "Headphones", false);
            var defaultOut = new Endpoint("other", "Speakers", true);
            var catalog = new Mock<IDeviceCatalog>(MockBehavior.Strict);
            catalog.Setup(c => c.ReadAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).ReturnsAsync(new Devices([mic], [output, defaultOut]));
            var timer = new TestTimer();
            using var model = new RecorderViewModel(recorder.Object, catalog.Object, timer,
                new FolderLauncher(), Mock.Of<IRecordingStorageInfo>(),
                new RecordingLinkClipboard(Clipboard.SetText), new TestLogger<RecorderViewModel>());
            await model.InitializeAsync(cancellationToken);
            model.Output.Should().Be(defaultOut);
            model.Output = output;
            model.Folder = @"C:\Recordings";
            await model.RefreshDevicesAsync(cancellationToken);
            model.Output.Should().Be(output);
            model.CanStart.Should().BeTrue();
            Assert.Equal(RecordingLayout.QuarterHourParts, model.Layout);
            Assert.True(model.SmartSplit);
            recorder.Setup(r => r.StartAsync(new RecordingSettings("mic", "out", model.Folder, RecordingMode.Meeting,
                RecordingLayout.QuarterHourParts, RecordingFileFormat.Mp3, smartSplit: true), It.Is<CancellationToken>(t => t.CanBeCanceled)))
                .Callback(() => snapshot = new(RecorderState.Recording, started: 0)).Returns(Task.CompletedTask);

            await model.StartAsync(cancellationToken);
            model.Mode = RecordingMode.Audio;
            model.Format = RecordingFileFormat.Wav;
            Assert.Equal(RecordingFileFormat.Mp3, model.Format);
            model.Layout = RecordingLayout.SingleFile;
            model.SmartSplit = false;
            Assert.Equal(RecordingMode.Meeting, model.Mode);
            Assert.Equal(RecordingLayout.QuarterHourParts, model.Layout);
            Assert.True(model.SmartSplit);
            model.Display.Title.Should().Contain("Recording");
            model.Display.StatusColor.Should().Be("#FF7975");
            model.CanEdit.Should().BeFalse();
            model.Display.CanFinish.Should().BeTrue();
            levels = new(0.25f, 0);
            elapsed = TimeSpan.FromSeconds(65);
            timer.Pulse();
            model.Display.Elapsed.Should().Be("00:01:05");
            model.Display.MicrophoneSignal.Should().Be("Signal detected");
            model.Display.ComputerLevel.Should().Be(0);
            levels = new(0, 0.5f, microphoneRecovering: true);
            timer.Pulse();
            Assert.Equal("Recovering microphone…", model.Display.Status);
            Assert.True(model.Display.CanPause);
            Assert.Equal("Signal detected", model.Display.ComputerSignal);
            levels = new(0, 0.5f);
            timer.Pulse();
            Assert.Equal("Recording", model.Display.Status);
            model.Display.ComputerSignal.Should().Be("Signal detected");
            model.Display.MicrophoneLevel.Should().Be(0);
            recorder.Setup(r => r.PauseAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => snapshot = new(RecorderState.Paused))
                .Returns(Task.CompletedTask);
            await model.TogglePauseAsync(cancellationToken);
            model.Display.PauseLabel.Should().Be("Resume");
            model.Display.ComputerSignal.Should().Be("Paused");
            model.Display.ComputerLevel.Should().Be(0);
            recorder.Setup(r => r.ResumeAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => snapshot = new(RecorderState.Recording, started: 0))
                .Returns(Task.CompletedTask);
            await model.TogglePauseAsync(cancellationToken);
            model.Display.CanPause.Should().BeTrue();
            recorder.Setup(r => r.FinishAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => snapshot = new(RecorderState.Saved,
                result: new(@"C:\Recordings\Voice 🎙.wav", 1040000, null, true))).Returns(Task.CompletedTask);
            await model.FinishAsync(cancellationToken);

            (model.Display.File?.Value).Should().Be(@"C:\Recordings\Voice 🎙.wav");
            model.Display.Elapsed.Should().Be("00:01:05");
            model.CanStart.Should().BeTrue();
        });

    /// <summary>User-facing status is English under a German display culture.</summary>
    [Trait("Category", "Unit")]
    [Theory(DisplayName = "User-facing status is English under a German display culture")]
    [InlineData(RecorderState.Ready, "Ready")]
    [InlineData(RecorderState.Starting, "Connecting to audio devices…")]
    [InlineData(RecorderState.Recording, "Recording")]
    [InlineData(RecorderState.Pausing, "Pausing…")]
    [InlineData(RecorderState.Paused, "Paused")]
    [InlineData(RecorderState.Resuming, "Connecting to audio devices…")]
    [InlineData(RecorderState.Saving, "Saving recording…")]
    [InlineData(RecorderState.Saved, "Saved")]
    [InlineData(RecorderState.Error, "Error")]
    public void StateShouldHaveEnglishStatus(RecorderState state, string status)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var display = RecorderDisplay.From(TestSnapshot(state), TimeSpan.Zero, default, string.Empty);
            display.Status.Should().Be(status);
            Assert.Equal(state == RecorderState.Saved, display.CanClear);
            display.CanEdit.Should().Be(state is RecorderState.Ready or RecorderState.Saved or RecorderState.Error);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Errors distinguish saved, unfinished and missing audio.</summary>
    [Trait("Category", "Unit")]
    [Theory(DisplayName = "Errors distinguish saved, unfinished and missing audio")]
    [InlineData(true, @"C:\Recordings\meeting.wav", "Available audio saved.")]
    [InlineData(false, @"C:\Recordings\meeting.wav.partial", "Unfinished file retained.")]
    [InlineData(false, null, "No recording file was saved.")]
    public void ErrorShouldShowFileOutcome(bool published, string? path, string outcome)
    {
        var result = new RecordingResult(path, 0, "The recording folder is unavailable.", published);
        var display = RecorderDisplay.From(new(RecorderState.Error, result: result),
            TimeSpan.Zero, default, string.Empty);
        display.Detail.Should().Contain(outcome);
        (display.File?.Value).Should().Be(path);
        display.CanCopyLink.Should().Be(published && path is not null);
    }

    /// <summary>The WPF window, folder chooser and close prompt have English controls at minimum size.</summary>
    [Trait("Category", "Integration")]
    [Fact(DisplayName = "The WPF window, folder chooser and close prompt have English controls at minimum size")]
    public Task WindowShouldPresentEnglishInteractions() =>
        TestDeadline.Run(token => OnDispatcherAsync(CheckWindowAsync, token));

    /// <summary>A missing source is identified and prevents recording.</summary>
    [Trait("Category", "Unit")]
    [Theory(DisplayName = "A missing source is identified and prevents recording")]
    [InlineData(false, false, "Microphone and computer audio")]
    [InlineData(false, true, "Microphone unavailable")]
    [InlineData(true, false, "Computer audio unavailable")]
    public Task MissingDeviceShouldDisableStart(bool hasMic, bool hasOutput, string notice) =>
        TestDeadline.Run(async cancellationToken =>
        {
            var recorder = ReadyRecorder();
            var device = new Endpoint("device", "USB", false);
            var catalog = new Mock<IDeviceCatalog>(MockBehavior.Strict);
            catalog.Setup(c => c.ReadAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).ReturnsAsync(new Devices(hasMic ? [device] : [],
                hasOutput ? [device] : []));
            using var model = new RecorderViewModel(recorder.Object, catalog.Object,
                new TestTimer(), new FolderLauncher(), Mock.Of<IRecordingStorageInfo>(),
                new RecordingLinkClipboard(Clipboard.SetText), new TestLogger<RecorderViewModel>());
            await model.InitializeAsync(cancellationToken);
            model.CanStart.Should().BeFalse();
            model.Display.Detail.Should().Contain(notice);
            await model.StartAsync(cancellationToken);
            recorder.Verify(r => r.StartAsync(It.IsAny<RecordingSettings>(), It.Is<CancellationToken>(t => t.CanBeCanceled)), Times.Never);
        });

    /// <summary>A failed enumeration clears old endpoints and a refresh recovers.</summary>
    [Trait("Category", "Unit")]
    [Fact(DisplayName = "A failed enumeration clears old endpoints and a refresh recovers")]
    public Task EnumerationFailureShouldAllowRefresh() =>
        TestDeadline.Run(async cancellationToken =>
        {
            var recorder = ReadyRecorder();
            var endpoint = new Endpoint("first", "First available", false);
            var catalog = new Mock<IDeviceCatalog>(MockBehavior.Strict);
            catalog.SetupSequence(c => c.ReadAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)))
                .ReturnsAsync(new Devices([endpoint], [endpoint]))
                .Throws(new RecordingException("Windows audio is unavailable."))
                .ReturnsAsync(new Devices([endpoint], [endpoint]));
            using var model = new RecorderViewModel(recorder.Object, catalog.Object,
                new TestTimer(), new FolderLauncher(), Mock.Of<IRecordingStorageInfo>(),
                new RecordingLinkClipboard(Clipboard.SetText), new TestLogger<RecorderViewModel>());
            await model.InitializeAsync(cancellationToken);
            model.CanStart.Should().BeTrue();
            await model.RefreshDevicesAsync(cancellationToken);
            model.Microphones.Should().BeEmpty();
            model.Output.Should().BeNull();
            model.Display.Detail.Should().Be("Windows audio is unavailable.");
            await model.RefreshDevicesAsync(cancellationToken);
            model.Display.Detail.Should().BeEmpty();
            model.CanStart.Should().BeTrue();
            model.Folder = " ";
            model.CanStart.Should().BeFalse();
        });

    /// <summary>Open folder uses the saved file and explains a missing directory.</summary>
    [Trait("Category", "Unit")]
    [Fact(DisplayName = "Open folder uses the saved file and explains a missing directory")]
    public void OpenFolderShouldReportShellFailure()
    {
        var recorder = ReadyRecorder();
        var timer = new TestTimer();
        var launcher = new TestLauncher();
        using var model = new RecorderViewModel(recorder.Object,
            new Mock<IDeviceCatalog>(MockBehavior.Strict).Object, timer, launcher, Mock.Of<IRecordingStorageInfo>(),
            new RecordingLinkClipboard(Clipboard.SetText), new TestLogger<RecorderViewModel>());
        model.OpenFolder();
        Assert.Equal(model.Folder, launcher.Path);
        model.Folder = "relative";
        model.OpenFolder();
        Assert.Contains("full recording folder path", model.FileActionStatus, StringComparison.Ordinal);
        model.Folder = @"C:\Next meeting";
        model.OpenFolder();
        Assert.Equal(model.Folder, launcher.Path);
        Assert.Empty(model.FileActionStatus);

        const string FILE = @"C:\Recordings\meeting.wav";
        recorder.SetupGet(r => r.Snapshot).Returns(new RecorderSnapshot(RecorderState.Saved,
            result: new(FILE, 10, null, true)));
        timer.Pulse();
        model.OpenFolder();
        launcher.Path.Should().Be(FILE);
        launcher.Unavailable = true;
        model.OpenFolder();
        model.FileActionStatus.Should().Contain("no longer available");
        (model.Display.File?.Value).Should().Be(FILE);
    }

    private static async Task OnDispatcherAsync(Func<CancellationToken, Task> checkWindow, CancellationToken cancellationToken)
    {
        var finished = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            using var stop = cancellationToken.Register(() => dispatcher.BeginInvokeShutdown(DispatcherPriority.Send));
            var check = dispatcher.InvokeAsync(() => checkWindow(cancellationToken),
                DispatcherPriority.Normal, cancellationToken).Task.Unwrap();
            _ = check.ContinueWith(_ => dispatcher.BeginInvokeShutdown(DispatcherPriority.Send),
                cancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
            Dispatcher.Run();
            finished.SetResult(check);
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
    }

    private static async Task SaveSettingsScreenshotAsync(Window window, string name, CancellationToken cancellationToken)
    {
        if (Environment.GetEnvironmentVariable("SOUNDSEAL_SCREENSHOTS") is not { Length: > 0 })
        {
            return;
        }

        // Let the switch finish sliding before rendering the README image.
        const int switchTransitionMs = 150;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(switchTransitionMs, cancellationToken);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        SaveScreenshot(window, name);
    }

    private static void SaveScreenshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SOUNDSEAL_SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        window.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,
            (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(output);
    }

    private static async Task CheckWindowAsync(CancellationToken cancellationToken)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        var recorder = ReadyRecorder();
        var state = RecorderState.Ready;
        var saved = new RecordingResult(@"C:\Team meetings #1\Meeting-2026-11-21_10-00-00.mp3", 65 * 16000, null, true);
        recorder.SetupGet(r => r.Snapshot).Returns(() => TestSnapshot(state, saved));
        recorder.Setup(r => r.ClearAsync(It.Is<CancellationToken>(t => t.CanBeCanceled)))
            .Callback(() => state = RecorderState.Ready).Returns(Task.CompletedTask);
        recorder.SetupGet(r => r.Elapsed).Returns(() => state == RecorderState.Saved ? RecordingFormat.Duration(saved.Frames).Value :
            state is RecorderState.Recording or RecorderState.Paused ? TimeSpan.FromSeconds(38) : TimeSpan.Zero);
        recorder.SetupGet(r => r.Levels).Returns(() => state == RecorderState.Recording ? new Levels(0.14f, 0.25f) : default);
        var catalog = new Mock<IDeviceCatalog>(MockBehavior.Strict);
        var microphone = new Endpoint("mic", "Microphone (USB Conference System)", true);
        var output = new Endpoint("out", "Headphones – HP USB-C Dock Audio Headset", true);
        var alternate = new Endpoint("alt", "Speakers (USB Audio)", false);
        catalog.Setup(c => c.ReadAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).ReturnsAsync(new Devices([microphone], [output, alternate]));
        var timer = new TestTimer();
        string? copied = null;
        DataObject? filesCopied = null;
        var soundCheck = new Mock<ISoundCheck>(MockBehavior.Strict);
        var folders = new TestLauncher();
        using var services = new ServiceCollection().AddLogging().AddMeetingRecorderPresentation(@"C:\Logs")
            .AddSingleton<IFolderLauncher>(folders)
            .AddSingleton(soundCheck.Object)
            .AddSingleton(new RecordingLinkClipboard(text => copied = text, data => filesCopied = data))
            .AddSingleton(recorder.Object).AddSingleton(catalog.Object)
            .AddSingleton<IUiTimer>(timer).BuildServiceProvider();
        var window = services.GetRequiredService<MainWindow>();
        var model = services.GetRequiredService<RecorderViewModel>();
        // The test dispatcher runs without the application's Fluent resource dictionary.
        window.Resources.MergedDictionaries.Insert(0, new ResourceDictionary
        {
            Source = new Uri("/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml", UriKind.Relative)
        });
        window.DataContext.Should().BeSameAs(model);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.ShowActivated = false;
        var defaultHeight = window.Height;
        var defaultWidth = window.Width;
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, _) =>
        {
            if (model.CanStart)
            {
                initialized.TrySetResult();
            }
        };
        window.Show();
        await initialized.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var tray = services.GetRequiredService<RecorderTray>();
        var buttons = Descendants(window).OfType<Button>()
            .Except(Descendants(window.CompactSurface).OfType<Button>()).ToList();
        Button FindButton(string text)
        {
            return buttons.Single(b => Equals(b.Content, text));
        }

        try
        {
            Assert.Equal("SoundSeal · Ready", tray.Status);
            window.WindowState = WindowState.Minimized;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(WindowState.Minimized, window.WindowState);
            tray.ActivateRecorder();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.False(FindButton("Finish & save").IsVisible);
            Assert.False(FindButton("Pause").IsVisible);
            foreach (var label in new[] { "Start recording", "Check sound" })
            {
                FindButton(label).IsVisible.Should().BeTrue();
            }

            Assert.True(window.RefreshButton.IsVisible);
            Assert.Equal("Refresh devices", AutomationProperties.GetName(window.RefreshButton));
            Assert.DoesNotContain(Descendants(window).OfType<ProgressBar>(), meter => meter.IsVisible);
            model.Folder = @"C:\Recordings";
            Assert.False(window.PartSelector.IsVisible);
            SaveScreenshot(window, "setup");
            window.Width = defaultWidth;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            SaveScreenshot(window, "default");
            window.Width = window.MinWidth;
            _ = window.OptionsButton.Focus();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var openFolder = buttons.Single(b => b.IsVisible && Equals(b.Content, "Open folder"));
            var settingsBottom = window.OptionsButton.TranslatePoint(new Point(0, window.OptionsButton.ActualHeight), window).Y;
            var folderTop = openFolder.TranslatePoint(new Point(), window).Y;
            Assert.True(folderTop - settingsBottom >= 10, "Keep the folder row clear of the settings focus outline.");
            Assert.True(folderTop + openFolder.ActualHeight <= window.ActualHeight);
            SaveScreenshot(window, "settings-focus");
            window.OptionsButton.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.True(window.PartSelector.IsVisible);
            var setupSelectors = Descendants(window).OfType<ComboBox>().Where(c => c.IsVisible).ToArray();
            Assert.Equal(4, setupSelectors.Length);
            foreach (var control in setupSelectors)
            {
                var bounds = control.TransformToAncestor(window).TransformBounds(
                    new Rect(control.RenderSize));
                bounds.Bottom.Should().BeLessThan(window.ActualHeight);
                bounds.Top.Should().BeGreaterThan(0);
            }

            foreach (var combo in setupSelectors)
            {
                foreach (var x in new[] { 10d, combo.ActualWidth / 2, combo.ActualWidth - 14 })
                {
                    var point = combo.TranslatePoint(new Point(x, combo.ActualHeight / 2), window);
                    var hit = Assert.IsType<UIElement>(window.InputHitTest(point), exactMatch: false);
                    hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    {
                        RoutedEvent = Mouse.MouseDownEvent
                    });
                    Assert.True(combo.IsDropDownOpen, $"{AutomationProperties.GetName(combo)} did not open at {x}.");
                    combo.IsDropDownOpen = false;
                }
            }

            model.Microphone.Should().Be(microphone);
            model.Output.Should().Be(output);
            var selector = window.PartSelector;
            var smart = window.SmartSplitToggle;
            var box = Assert.IsType<Border>(smart.Template.FindName("Box", smart));
            double CenterY(FrameworkElement element)
            {
                return element.TranslatePoint(new Point(0, element.ActualHeight / 2), window).Y;
            }

            void AssertSplitAlignment()
            {
                window.UpdateLayout();
                Assert.Equal(CenterY(window.FormatLabel), CenterY(window.SmartSplitLabel));
                Assert.Equal(CenterY(window.PartLabel), CenterY(window.SmartSplitLabel));
                Assert.InRange(Math.Abs(CenterY(box) - CenterY(selector)), 0, 1);
                Assert.InRange(Math.Abs(CenterY(box) - CenterY(window.FormatSelector)), 0, 1);
            }
            AssertSplitAlignment();
            Assert.Equal(RecordingLayout.QuarterHourParts, selector.SelectedValue);
            Assert.True(smart.IsChecked);
            Assert.Equal(5, selector.Items.Count);
            selector.SetCurrentValue(Selector.SelectedValueProperty, RecordingLayout.SingleFile);
            Assert.Equal(RecordingLayout.SingleFile, model.Layout);
            Assert.False(smart.IsEnabled);
            Assert.False(smart.IsChecked);
            Assert.False(model.SmartSplit);
            AssertSplitAlignment();
            selector.SetCurrentValue(Selector.SelectedValueProperty, RecordingLayout.HourlyParts);
            Assert.True(smart.IsEnabled && smart.IsChecked == true);
            smart.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            AssertSplitAlignment();
            Assert.False(model.SmartSplit);
            Assert.Contains("60-min parts", model.ResultFooter, StringComparison.Ordinal);
            selector.SetCurrentValue(Selector.SelectedValueProperty, RecordingLayout.SingleFile);
            Assert.False(smart.IsEnabled);
            selector.SetCurrentValue(Selector.SelectedValueProperty, RecordingLayout.TenMinuteParts);
            Assert.Contains("10-min parts", model.ResultFooter, StringComparison.Ordinal);
            Assert.False(model.SmartSplit);
            smart.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            selector.SetCurrentValue(Selector.SelectedValueProperty, RecordingLayout.QuarterHourParts);
            var format = (ComboBox)window.FindName("FormatSelector");
            Assert.Equal(RecordingFileFormat.Mp3, format.SelectedValue);
            Assert.Contains(Descendants(window).OfType<TextBlock>(), text => text.Text == "SoundSeal");
            var version = (TextBlock)window.FindName("VersionLabel");
            var build = typeof(MainWindow).Assembly.GetName().Version!;
            version.Text.Should().MatchRegex($@"^Version {build.Major}\.{build.Minor}\.{build.Build}(?:-[0-9A-Za-z.-]+)?$");
            Assert.False(version.IsVisible);
            model.Folder = @"C:\Recordings";
            window.AboutButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(version.IsVisible);
            if (window.MicaToggle.IsEnabled)
            {
                window.MicaToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                window.MicaToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            }
            PressShortcut(window.CloseAbout, Key.R, handled: false);
            await SaveSettingsScreenshotAsync(window, "shortcuts", cancellationToken);
            window.CloseAbout.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(version.IsVisible);
            window.ThemeSelector.SelectedIndex = 1;
            window.UpdateLayout();
            await SaveSettingsScreenshotAsync(window, "light", cancellationToken);
            Assert.True(((System.Windows.Media.SolidColorBrush)window.CanvasRoot.Background).Color.R > 200);
            window.ThemeSelector.SelectedIndex = 0;
            Assert.True(((System.Windows.Media.SolidColorBrush)window.CanvasRoot.Background).Color.R < 100);
            window.Icon.Should().NotBeNull();
            var readyIcon = window.Icon;
            var cup = Assert.IsType<System.Windows.Shapes.Ellipse>(window.Seal.Template.FindName("Cup", window.Seal));
            var bars = Assert.IsType<StackPanel>(window.Seal.Template.FindName("Bars", window.Seal));
            var centerBar = Assert.IsType<System.Windows.Shapes.Rectangle>(window.Seal.Template.FindName("CenterBar", window.Seal));
            var pause = Assert.IsType<StackPanel>(window.Seal.Template.FindName("Pause", window.Seal));
            Assert.False(cup.IsVisible);
            var idleLogo = model.Display.IconPath;
            var minimize = FindButton("─");
            var close = FindButton("✕");
            var minimizeRight = minimize.TranslatePoint(new Point(minimize.ActualWidth, 0), window).X;
            close.TranslatePoint(new Point(0, 0), window).X.Should().BeGreaterThan(minimizeRight);
            var modes = (ListBox)window.FindName("ModeSelector");
            modes.SelectedIndex = 1;
            model.Mode.Should().Be(RecordingMode.Audio);
            model.UsesMicrophone.Should().BeFalse();
            model.Layout = RecordingLayout.HalfHourParts;
            SaveScreenshot(window, "computer-audio");
            model.Microphone = null;
            model.CanStart.Should().BeTrue();
            modes.SelectedIndex = 2;
            model.CanStart.Should().BeFalse();
            model.Display.Detail.Should().Contain("Microphone unavailable");
            Assert.True(model.MissingMicrophone);
            Assert.Equal("Choose a microphone", model.Display.Status);
            model.Microphone = microphone;
            model.Display.Detail.Should().BeEmpty();
            model.CanStart.Should().BeTrue();
            model.UsesOutput.Should().BeFalse();
            model.Layout = RecordingLayout.SingleFile;
            await SaveSettingsScreenshotAsync(window, "dictaphone", cancellationToken);
            modes.SelectedIndex = 0;
            var clear = FindButton("Back to setup");
            Assert.False(clear.IsVisible);
            var copy = window.CopySingle;
            copy.IsVisible.Should().BeFalse();
            model.Folder = @"C:\Team meetings #1";
            state = RecorderState.Saved;
            timer.Pulse();
            window.UpdateLayout();
            Assert.Equal(idleLogo, model.Display.IconPath);
            Assert.Equal("SoundSeal · Saved", tray.Status);
            copy.IsVisible.Should().BeTrue();
            Assert.True(clear.IsVisible);
            Assert.Equal(copy.ActualHeight, clear.ActualHeight);
            Assert.Equal("Copy file", copy.Content);
            Assert.Equal(window.OpenResultFolder.ActualHeight, clear.ActualHeight);
            Assert.False(format.IsVisible);
            Assert.False(modes.IsVisible);
            Assert.Equal(saved.Path!.Name, window.SavedName.Text);
            Assert.Equal(model.Folder, window.SavedLocation.Text);
            var single = saved;
            const string sampleFolder = @"C:\Users\Alex\AppData\Local\MeetingRecorder\Recordings";
            const string samplePrefix = "Meeting-2026-11-21_10-00-00-c81a07b77e";
            model.Folder = sampleFolder;
            model.Layout = RecordingLayout.QuarterHourParts;
            static AudioOverview SampleOverview(int seconds, int offset)
            {
                return new AudioOverview(seconds * 6000L,
                    [.. Enumerable.Range(0, 144).Select(i => new SignalPeak((float)
                        Math.Pow(Math.Sin((i + offset) * 0.13) * Math.Cos((i + offset) * 0.53), 2)))]);
            }
            saved = RecordingResult.PublishedFile(new RecordingFile($@"{sampleFolder}\{samplePrefix}-Part-0001.mp3"),
                65 * 16000, null, SampleOverview(65, 1));
            timer.Pulse();
            window.UpdateLayout();
            Assert.Equal(sampleFolder, window.SavedLocation.Text);
            Assert.Equal(saved.Path!.Name, window.SavedName.Text);
            Assert.True(window.SavedName.ActualHeight < 24);
            SaveScreenshot(window, "saved");
            window.RenameButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(window.RenamePanel.IsVisible);
            Assert.Equal(samplePrefix, window.RecordingNameField.Text);
            window.RecordingNameField.Text = @"invalid\name";
            FindButton("Save name").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.NotEmpty(window.RenameNotice.Text);
            FindButton("Keep original").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.False(window.RenamePanel.IsVisible);
            var clearCenter = clear.TranslatePoint(new Point(clear.ActualWidth / 2, clear.ActualHeight / 2), window);
            Assert.True(clear.IsAncestorOf((DependencyObject)window.InputHitTest(clearCenter)));
            var resultArea = window.SingleResult;
            var copyBottom = copy.TranslatePoint(new Point(0, copy.ActualHeight), resultArea).Y;
            copyBottom.Should().BeLessThanOrEqualTo(resultArea.ActualHeight);
            int[] seconds = [893, 916, 891, 905, 886, 909, 900, 900, 900, 900];
            var parts = Enumerable.Range(1, 20).Select(index => RecordingResult.PublishedFile(
                new RecordingFile(FormattableString.Invariant($@"C:\Recordings\Meeting-2026-11-21_10-00-00-c81a07b77e-Part-{index:D4}.mp3")),
                seconds[(index - 1) % seconds.Length] * RecordingFormat.SampleRate, null,
                SampleOverview(seconds[(index - 1) % seconds.Length], index * 13))).ToArray();
            saved = RecordingResult.CombineParts(parts[..10], null);
            model.Folder = @"C:\Recordings";
            timer.Pulse();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("SavedParts");
            Assert.True(list.IsVisible);
            Assert.True(window.AllPartsHandle.IsVisible);
            Assert.False(window.SingleFileHandle.IsVisible);
            Assert.Equal(10, list.Items.Count);
            Assert.Equal(new SavedPart(10, parts[9].Path!, TimeSpan.FromMinutes(135), TimeSpan.FromMinutes(15))
            {
                Overview = parts[9].PublishedParts[0].Overview
            }, list.Items[^1]);
            Assert.True(clear.IsVisible);
            Assert.True(window.SettingsButton.IsVisible);
            Assert.False(modes.IsVisible);
            Assert.False(format.IsVisible);
            Assert.True(list.ActualHeight >= 5 * 43);
            Assert.Equal(clear.ActualHeight, window.AllPartsHandle.ActualHeight);
            SaveScreenshot(window, "parts");
            var toolbarPosition = clear.TranslatePoint(new Point(), window);
            list.ScrollIntoView(list.Items[^1]);
            window.UpdateLayout();
            Assert.Equal(toolbarPosition, clear.TranslatePoint(new Point(), window));
            var tenth = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(9);
            Assert.Equal(list.Items[^1], tenth.DataContext);
            var copyTenth = Assert.IsType<Button>(FindVisualButton(tenth));
            Assert.Equal(clear.ActualHeight, copyTenth.ActualHeight);
            SelectFileAction(copyTenth, "Copy file link");
            Assert.EndsWith("Part-0010.mp3", copied, StringComparison.Ordinal);
            window.SettingsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
            Assert.True(modes.IsVisible && format.IsVisible);
            Assert.False(list.IsVisible);
            Assert.False(clear.IsVisible);
            model.Folder = @"C:\Next session";
            model.OpenFolder();
            Assert.Equal(model.Folder, folders.Path);
            window.SettingsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
            Assert.True(list.IsVisible);
            Assert.Equal(@"C:\Recordings", window.SavedLocation.Text);
            model.OpenFolder();
            Assert.Equal(parts[9].Path!.Value, folders.Path);
            model.Folder = @"C:\Recordings";
            saved = RecordingResult.CombineParts(parts, null);
            timer.Pulse();
            window.Height = defaultHeight;
            window.UpdateLayout();
            Assert.Equal(20, list.Items.Count);
            list.ScrollIntoView(list.Items[^1]);
            window.UpdateLayout();
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1);
            var lastCopy = FindVisualButton(item);
            Assert.NotNull(lastCopy);
            SelectFileAction(lastCopy, "Copy file link");
            Assert.EndsWith("Part-0020.mp3", copied, StringComparison.Ordinal);
            model.CopyRecordingLink(new RecordingFile(@"C:\Recordings\other.wav"));
            Assert.EndsWith("Part-0020.mp3", copied, StringComparison.Ordinal);
            var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName() };
            using (File.OpenHandle(paths[0], options: FileOptions.DeleteOnClose))
            using (File.OpenHandle(paths[1], options: FileOptions.DeleteOnClose))
            {
                saved = RecordingResult.CombineParts([.. paths.Select(name => new RecordingResult(name, 100, null, true))], null);
                timer.Pulse();
                window.UpdateLayout();
                list.SelectedIndex = 1;
                PressShortcut(list, Key.C);
                Assert.Equal([paths[1]], filesCopied!.GetFileDropList().Cast<string>());
                list.SelectedItems.Add(list.Items[0]);
                PressShortcut(list, Key.C);
                Assert.Equal(paths, filesCopied!.GetFileDropList().Cast<string>());
                window.CopyAll.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(paths, filesCopied!.GetFileDropList().Cast<string>());
            }
            clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            timer.Pulse();
            window.UpdateLayout();
            Assert.Equal(RecorderState.Ready, model.Display.State);
            Assert.Equal("00:00:00", model.Display.Elapsed);
            Assert.Empty(model.FileActionStatus);
            Assert.Empty(model.Display.Files);
            Assert.False(list.IsVisible);
            Assert.False(resultArea.IsVisible);
            Assert.False(clear.IsVisible);
            Assert.True(model.CanStart);
            Assert.True(modes.IsVisible);
            Assert.False(window.SettingsButton.IsVisible);
            await SaveSettingsScreenshotAsync(window, "ready", cancellationToken);
            PressShortcut(window.FolderField, Key.C, handled: false);
            PressShortcut(window.FolderField, Key.R, handled: false);
            model.Folder = "meetings";
            Assert.False(window.StartButton.IsEnabled);
            Assert.Equal("Choose a recording folder", model.Display.Status);
            Assert.False(string.IsNullOrEmpty(model.FolderHint));
            SaveScreenshot(window, "folder-error");
            model.Folder = @"C:\Recordings";
            Assert.Equal("Ready", model.Display.Status);

            saved = single;
            state = RecorderState.Saved;
            model.Layout = RecordingLayout.QuarterHourParts;
            timer.Pulse();
            Assert.True(window.SingleFileHandle.IsVisible && window.SingleFileHandle.IsEnabled);
            Assert.False(window.AllPartsHandle.IsVisible);
            SelectFileAction(window.SingleOptions, "Copy path");
            Assert.Equal(single.Path!.Value, copied);
            SelectFileAction(window.SingleOptions, "Copy file link");
            copied.Should().Be("file:///C:/Team%20meetings%20%231/Meeting-2026-11-21_10-00-00.mp3");
            model.FileActionStatus.Should().Be("Link copied.");
            window.SettingsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
            Assert.True(format.IsVisible);
            format.SelectedValue = RecordingFileFormat.Wav;
            Assert.Equal(RecordingFileFormat.Wav, model.Format);
            var outputSelector = Descendants(window).OfType<ComboBox>().Single(c => c.ItemsSource == model.Outputs);
            outputSelector.IsDropDownOpen = true;
            outputSelector.UpdateLayout();
            outputSelector.ItemContainerGenerator.ContainerFromIndex(1).Should().BeOfType<ComboBoxItem>();
            outputSelector.SelectedIndex = 1;
            outputSelector.IsDropDownOpen = false;
            model.Output.Should().Be(alternate);
            await CheckSoundDialogAsync(window, FindButton("Check sound"), soundCheck, cancellationToken);
            Assert.Equal(@"C:\Logs", folders.Path);
            FindButton("Browse…").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            FindButton("Select folder").IsVisible.Should().BeTrue();
            var path = (TextBox)window.FindName("BrowserPath");
            path.Text = @"C:\Recordings\Team’s meetings";
            FindButton("Select folder").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            model.Folder.Should().Be(path.Text);
            recorder.Setup(r => r.StartAsync(new RecordingSettings("mic", "alt", model.Folder, RecordingMode.Meeting,
                RecordingLayout.QuarterHourParts, RecordingFileFormat.Wav, smartSplit: true), It.Is<CancellationToken>(t => t.CanBeCanceled)))
                .Callback(() => state = RecorderState.Recording).Returns(Task.CompletedTask);
            recorder.Setup(r => r.PauseAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => state = RecorderState.Paused)
                .Returns(Task.CompletedTask);
            recorder.Setup(r => r.ResumeAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => state = RecorderState.Recording)
                .Returns(Task.CompletedTask);
            Assert.True(model.Display.CanClear);
            window.UpdateLayout();
            var startButton = window.StartButton;
            var center = startButton.TranslatePoint(new Point(startButton.ActualWidth / 2, startButton.ActualHeight / 2), window);
            PressShortcut(startButton, Key.R);
            Assert.False(clear.IsVisible);
            window.Title.Should().Contain("Recording");
            Assert.False(format.IsEnabled);
            Assert.False(selector.IsEnabled);
            Assert.False(smart.IsEnabled);
            window.UpdateLayout();
            var afterStart = (DependencyObject)window.InputHitTest(center);
            Assert.True(window.PauseButton.IsAncestorOf(afterStart));
            Assert.False(window.FinishButton.IsAncestorOf(afterStart));
            var meterPhase = 0;
            recorder.SetupGet(r => r.Levels).Returns(() => new Levels(
                (float)(0.002 + (0.25 * Math.Pow(Math.Sin(meterPhase * 0.41), 6))), 0.002f));
            for (; meterPhase < 59; meterPhase++)
            {
                timer.Pulse();
            }
            recorder.SetupGet(r => r.Levels).Returns(new Levels(0.14f, 0.25f));
            timer.Pulse();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(defaultHeight, window.Height);
            SaveScreenshot(window, "recording");
            recorder.Setup(r => r.SetMuted(true, false));
            recorder.Setup(r => r.SetMuted(true, true));
            recorder.Setup(r => r.SetMuted(false, true));
            recorder.Setup(r => r.SetMuted(false, false));
            model.MicrophoneMuted = true;
            Assert.Equal("Muted", model.Display.MicrophoneSignal);
            Assert.Equal(0, model.Display.MicrophoneLevel);
            Assert.True(model.Display.ComputerLevel > 0);
            model.OutputMuted = true;
            Assert.True(model.Display.IsWarning);
            Assert.Contains("Muted", model.Display.Status, StringComparison.Ordinal);
            recorder.Verify(r => r.SetMuted(true, true), Times.Once);
            model.MicrophoneMuted = false;
            model.OutputMuted = false;
            Assert.False(model.Display.IsWarning);
            Assert.Equal(SystemParameters.ClientAreaAnimation, model.History.Any(level => level > 0));
            recorder.SetupGet(r => r.Elapsed).Returns(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(42));
            timer.Pulse();
            Assert.Contains("Waiting for a pause", model.Display.SessionProgress, StringComparison.Ordinal);
            SaveScreenshot(window, "smart-split");
            recorder.SetupGet(r => r.Elapsed).Returns(TimeSpan.FromSeconds(38));
            var recordingLogo = model.Display.IconPath;
            Assert.NotEqual(idleLogo, recordingLogo);
            Assert.Equal("SoundSeal · Recording", tray.Status);
            Assert.True(cup.IsVisible && bars.IsVisible && !pause.IsVisible);
            var activeHeight = centerBar.Height;
            recorder.SetupGet(r => r.Levels).Returns(default(Levels));
            timer.Pulse();
            Assert.Equal(SystemParameters.ClientAreaAnimation, centerBar.Height < activeHeight);
            recorder.SetupGet(r => r.Elapsed).Returns(TimeSpan.FromSeconds(53));
            timer.Pulse();
            Assert.Equal("SoundSeal · Recording · No signal", tray.Status);
            for (var i = 0; i < model.History.Length; i++)
            {
                timer.Pulse();
            }
            Assert.All(model.History, level => Assert.Equal(0, level));
            SaveScreenshot(window, "no-signal");
            recorder.SetupGet(r => r.Elapsed).Returns(() => state is RecorderState.Recording or RecorderState.Paused
                ? TimeSpan.FromSeconds(54) : TimeSpan.Zero);
            recorder.SetupGet(r => r.Levels).Returns(new Levels(0.14f, 0.25f));
            for (var i = 0; i < model.History.Length; i++)
            {
                timer.Pulse();
            }
            Assert.Equal(activeHeight, centerBar.Height);
            Assert.Equal("SoundSeal · Recording", tray.Status);
            var recordingIcon = window.Icon;
            Assert.NotNull(recordingIcon);
            Assert.NotSame(readyIcon, recordingIcon);
            Assert.True(FindButton("Finish & save").IsVisible);
            Assert.False(FindButton("Start recording").IsVisible);
            model.FileActionStatus.Should().BeEmpty();
            copy.IsVisible.Should().BeFalse();
            FindButton("Pause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(cup.IsVisible && !bars.IsVisible && pause.IsVisible);
            Assert.False(centerBar.HasAnimatedProperties);
            Assert.NotNull(window.Icon);
            Assert.NotSame(recordingIcon, window.Icon);
            Assert.Equal("SoundSeal · Paused", tray.Status);
            Assert.NotEqual(recordingLogo, model.Display.IconPath);
            Assert.NotEqual(idleLogo, model.Display.IconPath);
            var history = model.History;
            timer.Pulse();
            Assert.Same(history, model.History);
            SaveScreenshot(window, "paused");
            FindButton("Resume").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(recordingLogo, model.Display.IconPath);
            Assert.True(bars.IsVisible && !pause.IsVisible);
            model.Display.CanPause.Should().BeTrue();
            window.Close();
            FindButton("Finish and exit").IsVisible.Should().BeTrue();
            FindButton("Return to recorder").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            recorder.Setup(r => r.FinishAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => state = RecorderState.Error)
                .Returns(Task.CompletedTask);
            window.Close();
            FindButton("Finish and exit").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.IsVisible.Should().BeTrue();
            model.Display.Status.Should().Be("Error");
            Assert.Equal(idleLogo, model.Display.IconPath);
            Assert.Equal("SoundSeal · Error", tray.Status);
            Assert.False(cup.IsVisible);
            recorder.Setup(r => r.FinishAsync(It.Is<CancellationToken>(t => t.CanBeCanceled))).Callback(() => state = RecorderState.Saved)
                .Returns(Task.CompletedTask);
            FindButton("Start recording").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            FindButton("Pause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.Close();
            FindButton("Finish and exit").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.IsVisible.Should().BeFalse();
        }
        finally
        {
            state = RecorderState.Ready;
            timer.Pulse();
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    private static async Task CheckSoundDialogAsync(MainWindow window, Button open, Mock<ISoundCheck> check,
        CancellationToken cancellationToken)
    {
        var sample = new byte[] { 1, 2 };
        var captured = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        check.Setup(c => c.CaptureAsync(new EndpointId("mic"), new EndpointId("alt"), It.IsAny<IProgress<Levels>>(),
            It.IsAny<CancellationToken>())).Returns((EndpointId? _, EndpointId? _, IProgress<Levels> progress, CancellationToken _) =>
            {
                progress.Report(new Levels(0.1f, 0.2f));
                return captured.Task;
            });
        check.Setup(c => c.PlayAsync(new EndpointId("alt"), sample, It.IsAny<CancellationToken>()))
            .Returns((EndpointId? _, byte[] _, CancellationToken token) => Task.Delay(Timeout.InfiniteTimeSpan, token));
        var modal = window.Dispatcher.InvokeAsync(() => open.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var dialog = Assert.IsType<SoundCheckDialog>(Assert.Single(window.OwnedWindows.Cast<Window>()));
        try
        {
            Assert.Contains("Speakers (USB Audio)", dialog.OutputName.Text, StringComparison.Ordinal);
            PressLogShortcut(dialog.CaptureButton);
            dialog.CaptureButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("Signal detected", dialog.MicrophoneSignal.Text);
            Assert.Contains("Checking sound", dialog.Status.Text, StringComparison.Ordinal);
            Assert.False(dialog.ListenButton.IsEnabled);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.ListenButton.IsEnabledChanged += (_, change) =>
            {
                if (change.NewValue is true)
                {
                    ready.TrySetResult();
                }
            };
            captured.SetResult(sample);
            await ready.Task.WaitAsync(cancellationToken);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(dialog.ListenButton.IsEnabled);
            Assert.True(dialog.ListenButton.IsDefault);
            Assert.False(dialog.CaptureButton.IsDefault);
            Assert.Equal("All selected sources have a signal.", dialog.Instructions.Text);
            SaveScreenshot(dialog, "sound-check");
            dialog.ListenButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.False(dialog.CaptureButton.IsEnabled);
        }
        finally
        {
            captured.TrySetResult(sample);
            dialog.Close();
        }
        await modal.Task.WaitAsync(cancellationToken);
        check.VerifyAll();
    }

    private static void SelectFileAction(Button button, string name)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var menu = button.ContextMenu;
        Assert.True(menu.IsOpen);
        var action = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, name));
        action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
    }

    private static Button? FindVisualButton(DependencyObject root)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is Button button)
            {
                return button;
            }

            if (FindVisualButton(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        foreach (var element in LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>())
        {
            yield return element;
            foreach (var child in Descendants(element))
            {
                yield return child;
            }
        }
    }

    private static RecorderSnapshot TestSnapshot(RecorderState state, RecordingResult? saved = null) =>
        state switch
        {
            RecorderState.Recording => new(state, started: 0),
            RecorderState.Saved => new(state, result: saved ?? new(@"C:\Recordings\meeting.wav", 0, null, true)),
            RecorderState.Error => new(state, result: new(null, 0, "Device disconnected.", false)),
            RecorderState.Ready or RecorderState.Starting or RecorderState.Pausing
                or RecorderState.Paused or RecorderState.Resuming or RecorderState.Saving => new(state),
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        };

    private static Mock<IRecorder> ReadyRecorder()
    {
        var recorder = new Mock<IRecorder>(MockBehavior.Strict);
        recorder.SetupGet(r => r.Snapshot).Returns(new RecorderSnapshot(RecorderState.Ready));
        recorder.SetupGet(r => r.CurrentPart).Returns(new ActivePart(1, 0));
        recorder.SetupGet(r => r.Elapsed).Returns(TimeSpan.Zero);
        recorder.SetupGet(r => r.Levels).Returns(default(Levels));
        return recorder;
    }

    private sealed class TestLauncher : IFolderLauncher
    {
        internal string? Path { get; private set; }
        internal bool Unavailable { get; set; }

        public void OpenDestination(RecordingFolder folder) => Path = folder.Value;

        public void Open(RecordingFile file)
        {
            Path = file.Value;
            if (Unavailable)
            {
                throw new RecordingException("The recording folder is no longer available.");
            }
        }
    }

    private sealed class TestTimer : IUiTimer
    {
        public event EventHandler? Tick;
        public void StartTicks() { }
        public void StopTicks() { }
        internal void Pulse() => Tick?.Invoke(this, EventArgs.Empty);
    }
}
