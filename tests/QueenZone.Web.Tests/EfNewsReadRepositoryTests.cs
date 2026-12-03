using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfNewsReadRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task News_maps_latest_without_body()
    {
        var (repository, _) = await CreateSeededRepositoryAsync();

        var latest = await repository.GetLatestAsync(5);
        Assert.Equal(2, latest.Count);
        Assert.Equal(11, latest[0].Id);
        Assert.Equal("Ex2", latest[0].Excerpt);
        Assert.Equal(string.Empty, latest[0].Body);
        Assert.Equal(string.Empty, latest[1].Body);
    }

    [Fact]
    public async Task News_maps_count_and_archive_page_without_body()
    {
        var (repository, _) = await CreateSeededRepositoryAsync();

        Assert.Equal(2, await repository.GetPublishedCountAsync());
        var page = await repository.GetArchivePageAsync(1, 1);
        Assert.Single(page);
        Assert.Equal(string.Empty, page[0].Body);
    }

    [Fact]
    public async Task News_maps_detail_and_submitter()
    {
        var (repository, submitterMemberId) = await CreateSeededRepositoryAsync();

        var detail = await repository.GetByIdAsync(10);
        Assert.NotNull(detail);
        Assert.Equal("Headline", detail.Title);
        Assert.Equal("Full body text for detail", detail.Body);
        Assert.Equal(submitterMemberId, detail.SubmitterMemberId);
        Assert.Equal("News Submitter", detail.SubmitterDisplayName);
        Assert.Null(await repository.GetByIdAsync(404));
    }

    [Fact]
    public async Task News_batch_deduplicates_and_maps_submitter()
    {
        var (repository, submitterMemberId) = await CreateSeededRepositoryAsync();

        var batched = await repository.GetByIdsAsync([10, 11, 10, 404]);
        Assert.Equal(2, batched.Count);
        Assert.Contains(batched, item => item.Id == 10 && item.SubmitterMemberId == submitterMemberId);
        Assert.Contains(batched, item => item.Id == 11);
        Assert.Empty(await repository.GetByIdsAsync([]));
    }

    [Fact]
    public async Task News_maps_sitemap()
    {
        var (repository, _) = await CreateSeededRepositoryAsync();

        Assert.Equal(2, (await repository.GetPublishedSitemapEntriesAsync()).Count);
    }

    [Fact]
    public async Task News_decade_filter_pushes_the_date_bound_into_sql_instead_of_filtering_a_loaded_page()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS NewsRows (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Excerpt TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                SourceUrl TEXT,
                IsPublished INTEGER NOT NULL,
                Slug TEXT
            );
            """);

        // 20 recent (2020s) rows plus one 2008 row — an unfiltered first page (default size 20)
        // never reaches the 2008 row, so filtering must happen in SQL, not over a loaded page.
        for (var i = 1; i <= 20; i++)
        {
            DbContext.Database.ExecuteSqlRaw(
                "INSERT INTO NewsRows (Id, Title, Excerpt, Body, PublishedAt, IsPublished) VALUES ({0}, {1}, 'Ex', 'Body', {2}, 1)",
                i, $"Recent article {i}", $"2020-06-{i:D2}");
        }

        DbContext.Database.ExecuteSqlRaw(
            "INSERT INTO NewsRows (Id, Title, Excerpt, Body, PublishedAt, IsPublished) VALUES (9999, 'Old article', 'Ex', 'Body', '2008-03-04', 1)");

        const string listSelect = """
            SELECT Id, Title, Excerpt, CAST('' AS TEXT) AS Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId
            FROM NewsRows
            WHERE IsPublished = 1
            """;

        var repository = new EfNewsRepository(
            DbContext,
            new NewsRepositorySqlTemplates(
                LatestSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM NewsRows WHERE IsPublished = 1",
                ArchivePageSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {1} OFFSET {0}",
                ByIdSql: listSelect + " AND Id = {0}",
                SitemapSql: "SELECT Id, Title, PublishedAt, Slug FROM NewsRows WHERE IsPublished = 1")
            {
                ArchivePageByDecadeSql = listSelect +
                " AND date(PublishedAt) >= date({0}) AND date(PublishedAt) < date({1})" +
                " ORDER BY PublishedAt DESC, Id DESC LIMIT {3} OFFSET {2}",
                CountByDecadeSql = "SELECT COUNT(*) AS Value FROM NewsRows WHERE IsPublished = 1" +
                " AND date(PublishedAt) >= date({0}) AND date(PublishedAt) < date({1})"
            });

        // Unfiltered default page never contains the 2008 row.
        var unfilteredFirstPage = await repository.GetArchivePageAsync(1, 20);
        Assert.DoesNotContain(unfilteredFirstPage, item => item.Id == 9999);

        var filter = new NewsArchiveFilter(2000);
        var filteredCount = await repository.GetPublishedCountAsync(filter);
        var filteredPage = await repository.GetArchivePageAsync(1, 20, filter);

        Assert.Equal(1, filteredCount);
        Assert.Single(filteredPage);
        Assert.Equal(9999, filteredPage[0].Id);

        var emptyDecade = new NewsArchiveFilter(1980);
        Assert.Equal(0, await repository.GetPublishedCountAsync(emptyDecade));
        Assert.Empty(await repository.GetArchivePageAsync(1, 20, emptyDecade));

        // The year-rail scrubber (issue #886) reuses the same date-bounded SQL with a 1-year window.
        var yearFilter = new NewsArchiveFilter(null, 2008);
        var yearFilteredPage = await repository.GetArchivePageAsync(1, 20, yearFilter);
        Assert.Single(yearFilteredPage);
        Assert.Equal(9999, yearFilteredPage[0].Id);
        Assert.Equal(1, await repository.GetPublishedCountAsync(yearFilter));
    }

    [Fact]
    public async Task GetArchiveYearRangeAsync_returns_the_min_and_max_published_years()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS NewsRows (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Excerpt TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                SourceUrl TEXT,
                IsPublished INTEGER NOT NULL,
                Slug TEXT
            );
            INSERT INTO NewsRows (Id, Title, Excerpt, Body, PublishedAt, IsPublished) VALUES
                (1, 'Newest', 'Ex', 'Body', '2026-06-11', 1),
                (2, 'Oldest', 'Ex', 'Body', '2008-03-04', 1),
                (3, 'Hidden', 'Ex', 'Body', '2001-01-01', 0);
            """);

        var repository = new EfNewsRepository(
            DbContext,
            new NewsRepositorySqlTemplates(
                LatestSql: "SELECT Id, Title, Excerpt, Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId FROM NewsRows WHERE IsPublished = 1 LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM NewsRows WHERE IsPublished = 1",
                ArchivePageSql: "SELECT Id, Title, Excerpt, Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId FROM NewsRows WHERE IsPublished = 1 LIMIT {1} OFFSET {0}",
                ByIdSql: "SELECT Id, Title, Excerpt, Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId FROM NewsRows WHERE IsPublished = 1 AND Id = {0}",
                SitemapSql: "SELECT Id, Title, PublishedAt, Slug FROM NewsRows WHERE IsPublished = 1")
            {
                ArchiveYearRangeSql = "SELECT MIN(PublishedAt) AS MinPublishedAt, MAX(PublishedAt) AS MaxPublishedAt FROM NewsRows WHERE IsPublished = 1"
            });

        var range = await repository.GetArchiveYearRangeAsync();

        Assert.Equal(2008, range.MinYear);
        Assert.Equal(2026, range.MaxYear);
    }

    private async Task<(EfNewsRepository Repository, Guid SubmitterMemberId)> CreateSeededRepositoryAsync()
    {
        var submitterMemberId = Guid.NewGuid();
        var submitter = new QueenZone.Data.Entities.MemberAccount
        {
            Id = submitterMemberId,
            Email = "news-submit@example.com",
            DisplayName = "News Submitter",
        };
        var suggestions = new InMemoryNewsSuggestionRepository(
            id => id == submitterMemberId ? submitter : null);
        var suggestion = await suggestions.CreateAsync(new NewsSuggestion(
            Guid.NewGuid(),
            submitterMemberId,
            "https://example.com/submitted-news",
            NewsCandidateDedupe.ComputeUrlHash("https://example.com/submitted-news"),
            "Headline",
            null,
            NewsSuggestionStatus.Pending,
            DateTimeOffset.UtcNow,
            null,
            null,
            null,
            null,
            null,
            null,
            null));
        await suggestions.PromoteAsync(suggestion.Id, 10, "admin@test.local", null);

        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS NewsRows (
                Id INTEGER NOT NULL,
                Title TEXT NOT NULL,
                Excerpt TEXT NOT NULL,
                Body TEXT NOT NULL,
                PublishedAt TEXT NOT NULL,
                SourceUrl TEXT,
                IsPublished INTEGER NOT NULL,
                Slug TEXT
            );
            INSERT INTO NewsRows (Id, Title, Excerpt, Body, PublishedAt, SourceUrl, IsPublished, Slug)
            VALUES
                (10, 'Headline', 'Ex', 'Full body text for detail', '2021-03-01', 'https://example.com', 1, 'headline'),
                (11, 'Other', 'Ex2', 'Body2', '2021-04-01', NULL, 1, NULL);
            """);

        // List SQL projects empty Body (no ARTICLE LOB) — mapping must not require real body text.
        const string listSelect = """
            SELECT Id, Title, Excerpt, CAST('' AS TEXT) AS Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId
            FROM NewsRows
            WHERE IsPublished = 1
            """;
        const string detailSelect = """
            SELECT Id, Title, Excerpt, Body, PublishedAt, SourceUrl, IsPublished, Slug, CAST(NULL AS TEXT) AS ImageBlobKey, CAST(NULL AS INTEGER) AS ImageGalleryPicId, CAST(NULL AS INTEGER) AS ForumTopicId
            FROM NewsRows
            WHERE IsPublished = 1
            """;

        var repository = new EfNewsRepository(
            DbContext,
            new NewsRepositorySqlTemplates(
                LatestSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {0}",
                CountSql: "SELECT COUNT(*) AS Value FROM NewsRows WHERE IsPublished = 1",
                ArchivePageSql: listSelect + " ORDER BY PublishedAt DESC, Id DESC LIMIT {1} OFFSET {0}",
                ByIdSql: detailSelect + " AND Id = {0}",
                SitemapSql: """
                SELECT Id, Title, PublishedAt, Slug FROM NewsRows WHERE IsPublished = 1
                ORDER BY PublishedAt DESC, Id DESC
                """),
            newsSuggestionRepository: suggestions);
        return (repository, submitterMemberId);
    }
}
