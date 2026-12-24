using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace MeetingRecorder.Platform;

/// <summary>Enables the native Windows 11 backdrop with a solid fallback.</summary>
internal static partial class WindowBackdrop
{
    internal static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(WINDOWS_MAJOR, 0, MICA_BUILD);

    internal static void Apply(Window window, Panel canvas, bool enabled, bool light)
    {
        if (!Supported)
        {
            return;
        }

        var handle = new WindowInteropHelper(window).Handle;
        var dark = light ? 0 : 1;
        var mode = enabled ? MAIN_WINDOW : NO_BACKDROP;
        _ = DwmSetWindowAttribute(handle, DARK_MODE, ref dark, sizeof(int));
        var accepted = DwmSetWindowAttribute(handle, BACKDROP, ref mode, sizeof(int)) == 0;
        var chrome = WindowChrome.GetWindowChrome(window);
        if (chrome.IsFrozen)
        {
            chrome = (WindowChrome)chrome.Clone();
            WindowChrome.SetWindowChrome(window, chrome);
        }
        if (enabled && accepted)
        {
            chrome.GlassFrameThickness = WindowChrome.GlassFrameCompleteThickness;
            window.Background = Brushes.Transparent;
            canvas.Background = Brushes.Transparent;
        }
        else
        {
            chrome.GlassFrameThickness = new Thickness(0);
            window.SetResourceReference(Control.BackgroundProperty, CANVAS_BRUSH);
            canvas.SetResourceReference(Panel.BackgroundProperty, CANVAS_BRUSH);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private const int WINDOWS_MAJOR = 10;
    private const int MICA_BUILD = 22621;
    private const int DARK_MODE = 20;
    private const int BACKDROP = 38;
    private const int MAIN_WINDOW = 2;
    private const int NO_BACKDROP = 1;
    private const string CANVAS_BRUSH = "Canvas";
}
