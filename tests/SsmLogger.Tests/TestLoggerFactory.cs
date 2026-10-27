using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace SsmLogger.Tests;

/// <summary>
/// A logger factory for the tests: everything logged through it, from any category, lands
/// in <see cref="Entries"/>, so a test can check what SsmLogger wrote to its log.
/// </summary>
public sealed class TestLoggerFactory : ILoggerFactory
{
    /// <summary>
    /// One line of the log. The reader logs from its own thread, hence the concurrent queue.
    /// </summary>
    public record Entry(LogLevel Level, string Message, Exception? Exception);

    public ConcurrentQueue<Entry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new TestLogger(this);

    public void AddProvider(ILoggerProvider provider)
    {
        // Not needed: everything goes to Entries.
    }

    public void Dispose()
    {
    }

    private sealed class TestLogger(TestLoggerFactory factory) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            factory.Entries.Enqueue(new Entry(logLevel, formatter(state, exception), exception));
        }
    }
}
