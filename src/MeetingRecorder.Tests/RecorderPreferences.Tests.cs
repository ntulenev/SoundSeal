using System.IO;

using MeetingRecorder.Platform;

namespace MeetingRecorder.Tests;

/// <summary>Checks that theme and settings choices survive application restarts.</summary>
public sealed class RecorderPreferencesTests
{
    [Fact]
    public void AppearanceShouldRoundTripAndRecoverFromDamagedSettings()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "appearance.json");
            var preferences = RecorderPreferences.Load(path);
            Assert.False(preferences.IsLight());
            preferences.Theme = 1;
            preferences.Backdrop = true;
            preferences.Expanded = true;
            preferences.Save(path);

            var saved = RecorderPreferences.Load(path);
            Assert.True(saved.Expanded && saved.Backdrop && saved.IsLight());
            File.WriteAllText(path, "{");
            Assert.False(RecorderPreferences.Load(path).Expanded);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
