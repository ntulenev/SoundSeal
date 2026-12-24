using System.IO;
using System.Text.Json;

using Microsoft.Win32;

namespace MeetingRecorder.Platform;

/// <summary>Local appearance and setup choices for the recorder window.</summary>
internal sealed class RecorderPreferences
{
    internal static RecorderPreferences Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<RecorderPreferences>(File.ReadAllText(path))
                is { Theme: >= DARK and <= SYSTEM } saved)
            {
                return saved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Invalid or unavailable preferences must not block recording.
        }
        return new RecorderPreferences();
    }

    internal void Save(string path)
    {
        try
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Changes still apply for the lifetime of this window.
        }
    }

    internal bool IsLight()
    {
        if (Theme != SYSTEM)
        {
            return Theme == LIGHT;
        }

        try
        {
            return Registry.GetValue(PERSONALIZATION_KEY, APPS_LIGHT_THEME, 1) is 1;
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Selected appearance in the order shown in the preferences.</summary>
    public int Theme { get; set; }

    /// <summary>Whether output settings should start expanded.</summary>
    public bool Expanded { get; set; }

    /// <summary>Whether to use a Windows backdrop on supported desktops.</summary>
    public bool Backdrop { get; set; }

    internal static string FilePath => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "MeetingRecorder", "appearance.json");

    private const int DARK = 0;
    private const int LIGHT = 1;
    private const int SYSTEM = 2;
    private const string PERSONALIZATION_KEY =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string APPS_LIGHT_THEME = "AppsUseLightTheme";
}
