using QueenZone.Data;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web.Tests;

public sealed class LargeSitemapForumRepository : IForumRepository
{
    private readonly IForumRepository inner = new InMemoryForumRepository(
        SampleForumData.CreateSeedCategories(), SampleForumData.CreateSeedStats());

    public Task<IReadOnlyList<ForumCategoryItem>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        return inner.GetCategoriesAsync(cancellationToken);
    }

    public Task<ForumCategoryItem?> GetCategoryByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return inner.GetCategoryByIdAsync(id, cancellationToken);
    }

    public Task<ForumCategoryTopicsPage> GetCategoryTopicsPageAsync(int forumId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        return inner.GetCategoryTopicsPageAsync(forumId, page, pageSize, cancellationToken);
    }

    public Task<ForumTopicPostsPage?> GetTopicPostsPageAsync(int topicId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        return inner.GetTopicPostsPageAsync(topicId, page, pageSize, cancellationToken);
    }

    public Task<int> GetTotalThreadCountAsync(CancellationToken cancellationToken = default)
    {
        return inner.GetTotalThreadCountAsync(cancellationToken);
    }

    public Task<IReadOnlyList<ForumRecentThreadItem>> GetRecentThreadsAsync(int count, CancellationToken cancellationToken = default)
    {
        return inner.GetRecentThreadsAsync(count, cancellationToken);
    }

    public Task<IReadOnlyList<ForumRecentThreadItem>> GetLegacyDiscographyThreadsAsync(CancellationToken cancellationToken = default)
    {
        return inner.GetLegacyDiscographyThreadsAsync(cancellationToken);
    }

    public Task<ForumArchiveStats> GetArchiveStatsAsync(CancellationToken cancellationToken = default)
    {
        return inner.GetArchiveStatsAsync(cancellationToken);
    }

    public Task<int> GetTopicSitemapCountAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ForumSitemapLimits.MaxUrlsPerFile);
    }

    public Task<IReadOnlyList<ForumTopicSitemapItem>> GetTopicSitemapPageAsync(int offset, int pageSize, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ForumTopicSitemapItem> topics = Enumerable.Range(1, ForumSitemapLimits.MaxUrlsPerFile)
            .Skip(offset)
            .Take(pageSize)
            .Select(id => new ForumTopicSitemapItem(
                id, "Queen live concert archive discussion " + new string('a', 160), null))
            .ToArray();
        return Task.FromResult(topics);
    }

    public Task<ForumSearchPage> SearchForumAsync(string query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        return inner.SearchForumAsync(query, page, pageSize, cancellationToken);
    }

    public Task<ForumLegacyPostLocation?> FindLegacyPostAsync(int legacyPostId, CancellationToken cancellationToken = default)
    {
        return inner.FindLegacyPostAsync(legacyPostId, cancellationToken);
    }
}
