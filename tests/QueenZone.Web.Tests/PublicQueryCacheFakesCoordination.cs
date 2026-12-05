using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal sealed class PendingNewsLoad
{
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<IReadOnlyList<NewsItem>> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitUntilEnteredAsync() => entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

    public void Complete() => result.TrySetResult([]);

    public void Fail() => result.TrySetException(new InvalidOperationException("Expected cache-load failure."));

    public async Task<IReadOnlyList<NewsItem>> RunAsync(CancellationToken cancellationToken)
    {
        entered.TrySetResult();
        return await result.Task.WaitAsync(cancellationToken);
    }
}

internal sealed class ControlledNewsRepository(params PendingNewsLoad[] loads) : CountingNewsRepository
{
    private int startedCallCount;

    public int StartedCallCount => Volatile.Read(ref startedCallCount);

    public override Task<IReadOnlyList<NewsItem>> GetLatestAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        var index = Interlocked.Increment(ref startedCallCount) - 1;
        if (index >= loads.Length)
        {
            throw new InvalidOperationException("Unexpected concurrent cache factory.");
        }

        return loads[index].RunAsync(cancellationToken);
    }
}

internal sealed class CancellationBlockingNewsRepository : CountingNewsRepository
{
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitUntilEnteredAsync() => entered.Task;

    public override async Task<IReadOnlyList<NewsItem>> GetLatestAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        entered.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return await base.GetLatestAsync(count, cancellationToken);
    }
}

internal sealed class ImmediateTimeoutNewsRepository : CountingNewsRepository
{
    public override Task<IReadOnlyList<NewsItem>> GetLatestAsync(
        int count,
        CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<NewsItem>>(new OperationCanceledException());
}

internal sealed class SlowCountingQuoteRepository(TimeSpan delay, params QuoteItem[] quotes)
    : CountingQuoteRepository(quotes)
{
    public override async Task<IReadOnlyList<QuoteItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await Task.Delay(delay, cancellationToken);
        return await base.GetAllAsync(cancellationToken);
    }
}

internal sealed class ConcurrentEntryGate
{
    private int inFlight;
    private int maxInFlight;
    private int entered;

    public int Entered => Volatile.Read(ref entered);

    public int MaxInFlight => Volatile.Read(ref maxInFlight);

    public async Task EnterAsync(CancellationToken cancellationToken)
    {
        var current = Interlocked.Increment(ref inFlight);
        Interlocked.Increment(ref entered);
        UpdateMax(current);
        try
        {
            // Yield so a WhenAll sibling could overlap if priming were still concurrent.
            await Task.Delay(25, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref inFlight);
        }
    }

    private void UpdateMax(int current)
    {
        int snapshot;
        while (current > (snapshot = Volatile.Read(ref maxInFlight))
            && Interlocked.CompareExchange(ref maxInFlight, current, snapshot) != snapshot)
        {
        }
    }
}

internal sealed class BarrierNewsRepository(ConcurrentEntryGate gate) : CountingNewsRepository
{
    public override async Task<IReadOnlyList<NewsItem>> GetLatestAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetLatestAsync(count, cancellationToken);
    }

    public override async Task<int> GetPublishedCountAsync(NewsArchiveFilter filter = default, CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetPublishedCountAsync(filter, cancellationToken);
    }
}

internal sealed class BarrierArticlesRepository(ConcurrentEntryGate gate) : CacheCountingArticlesRepository
{
    public override async Task<int> GetPublishedCountAsync(CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetPublishedCountAsync(cancellationToken);
    }

    public override async Task<IReadOnlyList<ArticleItem>> GetLatestAsync(int count, CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetLatestAsync(count, cancellationToken);
    }
}

internal sealed class BarrierForumRepository(ConcurrentEntryGate gate) : CountingForumRepository
{
    public override async Task<IReadOnlyList<ForumCategoryItem>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetCategoriesAsync(cancellationToken);
    }

    public override async Task<int> GetTotalThreadCountAsync(CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetTotalThreadCountAsync(cancellationToken);
    }

    public override async Task<IReadOnlyList<ForumRecentThreadItem>> GetRecentThreadsAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetRecentThreadsAsync(count, cancellationToken);
    }

    public override async Task<IReadOnlyList<ForumRecentThreadItem>> GetLegacyDiscographyThreadsAsync(
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetLegacyDiscographyThreadsAsync(cancellationToken);
    }
}

internal sealed class BarrierQueenHistoryRepository(ConcurrentEntryGate gate) : CountingQueenHistoryRepository
{
    public override async Task<IReadOnlyList<QueenHistoryEvent>> GetOnThisDayAsync(
        DateOnly date,
        int count,
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetOnThisDayAsync(date, count, cancellationToken);
    }

    public override async Task<IReadOnlyList<QueenHistoryEvent>> GetAroundThisDayAsync(
        DateOnly date,
        int dayWindow,
        int count,
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetAroundThisDayAsync(date, dayWindow, count, cancellationToken);
    }
}

internal sealed class BarrierPhotoRepository(ConcurrentEntryGate gate) : CountingPhotoRepository
{
    public override async Task<IReadOnlyList<PhotoCategory>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        await gate.EnterAsync(cancellationToken);
        return await base.GetCategoriesAsync(cancellationToken);
    }
}
