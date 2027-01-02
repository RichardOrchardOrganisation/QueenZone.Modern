using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal class CountingNewsRepository : INewsRepository
{
    public int LatestCallCount { get; private set; }

    public int PublishedCountCallCount { get; private set; }

    public int ArchivePageCallCount { get; private set; }

    public virtual Task<IReadOnlyList<NewsItem>> GetLatestAsync(int count, CancellationToken cancellationToken = default)
    {
        LatestCallCount++;
        var item = new NewsItem(
            1,
            $"Cached news {LatestCallCount}",
            "Cached news excerpt.",
            "Cached news body.",
            new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc),
            null,
            true);
        return Task.FromResult<IReadOnlyList<NewsItem>>([item]);
    }

    public virtual Task<int> GetPublishedCountAsync(NewsArchiveFilter filter = default, CancellationToken cancellationToken = default)
    {
        PublishedCountCallCount++;
        return Task.FromResult(PublishedCountCallCount);
    }

    public Task<IReadOnlyList<NewsItem>> GetArchivePageAsync(
        int page,
        int pageSize,
        NewsArchiveFilter filter = default,
        CancellationToken cancellationToken = default)
    {
        ArchivePageCallCount++;
        var item = new NewsItem(
            page,
            $"Cached archive {page}:{pageSize}:{filter.DecadeStartYear}:{filter.Year}",
            "Cached news excerpt.",
            "Cached news body.",
            new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc),
            null,
            true);
        return Task.FromResult<IReadOnlyList<NewsItem>>([item]);
    }

    public Task<NewsArchiveYearRange> GetArchiveYearRangeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new NewsArchiveYearRange(null, null));

    public Task<NewsItem?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult<NewsItem?>(null);

    public Task<IReadOnlyList<NewsItem>> GetByIdsAsync(
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<NewsItem>>([]);

    public Task<IReadOnlyList<SitemapContentEntry>> GetPublishedSitemapEntriesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SitemapContentEntry>>([]);

    public Task<NewsSearchPage> SearchAsync(string query, int page, int pageSize, CancellationToken cancellationToken = default) =>
        Task.FromResult(new NewsSearchPage([], 0, page, pageSize));
}

internal class CacheCountingArticlesRepository : IArticlesRepository
{
    private readonly ArticleItem item = new(
        1,
        "Cached article",
        "Cached article excerpt.",
        "Cached article body.",
        new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc),
        null,
        null,
        true);

    public int PublishedCountCallCount { get; private set; }

    public int LatestCallCount { get; private set; }

    public int ArchivePageCallCount { get; private set; }

    public virtual Task<int> GetPublishedCountAsync(CancellationToken cancellationToken = default)
    {
        PublishedCountCallCount++;
        return Task.FromResult(1);
    }

    public Task<IReadOnlyList<ArticleFeedKey>> GetPublishedFeedKeysAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ArticleFeedKey>>(
            [ArticleFeedKey.Archive(item.Id, item.PublishedAt)]);

    public Task<IReadOnlyList<ArticleItem>> GetPublishedByIdsAsync(
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ArticleItem>>(
            ids.Contains(item.Id) ? [item] : []);

    public virtual Task<IReadOnlyList<ArticleItem>> GetLatestAsync(int count, CancellationToken cancellationToken = default)
    {
        LatestCallCount++;
        return Task.FromResult<IReadOnlyList<ArticleItem>>([item]);
    }

    public Task<IReadOnlyList<ArticleItem>> GetArchivePageAsync(int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ArchivePageCallCount++;
        return Task.FromResult<IReadOnlyList<ArticleItem>>([
            item with { Id = page, Title = $"Cached article page {page}:{pageSize}" }
        ]);
    }

    public Task<IReadOnlyList<ArticleItem>> GetPublishedDetailsByIdsAsync(
        IReadOnlyCollection<int> ids, CancellationToken cancellationToken = default) =>
        GetPublishedByIdsAsync(ids, cancellationToken);

    public Task<ArticleItem?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult<ArticleItem?>(id == item.Id ? item : null);

    public Task<IReadOnlyList<SitemapContentEntry>> GetPublishedSitemapEntriesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SitemapContentEntry>>([new SitemapContentEntry(item.Id, item.Title, item.PublishedAt)]);
}

internal sealed class CountingCommunityArticleRepository : IArticleRepository
{
    private readonly PublishedArticleSubmission item = new(
        Guid.NewGuid(),
        "Cached community article",
        "cached-community-article",
        "Cached community excerpt.",
        string.Empty,
        null,
        null,
        DateTimeOffset.Parse("2026-07-06T00:00:00Z"),
        "Cached Author",
        20);

    public int PageCallCount { get; private set; }

    public Task<int> GetCountAsync(string? tag = null, CancellationToken ct = default) =>
        Task.FromResult(1);

    public Task<IReadOnlyList<ArticleFeedKey>> GetPublishedFeedKeysAsync(
        string? tag = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ArticleFeedKey>>(
            [ArticleFeedKey.Community(item.Id, item.PublishedAt.UtcDateTime)]);

    public Task<IReadOnlyList<PublishedArticleSubmission>> GetPublishedByIdsAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PublishedArticleSubmission>>(
            ids.Contains(item.Id) ? [item] : []);

    public Task<IReadOnlyList<PublishedArticleSubmission>> GetPageAsync(
        int page,
        int pageSize,
        string? tag = null,
        CancellationToken ct = default)
    {
        PageCallCount++;
        return Task.FromResult<IReadOnlyList<PublishedArticleSubmission>>([item]);
    }

    public Task<PublishedArticleSubmission?> GetBySlugAsync(string slug, CancellationToken ct = default) =>
        Task.FromResult<PublishedArticleSubmission?>(slug == item.Slug ? item : null);

    public Task<(PublishedArticleSubmission? Previous, PublishedArticleSubmission? Next)> GetAdjacentAsync(
        DateTimeOffset publishedAt,
        CancellationToken ct = default) =>
        Task.FromResult<(PublishedArticleSubmission?, PublishedArticleSubmission?)>((null, null));

    public Task<IReadOnlyList<PublishedArticleSubmission>> GetSitemapEntriesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PublishedArticleSubmission>>([item]);
}
