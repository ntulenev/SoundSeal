using System.Runtime.InteropServices;

using MeetingRecorder.Domain;

namespace MeetingRecorder.Infrastructure.Wasapi;

/// <summary>Translates native audio errors into actionable recording failures.</summary>
internal static class DeviceErrors
{
    /// <summary>Identifies failures reported by Windows audio APIs.</summary>
    /// <param name="ex">The exception reported by the Windows audio API.</param>
    internal static bool IsDeviceError(Exception ex) =>
        ex is COMException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or IOException or NotSupportedException;

    /// <summary>
    /// Identifies the failing device role and preserves the native exception.
    /// </summary>
    /// <param name="loopback">
    /// Whether the selected endpoint is a render loopback source.
    /// </param>
    /// <param name="ex">The exception reported by the Windows audio API.</param>
    internal static RecordingException Translate(bool loopback, Exception ex)
    {
        var source = loopback ? "Computer audio" : "Microphone";
        var cause = ex.HResult switch
        {
            ACCESS_DENIED when !loopback =>
                "access was denied. In Windows Settings, open Privacy & security > " +
                "Microphone and allow desktop apps to access your microphone.",
            ACCESS_DENIED => "access was denied.",
            AUDIO_DEVICE_IN_USE => "is busy. Close the app using the device in exclusive mode.",
            UNSUPPORTED_AUDIO_FORMAT => "uses an unsupported audio format.",
            _ => "is unavailable or was disconnected. Check its connection and refresh devices."
        };
        return new(source + " " + cause, ex);
    }

    private const int ACCESS_DENIED = unchecked((int)0x80070005);
    private const int AUDIO_DEVICE_IN_USE = unchecked((int)0x8889000A);
    private const int UNSUPPORTED_AUDIO_FORMAT = unchecked((int)0x88890008);
}
