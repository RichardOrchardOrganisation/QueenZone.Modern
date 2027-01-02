using System.Collections;
using System.Reflection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheCoordinationTests
{
    private static readonly TimeSpan CoordinationTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task LatestNewsCacheKeys_are_isolated_by_count_until_version_bump()
    {
        var newsRepository = new CountingNewsRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();

        var latest3 = await service.GetLatestNewsAsync(3);
        var latest5 = await service.GetLatestNewsAsync(5);
        await service.GetLatestNewsAsync(3);
        await service.GetLatestNewsAsync(5);

        Assert.Equal(2, newsRepository.LatestCallCount);
        Assert.NotSame(latest3, latest5);

        service.InvalidateNewsCache();
        var latest3After = await service.GetLatestNewsAsync(3);

        Assert.Equal(3, newsRepository.LatestCallCount);
        Assert.NotSame(latest3, latest3After);
    }

    [Fact]
    public async Task Concurrent_cold_cache_hits_invoke_factory_once()
    {
        var load = new PendingNewsLoad();
        var newsRepository = new ControlledNewsRepository(load);
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();
        service.InvalidateNewsCache();
        var key = PublicQueryCacheKeys.LatestNews(fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!, 5);
        var tasks = Enumerable.Range(0, 12).Select(_ => service.GetLatestNewsAsync(5)).ToArray();

        try
        {
            await load.WaitUntilEnteredAsync();
            Assert.Equal(1, newsRepository.StartedCallCount);
            Assert.All(tasks, task => Assert.False(task.IsCompleted));
            Assert.Single(GetRetainedLoadGates([key]));
        }
        finally
        {
            load.Complete();
        }

        var results = await Task.WhenAll(tasks).WaitAsync(CoordinationTimeout);
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Equal(1, newsRepository.StartedCallCount);
        Assert.Empty(GetRetainedLoadGates([key]));
    }

    [Fact]
    public async Task Concurrent_cold_cache_hits_across_scoped_instances_invoke_factory_once()
    {
        // Production registers PublicQueryCacheService as scoped; gates must be process-wide.
        var loads = Enumerable.Range(0, 3).Select(_ => new PendingNewsLoad()).ToArray();
        var newsRepository = new ControlledNewsRepository(loads);
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var services = Enumerable.Range(0, 12)
            .Select(_ => fixture.Build())
            .ToArray();
        services[0].InvalidateNewsCache();
        var key = PublicQueryCacheKeys.LatestNews(fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!, 5);
        object? previousGate = null;

        for (var round = 0; round < loads.Length; round++)
        {
            fixture.MemoryCache.Remove(key);
            var tasks = services.Select(service => service.GetLatestNewsAsync(5)).ToArray();
            try
            {
                await loads[round].WaitUntilEnteredAsync();
                Assert.Equal(round + 1, newsRepository.StartedCallCount);
                Assert.All(tasks, task => Assert.False(task.IsCompleted));
                var currentGate = Assert.Single(GetRetainedLoadGates([key]));
                Assert.NotSame(previousGate, currentGate);
                previousGate = currentGate;
            }
            finally
            {
                loads[round].Complete();
            }

            var results = await Task.WhenAll(tasks).WaitAsync(CoordinationTimeout);
            Assert.All(results, result => Assert.Same(results[0], result));
            Assert.Equal(round + 1, newsRepository.StartedCallCount);
            Assert.Empty(GetRetainedLoadGates([key]));
        }
    }

    [Fact]
    public async Task Waiting_for_busy_cache_key_observes_cancellation()
    {
        var load = new PendingNewsLoad();
        var newsRepository = new ControlledNewsRepository(load);
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();
        var otherScope = fixture.Build();
        service.InvalidateNewsCache();
        var key = PublicQueryCacheKeys.LatestNews(fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!, 5);
        var first = service.GetLatestNewsAsync(5);
        using var cancellation = new CancellationTokenSource();
        var cancelled = otherScope.GetLatestNewsAsync(5, cancellation.Token);
        var survivingWaiter = otherScope.GetLatestNewsAsync(5);
        Task<IReadOnlyList<NewsItem>>? lateArrival = null;

        try
        {
            await load.WaitUntilEnteredAsync();
            var activeGate = Assert.Single(GetRetainedLoadGates([key]));
            Assert.False(cancelled.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(CoordinationTimeout));

            lateArrival = otherScope.GetLatestNewsAsync(5);
            Assert.False(survivingWaiter.IsCompleted);
            Assert.False(lateArrival.IsCompleted);
            Assert.Equal(1, newsRepository.StartedCallCount);
            Assert.Same(activeGate, Assert.Single(GetRetainedLoadGates([key])));
        }
        finally
        {
            load.Complete();
        }

        var results = await Task.WhenAll(first, survivingWaiter, lateArrival!).WaitAsync(CoordinationTimeout);
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Equal(1, newsRepository.StartedCallCount);
        Assert.Empty(GetRetainedLoadGates([key]));
    }

    [Fact]
    public async Task GetLatestNewsAsync_PreCancelledCaller_ReclaimsGateAndAllowsRetry()
    {
        var load = new PendingNewsLoad();
        var repository = new ControlledNewsRepository(load);
        using var fixture = new PublicQueryCacheFixture
        {
            News = repository,
        };
        var service = fixture.Build();
        service.InvalidateNewsCache();
        var key = PublicQueryCacheKeys.LatestNews(fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!, 5);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetLatestNewsAsync(5, cancellation.Token));

        Assert.Equal(0, repository.StartedCallCount);
        Assert.Empty(GetRetainedLoadGates([key]));
        var retry = service.GetLatestNewsAsync(5);
        try
        {
            await load.WaitUntilEnteredAsync();
            Assert.Single(GetRetainedLoadGates([key]));
        }
        finally
        {
            load.Complete();
        }

        await retry.WaitAsync(CoordinationTimeout);
        Assert.Equal(1, repository.StartedCallCount);
        Assert.Empty(GetRetainedLoadGates([key]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetLatestNewsAsync_FailedOrCancelledFactory_PreservesWaitersAndAllowsRetry(bool cancelFactory)
    {
        var failedLoad = new PendingNewsLoad();
        var successfulLoad = new PendingNewsLoad();
        var repository = new ControlledNewsRepository(failedLoad, successfulLoad);
        using var fixture = new PublicQueryCacheFixture
        {
            News = repository,
        };
        var service = fixture.Build();
        var otherScope = fixture.Build();
        service.InvalidateNewsCache();
        var key = PublicQueryCacheKeys.LatestNews(fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!, 5);
        using var cancellation = new CancellationTokenSource();
        var first = service.GetLatestNewsAsync(5, cancellation.Token);
        var waiting = otherScope.GetLatestNewsAsync(5);
        Task<IReadOnlyList<NewsItem>>? lateArrival = null;

        try
        {
            await failedLoad.WaitUntilEnteredAsync();
            var activeGate = Assert.Single(GetRetainedLoadGates([key]));
            if (cancelFactory)
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(CoordinationTimeout));
            }
            else
            {
                failedLoad.Fail();
                await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(CoordinationTimeout));
            }

            await successfulLoad.WaitUntilEnteredAsync();
            // A new caller must join the promoted waiter, not create a second active gate.
            lateArrival = otherScope.GetLatestNewsAsync(5);
            Assert.False(waiting.IsCompleted);
            Assert.False(lateArrival.IsCompleted);
            Assert.Equal(2, repository.StartedCallCount);
            Assert.Same(activeGate, Assert.Single(GetRetainedLoadGates([key])));
        }
        finally
        {
            failedLoad.Complete();
            successfulLoad.Complete();
        }

        var results = await Task.WhenAll(waiting, lateArrival!).WaitAsync(CoordinationTimeout);
        Assert.Same(results[0], results[1]);
        Assert.Same(results[0], await service.GetLatestNewsAsync(5));
        Assert.Equal(2, repository.StartedCallCount);
        Assert.Empty(GetRetainedLoadGates([key]));
    }

    [Fact]
    public async Task GetLatestNewsAsync_DifferentKeys_LoadConcurrently()
    {
        var firstLoad = new PendingNewsLoad();
        var secondLoad = new PendingNewsLoad();
        var repository = new ControlledNewsRepository(firstLoad, secondLoad);
        using var fixture = new PublicQueryCacheFixture
        {
            News = repository,
        };
        var service = fixture.Build();
        var otherScope = fixture.Build();
        service.InvalidateNewsCache();
        var version = fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.NewsVersion)!;
        var keys = new[] { PublicQueryCacheKeys.LatestNews(version, 5), PublicQueryCacheKeys.LatestNews(version, 6) };
        var first = service.GetLatestNewsAsync(5);
        var second = otherScope.GetLatestNewsAsync(6);

        try
        {
            await Task.WhenAll(firstLoad.WaitUntilEnteredAsync(), secondLoad.WaitUntilEnteredAsync());
            Assert.Equal(2, repository.StartedCallCount);
            Assert.Equal(2, GetRetainedLoadGates(keys).Length);
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
        }
        finally
        {
            firstLoad.Complete();
            secondLoad.Complete();
        }

        await Task.WhenAll(first, second).WaitAsync(CoordinationTimeout);
        Assert.Empty(GetRetainedLoadGates(keys));
    }

    [Fact]
    public async Task GetPhotoCategoryPageAsync_ManyPagesAndVersions_DoesNotRetainCompletedGates()
    {
        const int versionCount = 8;
        const int pagesPerVersion = 256;
        var repository = new CountingPhotoRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Photo = repository,
        };
        var service = fixture.Build();
        var keys = new List<string>();

        for (var versionIndex = 0; versionIndex < versionCount; versionIndex++)
        {
            service.InvalidatePhotoCache();
            var version = fixture.MemoryCache.Get<string>(PublicQueryCacheKeys.PhotoVersion)!;
            keys.AddRange(Enumerable.Range(1, pagesPerVersion)
                .Select(page => PublicQueryCacheKeys.PhotoCategoryPage(version, 1, page, 24)));
            Assert.Empty(GetRetainedLoadGates(keys));

            for (var page = 1; page <= pagesPerVersion; page++)
            {
                await service.GetPhotoCategoryPageAsync(1, page, 24);
            }

            Assert.Empty(GetRetainedLoadGates(keys));
        }

        // The old process-lifetime dictionary would retain all 2,048 workload gates. The new
        // registry returns from zero to zero after every version, without an RSS/GC assertion.
        Assert.Equal(2_048, keys.Count);
        Assert.Equal(keys.Count, repository.PageCallCount);
        Assert.Empty(GetRetainedLoadGates(keys));
    }

    [Fact]
    public async Task PublicWarmupService_times_out_slow_cache_prime()
    {
        var newsRepository = new CancellationBlockingNewsRepository();
        var articlesRepository = new CacheCountingArticlesRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Articles = articlesRepository,
        };
        var cache = fixture.Build();
        await using var provider = CreateWarmupProvider(cache);
        var warmup = new PublicWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<PublicWarmupService>.Instance,
            TimeSpan.FromMilliseconds(50));

        var failure = await Assert.ThrowsAsync<PublicWarmupException>(() =>
            warmup.WarmPublicCachesAsync());

        await newsRepository.WaitUntilEnteredAsync();
        Assert.Single(failure.InnerExceptions);
        Assert.IsAssignableFrom<OperationCanceledException>(failure.InnerExceptions[0]);
        Assert.Equal(PublicWarmupService.StepCount - 1, failure.Succeeded);
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);
        Assert.Equal(1, articlesRepository.LatestCallCount);
    }

    [Fact]
    public async Task PublicWarmupService_continues_after_first_step_timeout()
    {
        var newsRepository = new ImmediateTimeoutNewsRepository();
        var articlesRepository = new CacheCountingArticlesRepository();
        var forumRepository = new CountingForumRepository();
        var historyRepository = new CountingQueenHistoryRepository();
        var photoRepository = new CountingPhotoRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Articles = articlesRepository,
            Forum = forumRepository,
            History = historyRepository,
            Photo = photoRepository,
        };
        var cache = fixture.Build();
        await using var provider = CreateWarmupProvider(cache);
        var warmup = new PublicWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<PublicWarmupService>.Instance,
            TimeSpan.FromSeconds(2));

        var failure = await Assert.ThrowsAsync<PublicWarmupException>(() =>
            warmup.WarmPublicCachesAsync());

        Assert.Equal(PublicWarmupService.StepCount - 1, failure.Succeeded);
        Assert.Equal(1, failure.Failed);
        Assert.Equal(0, failure.Skipped);
        Assert.True(failure.Partial);
        Assert.Equal(1, newsRepository.PublishedCountCallCount);
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);
        Assert.Equal(1, articlesRepository.LatestCallCount);
        Assert.Equal(1, forumRepository.CategoriesCallCount);
        Assert.Equal(1, forumRepository.ThreadCountCallCount);
        Assert.Equal(1, forumRepository.RecentThreadsCallCount);
        Assert.Equal(1, historyRepository.OnThisDayCallCount);
        Assert.Equal(1, historyRepository.AroundThisDayCallCount);
        Assert.Equal(1, photoRepository.CategoriesCallCount);
    }

    [Fact]
    public async Task PublicWarmupService_primes_cache_steps_serially()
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
        await using var provider = CreateWarmupProvider(cache);
        var warmup = new PublicWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<PublicWarmupService>.Instance,
            TimeSpan.FromSeconds(2));

        await warmup.WarmPublicCachesAsync();

        Assert.Equal(1, gate.MaxInFlight);
        Assert.Equal(PublicWarmupService.StepCount, gate.Entered);
    }

    [Fact]
    public async Task PublicWarmupService_stops_remaining_steps_when_cancelled()
    {
        var newsRepository = new CancellationBlockingNewsRepository();
        var articlesRepository = new CacheCountingArticlesRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Articles = articlesRepository,
        };
        var cache = fixture.Build();
        await using var provider = CreateWarmupProvider(cache);
        var warmup = new PublicWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<PublicWarmupService>.Instance,
            TimeSpan.FromSeconds(2));
        using var cancelled = new CancellationTokenSource();
        var priming = warmup.WarmPublicCachesAsync(cancelled.Token);

        await newsRepository.WaitUntilEnteredAsync();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => priming);
        Assert.Equal(0, articlesRepository.PublishedCountCallCount);
        Assert.Equal(0, articlesRepository.LatestCallCount);
    }

    [Fact]
    public async Task OnThisDayCacheVariesByDateAndCount()
    {
        var historyRepository = new CountingQueenHistoryRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            History = historyRepository,
        };
        var service = fixture.Build();

        var july6Count3First = await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        var july6Count3Second = await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        var july7Count3 = await service.GetOnThisDayAsync(new DateOnly(2026, 7, 7), 3);
        var july6Count4 = await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 4);
        var aroundFirst = await service.GetAroundThisDayAsync(new DateOnly(2026, 7, 6), 7, 3);
        var aroundSecond = await service.GetAroundThisDayAsync(new DateOnly(2026, 7, 6), 7, 3);

        Assert.Same(july6Count3First, july6Count3Second);
        Assert.Same(aroundFirst, aroundSecond);
        Assert.NotSame(july6Count3First, july7Count3);
        Assert.NotSame(july6Count3First, july6Count4);
        Assert.Equal("on-this-day:2026-07-06:3", july6Count3First[0].Title);
        Assert.Equal("on-this-day:2026-07-07:3", july7Count3[0].Title);
        Assert.Equal("on-this-day:2026-07-06:4", july6Count4[0].Title);
        Assert.Equal(3, historyRepository.OnThisDayCallCount);
        Assert.Equal(1, historyRepository.AroundThisDayCallCount);
    }

    [Fact]
    public async Task Concurrent_random_quote_cold_hits_load_published_pool_once()
    {
        var quoteRepository = new SlowCountingQuoteRepository(
            TimeSpan.FromMilliseconds(100),
            new QuoteItem(1, "Published one", "Freddie", DateTime.UtcNow, true),
            new QuoteItem(2, "Published two", "Brian", DateTime.UtcNow, true));
        using var fixture = new PublicQueryCacheFixture
        {
            Quote = quoteRepository,
        };
        var service = fixture.Build();

        var tasks = Enumerable.Range(0, 12)
            .Select(_ => service.GetRandomPublishedQuoteAsync())
            .ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(1, quoteRepository.AllCallCount);
        Assert.All(tasks, t => Assert.NotNull(t.Result));
    }

    private static ServiceProvider CreateWarmupProvider(PublicQueryCacheService cache)
    {
        var services = new ServiceCollection();
        services.AddSingleton(cache);
        return services.BuildServiceProvider();
    }

    // The retained coordination-object count is an architectural contract, so inspect the
    // registry rather than source text or GC/RSS. Filter to this test's unique cache versions
    // to avoid interference from other test classes loading unrelated keys in parallel.
    private static object[] GetRetainedLoadGates(IEnumerable<string> keys)
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        // Locking a reflected object as object would take a different monitor from the store.
        var sync = Assert.IsType<Lock>(typeof(PublicQueryCacheStore).GetField("LoadGatesSync", flags)!.GetValue(null));
        lock (sync)
        {
            var gates = (IDictionary)typeof(PublicQueryCacheStore).GetField("LoadGates", flags)!.GetValue(null)!;
            return keys.Select(key => gates[key]).OfType<object>().ToArray();
        }
    }

}
