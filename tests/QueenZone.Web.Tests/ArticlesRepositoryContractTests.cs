using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Search.Shared;

namespace QueenZone.Web.Tests;

public abstract class ArticlesRepositoryContractTests
{
    protected abstract IArticlesRepository Repository { get; }
    protected abstract IEditorialArticleRepository Editorial { get; }
    protected abstract Task SeedAsync(ArticleItem item);
    private static ArticleItem Article(int id, DateTime date, bool published = true) =>
        new(id, $"Archive {id}", "Archive body", "Archive body", date, "Magazine", "Interviews", published);

    [Fact]
    public async Task Published_archive_lists_page_in_date_and_id_order_and_omit_body()
    {
        await SeedAsync(Article(1, new(2008, 3, 4)));
        await SeedAsync(Article(2, new(2020, 6, 2)));
        await SeedAsync(Article(3, new(2020, 6, 2)));
        await SeedAsync(Article(4, new(2026, 9, 1), false));
        var latest = await Repository.GetLatestAsync(10);
        Assert.Equal(new[] { 3, 2, 1 }, latest.Select(x => x.Id));
        Assert.All(latest, x => Assert.Empty(x.Body));
        Assert.Equal(3, Assert.Single(await Repository.GetLatestAsync(1)).Id);
        Assert.Equal(3, Assert.Single(await Repository.GetLatestAsync(0)).Id);
        Assert.Equal(3, Assert.Single(await Repository.GetArchivePageAsync(1, 1)).Id);
        Assert.Equal(2, Assert.Single(await Repository.GetArchivePageAsync(2, 1)).Id);
        Assert.Equal(3, Assert.Single(await Repository.GetArchivePageAsync(0, 0)).Id);
        Assert.All(await Repository.GetArchivePageAsync(1, 10), x => Assert.Empty(x.Body));
        Assert.Equal(3, await Repository.GetPublishedCountAsync());
        Assert.Equal(new[] { 1, 2, 3 }, (await Repository.GetPublishedFeedKeysAsync()).Select(x => x.ArchiveId).Order());
        Assert.Equal(new[] { 1, 2, 3 }, (await Repository.GetPublishedSitemapEntriesAsync()).Select(x => x.Id).Order());
        var bulk = await Repository.GetPublishedByIdsAsync([1, 2, 2, 3, 4, -1]);
        Assert.Equal(new[] { 1, 2, 3 }, bulk.Select(x => x.Id).Order());
        Assert.All(bulk, x => Assert.Empty(x.Body));
        Assert.Empty(await Repository.GetPublishedByIdsAsync([]));
        Assert.Null(await Repository.GetByIdAsync(-1));
        Assert.Null(await Repository.GetByIdAsync(4));
        var detail = await Repository.GetByIdAsync(1);
        Assert.Equal("Archive 1", detail!.Title);
        Assert.Equal("Archive body", detail.Body);
    }

