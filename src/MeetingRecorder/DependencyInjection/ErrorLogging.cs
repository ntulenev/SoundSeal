using System.IO;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Serilog;
using Serilog.Formatting.Json;

namespace MeetingRecorder.DependencyInjection;

/// <summary>Configures the recorder's rolling JSON error log.</summary>
internal static class ErrorLogging
{
    /// <summary>Routes error and fatal events to log files in the specified directory.</summary>
    /// <param name="builder">The recorder host whose logging providers are configured.</param>
    /// <param name="directory">Directory for the rolling error log files.</param>
    internal static void AddRecorderErrorLog(this IHostApplicationBuilder builder, string directory)
    {
        _ = builder.Logging.ClearProviders();
        _ = builder.Services.AddSerilog((_, configuration) => configuration
            .MinimumLevel.Error()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("ApplicationVersion", typeof(App).Assembly.GetName().Version?.ToString(3))
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(new JsonFormatter(renderMessage: true), Path.Combine(directory, "errors-.jsonl"),
                rollingInterval: RollingInterval.Day, fileSizeLimitBytes: 5 * 1024 * 1024,
                rollOnFileSizeLimit: true, retainedFileCountLimit: 14, shared: true), preserveStaticLogger: true);
    }
}
