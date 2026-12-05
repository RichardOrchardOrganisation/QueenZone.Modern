using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal sealed class CountingLiveActivityQueryService : ILiveActivityQueryService
{
    public int CallCount { get; private set; }

    public int NextResult { get; set; } = 7;

    public Task<int> GetNewForumRepliesTodayAsync(CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult(NextResult);
    }
}

internal class CountingForumRepository : IForumRepository
{
    private readonly ForumCategoryItem category = new(
        1,
        "Cached forum",
        "Cached forum description.",
        12,
        new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc),
        "Cached thread",
        1);

    public int CategoriesCallCount { get; private set; }

    public int ThreadCountCallCount { get; private set; }

    public int RecentThreadsCallCount { get; private set; }

    public virtual Task<IReadOnlyList<ForumCategoryItem>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        CategoriesCallCount++;
        return Task.FromResult<IReadOnlyList<ForumCategoryItem>>([category]);
    }

    public virtual Task<int> GetTotalThreadCountAsync(CancellationToken cancellationToken = default)
    {
        ThreadCountCallCount++;
        return Task.FromResult(4);
    }

    public virtual Task<IReadOnlyList<ForumRecentThreadItem>> GetRecentThreadsAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        RecentThreadsCallCount++;
        return Task.FromResult<IReadOnlyList<ForumRecentThreadItem>>([
            new ForumRecentThreadItem(
                1001,
                "Cached recent thread",
                category.Id,
                category.Name,
                3,
                category.LastActivityAt ?? DateTime.UtcNow)
        ]);
    }

    public virtual Task<IReadOnlyList<ForumRecentThreadItem>> GetLegacyDiscographyThreadsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ForumRecentThreadItem>>([]);

    public Task<ForumArchiveStats> GetArchiveStatsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ForumArchiveStats(1, 4, 12));

    public Task<ForumCategoryItem?> GetCategoryByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult<ForumCategoryItem?>(id == category.Id ? category : null);

    public Task<ForumCategoryTopicsPage> GetCategoryTopicsPageAsync(int forumId, int page, int pageSize, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ForumTopicPostsPage?> GetTopicPostsPageAsync(int topicId, int page, int pageSize, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<int> GetTopicSitemapCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    public Task<IReadOnlyList<ForumTopicSitemapItem>> GetTopicSitemapPageAsync(int offset, int pageSize, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ForumTopicSitemapItem>>([]);

    public Task<ForumSearchPage> SearchForumAsync(string query, int page, int pageSize, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ForumLegacyPostLocation?> FindLegacyPostAsync(int legacyPostId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
