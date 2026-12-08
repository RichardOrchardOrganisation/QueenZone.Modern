using System.Runtime;
using Microsoft.Extensions.Logging;

namespace QueenZone.Web.Tests;

public sealed class GcRuntimeStartupLogTests
{
    [Fact]
    public void Write_logs_server_gc_processor_count_and_available_memory()
    {
        var provider = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(provider));

        GcRuntimeStartupLog.Write(loggerFactory);

        var entry = Assert.Single(provider.Entries);
        Assert.Equal(GcRuntimeStartupLog.LogCategory, entry.Category);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains(entry.State, pair => pair.Key == "IsServerGC" && Equals(pair.Value, GCSettings.IsServerGC));
        Assert.Contains(entry.State, pair => pair.Key == "ProcessorCount" && Equals(pair.Value, Environment.ProcessorCount));
        var memory = Assert.Single(entry.State, pair => pair.Key == "TotalAvailableMemoryBytes");
        Assert.True(Convert.ToInt64(memory.Value) > 0);
        Assert.Contains("GC runtime:", entry.Message, StringComparison.Ordinal);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(string Category, LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(
            string category,
            List<(string, LogLevel, string, IReadOnlyList<KeyValuePair<string, object?>>)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Add((
                    category,
                    logLevel,
                    formatter(state, exception),
                    (state as IReadOnlyList<KeyValuePair<string, object?>>) ?? []));
        }
    }
}
