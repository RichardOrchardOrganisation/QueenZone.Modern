namespace QueenZone.Web;

/// <summary>
/// Primes process-local public query caches for <c>/warmup</c> and Production startup.
/// Steps run one after another on a single B1 vCPU (#2629). Each step keeps its own DI
/// scope and 8s timeout so a cancelled EF <c>QueenZoneDbContext</c> is not reused
/// (issues #322 / #335). A step timeout or failure is logged and the remaining steps
/// still run unless the caller cancels (startup budget or shutdown).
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
        var failures = new List<Exception>();
        var succeeded = 0;

        foreach (var step in Steps)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                LogCancellationSkip(step.Name, succeeded, failures.Count);
                cancellationToken.ThrowIfCancellationRequested();
            }

            try
            {
                await WarmStepAsync(
                    step.Name,
                    (cache, stepToken) => step.Warm(cache, today, stepToken),
                    cancellationToken);
                succeeded++;
            }
            catch (Exception exception) when (cancellationToken.IsCancellationRequested)
            {
                LogCancellationSkip(step.Name, succeeded, failures.Count);
                if (exception is OperationCanceledException)
                {
                    throw;
                }

                throw new OperationCanceledException("Public warmup cancelled.", exception, cancellationToken);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new PublicWarmupException(succeeded, skipped: 0, failures);
        }
    }

    private void LogCancellationSkip(string currentStep, int succeeded, int failed)
    {
        var skipped = StepCount - succeeded - failed;
        logger.LogInformation(
            "Public warmup cancelled while priming {WarmupStep}; skipped {SkippedSteps} remaining steps ({SucceededSteps} succeeded, {FailedSteps} failed).",
            currentStep,
            skipped,
            succeeded,
            failed);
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
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Public warmup timed out while priming {WarmupStep}.", stepName);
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

/// <summary>
/// Thrown when one or more serial warmup steps failed or timed out after the remaining
/// steps were still attempted. <c>/warmup</c> maps this to 503.
/// </summary>
internal sealed class PublicWarmupException : AggregateException
{
    public PublicWarmupException(int succeeded, int skipped, IReadOnlyCollection<Exception> failures)
        : base(
            $"Public warmup failed {failures.Count} cache step(s) ({succeeded} succeeded, {skipped} skipped).",
            failures)
    {
        Succeeded = succeeded;
        Skipped = skipped;
    }

    public int Succeeded { get; }

    public int Skipped { get; }

    public int Failed => InnerExceptions.Count;

    public bool Partial => Failed > 0 || Skipped > 0;
}
