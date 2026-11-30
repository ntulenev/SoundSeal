using System.IO;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Serilog;
using Serilog.Formatting.Json;

namespace MeetingRecorder.DependencyInjection;

/// <summary>Configures the recorder's rolling JSON error log.</summary>
internal static class ErrorLogging
{
    /// <summary>
    /// Routes error and fatal events to log files in the specified directory.
    /// </summary>
    /// <param name="builder">
    /// The recorder host whose logging providers are configured.
    /// </param>
    /// <param name="directory">Directory for the rolling error log files.</param>
    internal static void AddRecorderErrorLog(this IHostApplicationBuilder builder, string directory)
    {
        _ = builder.Logging.ClearProviders();
        _ = builder.Services.AddSerilog((_, configuration) => configuration
            .MinimumLevel.Error()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("ApplicationVersion", typeof(App).Assembly.GetName().Version?.ToString(VERSION_COMPONENT_COUNT))
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(new JsonFormatter(renderMessage: true), Path.Combine(directory, ROLLING_LOG_FILE_NAME),
                rollingInterval: RollingInterval.Day, fileSizeLimitBytes: MAX_LOG_FILE_BYTES,
                rollOnFileSizeLimit: true, retainedFileCountLimit: RETAINED_LOG_FILE_COUNT, shared: true), preserveStaticLogger: true);
    }

    private const int VERSION_COMPONENT_COUNT = 3;
    private const int MAX_LOG_FILE_BYTES = 5 * 1024 * 1024;
    private const int RETAINED_LOG_FILE_COUNT = 14;
    private const string ROLLING_LOG_FILE_NAME = "errors-.jsonl";
}
