using System.Collections.Frozen;
using System.Globalization;

using MeetingRecorder.Abstractions;
using MeetingRecorder.Infrastructure.Audio;
using MeetingRecorder.Infrastructure.Wasapi;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRecorder.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the WASAPI adapters and the factory for per-recording resources.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Adds WASAPI capture and device discovery to the host.</summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="configuration">
    /// The configuration supplied by the application host.
    /// </param>
    /// <returns>The collection for further registration.</returns>
    public static IServiceCollection AddMeetingRecorderInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(AUDIO_CAPTURE_SECTION);
        _ = services.AddOptions<AudioCaptureOptions>()
            .Configure(options => ConfigureAudioCapture(options, section))
            .Validate(options => options.MinimumSampleRate > 0,
                "AudioCapture:MinimumSampleRate must be positive.")
            .Validate(options => options.MaximumSampleRate >= options.MinimumSampleRate,
                "AudioCapture:MaximumSampleRate must be at least MinimumSampleRate.")
            .Validate(options => options.MaximumChannels is > 0 and <= AudioCaptureOptions.CHANNEL_MASK_BITS,
                "AudioCapture:MaximumChannels must fit the native channel mask.")
            .Validate(options => options.QueueCapacity > 0,
                "AudioCapture:QueueCapacity must be positive.")
            .ValidateOnStart();
        return services.AddSingleton<IRecordingClock, PerformanceClock>()
            .AddSingleton<IDeviceCatalog, EndpointCatalog>()
            .AddSingleton<ISoundCheck, SoundCheck>()
            .AddSingleton<ICaptureFactory, CaptureFactory>();
    }

    private static void ConfigureAudioCapture(AudioCaptureOptions options, IConfigurationSection section)
    {
        options.MinimumSampleRate = ReadInt(section, nameof(options.MinimumSampleRate), options.MinimumSampleRate);
        options.MaximumSampleRate = ReadInt(section, nameof(options.MaximumSampleRate), options.MaximumSampleRate);
        options.MaximumChannels = ReadInt(section, nameof(options.MaximumChannels), options.MaximumChannels);
        options.QueueCapacity = ReadInt(section, nameof(options.QueueCapacity), options.QueueCapacity);
        if (section[nameof(options.AllowedEncodings)] is { } encodings)
        {
            options.AllowedEncodings = ParseEncodings(encodings);
        }
    }

    private static int ReadInt(IConfigurationSection section, string key, int fallback)
    {
        if (section[key] is not { } value)
        {
            return fallback;
        }

        return int.TryParse(value, CultureInfo.InvariantCulture, out var number)
            ? number : throw new FormatException($"AudioCapture:{key} must be an integer.");
    }

    private static FrozenSet<SampleEncoding> ParseEncodings(string value)
    {
        var encodings = new HashSet<SampleEncoding>();
        foreach (var name in value.Split(ENCODING_SEPARATOR, StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<SampleEncoding>(name, true, out var encoding)
                || !Enum.IsDefined(encoding)
                || !string.Equals(name, encoding.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException($"Unsupported AudioCapture:AllowedEncodings entry '{name}'.");
            }

            _ = encodings.Add(encoding);
        }

        return encodings.ToFrozenSet();
    }

    private const string AUDIO_CAPTURE_SECTION = "AudioCapture";
    private const char ENCODING_SEPARATOR = ',';
}
