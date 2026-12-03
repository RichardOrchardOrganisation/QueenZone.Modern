using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfArticleReadRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task Articles_maps_latest_without_body()
    {
        var repository = CreateSeededRepository();

        var latest = await repository.GetLatestAsync(10);
        Assert.Equal(2, latest.Count);
        Assert.Equal("Second", latest[0].Title);
        // List mapping does not require body; Body is always empty on list items.
        Assert.Equal(string.Empty, latest[0].Body);
        Assert.Equal(string.Empty, latest[1].Body);
    }

    [Fact]
    public async Task Articles_maps_count_and_archive_page_without_body()
    {
        var repository = CreateSeededRepository();

        Assert.Equal(2, await repository.GetPublishedCountAsync());

        var page = await repository.GetArchivePageAsync(1, 1);
        Assert.Single(page);
        Assert.Equal(2, page[0].Id);
        Assert.Equal(string.Empty, page[0].Body);
    }

    [Fact]
    public async Task Articles_maps_detail_with_full_body()
    {
        var repository = CreateSeededRepository();

        var detail = await repository.GetByIdAsync(1);
        Assert.NotNull(detail);
        Assert.Equal("First", detail.Title);
        Assert.Equal("Body one is long enough for an excerpt", detail.Body);
        Assert.False(string.IsNullOrWhiteSpace(detail.Excerpt));
        Assert.Null(await repository.GetByIdAsync(999));
    }

    [Fact]
    public async Task Articles_maps_sitemap()
    {
        var repository = CreateSeededRepository();

        var sitemap = await repository.GetPublishedSitemapEntriesAsync();
        Assert.Equal(2, sitemap.Count);
    }

    [Fact]
    public async Task Articles_hydrates_feed_keys_without_body()
    {
        var repository = CreateSeededRepository();

        var keys = await repository.GetPublishedFeedKeysAsync();
        Assert.Equal(new[] { 1, 2 }, keys.Select(key => key.ArchiveId).OrderBy(id => id));
        var hydrated = await repository.GetPublishedByIdsAsync([1, 2]);
        Assert.Equal(2, hydrated.Count);
        Assert.All(hydrated, item => Assert.Equal(string.Empty, item.Body));
        Assert.Empty(await repository.GetPublishedByIdsAsync([]));
    }

    [Fact]
    public async Task Articles_list_with_body_preview_derives_excerpt_but_clears_body()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS ArticlesPreview (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                Source TEXT,
                CategoryName TEXT,
                IsPublished INTEGER NOT NULL
            );
            INSERT INTO ArticlesPreview (Id, Title, Body, PublishedAt, Source, CategoryName, IsPublished)
            VALUES
                (1, 'Previewed', 'Body one is long enough for an excerpt', '2020-01-01', 'BBC', 'News', 1);
            """);

        // Mirrors production list: truncated Body used only for excerpt, then discarded.
        const string listSelect = """
            SELECT Id, Title, substr(Body, 1, 2000) AS Body, PublishedAt, Source, CategoryName, IsPublished
            FROM ArticlesPreview
            WHERE IsPublished = 1
            """;

        var repository = new EfArticlesRepository(
            DbContext,
            new ArticleRepositorySqlTemplates(
                LatestSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM ArticlesPreview WHERE IsPublished = 1",
                ArchivePageSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {1} OFFSET {0}",
                ByIdSql: listSelect + " AND Id = {0}",
                SitemapSql: """
                SELECT Id, Title, PublishedAt, CAST(NULL AS TEXT) AS Slug
                FROM ArticlesPreview WHERE IsPublished = 1
                """));

        var latest = await repository.GetLatestAsync(1);
        Assert.Single(latest);
        Assert.False(string.IsNullOrWhiteSpace(latest[0].Excerpt));
        Assert.Equal(string.Empty, latest[0].Body);
    }

    [Fact]
    public async Task Articles_archive_pages_beyond_the_first_hundred_from_sql()
    {
        var repository = await CreateLargeArchiveAsync();

        Assert.Equal(120, await repository.GetPublishedCountAsync());

        var pageSix = await repository.GetArchivePageAsync(6, 20);
        Assert.Equal(20, pageSix.Count);
        Assert.Equal(20, pageSix[0].Id);
        Assert.Equal(1, pageSix[^1].Id);
        Assert.DoesNotContain(pageSix, item => item.Id > 20);
        Assert.Contains(pageSix, item => item.Id == 15 && item.Title == "Overlay on feature 15");
    }

    [Fact]
    public async Task Articles_first_page_does_not_promote_old_overlay()
    {
        var repository = await CreateLargeArchiveAsync();

        var pageOne = await repository.GetArchivePageAsync(1, 20);
        Assert.Equal(20, pageOne.Count);
        Assert.DoesNotContain(pageOne, item => item.Id == 15);
    }

    [Fact]
    public async Task Articles_latest_uses_sql_limit_on_large_archive()
    {
        var repository = await CreateLargeArchiveAsync();

        var latest = await repository.GetLatestAsync(5);
        Assert.Equal(5, latest.Count);
        Assert.Equal(120, latest[0].Id);
        Assert.Equal(116, latest[^1].Id);
    }

    private EfArticlesRepository CreateSeededRepository()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS Articles (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                Source TEXT,
                CategoryName TEXT,
                IsPublished INTEGER NOT NULL
            );
            INSERT INTO Articles (Id, Title, Body, PublishedAt, Source, CategoryName, IsPublished)
            VALUES
                (1, 'First', 'Body one is long enough for an excerpt', '2020-01-01', 'BBC', 'News', 1),
                (2, 'Second', 'Body two', '2020-02-01', NULL, NULL, 1);
            """);

        // List SQL projects empty Body (no ARTICLE_TEXT LOB) — mapping must still work.
        const string listSelect = """
            SELECT Id, Title, CAST('' AS TEXT) AS Body, PublishedAt, Source, CategoryName, IsPublished
            FROM Articles
            WHERE IsPublished = 1
            """;
        const string detailSelect = """
            SELECT Id, Title, Body, PublishedAt, Source, CategoryName, IsPublished
            FROM Articles
            WHERE IsPublished = 1
            """;

        return new EfArticlesRepository(
            DbContext,
            new ArticleRepositorySqlTemplates(
                LatestSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM Articles WHERE IsPublished = 1",
                ArchivePageSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {1} OFFSET {0}",
                ByIdSql: detailSelect + " AND Id = {0}",
                SitemapSql: """
                SELECT Id, Title, PublishedAt, CAST(NULL AS TEXT) AS Slug
                FROM Articles WHERE IsPublished = 1
                ORDER BY PublishedAt DESC, Id DESC
                """
            )
            {
                FeedKeysSql = "SELECT Id, PublishedAt FROM Articles WHERE IsPublished = 1",
                ByIdsSql = listSelect + " AND Id = {0}"
            });
    }

    private async Task<EfArticlesRepository> CreateLargeArchiveAsync()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS ArticlesPaged (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                Source TEXT,
                CategoryName TEXT,
                IsPublished INTEGER NOT NULL
            );
            """);
        for (var id = 1; id <= 120; id++)
        {
            DbContext.Database.ExecuteSqlRaw(
                """
                INSERT INTO ArticlesPaged (Id, Title, Body, PublishedAt, Source, CategoryName, IsPublished)
                VALUES ({0}, {1}, 'Body', {2}, NULL, 'Features', 1);
                """,
                id,
                $"Archive feature {id:000}",
                new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(id).ToString("yyyy-MM-dd"));
        }

        const string listSelect = """
            SELECT Id, Title, CAST('' AS TEXT) AS Body, PublishedAt, Source, CategoryName, IsPublished
            FROM ArticlesPaged
            WHERE IsPublished = 1
            """;
        var editorial = new InMemoryEditorialArticleRepository();
        var overlay = await editorial.SaveDraftAsync(
            new EditorialArticleDraft(
                null,
                15,
                null,
                "Overlay on feature 15",
                null,
                "Overlay excerpt",
                "<p>Overlay body</p>",
                "Archive Editor",
                "Features",
                "overlay",
                null,
                "editors/admin/015.webp",
                DateTimeOffset.Parse("2026-09-01T00:00:00Z")),
            "admin");
        await editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Published, "admin");

        return new EfArticlesRepository(
            DbContext,
            new ArticleRepositorySqlTemplates(
                LatestSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM ArticlesPaged WHERE IsPublished = 1",
                ArchivePageSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {1} OFFSET {0}",
                ByIdSql: listSelect + " AND Id = {0}",
                SitemapSql: """
                SELECT Id, Title, PublishedAt, CAST(NULL AS TEXT) AS Slug
                FROM ArticlesPaged WHERE IsPublished = 1
                """
            ),
            editorialArticles: editorial);
    }
}
