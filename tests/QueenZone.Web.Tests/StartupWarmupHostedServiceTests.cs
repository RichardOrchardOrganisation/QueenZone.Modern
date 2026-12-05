using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace QueenZone.Web.Tests;

public sealed class StartupWarmupHostedServiceTests
{
    [Fact]
    public void Hosted_service_constructor_has_no_http_or_server_dependencies()
    {
        var parameterTypes = typeof(StartupWarmupHostedService)
            .GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .ToHashSet();

        Assert.DoesNotContain(typeof(HttpMessageHandler), parameterTypes);
        Assert.DoesNotContain(typeof(HttpClient), parameterTypes);
        Assert.DoesNotContain(typeof(IHttpClientFactory), parameterTypes);
        Assert.DoesNotContain(typeof(IServer), parameterTypes);
        Assert.DoesNotContain(typeof(IOptions<SiteOptions>), parameterTypes);
    }

    [Fact]
    public void PrimingBudgetSeconds_defaults_to_20() =>
        Assert.Equal(20, new StartupWarmupOptions().PrimingBudgetSeconds);

    [Fact]
    public void TryCancelBudget_cancels_an_open_source()
    {
        using var source = new CancellationTokenSource();
        StartupWarmupHostedService.TryCancelBudget(source);
        Assert.True(source.IsCancellationRequested);
    }

    [Fact]
    public void TryCancelBudget_does_not_throw_when_the_source_is_disposed()
    {
        var source = new CancellationTokenSource();
        source.Dispose();
        var exception = Record.Exception(() =>
            StartupWarmupHostedService.TryCancelBudget(
                source,
                NullLogger<StartupWarmupHostedService>.Instance));
        Assert.Null(exception);
    }

    [Theory]
    [InlineData("Production", true, true)]
    [InlineData("Production", false, false)]
    [InlineData("Development", true, false)]
    [InlineData("Testing", true, false)]
    public async Task StartAsync_schedules_the_warmup_only_for_enabled_production(
        string environmentName,
        bool enabled,
        bool expectScheduled)
    {
        var lifetime = new FakeLifetime();
        var service = CreateService(lifetime, environmentName, enabled);

        await service.StartAsync(CancellationToken.None);
        lifetime.Start();
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(expectScheduled, service.CacheWarms == 1);
    }

    [Fact]
    public async Task StartAsync_returns_before_priming_completes()
    {
        var primingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePriming = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = new FakeLifetime();
        var service = CreateService(lifetime, "Production", true);
        service.OnPrime = async cancellationToken =>
        {
            primingStarted.TrySetResult();
            await releasePriming.Task.WaitAsync(cancellationToken);
        };

        var start = service.StartAsync(CancellationToken.None);
        await start.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(start.IsCompletedSuccessfully);
        Assert.False(primingStarted.Task.IsCompleted);

        lifetime.Start();
        await primingStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(releasePriming.Task.IsCompleted);

        releasePriming.SetResult();
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StartAsync_stops_priming_when_the_host_is_stopping()
    {
        var primingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = new FakeLifetime();
        var service = CreateService(lifetime, "Production", true);
        service.OnPrime = async cancellationToken =>
        {
            primingStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        };

        await service.StartAsync(CancellationToken.None);
        lifetime.Start();
        await primingStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        lifetime.Stop();
        await service.StopAsync(CancellationToken.None);

        Assert.True(service.SawCancellation);
    }

    [Fact]
    public async Task RunAsync_primes_caches_without_http_client_dependencies()
    {
        var service = CreateService(new FakeLifetime(), "Production", true);

        await service.RunAsync(CancellationToken.None);

        Assert.Equal(1, service.CacheWarms);
    }

    [Fact]
    public async Task RunAsync_primes_cache_steps_serially()
    {
        var gate = new ConcurrentEntryGate();
        using var fixture = new PublicQueryCacheFixture
        {
            News = new BarrierNewsRepository(gate),
            Articles = new BarrierArticlesRepository(gate),
            Forum = new BarrierForumRepository(gate),
            History = new BarrierQueenHistoryRepository(gate),
            Photo = new BarrierPhotoRepository(gate),
        };
        var cache = fixture.Build();
        await using var provider = new ServiceCollection()
            .AddSingleton(cache)
            .AddSingleton(TimeProvider.System)
            .AddLogging()
            .AddScoped<PublicWarmupService>()
            .BuildServiceProvider();

        var service = new StartupWarmupHostedService(
            new FakeLifetime(),
            new FakeEnvironment("Production"),
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new StartupWarmupOptions { Enabled = true, PrimingBudgetSeconds = 20 }),
            TimeProvider.System,
            NullLogger<StartupWarmupHostedService>.Instance);

        await service.RunAsync(CancellationToken.None);

        Assert.Equal(1, gate.MaxInFlight);
        Assert.Equal(PublicWarmupService.StepCount, gate.Entered);
    }

    [Fact]
    public async Task RunAsync_cancels_remaining_priming_when_the_budget_elapses()
    {
        var clock = new TimerAwareFakeTimeProvider();
        var primingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loggerProvider = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(loggerProvider));
        var service = CreateService(
            new FakeLifetime(),
            "Production",
            true,
            timeProvider: clock,
            logger: loggerFactory.CreateLogger<StartupWarmupHostedService>());
        service.OnPrime = async cancellationToken =>
        {
            primingStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        };

