using Microsoft.Extensions.Logging;

namespace RomTrace.RomEditor.Tests;

// Keeps every line logged, with its level and exception, so a test can check what's in them.
public sealed class LogLines : ILoggerFactory, ILogger
{
    public List<string> Lines { get; } = [];

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines)
        {
            // As the log file has it: the exception whole, with any inner one, as ToString gives it.
            Lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
        }
    }
}
