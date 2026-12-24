using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Domain;
using MeetingRecorder.Platform;
using MeetingRecorder.ViewModels;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.Views;

/// <summary>Hosts the recorder and its English folder and close interactions.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001",
    Justification = "WPF owns the window and releases the token source in OnClosed.")]
public partial class MainWindow : Window
{
    /// <summary>Binds the recorder and folder chooser to their views.</summary>
    /// <param name="model">The recorder state and commands bound to the window.</param>
    /// <param name="browser">The state and commands bound to the folder chooser.</param>
    /// <param name="soundCheck">The service that captures and plays test audio.</param>
    /// <param name="logFolder">The directory used by the file error log.</param>
    /// <param name="soundCheckLogger">
    /// The logger passed to each sound-check dialog.
    /// </param>
    /// <param name="preferences">Window appearance and setup preferences.</param>
    internal MainWindow(RecorderViewModel model, FolderBrowserViewModel browser, ISoundCheck soundCheck,
        RecordingFolder logFolder, ILogger<SoundCheckDialog> soundCheckLogger, RecorderPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(soundCheck);
        ArgumentNullException.ThrowIfNull(soundCheckLogger);
        ArgumentNullException.ThrowIfNull(preferences);
        _preferences = preferences;
        _soundCheck = soundCheck;
        _soundCheckLogger = soundCheckLogger;
        _model = model;
        _browser = browser;
        _logFolder = logFolder;
        InitializeComponent();
        _lightPalette = (ResourceDictionary)System.Windows.Application.LoadComponent(
            new Uri("/SoundSeal;component/Themes/Light.xaml", UriKind.Relative));
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        const char buildMetadataSeparator = '+';
        VersionLabel.Text = $"Version {version.Split(buildMetadataSeparator)[0]}";
        DataContext = model;
        FolderPanel.DataContext = browser;
        model.SettingsExpanded = preferences.Expanded;
        MicaToggle.IsEnabled = WindowBackdrop.Supported;
        MicaToggle.IsChecked = preferences.Backdrop && MicaToggle.IsEnabled;
        ThemeSelector.SelectedIndex = preferences.Theme;
        Activated += OnActivated;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // Shrink only an auto-expanded window. Keep the user's larger view intact.
        if (e.Property == MinHeightProperty && IsLoaded && _fullBounds is null
            && WindowState == WindowState.Normal && MinHeight > 0
            && (double)e.OldValue > MinHeight && Height <= (double)e.OldValue)
        {
            Height = MinHeight;
        }
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        StopPlayback();
        _model.PropertyChanged -= OnCompactRecorderChanged;
        _preferences.Expanded = _model.SettingsExpanded;
        Activated -= OnActivated;
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyAppearance();
        RunAsync(_model.InitializeAsync, _lifetime.Token);
    }

    private void OnAppearance(object sender, RoutedEventArgs e)
    {
        if (ThemeSelector.SelectedIndex < 0)
        {
            return;
        }

        _preferences.Theme = ThemeSelector.SelectedIndex;
        _preferences.Backdrop = MicaToggle.IsChecked == true;
        ApplyAppearance();
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        if (_preferences.IsLight() != _light)
        {
            ApplyAppearance();
        }
    }

