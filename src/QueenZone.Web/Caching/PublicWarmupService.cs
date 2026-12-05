namespace QueenZone.Web;

/// <summary>
/// Primes process-local public query caches for <c>/warmup</c> and Production startup.
/// Steps run one after another on a single B1 vCPU (#2629). Each step keeps its own DI
/// scope and 8s timeout so a cancelled EF <c>QueenZoneDbContext</c> is not reused
/// (issues #322 / #335).
/// </summary>
public sealed class PublicWarmupService
{
    internal static readonly TimeSpan DefaultStepTimeout = TimeSpan.FromSeconds(8);

    private static readonly WarmupStep[] Steps =
    [
        new("latest-news", (cache, _, token) => cache.GetLatestNewsAsync(5, token)),
        new("news-count", (cache, _, token) => cache.GetNewsPublishedCountAsync(token)),
        new("article-count", (cache, _, token) => cache.GetArticlePublishedCountAsync(token)),
        new("latest-articles", (cache, _, token) => cache.GetLatestArticlesAsync(ArticlesRoutes.HomeFeaturedCount, token)),
        new("forum-categories", (cache, _, token) => cache.GetForumCategoriesAsync(token)),
        new("forum-thread-count", (cache, _, token) => cache.GetForumThreadCountAsync(token)),
        new("forum-recent-threads", (cache, _, token) => cache.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount, token)),
        new("forum-legacy-discography-threads", (cache, _, token) => cache.GetForumLegacyDiscographyThreadsAsync(token)),
        new("on-this-day", (cache, today, token) => cache.GetOnThisDayAsync(today, 3, token)),
        new("around-this-day", (cache, today, token) => cache.GetAroundThisDayAsync(today, 7, 3, token)),
        new("photo-categories", (cache, _, token) => cache.GetPhotoCategoriesAsync(token)),
    ];

    internal static int StepCount => Steps.Length;

    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<PublicWarmupService> logger;
    private readonly TimeSpan stepTimeout;

    public PublicWarmupService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<PublicWarmupService> logger)
        : this(scopeFactory, timeProvider, logger, DefaultStepTimeout)
    {
    }

    internal PublicWarmupService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<PublicWarmupService> logger,
        TimeSpan stepTimeout)
    {
        this.scopeFactory = scopeFactory;
        this.timeProvider = timeProvider;
        this.logger = logger;
        this.stepTimeout = stepTimeout;
    }

    public async Task WarmPublicCachesAsync(CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        foreach (var step in Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WarmStepAsync(
                step.Name,
                (cache, stepToken) => step.Warm(cache, today, stepToken),
                cancellationToken);
        }
    }

    private async Task WarmStepAsync(
        string stepName,
        Func<PublicQueryCacheService, CancellationToken, Task> warmStep,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var publicQueryCache = scope.ServiceProvider.GetRequiredService<PublicQueryCacheService>();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(stepTimeout);

        try
        {
            await warmStep(publicQueryCache, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Public warmup timed out while priming {WarmupStep}.", stepName);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            logger.LogWarning("Public warmup failed while priming {WarmupStep}.", stepName);
            throw;
        }
    }

    private readonly record struct WarmupStep(
        string Name,
        Func<PublicQueryCacheService, DateOnly, CancellationToken, Task> Warm);
}
