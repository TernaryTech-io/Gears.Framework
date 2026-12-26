using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>One captured log entry.</summary>
public sealed record LogEntry(string Category, LogLevel Level, EventId EventId, string Message, Exception? Exception);

/// <summary>
/// A logger provider that captures every entry (for assertions) and echoes entries at or above
/// <see cref="OutputLevel"/> to the current xUnit test's output.
/// </summary>
public sealed class TestLog : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    /// <summary>The minimum level written to the test output. Captured entries aren't filtered.</summary>
    public LogLevel OutputLevel { get; set; } = LogLevel.Debug;

    /// <summary>Every captured entry, oldest first.</summary>
    public IReadOnlyList<LogEntry> Entries => _entries.ToArray();

    /// <summary>Captured entries at <paramref name="level"/>.</summary>
    public IEnumerable<LogEntry> At(LogLevel level) => _entries.Where(e => e.Level == level);

    /// <summary>Whether an entry at <paramref name="level"/> contains <paramref name="text"/>.</summary>
    public bool Contains(LogLevel level, string text)
        => _entries.Any(e => e.Level == level && e.Message.Contains(text, StringComparison.OrdinalIgnoreCase));

    /// <summary>Discards the captured entries.</summary>
    public void Clear() => _entries.Clear();

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private void Write(LogEntry entry)
    {
        _entries.Enqueue(entry);
        if (entry.Level < OutputLevel)
            return;
        try
        {
            var category = entry.Category[(entry.Category.LastIndexOf('.') + 1)..];
            TestContext.Current.TestOutputHelper?.WriteLine($"[{ShortLevel(entry.Level)}] {category}: {entry.Message}"
                + (entry.Exception != null ? $"{Environment.NewLine}    {entry.Exception.GetType().Name}: {entry.Exception.Message}" : string.Empty));
        }
        catch (InvalidOperationException)
        {
            // No test is running (e.g. background work finishing after the test).
        }
    }

    private static string ShortLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => "trce",
        LogLevel.Debug => "dbug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "fail",
        LogLevel.Critical => "crit",
        _ => "none"
    };

    private sealed class Logger(TestLog owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => owner.Write(new LogEntry(category, logLevel, eventId, formatter(state, exception), exception));
    }
}
