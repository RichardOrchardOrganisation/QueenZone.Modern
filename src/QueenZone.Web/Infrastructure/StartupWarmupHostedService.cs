using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace QueenZone.Web;

public sealed class StartupWarmupOptions
{
    public const string SectionName = "StartupWarmup";

    /// <summary>Master switch. The service also only runs in the Production environment.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Wall-clock budget for background cache priming after the server is listening, in seconds.
    /// Remaining steps are cancelled when the budget elapses so a single B1 vCPU can serve traffic.
    /// Must be greater than 0 and at most <see cref="StartupWarmupOptionsValidator.MaximumPrimingBudgetSeconds"/>.
    /// </summary>
    public int PrimingBudgetSeconds { get; init; } = 20;
}

/// <summary>
/// After the server is listening, primes public query caches in the background (the same steps as
/// <c>/warmup</c>). A restart otherwise leaves the first visitors waiting on a B1 instance (#2391,
/// #2629). Priming is serial, bounded by <see cref="StartupWarmupOptions.PrimingBudgetSeconds"/>,
/// and makes no self-HTTP calls. Everything is best-effort; a failure is logged and never affects
/// startup or readiness. <c>/health</c> stays liveness (#673, #684; <c>deploy.yml</c> still gates
/// on <c>/warmup</c>).
/// </summary>
public class StartupWarmupHostedService(
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    IServiceScopeFactory scopeFactory,
    IOptions<StartupWarmupOptions> options,
    TimeProvider timeProvider,
    ILogger<StartupWarmupHostedService> logger) : IHostedService
{
    /// <summary>
    /// Logger category of this service. <c>AddQueenZoneApplicationInsights</c> exports this category
    /// at Information so the warm-up summary survives the global warning-only log export (#2391).
    /// </summary>
    internal static readonly string LogCategory = typeof(StartupWarmupHostedService).FullName!;

    private Task? running;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsProduction() || !options.Value.Enabled)
        {
            return Task.CompletedTask;
        }

        // Host shutdown (ApplicationStopping) cancels the warm-up; the priming budget CTS lives
        // inside RunAsync. StartAsync must return without waiting on priming so Kestrel can listen.
        var stopping = lifetime.ApplicationStopping;
        lifetime.ApplicationStarted.Register(() => running = Task.Run(() => RunAsync(stopping), stopping));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (running is { } task)
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        var startedAfterMs = ProcessUptimeMs();
        var total = Stopwatch.StartNew();
        var budgetSeconds = options.Value.PrimingBudgetSeconds;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var budgetTimer = timeProvider.CreateTimer(
            state =>
            {
                if (state is CancellationTokenSource source)
                {
                    TryCancelBudget(source, logger);
                }
            },
            budget,
            TimeSpan.FromSeconds(budgetSeconds),
            Timeout.InfiniteTimeSpan);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var caches = await WarmCachesAsync(budget.Token);
            logger.LogInformation(
                "Startup warmup finished in {TotalMs}ms (started {StartedAfterMs}ms after process start, public caches {CachesMs}ms, {Succeeded} succeeded, {Failed} failed, {Skipped} skipped, partial {Partial}).",
                total.ElapsedMilliseconds,
                startedAfterMs,
                caches.CachesMs,
                caches.Succeeded,
                caches.Failed,
                caches.Skipped,
                caches.Partial);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(exception, "Startup warmup stopped by shutdown after {TotalMs}ms.", total.ElapsedMilliseconds);
        }
        catch (OperationCanceledException exception) when (budget.IsCancellationRequested)
        {
            logger.LogInformation(
                exception,
                "Startup warmup reached the {BudgetSeconds}s priming budget after {TotalMs}ms; remaining cache steps were skipped.",
                budgetSeconds,
                total.ElapsedMilliseconds);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Startup warmup aborted after {TotalMs}ms.", total.ElapsedMilliseconds);
        }
    }

    /// <summary>
    /// Cancels the priming-budget CTS. The timer callback can still run after the timer is
    /// disposed, so <see cref="ObjectDisposedException"/> is ignored.
    /// </summary>
    internal static void TryCancelBudget(CancellationTokenSource source, ILogger? logger = null)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException exception)
        {
            logger?.LogTrace(
                exception,
                "Startup warmup budget timer fired after the budget CTS was disposed.");
        }
    }

    private static long ProcessUptimeMs()
    {
        using var process = Process.GetCurrentProcess();
        return (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
    }

    /// <summary>Resolves <see cref="PublicWarmupService"/> in its own scope and primes the caches.</summary>
    protected virtual async Task PrimeCachesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PublicWarmupService>()
            .WarmPublicCachesAsync(cancellationToken);
    }

    private async Task<CacheWarmupRun> WarmCachesAsync(CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            await PrimeCachesAsync(cancellationToken);
            return new CacheWarmupRun(timer.ElapsedMilliseconds, PublicWarmupService.StepCount, 0, 0);
        }
        catch (PublicWarmupException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Startup warmup could not prime every public cache.");
            return new CacheWarmupRun(
                timer.ElapsedMilliseconds,
                exception.Succeeded,
                exception.Failed,
                exception.Skipped);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Startup warmup could not prime every public cache.");
            return new CacheWarmupRun(timer.ElapsedMilliseconds, 0, 1, 0);
        }
    }

    private readonly record struct CacheWarmupRun(long CachesMs, int Succeeded, int Failed, int Skipped)
    {
        public bool Partial => Failed > 0 || Skipped > 0;
    }
}
