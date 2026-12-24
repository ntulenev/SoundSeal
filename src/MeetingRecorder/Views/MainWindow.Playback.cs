using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

using MeetingRecorder.ViewModels;

namespace MeetingRecorder.Views;

/// <summary>Plays only explicitly selected files from the last recording.</summary>
public partial class MainWindow
{
    private void OnPlayFile(object sender, RoutedEventArgs e)
    {
        if (!_model.ShowResults || FileFor(sender) is not { } file || !_model.Display.Files.Contains(file))
        {
            return;
        }

        StopPlayback();
        var player = new MediaPlayer();
        _player = player;
        player.MediaOpened += OnMediaOpened;
        player.MediaFailed += OnPlaybackFailed;
        player.MediaEnded += OnPlaybackEnded;
        NowPlaying.Text = file.Name;
        PlayerStrip.Visibility = Visibility.Visible;
        _model.ShowFileNotice(string.Empty);
        try
        {
            player.Open(new Uri(Path.GetFullPath(file.Value), UriKind.Absolute));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException or UriFormatException)
        {
            PlaybackFailure();
        }
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        if (sender != _player || _player is null)
        {
            return;
        }

        Seek.Maximum = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        Seek.IsEnabled = Seek.Maximum > 0;
        _playbackTimer.Tick += UpdatePlayback;
        _playbackTimer.Start();
        PlayPause.IsEnabled = true;
        SetPlaying(true);
    }

    private void UpdatePlayback(object? sender, EventArgs e)
    {
        if (_player is null)
        {
            return;
        }

        _updatingSeek = true;
        Seek.Value = _player.Position.TotalSeconds;
        PlaybackTime.Text = RecorderDisplay.PartClock(_player.Position);
        _updatingSeek = false;
    }

    private void OnSeek(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updatingSeek && _player is not null && Seek.IsEnabled)
        {
            _player.Position = TimeSpan.FromSeconds(e.NewValue);
        }
    }

    private void OnPlayPause(object sender, RoutedEventArgs e) => SetPlaying(!_playing);

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        PlayPause.Tag = playing ? PAUSE_ICON : PLAY_ICON;
        PlayPause.ToolTip = playing ? "Pause playback" : "Resume playback";
        if (playing)
        {
            _player?.Play();
        }
        else
        {
            _player?.Pause();
        }
    }

    private void OnPlaybackFailed(object? sender, ExceptionEventArgs e)
    {
        if (sender == _player)
        {
            PlaybackFailure();
        }
    }

    private void PlaybackFailure()
    {
        StopPlayback();
        _model.ShowFileNotice("Cannot play this recording. Check the file and audio output.");
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        if (sender == _player)
        {
            StopPlayback();
        }
    }

    private void OnStopPlayback(object sender, RoutedEventArgs e) => StopPlayback();

    private void StopPlayback()
    {
        if (_player is not { } player)
        {
            return;
        }

        _player = null;
        _playing = false;
        _playbackTimer.Stop();
        _playbackTimer.Tick -= UpdatePlayback;
        player.MediaOpened -= OnMediaOpened;
        player.MediaFailed -= OnPlaybackFailed;
        player.MediaEnded -= OnPlaybackEnded;
        player.Close();
        PlayerStrip.Visibility = Visibility.Collapsed;
        PlayPause.IsEnabled = false;
        Seek.IsEnabled = false;
        Seek.Value = 0;
        PlaybackTime.Text = "00:00";
    }

    private const int PLAYBACK_REFRESH_MS = 200;
    private const string PAUSE_ICON = "\uE769";
    private const string PLAY_ICON = "\uE768";
    private readonly DispatcherTimer _playbackTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(PLAYBACK_REFRESH_MS)
    };
    private MediaPlayer? _player;
    private bool _updatingSeek;
    private bool _playing;
}
