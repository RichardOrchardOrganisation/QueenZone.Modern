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
    /// </summary>
    public int PrimingBudgetSeconds { get; init; } = 20;
}

/// <summary>
/// After the server is listening, primes public query caches in the background (the same steps as
/// <c>/warmup</c>). A restart otherwise leaves the first visitors waiting on a B1 instance (#2391,
/// #2629). Priming is serial, bounded by <see cref="StartupWarmupOptions.PrimingBudgetSeconds"/>,
/// and makes no self-HTTP calls. Everything is best-effort; a failure is logged and never affects
/// startup or readiness. <c>/health</c> stays liveness (ADR 0008).
/// </summary>
public class StartupWarmupHostedService(
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    IServiceScopeFactory scopeFactory,
    IOptions<StartupWarmupOptions> options,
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
        var budgetSeconds = Math.Max(options.Value.PrimingBudgetSeconds, 1);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(budgetSeconds));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cachesMs = await WarmCachesAsync(budget.Token);
            logger.LogInformation(
                "Startup warmup finished in {TotalMs}ms (started {StartedAfterMs}ms after process start, public caches {CachesMs}ms).",
                total.ElapsedMilliseconds,
                startedAfterMs,
                cachesMs);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(exception, "Startup warmup stopped by shutdown after {TotalMs}ms.", total.ElapsedMilliseconds);
        }
        catch (OperationCanceledException exception) when (budget.IsCancellationRequested)
        {
            logger.LogInformation(
                exception,
                "Startup warmup reached the {BudgetSeconds}s priming budget after {TotalMs}ms.",
                budgetSeconds,
                total.ElapsedMilliseconds);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Startup warmup aborted after {TotalMs}ms.", total.ElapsedMilliseconds);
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

    private async Task<long> WarmCachesAsync(CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            await PrimeCachesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Startup warmup could not prime every public cache.");
        }

        return timer.ElapsedMilliseconds;
    }
}
