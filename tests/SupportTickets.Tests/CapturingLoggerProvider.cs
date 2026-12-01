using Microsoft.Extensions.Logging;

namespace SupportTickets.Tests;

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public List<string> Entries { get; } = [];

    public ILogger CreateLogger(string categoryName) => new Capture(Entries);
    public void Dispose() { }

    private sealed class Capture(List<string> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (entries)
                entries.Add(formatter(state, exception) + " " + exception);
        }
    }
}