    private void ApplyAppearance()
    {
        var light = _preferences.IsLight();
        if (light != _light)
        {
            if (light)
            {
                Resources.MergedDictionaries.Add(_lightPalette);
            }
            else
            {
                _ = Resources.MergedDictionaries.Remove(_lightPalette);
            }
            _light = light;
        }

        if (IsLoaded)
        {
            WindowBackdrop.Apply(this, CanvasRoot, _preferences.Backdrop, light);
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) =>
        RunAsync(_model.RefreshDevicesAsync, _lifetime.Token);

    private void OnCheckSound(object sender, RoutedEventArgs e)
    {
        if (_model.CanCheckSound)
        {
            var dialog = new SoundCheckDialog(_soundCheck, _model.UsesMicrophone ? _model.Microphone : null,
                _model.UsesOutput ? _model.Output : null, _soundCheckLogger)
            {
                Owner = this
            };
            if (_light)
            {
                dialog.Resources.MergedDictionaries.Add(_lightPalette);
            }
            dialog.PreviewKeyDown += OnKeyDown;
            _ = dialog.ShowDialog();
        }
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        _model.ToggleSettings();
    }

    private void OnTransportDown(object sender, MouseButtonEventArgs e)
    {
        // The second press may land on a different button after the layout changes.
        if (e.ClickCount > 1)
        {
            e.Handled = true;
        }
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        RunAsync(_model.StartAsync, _lifetime.Token);
    }

    private void OnPause(object sender, RoutedEventArgs e) =>
        RunAsync(_model.TogglePauseAsync, _lifetime.Token);

    private void OnFinish(object sender, RoutedEventArgs e)
    {
        RunAsync(_model.FinishAsync, _lifetime.Token);
        RestoreFullView();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        RunAsync(_model.ClearAsync, _lifetime.Token);
    }

    private void OnCompactView(object sender, RoutedEventArgs e)
    {
        SetCompactDetails(false);
        var anchor = CompactButton.PointToScreen(new Point(CompactButton.ActualWidth, 0));
        var position = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(anchor);
        _fullWindowState = WindowState;
        _fullBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        WindowState = WindowState.Normal;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = MinHeight = 0;
        Width = CompactSurface.Width;
        Height = CompactSurface.Height;
        Left = position.X - Width;
        Top = position.Y;
        RecorderSurface.Visibility = Visibility.Collapsed;
        CompactSurface.Visibility = Visibility.Visible;
        Topmost = true;
        _model.PropertyChanged += OnCompactRecorderChanged;
        _ = FullViewButton.Focus();
    }

    private void OnCompactEnter(object sender, MouseEventArgs e) => SetCompactDetails(true);

    private void OnCompactLeave(object sender, MouseEventArgs e) => SetCompactDetails(false);

    internal void SetCompactDetails(bool expanded)
    {
        CompactDetails.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        CompactSurface.Height = expanded ? COMPACT_EXPANDED_HEIGHT : COMPACT_HEIGHT;
        if (_fullBounds.HasValue && CompactSurface.IsVisible)
        {
            Height = CompactSurface.Height;
        }
    }

    private void OnFullView(object sender, RoutedEventArgs e) => RestoreFullView();

    private void OnCompactRecorderChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecorderViewModel.Display) && _model.Display.State is RecorderState.Error or RecorderState.Saved)
        {
            RestoreFullView();
        }
    }

    private void RestoreFullView()
    {
        if (_fullBounds is not { } bounds)
        {
            return;
        }

        _fullBounds = null;
        _model.PropertyChanged -= OnCompactRecorderChanged;
        Topmost = false;
        CompactSurface.Visibility = Visibility.Collapsed;
        RecorderSurface.Visibility = Visibility.Visible;
        ClearValue(MinWidthProperty);
        ClearValue(MinHeightProperty);
        ClearValue(ResizeModeProperty);
        Width = bounds.Width;
        Height = bounds.Height;
        Left = bounds.Left;
        Top = bounds.Top;
        WindowState = _fullWindowState;
        _ = CompactButton.Focus();
    }

    private static async void RunAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await action(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the window cancels pending UI work.
        }
    }

    private void OnOpen(object sender, RoutedEventArgs e) => _model.OpenFolder();

    private void OnFileDragDown(object sender, MouseButtonEventArgs e)
    {
        var handle = (FrameworkElement)sender;
        if (handle.DataContext is SavedPart part)
        {
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
            {
                return;
            }
            if (!SavedParts.SelectedItems.Contains(part))
            {
                SavedParts.SelectedItem = part;
            }
            _ = SavedParts.Focus();
        }
        _dragOrigin = e.GetPosition(handle);
        e.Handled = handle.CaptureMouse();
    }

    private void OnFileDragUp(object sender, MouseButtonEventArgs e)
    {
        var handle = (FrameworkElement)sender;
        if (handle.IsMouseCaptured)
        {
            handle.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void OnFileDragMove(object sender, MouseEventArgs e)
    {
        var handle = (FrameworkElement)sender;
        if (!handle.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var offset = e.GetPosition(handle) - _dragOrigin;
        if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        handle.ReleaseMouseCapture();
        var payload = handle.DataContext is SavedPart && SavedParts.SelectedItems.Count > 1
            ? _model.SelectionData(SelectedFiles())
            : _model.CreateDragData((handle.DataContext as SavedPart)?.File);
        if (payload is { } data)
        {
            _ = DragDrop.DoDragDrop(handle, data, DragDropEffects.Copy);
        }
        e.Handled = true;
    }

    private void OnCopyAll(object sender, RoutedEventArgs e) => _model.CopyFiles(null);

    private RecordingFile? FileFor(object sender)
    {
        if (sender is FrameworkElement { DataContext: SavedPart part })
        {
            SavedParts.SelectedItem = part;
            return part.File;
        }
        return _model.Display is { ShowSingleFile: true, CanCopyLink: true } result ? result.File : null;
    }

    private void OnCopyFile(object sender, RoutedEventArgs e)
    {
        if (FileFor(sender) is { } file)
        {
            _model.CopyFiles(file);
        }
    }

    private void OnCopyLink(object sender, RoutedEventArgs e)
    {
        if (FileFor(sender) is { } file)
        {
            _model.CopyRecordingLink(file);
        }
    }

    private void OnCopyPath(object sender, RoutedEventArgs e)
    {
        if (FileFor(sender) is { } file)
        {
            _model.CopyPath(file);
        }
    }

    private void OnFileOptions(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = button.ContextMenu;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void OnFileMenuOpened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        var button = (Button)menu.PlacementTarget;
        menu.DataContext = button.DataContext;
        ((MenuItem)menu.Items[0]).Header = FileFor(button)?.Name;
    }

    private void OnFileMenuClosed(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.ClearValue(ContextMenu.PlacementTargetProperty);
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_renaming)
        {
            e.Cancel = true;
            return;
        }
        if (_model.Display.CanEdit)
        {
            return;
        }

        e.Cancel = true;
        if (!_finishingExit && _model.Display.CanFinish)
        {
            RestoreFullView();
            ShowPanel(folder: false);
            _ = ReturnButton.Focus();
        }
    }

    private void OnExit(object sender, RoutedEventArgs e) => RunAsync(FinishAndExitAsync, _lifetime.Token);

    private async Task FinishAndExitAsync(CancellationToken cancellationToken)
    {
        if (_finishingExit)
        {
            return;
        }

        _finishingExit = true;
        HidePanel();
        await _model.FinishAsync(cancellationToken);
        _finishingExit = false;
        if (_model.Display.State == RecorderState.Saved)
        {
            Close();
        }
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        ShowPanel(folder: false);
        ExitPanel.Visibility = Visibility.Collapsed;
        RenamePanel.Visibility = Visibility.Visible;
        RenameNotice.Text = string.Empty;
        RecordingNameField.Text = _model.Display.RecordingStem;
        _ = RecordingNameField.Focus();
        RecordingNameField.SelectAll();
    }

    private void OnSaveName(object sender, RoutedEventArgs e) => RunAsync(SaveNameAsync, _lifetime.Token);

    private async Task SaveNameAsync(CancellationToken cancellationToken)
    {
        if (_renaming)
        {
            return;
        }
        _renaming = true;
        RenamePanel.IsEnabled = false;
        try
        {
            await _model.RenameAsync(RecordingNameField.Text, cancellationToken);
            HidePanel();
        }
        catch (RecordingException ex)
        {
            RenameNotice.Text = ex.Message;
        }
        finally
        {
            _renaming = false;
            RenamePanel.IsEnabled = true;
        }
    }

    private void ShowPanel(bool folder)
    {
        RenamePanel.Visibility = AboutPanel.Visibility = Visibility.Collapsed;
        RecorderSurface.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        FolderPanel.Visibility = folder ? Visibility.Visible : Visibility.Collapsed;
        ExitPanel.Visibility = folder ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HidePanel()
    {
        _browser.CancelNavigation();
        Overlay.Visibility = Visibility.Collapsed;
        RecorderSurface.IsEnabled = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => HidePanel();

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        RecorderSurface.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        RenamePanel.Visibility = FolderPanel.Visibility = ExitPanel.Visibility = Visibility.Collapsed;
        AboutPanel.Visibility = Visibility.Visible;
        _ = CloseAbout.Focus();
    }

    private void OnKeyDown(object sender, KeyEventArgs e) =>
        HandleShortcut((Window)sender, e, e.KeyboardDevice.Modifiers);

    /// <summary>Routes one key press within the active recorder or sound check.</summary>
    /// <param name="source">The window receiving the key press.</param>
    /// <param name="e">The routed key event, including its focused element.</param>
    /// <param name="modifiers">Modifier keys held when the event arrived.</param>
    internal void HandleShortcut(Window source, KeyEventArgs e, ModifierKeys modifiers)
    {
        if (e.Key == Key.L && modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                _model.OpenLogFolder(_logFolder);
            }
            return;
        }
        if (source != this)
        {
            return;
        }
        if (Overlay.IsVisible)
        {
            if (e.Key == Key.Escape && !_renaming)
            {
                HidePanel();
                e.Handled = true;
            }
            return;
        }

        if (e.OriginalSource is TextBoxBase or ComboBox { IsDropDownOpen: true })
        {
            return;
        }

        var display = _model.Display;
        Action? action = (modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.R) when _model.CanStart => () => OnStart(source, e),
            (ModifierKeys.Control, Key.P) when display.CanFinish => () => OnPause(source, e),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) when display.CanFinish => () => OnFinish(source, e),
            (ModifierKeys.Control, Key.M) when display.CanFinish => _fullBounds is null
                ? () => OnCompactView(source, e) : RestoreFullView,
            (ModifierKeys.Control, Key.O) => _model.OpenFolder,
            (ModifierKeys.Control, Key.C) when _model.ShowResults => CopySelection,
            _ => null
        };
        if (action is not null)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                action();
            }
        }
    }

    private RecordingFile[] SelectedFiles() =>
        [.. SavedParts.SelectedItems.Cast<SavedPart>().Select(part => part.File)];

    private void CopySelection()
    {
        if (_model.Display.ShowParts && SavedParts.SelectedItems.Count > 0)
        {
            _model.CopySelection(SelectedFiles());
        }
        else if (_model.Display is { ShowSingleFile: true, CanCopyLink: true, File: { } file })
        {
            _model.CopyFiles(file);
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e) => RunAsync(BrowseAsync, _lifetime.Token);

    private async Task BrowseAsync(CancellationToken cancellationToken)
    {
        ShowPanel(folder: true);
        _ = BrowserPath.Focus();
        await _browser.OpenAsync(_model.Folder, cancellationToken);
    }

    private void OnGo(object sender, RoutedEventArgs e) =>
        RunAsync(_browser.GoAsync, _lifetime.Token);

    private void OnUp(object sender, RoutedEventArgs e) =>
        RunAsync(_browser.UpAsync, _lifetime.Token);

    private void OnEnterFolder(object sender, MouseButtonEventArgs e) =>
        RunAsync(_browser.EnterAsync, _lifetime.Token);

    private void OnFolderKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _browser.SelectedName is not null)
        {
            e.Handled = true;
            RunAsync(_browser.EnterAsync, _lifetime.Token);
        }
    }

    private void OnPathKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            RunAsync(_browser.GoAsync, _lifetime.Token);
        }
    }

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (_browser.Choose() is { } path)
        {
            _model.Folder = path;
            HidePanel();
        }
    }

    private readonly RecorderPreferences _preferences;
    private readonly ResourceDictionary _lightPalette;
    private bool _light;
    private const int COMPACT_HEIGHT = 64;
    private const int COMPACT_EXPANDED_HEIGHT = 118;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ISoundCheck _soundCheck;
    private readonly ILogger<SoundCheckDialog> _soundCheckLogger;
    private readonly RecorderViewModel _model;
    private readonly FolderBrowserViewModel _browser;
    private readonly RecordingFolder _logFolder;
    private bool _renaming;
    private bool _finishingExit;
    private Point _dragOrigin;
    private Rect? _fullBounds;
    private WindowState _fullWindowState;
}
