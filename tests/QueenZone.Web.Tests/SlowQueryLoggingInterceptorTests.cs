using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class SlowQueryLoggingInterceptorTests
{
    private const string EfCommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    [Theory]
    [InlineData(25, true)]
    [InlineData(0, false)]
    [InlineData(600_000, false)]
    public async Task LogsWarningOnlyWhenCommandMeetsThreshold(int thresholdMs, bool expectWarning)
    {
        var logger = new CapturingLogger();
        var interceptor = new SlowQueryLoggingInterceptor(
            Options.Create(new SlowQueryLoggingOptions { SlowQueryThresholdMilliseconds = thresholdMs }),
            logger);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("slow_one", () =>
        {
            SpinWait.SpinUntil(() => false, 60);
            return 1;
        });
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new DbContext(options);

        await db.Database.ExecuteSqlRawAsync("SELECT slow_one()");
        await db.Database.ExecuteSqlRawAsync("SELECT 1");

        if (expectWarning)
        {
            var warning = Assert.Single(logger.Warnings);
            Assert.Contains("Slow SQL command", warning);
            Assert.Contains("slow_one", warning);
        }
        else
        {
            Assert.Empty(logger.Warnings);
        }
    }

    [Fact]
    public async Task Appsettings_keeps_slow_query_warnings_when_ef_command_is_warning()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile(RepoPaths.Combine("src", "QueenZone.Web", "appsettings.json"))
            .Build();
        Assert.Equal("Warning", config[$"Logging:LogLevel:{EfCommandCategory}"]);

        var capturing = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddConfiguration(config.GetSection("Logging"));
            builder.AddProvider(capturing);
        });

        var commandLogger = loggerFactory.CreateLogger(EfCommandCategory);
        Assert.False(commandLogger.IsEnabled(LogLevel.Information));
        Assert.True(commandLogger.IsEnabled(LogLevel.Warning));
        commandLogger.LogInformation("Executed DbCommand");
        commandLogger.LogWarning("command warning");
        Assert.DoesNotContain(capturing.Entries, entry => entry.Message == "Executed DbCommand");
        Assert.Contains(capturing.Entries, entry =>
            entry.Category == EfCommandCategory
            && entry.Level == LogLevel.Warning
            && entry.Message == "command warning");

        var interceptorLogger = loggerFactory.CreateLogger<SlowQueryLoggingInterceptor>();
        Assert.True(interceptorLogger.IsEnabled(LogLevel.Warning));
        var interceptor = new SlowQueryLoggingInterceptor(
            Options.Create(new SlowQueryLoggingOptions { SlowQueryThresholdMilliseconds = 25 }),
            interceptorLogger);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("slow_one", () =>
        {
            SpinWait.SpinUntil(() => false, 60);
            return 1;
        });
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new DbContext(options);

        await db.Database.ExecuteSqlRawAsync("SELECT slow_one()");

        Assert.Contains(capturing.Entries, entry =>
            entry.Category == typeof(SlowQueryLoggingInterceptor).FullName
            && entry.Level == LogLevel.Warning
            && entry.Message.Contains("Slow SQL command", StringComparison.Ordinal));
    }

    private sealed class CapturingLogger : ILogger<SlowQueryLoggingInterceptor>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, string Category, string Message)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class Logger(
            string category,
            List<(LogLevel, string, string)> entries) : ILogger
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
                entries.Add((logLevel, category, formatter(state, exception)));
        }
    }
}
