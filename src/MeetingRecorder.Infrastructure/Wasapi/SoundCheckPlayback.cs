using MeetingRecorder.Domain;

using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingRecorder.Infrastructure.Wasapi;

/// <summary>
/// Routes the reference tone and captured mix to the intended Windows render endpoint.
/// </summary>
internal static class SoundCheckPlayback
{
    internal static Task ToneAsync(EndpointId output, CancellationToken cancellationToken)
    {
        var tone = new SignalGenerator(RecordingFormat.SampleRate, RecordingFormat.ChannelCount)
        {
            Type = SignalGeneratorType.Sin,
            Frequency = REFERENCE_TONE_FREQUENCY_HZ,
            Gain = REFERENCE_TONE_GAIN
        };
        return PlayAsync(output, tone.Take(_referenceToneDuration).ToWaveProvider(), cancellationToken);
    }

    internal static async Task SampleAsync(EndpointId? output, byte[] sample, CancellationToken cancellationToken)
    {
        using var wave = new RawSourceWaveStream(sample, 0, sample.Length, new WaveFormat(RecordingFormat.SampleRate, RecordingFormat.BitsPerSample, RecordingFormat.ChannelCount));
        await PlayAsync(output, wave, cancellationToken).ConfigureAwait(false);
    }

    private static Task PlayAsync(EndpointId? output, IWaveProvider source, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            try
            {
                using var devices = new MMDeviceEnumerator();
                using var device = output is null ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                    : devices.GetDevice(output.Value);
                using var player = new WasapiOut(device, AudioClientShareMode.Shared, true, PLAYBACK_LATENCY_MILLISECONDS);
                var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
                player.PlaybackStopped += (sender, e) => stopped.TrySetResult(e.Exception);
                player.Init(source);
                cancellationToken.ThrowIfCancellationRequested();
                player.Play();
                try
                {
                    var error = await stopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (error is not null)
                    {
                        throw new RecordingException("Playback failed. Check the output device.", error);
                    }
                }
                finally
                {
                    player.Stop();
                }
            }
            catch (Exception ex) when (ex is not RecordingException && DeviceErrors.IsDeviceError(ex))
            {
                throw DeviceErrors.Translate(true, ex);
            }
        }, cancellationToken);

    private const int REFERENCE_TONE_FREQUENCY_HZ = 440;
    private const double REFERENCE_TONE_GAIN = 0.15;
    private const int PLAYBACK_LATENCY_MILLISECONDS = 100;
    private static readonly TimeSpan _referenceToneDuration = TimeSpan.FromMilliseconds(500);
}
