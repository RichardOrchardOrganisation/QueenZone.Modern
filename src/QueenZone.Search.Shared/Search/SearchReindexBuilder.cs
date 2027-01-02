using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Routing;

namespace QueenZone.Search.Shared;

/// <summary>
/// Repeatable batch job that rebuilds <c>SearchDocument</c> rows for one or more content types by
/// reading the same public repositories the archive pages already use — so the visibility rules
/// applied there (published/display flags) are exactly the rules search inherits. Lives in
/// QueenZone.Search.Shared (not QueenZone.Data) because it needs the same canonical-URL route helpers
/// (<see cref="NewsRoutes"/>, <see cref="ForumRoutes"/>, <see cref="ArticlesRoutes"/>) that
/// the public sitemap builders use for the same reason.
/// </summary>
/// <remarks>
/// Covers News, Forum threads, Community Articles, legacy Articles, Biography, Discography,
/// Songs, Timeline, and Fan Performances. Photography is not yet wired in — it needs the same
/// three-step treatment (paginate the existing public repository, map to
/// <see cref="SearchDocumentEntity"/>, call <see cref="ISearchIndexService.ReplaceContentTypeAsync"/>)
/// and can be added as an additional <c>Reindex*Async</c> method following the pattern below.
/// Freddie Tribute content is deliberately not indexed — <see cref="SiteSearchExclusion"/>
/// excludes tribute content types (including <c>freddie-tribute</c>) and tribute source-key
/// prefixes from <c>SearchDocument</c> writes, leftover cleanup, and
/// <c>dbo.SearchDocument_Search</c>.
/// </remarks>
public sealed class SearchReindexBuilder(
    ISearchIndexService searchIndexService,
    INewsRepository newsRepository,
    IForumRepository forumRepository,
    IArticleRepository articleRepository,
    IArticlesRepository articlesRepository,
    CatalogSearchReindexer catalogReindexer)
{
    private const int BatchSize = 200;
    private const int ArchivePageSize = 100;

    /// <param name="onContentTypeStarted">
    /// Optional progress callback with the <see cref="SiteSearchContentType"/> key about to be replaced.
    /// Used by the admin background job UI; ignored by startup seed and unit tests.
    /// </param>
    public async Task ReindexAllAsync(
        Action<string>? onContentTypeStarted = null,
        CancellationToken cancellationToken = default)
    {
        await RunContentTypeAsync(SiteSearchContentType.News, () => ReindexNewsAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Forum, () => ReindexForumAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Article, () => ReindexArticlesAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.LegacyArticle, () => ReindexLegacyArticlesAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Biography, () => ReindexBiographyAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Discography, () => ReindexDiscographyAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Song, () => ReindexSongsAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.Timeline, () => ReindexTimelineAsync(cancellationToken), onContentTypeStarted);
        await RunContentTypeAsync(SiteSearchContentType.FanPerformance, () => ReindexFanPerformancesAsync(cancellationToken), onContentTypeStarted);
        await searchIndexService.ReplaceContentTypeAsync(SiteSearchContentType.Tribute, [], cancellationToken);
    }

    private static async Task RunContentTypeAsync(
        string contentType,
        Func<Task> reindex,
        Action<string>? onContentTypeStarted)
    {
        onContentTypeStarted?.Invoke(contentType);
        await reindex();
    }

    public async Task ReindexNewsAsync(CancellationToken cancellationToken = default)
    {
        var totalCount = await newsRepository.GetPublishedCountAsync(cancellationToken: cancellationToken);
        var documents = new List<SearchDocumentEntity>();

        for (var page = 1; (page - 1) * ArchivePageSize < totalCount; page++)
        {
            var items = await newsRepository.GetArchivePageAsync(page, ArchivePageSize, cancellationToken: cancellationToken);
            var details = await newsRepository.GetByIdsAsync(items.Select(item => item.Id).ToArray(), cancellationToken);
            documents.AddRange(details.Select(MapNews));
        }

        await searchIndexService.ReplaceContentTypeAsync(SiteSearchContentType.News, documents, cancellationToken);
    }

    public async Task ReindexForumAsync(CancellationToken cancellationToken = default)
    {
        var totalCount = await forumRepository.GetTopicSitemapCountAsync(cancellationToken);
        var documents = new List<SearchDocumentEntity>();

        for (var offset = 0; offset < totalCount; offset += BatchSize)
        {
            var items = await forumRepository.GetTopicSitemapPageAsync(offset, BatchSize, cancellationToken);
            documents.AddRange(items.Select(MapForumThread));
        }

        await searchIndexService.ReplaceContentTypeAsync(SiteSearchContentType.Forum, documents, cancellationToken);
    }

    public async Task ReindexArticlesAsync(CancellationToken cancellationToken = default)
    {
        // Snapshot published IDs once so changes in list ordering cannot shift batch boundaries.
        var keys = await articleRepository.GetPublishedFeedKeysAsync(ct: cancellationToken);
        var documents = new List<SearchDocumentEntity>(keys.Count);
        foreach (var ids in keys.Select(key => key.CommunityId).Order().Chunk(BatchSize))
        {
            var items = await articleRepository.GetPublishedByIdsAsync(ids, includeBody: true, ct: cancellationToken);
            documents.AddRange(items.Select(MapArticle));
        }

        await searchIndexService.ReplaceContentTypeAsync(SiteSearchContentType.Article, documents, cancellationToken);
    }

    public async Task ReindexLegacyArticlesAsync(CancellationToken cancellationToken = default)
    {
        var totalCount = await articlesRepository.GetPublishedCountAsync(cancellationToken);
        var documents = new List<SearchDocumentEntity>();

        for (var page = 1; (page - 1) * ArchivePageSize < totalCount; page++)
        {
            var items = await articlesRepository.GetArchivePageAsync(page, ArchivePageSize, cancellationToken);
            foreach (var item in items)
            {
                var detail = await articlesRepository.GetByIdAsync(item.Id, cancellationToken);
                if (detail is not null)
                {
                    documents.Add(MapLegacyArticle(detail));
                }
            }
        }

        await searchIndexService.ReplaceContentTypeAsync(SiteSearchContentType.LegacyArticle, documents, cancellationToken);
    }

    public Task ReindexBiographyAsync(CancellationToken cancellationToken = default) =>
        catalogReindexer.ReindexBiographyAsync(cancellationToken);

    public Task ReindexDiscographyAsync(CancellationToken cancellationToken = default) =>
        catalogReindexer.ReindexDiscographyAsync(cancellationToken);

    public Task ReindexSongsAsync(CancellationToken cancellationToken = default) =>
        catalogReindexer.ReindexSongsAsync(cancellationToken);

    public Task ReindexTimelineAsync(CancellationToken cancellationToken = default) =>
        catalogReindexer.ReindexTimelineAsync(cancellationToken);

    public Task ReindexFanPerformancesAsync(CancellationToken cancellationToken = default) =>
        catalogReindexer.ReindexFanPerformancesAsync(cancellationToken);

    /// <summary>
    /// Maps one published legacy archive article to its <see cref="SearchDocumentEntity"/> shape.
    /// Exposed so admin publish/unpublish handlers can upsert a single document immediately rather
    /// than waiting for the next full reindex — see <c>Admin/Articles/Status.cshtml.cs</c>.
    /// </summary>
    public static SearchDocumentEntity MapLegacyArticle(ArticleItem item)
    {
        var plainBody = SearchDocumentText.ToPlainText(item.Body);
        return new SearchDocumentEntity
        {
            SourceKey = $"legacy-article:{item.Id}",
            ContentType = SiteSearchContentType.LegacyArticle,
            Title = item.Title,
            Body = plainBody,
            Summary = SearchDocumentText.Summarize(
                string.IsNullOrWhiteSpace(item.Excerpt) ? plainBody : item.Excerpt),
            Url = ArticlesRoutes.GetArticleDetailPath(item.Id, item.Title),
            PublishedAt = item.PublishedAt,
            Category = item.CategoryName,
        };
    }

    /// <summary>Stable search index identity for a published fan performance, e.g. <c>fan-performance:187</c>.</summary>
    public static string FanPerformanceSourceKey(int id) => $"fan-performance:{id}";

    /// <summary>
    /// Maps one visible fan performance to its <see cref="SearchDocumentEntity"/> shape. Exposed so
    /// admin publish/update/hide handlers can upsert or remove a single document immediately rather
    /// than waiting for the next full reindex.
    /// </summary>
    public static SearchDocumentEntity MapFanPerformance(FanPerformance performance) =>
        new()
        {
            SourceKey = FanPerformanceSourceKey(performance.Id),
            ContentType = SiteSearchContentType.FanPerformance,
            Title = performance.Title,
            Body = performance.Description,
            Summary = SearchDocumentText.Summarize(performance.Description),
            Url = FanPerformanceRoutes.GetIndexPath(),
            PublishedAt = performance.DateAdded,
            AuthorDisplayName = performance.PerformedBy,
        };

    /// <summary>Stable search index identity for a modern forum thread, e.g. <c>forum-thread:4521</c>.</summary>
    public static string ForumThreadSourceKey(int topicId) => $"forum-thread:{topicId}";

    /// <summary>
    /// Maps one published news item to its <see cref="SearchDocumentEntity"/> shape. Exposed so
    /// admin publish/unpublish handlers can upsert a single document immediately rather than
    /// waiting for the next full reindex — see <c>Admin/News/Action.cshtml.cs</c>.
    /// </summary>
    public static SearchDocumentEntity MapNews(NewsItem item)
    {
        var plainBody = SearchDocumentText.ToPlainText(item.Body);
        return new SearchDocumentEntity
        {
            SourceKey = $"news:{item.Id}",
            ContentType = SiteSearchContentType.News,
            Title = item.Title,
            Body = plainBody,
            Summary = SearchDocumentText.Summarize(
                string.IsNullOrWhiteSpace(item.Excerpt) ? plainBody : item.Excerpt),
            Url = NewsRoutes.GetNewsDetailPath(item),
            PublishedAt = item.PublishedAt,
        };
    }

    /// <summary>
    /// Maps one public forum thread to its title-oriented <see cref="SearchDocumentEntity"/> shape.
    /// Exposed so create/reply handlers can upsert a single document immediately rather than
    /// waiting for the next full reindex — see <c>ForumSearchIndexSynchronizer</c>.
    /// </summary>
    public static SearchDocumentEntity MapForumThread(ForumTopicSitemapItem item) =>
        new()
        {
            SourceKey = ForumThreadSourceKey(item.TopicId),
            ContentType = SiteSearchContentType.Forum,
            Title = item.Title,
            // Sitemap projection only carries the thread title, not post bodies — full post
            // text would need a dedicated bulk read from ModernForumPost; title-only indexing
            // is a deliberate scope trade-off for the initial reindex source (see remarks above).
            Body = item.Title,
            Summary = item.Title,
            Url = ForumRoutes.GetTopicCanonicalPath(item.TopicId, item.Title),
            PublishedAt = item.LastActivityAt,
        };

    /// <summary>
    /// Maps one published community article to its <see cref="SearchDocumentEntity"/> shape.
    /// Exposed for the same immediate-upsert reason as <see cref="MapNews"/> — see
    /// <c>Admin/Articles/Action.cshtml.cs</c>.
    /// </summary>
    public static SearchDocumentEntity MapArticle(PublishedArticleSubmission item)
    {
        var plainBody = SearchDocumentText.ToPlainText(item.Body);
        return new SearchDocumentEntity
        {
            SourceKey = $"article:{item.Slug}",
            ContentType = SiteSearchContentType.Article,
            Title = item.Title,
            Body = plainBody,
            Summary = SearchDocumentText.Summarize(
                string.IsNullOrWhiteSpace(item.Excerpt) ? plainBody : item.Excerpt),
            Url = ArticlesRoutes.GetCommunityArticleDetailPath(item.Slug),
            PublishedAt = item.PublishedAt,
            AuthorDisplayName = item.AuthorDisplayName,
        };
    }
}
