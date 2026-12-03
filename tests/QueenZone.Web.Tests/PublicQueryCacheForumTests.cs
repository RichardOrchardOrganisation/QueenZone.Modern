using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheForumTests
{
    [Fact]
    public async Task ForumCategoriesAndThreadCountAreCached()
    {
        var forumRepository = new CountingForumRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Forum = forumRepository,
        };
        var service = fixture.Build();

        await service.GetForumCategoriesAsync();
        await service.GetForumCategoriesAsync();
        await service.GetForumThreadCountAsync();
        await service.GetForumThreadCountAsync();
        await service.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount);
        await service.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount);

        Assert.Equal(1, forumRepository.CategoriesCallCount);
        Assert.Equal(1, forumRepository.ThreadCountCallCount);
        Assert.Equal(1, forumRepository.RecentThreadsCallCount);
    }

    [Fact]
    public async Task InvalidateForumStatsCache_evicts_categories_thread_count_and_recent_threads()
    {
        var forumRepository = new CountingForumRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Forum = forumRepository,
        };
        var service = fixture.Build();

        await service.GetForumCategoriesAsync();
        await service.GetForumThreadCountAsync();
        await service.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount);

        service.InvalidateForumStatsCache();

        await service.GetForumCategoriesAsync();
        await service.GetForumThreadCountAsync();
        await service.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount);

        Assert.Equal(2, forumRepository.CategoriesCallCount);
        Assert.Equal(2, forumRepository.ThreadCountCallCount);
        Assert.Equal(2, forumRepository.RecentThreadsCallCount);
    }

    [Fact]
    public async Task LiveActivityCountIsCachedForTheConfiguredDuration()
    {
        var liveActivityQuery = new CountingLiveActivityQueryService { NextResult = 2 };
        using var fixture = new PublicQueryCacheFixture
        {
            LiveActivityQuery = liveActivityQuery,
        };
        var service = fixture.Build();

        var first = await service.GetLiveActivityNewForumRepliesTodayAsync();
        liveActivityQuery.NextResult = 5;
        var second = await service.GetLiveActivityNewForumRepliesTodayAsync();

        Assert.Equal(2, first);
        Assert.Equal(2, second);
        Assert.Equal(1, liveActivityQuery.CallCount);
    }
}