    private async Task<Guid> HideAsync(int id)
    {
        var overlay = await Editorial.SaveDraftAsync(
            EditorialArticleRepositoryContractTests.Draft($"Edited archive {id}") with { LegacyArticleId = id }, "editor");
        await Editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Published, "editor");
        await Editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Unpublished, "editor");
        return overlay.Id;
    }

    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    public async Task Hidden_first_row_does_not_shorten_visible_pages(int size)
    {
        for (var id = 1; id <= 101; id++)
            await SeedAsync(Article(id, new(2020, 6, 2)));
        await HideAsync(101);
        var repository = Repository;
        Assert.Equal(100, await repository.GetPublishedCountAsync());
        using var fixture = new PublicQueryCacheFixture { Articles = repository };
        var cache = fixture.Build();
        var seen = new List<int>();
        for (var page = 1; page <= 100 / size; page++)
        {
            var result = await ContentArticleApiEndpoints.GetArticlesListAsync(cache, page, size, CancellationToken.None);
            var payload = Assert.IsType<ApiPagedResponse<ArticleListItemDto>>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
            Assert.Equal(100, payload.TotalCount);
            Assert.Equal(100 / size, payload.TotalPages);
            Assert.Equal(size, payload.Items.Count);
            seen.AddRange(payload.Items.Select(x => x.Id));
        }
        Assert.Equal(Enumerable.Range(1, 100).Reverse(), seen);
        Assert.Empty(await repository.GetArchivePageAsync(100 / size + 1, size));
    }

    [Fact]
    public async Task Archive_skips_a_hidden_page_and_reorders_restored_live_dates_before_paging()
    {
        for (var id = 1; id <= 4; id++)
            await SeedAsync(Article(id, new(2020, 6, 2)));
        await HideAsync(4);
        await HideAsync(3);
        Assert.Equal(new[] { 2, 1 }, (await Repository.GetArchivePageAsync(1, 2)).Select(x => x.Id));
        var restored = await HideAsync(1);
        await Editorial.SetStatusAsync(restored, EditorialArticleStatus.Published, "editor");
        Assert.Equal(1, Assert.Single(await Repository.GetLatestAsync(1)).Id);
        Assert.Equal(2, Assert.Single(await Repository.GetArchivePageAsync(2, 1)).Id);
        await SeedAsync(Article(5, new(2020, 6, 2), false));
        await HideAsync(5);
        Assert.Equal(2, await Repository.GetPublishedCountAsync());
    }

    [Fact]
    public async Task Rebuild_indexes_all_visible_details_across_a_hidden_boundary()
    {
        for (var id = 1; id <= 101; id++)
            await SeedAsync(Article(id, new(2020, 6, 2)));
        await HideAsync(101);
        var restored = await HideAsync(2);
        await Editorial.SetStatusAsync(restored, EditorialArticleStatus.Published, "editor");
        using var services = new ServiceCollection().AddQueenZoneInMemoryData().AddSingleton(Repository)
            .AddSingleton<CatalogSearchReindexer>().AddSingleton<SearchReindexBuilder>().BuildServiceProvider();
        await services.GetRequiredService<SearchReindexBuilder>().ReindexLegacyArticlesAsync();
        var indexed = services.GetRequiredService<SharedSearchIndexStore>().GetAll().ToDictionary(x => x.SourceKey);
        Assert.Equal(100, indexed.Count);
        Assert.DoesNotContain("legacy-article:101", indexed.Keys);
        Assert.Equal("Archive body", indexed["legacy-article:1"].Body);
        Assert.Equal("Body", indexed["legacy-article:2"].Body);
    }

    [Fact]
    public async Task Latest_and_archive_sizes_are_capped_at_one_hundred()
    {
        for (var id = 1; id <= 101; id++)
        {
            await SeedAsync(Article(id, new(2020, 6, 2)));
        }
        Assert.Equal(100, (await Repository.GetLatestAsync(1000)).Count);
        Assert.Equal(100, (await Repository.GetArchivePageAsync(1, 1000)).Count);
        Assert.Single(await Repository.GetArchivePageAsync(2, 1000));
    }

    [Fact]
    public async Task Published_overlay_changes_detail_and_unpublished_overlay_hides_every_public_surface()
    {
        await SeedAsync(Article(101, new(2008, 3, 4)));
        var overlay = await Editorial.SaveDraftAsync(EditorialArticleRepositoryContractTests.Draft("Edited archive") with { LegacyArticleId = 101 }, "editor");
        await Editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Published, "editor");
        var detail = await Repository.GetByIdAsync(101);
        Assert.Equal("Edited archive", detail!.Title);
        Assert.Equal("Excerpt", detail.Excerpt);
        Assert.Equal("<p>Body</p>", detail.Body);
        Assert.Empty(Assert.Single(await Repository.GetLatestAsync(10)).Body);
        Assert.Empty(Assert.Single(await Repository.GetPublishedByIdsAsync([101])).Body);
        await Editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Unpublished, "editor");
        Assert.Null(await Repository.GetByIdAsync(101));
        Assert.Empty(await Repository.GetLatestAsync(10));
        Assert.Empty(await Repository.GetArchivePageAsync(1, 10));
        Assert.Empty(await Repository.GetPublishedByIdsAsync([101]));
        Assert.Equal(0, await Repository.GetPublishedCountAsync());
        Assert.Empty(await Repository.GetPublishedSitemapEntriesAsync());
        Assert.Empty(await Repository.GetPublishedFeedKeysAsync());
    }
}

public sealed class InMemoryArticlesRepositoryContractTests : ArticlesRepositoryContractTests
{
    private readonly List<ArticleItem> articles = [];
    protected override IEditorialArticleRepository Editorial { get; } = new InMemoryEditorialArticleRepository(new NewsEditorialContractClock());
    protected override IArticlesRepository Repository => new QueenZone.Data.InMemoryArticlesRepository(articles, Editorial);
    protected override Task SeedAsync(ArticleItem item)
    {
        articles.Add(item);
        return Task.CompletedTask;
    }
}

public sealed class EfArticlesRepositoryContractTests : ArticlesRepositoryContractTests, IAsyncDisposable
{
    private readonly NewsEditorialContractFixture fixture = new();
    protected override IEditorialArticleRepository Editorial => fixture.Editorial;
    protected override IArticlesRepository Repository { get; }
    public EfArticlesRepositoryContractTests() => Repository = fixture.Articles();
    protected override async Task SeedAsync(ArticleItem item) =>
        await fixture.Context.Database.ExecuteSqlAsync($"""
            INSERT INTO Articles (Id, Title, Body, PublishedAt, Source, CategoryName, IsPublished)
            VALUES ({item.Id}, {item.Title}, {item.Body}, {item.PublishedAt}, {item.Source}, {item.CategoryName}, {item.IsPublished});
            """);
    [Fact]
    public async Task Rebuild_reads_one_key_set_and_two_queries_per_hundred_details()
    {
        for (var id = 1; id <= 201; id++)
            await SeedAsync(new ArticleItem(id, $"Archive {id}", "", "Body", new(2020, 6, 2), null, null, true));
        using var services = new ServiceCollection().AddQueenZoneInMemoryData().AddSingleton(Repository)
            .AddSingleton<CatalogSearchReindexer>().AddSingleton<SearchReindexBuilder>().BuildServiceProvider();
        fixture.Queries.Reset();
        await services.GetRequiredService<SearchReindexBuilder>().ReindexLegacyArticlesAsync();
        Assert.Equal(7, fixture.Queries.ReaderCount);
        Assert.Equal(201, services.GetRequiredService<SharedSearchIndexStore>().GetAll().Count);
    }

    public ValueTask DisposeAsync() => fixture.DisposeAsync();
}
