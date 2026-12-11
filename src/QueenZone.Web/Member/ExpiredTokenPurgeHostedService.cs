namespace QueenZone.Web;

/// <summary>
/// Periodically deletes expired idempotency receipts and long-expired mobile auth grants.
/// </summary>
public sealed class ExpiredTokenPurgeHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<ExpiredTokenPurgeHostedService> logger)
    : PeriodicScopedHostedService(scopeFactory, timeProvider, logger, DefaultRunInterval)
{
    internal static readonly TimeSpan DefaultRunInterval = TimeSpan.FromHours(24);

    private readonly TimeProvider clock = timeProvider;

    protected override string FailureMessage => "Expired token purge failed.";

    protected override Task RunJobAsync(IServiceProvider scopedServices, CancellationToken cancellationToken) =>
        MaintenanceJobs.RunExpiredTokenPurgeAsync(scopedServices, clock, Logger, cancellationToken);
}
