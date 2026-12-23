using System.ComponentModel;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;

using MeetingRecorder.ViewModels;
using MeetingRecorder.Views;

namespace MeetingRecorder.Platform;

/// <summary>Reflects capture status in the Windows notification area.</summary>
internal sealed class RecorderTray : IDisposable
{
    /// <summary>Connects the tray icon to the single recorder window.</summary>
    /// <param name="window">Window to activate when the user clicks the icon.</param>
    /// <param name="model">Source of recording status changes.</param>
    public RecorderTray(MainWindow window, RecorderViewModel model)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(model);
        _window = window;
        _model = model;
        UpdateStatus();
        _model.PropertyChanged += OnDisplayChanged;
        _notification.MouseClick += OnMouseClick;
    }

    /// <summary>Status text shown on hover, including recovery and saving.</summary>
    internal string Status => _notification.Text;

    /// <summary>Shows the icon once the main window has opened.</summary>
    internal void Show() => _notification.Visible = true;

    /// <summary>Restores the recorder or focuses its active sound check.</summary>
    internal void ActivateRecorder()
    {
        if (_window.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(_window);
        }

        var dialog = _window.OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
        _ = (dialog ?? _window).Activate();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _model.PropertyChanged -= OnDisplayChanged;
        _notification.MouseClick -= OnMouseClick;
        _notification.Dispose();
        _icon?.Dispose();
    }

    private void OnDisplayChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecorderViewModel.Display))
        {
            UpdateStatus();
        }
    }

    private void UpdateStatus()
    {
        var display = _model.Display;
        if (display.Status == _status)
        {
            return;
        }

        _status = display.Status;
        _notification.Text = $"SoundSeal · {_status}";
        if (display.IconPath != _iconPath)
        {
            var uri = new Uri(display.IconPath, UriKind.Relative);
            using var stream = System.Windows.Application.GetResourceStream(uri).Stream;
            var next = new Icon(stream, SystemInformation.SmallIconSize);
            _notification.Icon = next;
            _icon?.Dispose();
            _icon = next;
            _iconPath = display.IconPath;
        }
    }

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ActivateRecorder();
        }
    }

    private readonly MainWindow _window;
    private readonly RecorderViewModel _model;
    private readonly NotifyIcon _notification = new();
    private Icon? _icon;
    private string? _iconPath;
    private string? _status;
}