        var run = service.RunAsync(CancellationToken.None);
        await primingStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await clock.WaitForTimersCreatedAsync(1);
        clock.Advance(TimeSpan.FromSeconds(20));
        await run.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(service.SawCancellation);
        Assert.Contains(
            loggerProvider.Entries,
            entry => entry.Message.Contains("remaining cache steps were skipped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_passes_the_budget_token_to_public_warmup_steps()
    {
        var clock = new TimerAwareFakeTimeProvider();
        var newsRepository = new CancellationBlockingNewsRepository();
        var articlesRepository = new CacheCountingArticlesRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Articles = articlesRepository,
        };
        var cache = fixture.Build();
        await using var provider = new ServiceCollection()
            .AddSingleton(cache)
            .AddSingleton<TimeProvider>(clock)
            .AddLogging()
            .AddScoped<PublicWarmupService>()
            .BuildServiceProvider();

        var service = new StartupWarmupHostedService(
            new FakeLifetime(),
            new FakeEnvironment("Production"),
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new StartupWarmupOptions { Enabled = true, PrimingBudgetSeconds = 20 }),
            clock,
            NullLogger<StartupWarmupHostedService>.Instance);

        var run = service.RunAsync(CancellationToken.None);
        await newsRepository.WaitUntilEnteredAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await clock.WaitForTimersCreatedAsync(1);
        clock.Advance(TimeSpan.FromSeconds(20));
        await run.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, articlesRepository.PublishedCountCallCount);
        Assert.Equal(0, articlesRepository.LatestCallCount);
    }

    [Fact]
    public async Task RunAsync_swallows_cache_warm_failures()
    {
        var loggerProvider = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(loggerProvider));
        var service = CreateService(
            new FakeLifetime(),
            "Production",
            true,
            logger: loggerFactory.CreateLogger<StartupWarmupHostedService>());
        service.ThrowOnCacheWarm = true;

        await service.RunAsync(CancellationToken.None);

        Assert.Equal(1, service.CacheWarms);
        var summary = Assert.Single(
            loggerProvider.Entries,
            entry => entry.Message.StartsWith("Startup warmup finished in", StringComparison.Ordinal));
        Assert.Contains(summary.State, pair => pair.Key == "Failed" && Equals(pair.Value, 1));
        Assert.Contains(summary.State, pair => pair.Key == "Partial" && Equals(pair.Value, true));
    }

    [Fact]
    public async Task RunAsync_logs_a_queryable_summary_under_the_category_the_telemetry_filter_exports()
    {
        var provider = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var logger = loggerFactory.CreateLogger<StartupWarmupHostedService>();
        var service = CreateService(
            new FakeLifetime(), "Production", true, logger: logger);

        await service.RunAsync(CancellationToken.None);

        var summary = Assert.Single(provider.Entries, entry => entry.Message.StartsWith("Startup warmup finished in", StringComparison.Ordinal));
        Assert.Equal(StartupWarmupHostedService.LogCategory, summary.Category);
        Assert.Equal(LogLevel.Information, summary.Level);
        Assert.Contains(summary.State, pair => pair.Key == "TotalMs");
        Assert.Contains(summary.State, pair => pair.Key == "CachesMs");
        Assert.Contains(summary.State, pair => pair.Key == "Succeeded");
        Assert.Contains(summary.State, pair => pair.Key == "Failed" && Equals(pair.Value, 0));
        Assert.Contains(summary.State, pair => pair.Key == "Skipped" && Equals(pair.Value, 0));
        Assert.Contains(summary.State, pair => pair.Key == "Partial" && Equals(pair.Value, false));
        Assert.DoesNotContain(summary.State, pair => pair.Key == "Pages");
        var startedAfter = Assert.Single(summary.State, pair => pair.Key == "StartedAfterMs");
        Assert.True(Convert.ToInt64(startedAfter.Value) > 0);
        Assert.DoesNotContain(provider.Entries, entry => entry.Message.Contains("rendered", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_stops_quietly_when_shutdown_is_requested()
    {
        var service = CreateService(new FakeLifetime(), "Production", true);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await service.RunAsync(cancelled.Token);

        Assert.Equal(0, service.CacheWarms);
    }

    private static TestableWarmup CreateService(
        FakeLifetime lifetime,
        string environmentName,
        bool enabled,
        int primingBudgetSeconds = 20,
        TimeProvider? timeProvider = null,
        ILogger<StartupWarmupHostedService>? logger = null) =>
        new(
            lifetime,
            new FakeEnvironment(environmentName),
            Options.Create(new StartupWarmupOptions
            {
                Enabled = enabled,
                PrimingBudgetSeconds = primingBudgetSeconds,
            }),
            timeProvider ?? TimeProvider.System,
            logger ?? NullLogger<StartupWarmupHostedService>.Instance);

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

    private sealed class TestableWarmup(
        FakeLifetime lifetime,
        IHostEnvironment environment,
        IOptions<StartupWarmupOptions> options,
        TimeProvider timeProvider,
        ILogger<StartupWarmupHostedService> logger)
        : StartupWarmupHostedService(
            lifetime,
            environment,
            null!,
            options,
            timeProvider,
            logger)
    {
        public int CacheWarms { get; private set; }

        public bool SawCancellation { get; private set; }

        public bool ThrowOnCacheWarm { get; set; }

        public Func<CancellationToken, Task>? OnPrime { get; set; }

        protected override async Task PrimeCachesAsync(CancellationToken cancellationToken)
        {
            try
            {
                CacheWarms++;
                if (ThrowOnCacheWarm)
                {
                    throw new InvalidOperationException("cache warm failed");
                }

                if (OnPrime is { } onPrime)
                {
                    await onPrime(cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SawCancellation = true;
                throw;
            }
        }
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource started = new();
        private readonly CancellationTokenSource stopping = new();

        public CancellationToken ApplicationStarted => started.Token;

        public CancellationToken ApplicationStopping => stopping.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void Start() => started.Cancel();

        public void Stop() => stopping.Cancel();

        public void StopApplication() => stopping.Cancel();
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "QueenZone.Web";

        public string ContentRootPath { get; set; } = string.Empty;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
