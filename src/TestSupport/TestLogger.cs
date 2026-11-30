using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace MeetingRecorder.TestSupport;

internal sealed class TestLogger<T> : ILogger<T>
{
    internal ConcurrentQueue<(LogLevel Level, Exception? Error, Dictionary<string, object?> Fields)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var fields = Assert.IsType<IEnumerable<KeyValuePair<string, object?>>>(state, exactMatch: false);
        Entries.Enqueue((logLevel, exception, fields.ToDictionary()));
    }
}
