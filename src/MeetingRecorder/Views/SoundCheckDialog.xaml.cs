using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;
using MeetingRecorder.ViewModels;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Views;

/// <summary>
/// Owns a short audio check and releases the devices before returning to the recorder.
/// </summary>
internal partial class SoundCheckDialog : Window
{
    /// <summary>Binds the selected endpoints and audio check to the dialog.</summary>
    /// <param name="check">Runs the audio sample capture and playback.</param>
    /// <param name="microphone">The selected microphone, or null if omitted.</param>
    /// <param name="output">The selected loopback endpoint, or null if omitted.</param>
    /// <param name="logger">The logger for failures reported by this component.</param>
    internal SoundCheckDialog(ISoundCheck check, Endpoint? microphone, Endpoint? output, ILogger<SoundCheckDialog> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _check = check;
        _logger = logger;
        _microphone = microphone?.Id;
        _output = output?.Id;
        MicrophonePanel.Visibility = microphone is null ? Visibility.Collapsed : Visibility.Visible;
        OutputPanel.Visibility = output is null ? Visibility.Collapsed : Visibility.Visible;
        MicrophoneName.Text = microphone?.Name.Value;
        OutputName.Text = output?.Name.Value;
        Instructions.Text = (output is null ? "" : "A short tone will play on the selected output. ")
            + (microphone is null ? "The check captures five seconds of computer audio." : "Speak for five seconds after starting the check.");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_operation is not null)
        {
            e.Cancel = true;
            _closing = true;
            _operation.Cancel();
        }
        base.OnClosing(e);
    }

    private async void OnCheckAsync(object sender, RoutedEventArgs e) => await RunAsync(listen: false);

    private async void OnListenAsync(object sender, RoutedEventArgs e) => await RunAsync(listen: true);

    private async Task RunAsync(bool listen)
    {
        if (_operation is not null)
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        using var scope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["Operation"] = listen ? "SoundCheckPlayback" : "SoundCheckCapture",
            ["MicrophoneId"] = _microphone?.Value,
            ["OutputId"] = _output?.Value
        });
        _operation = operation;
        CaptureButton.IsEnabled = ListenButton.IsEnabled = false;
        try
        {
            if (listen && _sample is not null)
            {
                Status.Text = "Playing the sample…";
                await _check.PlayAsync(_output, _sample, operation.Token);
                Status.Text = "Playback finished.";
            }
            else
            {
                _sample = null;
                Instructions.Text = _microphone is null ? "Checking computer audio…" : "Speak into your microphone now.";
                UpdatePeaks(default);
                var progress = new Progress<Levels>(levels =>
                {
                    if (_operation == operation)
                    {
                        UpdatePeaks(levels);
                    }
                });
                _sample = await CaptureSampleAsync(progress, operation.Token);
                ShowResult();
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            // Closing waits for capture or playback to release the device.
        }
        catch (RecordingException ex)
        {
            LogCheckFailure(_logger, ex);
            Instructions.Text = "Check your devices and try again.";
            Status.Text = ex.Message;
        }
        finally
        {
            _operation = null;
            if (_closing)
            {
                Close();
            }
            else
            {
                CaptureButton.Content = "Check again";
                CaptureButton.IsEnabled = true;
                ListenButton.IsEnabled = _sample is not null;
                CaptureButton.IsDefault = _sample is null;
                ListenButton.IsDefault = _sample is not null;
                const string primaryActionStyle = "Primary";
                CaptureButton.SetResourceReference(StyleProperty, _sample is null ? primaryActionStyle : typeof(Button));
                ListenButton.SetResourceReference(StyleProperty, _sample is null ? typeof(Button) : primaryActionStyle);
            }
        }
    }

    [LoggerMessage(1, LogLevel.Error, "Sound check failed.")]
    private static partial void LogCheckFailure(ILogger logger, Exception exception);

    private async Task<byte[]> CaptureSampleAsync(IProgress<Levels> progress, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        var countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void UpdateCountdown(object? sender, EventArgs e)
        {
            var remaining = RecordingFormat.SoundCheckSeconds - (int)elapsed.Elapsed.TotalSeconds;
            Status.Text = remaining > 0 ? $"Checking sound… {remaining} s" : "Finishing check…";
        }

        countdown.Tick += UpdateCountdown;
        UpdateCountdown(null, EventArgs.Empty);
        countdown.Start();
        try
        {
            return await _check.CaptureAsync(_microphone, _output, progress, cancellationToken);
        }
        finally
        {
            countdown.Stop();
            countdown.Tick -= UpdateCountdown;
        }
    }

    private void ShowResult()
    {
        var missingMic = _microphone is not null && !RecorderDisplay.HasSignal(_peaks.Microphone.Value);
        var missingOutput = _output is not null && !RecorderDisplay.HasSignal(_peaks.Computer.Value);
        Instructions.Text = missingMic || missingOutput ? "Some audio was missing." : "All selected sources have a signal.";
        Status.Text = (missingMic, missingOutput) switch
        {
            (true, true) => "Check both devices and try again.",
            (true, false) => "Check your microphone selection and mute button, then try again.",
            (false, true) => "Check your playback device and volume, then try again.",
            _ => "Listen to the sample to verify the sound."
        };
    }

    private void UpdatePeaks(Levels levels)
    {
        _peaks = levels;
        ShowPeak(MicrophonePeak, MicrophoneSignal, levels.Microphone.Value);
        ShowPeak(OutputPeak, OutputSignal, levels.Computer.Value);
    }

    private static void ShowPeak(ProgressBar meter, TextBlock signal, float peak)
    {
        meter.Value = RecorderDisplay.ScalePeak(peak);
        signal.Text = RecorderDisplay.DescribePeak(peak);
    }

    private readonly ISoundCheck _check;
    private readonly ILogger<SoundCheckDialog> _logger;
    private readonly EndpointId? _microphone;
    private readonly EndpointId? _output;
    private Levels _peaks;
    private CancellationTokenSource? _operation;
    private byte[]? _sample;
    private bool _closing;
}
