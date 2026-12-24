using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace AgentsHub.TestSupport;

/// <summary>
///     A logger provider that keeps every entry the host's filters let through: <c>b.Logging.AddProvider(capture)</c>
///     .
/// </summary>
public sealed class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName)
    {
        return new Logger(this, categoryName);
    }

    public void Dispose()
    {
    }

    private sealed class Logger(LogCapture capture, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            capture.Entries.Enqueue((logLevel, category, formatter(state, exception)));
        }
    }
}