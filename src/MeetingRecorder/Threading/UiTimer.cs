using System.Windows.Threading;

using MeetingRecorder.Abstractions;

namespace MeetingRecorder.Threading;

/// <summary>Raises recording display updates on the WPF dispatcher.</summary>
internal sealed class UiTimer : IUiTimer
{
    /// <inheritdoc/>
    public event EventHandler? Tick {
        add => _timer.Tick += value;
        remove => _timer.Tick -= value;
    }

    /// <inheritdoc/>
    public void StartTicks() => _timer.Start();

    /// <inheritdoc/>
    public void StopTicks() => _timer.Stop();

    private const int REFRESH_INTERVAL_MILLISECONDS = 100;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(REFRESH_INTERVAL_MILLISECONDS)
    };
}
