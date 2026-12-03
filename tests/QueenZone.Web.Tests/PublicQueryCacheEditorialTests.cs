using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheEditorialTests
{
    [Fact]
    public async Task LatestNewsAndPublishedCountAreCachedUntilInvalidated()
    {
        var newsRepository = new CountingNewsRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();

        var firstLatest = await service.GetLatestNewsAsync(5);
        var secondLatest = await service.GetLatestNewsAsync(5);
        var firstPublishedCount = await service.GetNewsPublishedCountAsync();
        var secondPublishedCount = await service.GetNewsPublishedCountAsync();

        Assert.Same(firstLatest, secondLatest);
        Assert.Equal(firstLatest[0].Title, secondLatest[0].Title);
        Assert.Equal(firstPublishedCount, secondPublishedCount);
        Assert.Equal(1, newsRepository.LatestCallCount);
        Assert.Equal(1, newsRepository.PublishedCountCallCount);

        service.InvalidateNewsCache();
        var thirdLatest = await service.GetLatestNewsAsync(5);
        var thirdPublishedCount = await service.GetNewsPublishedCountAsync();

        Assert.NotSame(firstLatest, thirdLatest);
        Assert.NotEqual(firstLatest[0].Title, thirdLatest[0].Title);
        Assert.NotEqual(firstPublishedCount, thirdPublishedCount);
        Assert.Equal(2, newsRepository.LatestCallCount);
        Assert.Equal(2, newsRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task ArchiveCountsAreCachedPerContentType()
    {
        var newsRepository = new CountingNewsRepository();
        var articlesRepository = new CacheCountingArticlesRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Articles = articlesRepository,
        };
        var service = fixture.Build();

        await service.GetNewsPublishedCountAsync();
        await service.GetNewsPublishedCountAsync();
        await service.GetArticlePublishedCountAsync();
        await service.GetArticlePublishedCountAsync();

        Assert.Equal(1, newsRepository.PublishedCountCallCount);
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task InvalidateNewsCache_evicts_all_latest_count_variants_not_just_homepage_default()
    {
        var newsRepository = new CountingNewsRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();

        await service.GetLatestNewsAsync(3);
        await service.GetLatestNewsAsync(5);
        await service.GetLatestNewsAsync(10);
        await service.GetNewsPublishedCountAsync();

        Assert.Equal(3, newsRepository.LatestCallCount);
        Assert.Equal(1, newsRepository.PublishedCountCallCount);

        service.InvalidateNewsCache();

        await service.GetLatestNewsAsync(3);
        await service.GetLatestNewsAsync(5);
        await service.GetLatestNewsAsync(10);
        await service.GetNewsPublishedCountAsync();

        Assert.Equal(6, newsRepository.LatestCallCount);
        Assert.Equal(2, newsRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task NewsArchivePagesAndFilteredCountsAreCachedUntilInvalidated()
    {
        var newsRepository = new CountingNewsRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
        };
        var service = fixture.Build();
        var decade = new NewsArchiveFilter(2010);
        var year = new NewsArchiveFilter(null, 2008);

        var firstPage = await service.GetNewsArchivePageAsync(1, 20);
        var secondPage = await service.GetNewsArchivePageAsync(1, 20);
        var otherPage = await service.GetNewsArchivePageAsync(2, 20);
        var decadePage = await service.GetNewsArchivePageAsync(1, 20, decade);
        await service.GetNewsPublishedCountAsync();
        await service.GetNewsPublishedCountAsync();
        await service.GetNewsPublishedCountAsync(decade);
        await service.GetNewsPublishedCountAsync(decade);
        await service.GetNewsPublishedCountAsync(year);
        await service.GetNewsPublishedCountAsync(NewsArchiveFilter.None);

        Assert.Same(firstPage, secondPage);
        Assert.NotSame(firstPage, otherPage);
        Assert.NotSame(firstPage, decadePage);
        Assert.Equal(3, newsRepository.ArchivePageCallCount);
        Assert.Equal(3, newsRepository.PublishedCountCallCount);

        service.InvalidateNewsCache();

        _ = await service.GetNewsArchivePageAsync(1, 20);
        _ = await service.GetNewsArchivePageAsync(2, 20);
        _ = await service.GetNewsArchivePageAsync(1, 20, decade);
        _ = await service.GetNewsPublishedCountAsync();
        _ = await service.GetNewsPublishedCountAsync(decade);
        _ = await service.GetNewsPublishedCountAsync(year);

        Assert.Equal(6, newsRepository.ArchivePageCallCount);
        Assert.Equal(6, newsRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task ArticleArchiveLatestAndCountShareArticleVersionInvalidation()
    {
        var articlesRepository = new CacheCountingArticlesRepository();
        var communityArticleRepository = new CountingCommunityArticleRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Articles = articlesRepository,
            CommunityArticles = communityArticleRepository,
        };
        var service = fixture.Build();

        var firstArchive = await service.GetArticlesArchivePageAsync(1, 12);
        var secondArchive = await service.GetArticlesArchivePageAsync(1, 12);
        var otherArchive = await service.GetArticlesArchivePageAsync(2, 12);
        var firstLatest = await service.GetLatestArticlesAsync(3);
        var secondLatest = await service.GetLatestArticlesAsync(3);
        var firstCommunity = await service.GetLatestCommunityArticlesAsync(3);
        var secondCommunity = await service.GetLatestCommunityArticlesAsync(3);
        await service.GetArticlePublishedCountAsync();
        await service.GetArticlePublishedCountAsync();

        Assert.Same(firstArchive, secondArchive);
        Assert.NotSame(firstArchive, otherArchive);
        Assert.Same(firstLatest, secondLatest);
        Assert.Same(firstCommunity, secondCommunity);
        Assert.Equal(2, articlesRepository.ArchivePageCallCount);
        Assert.Equal(1, articlesRepository.LatestCallCount);
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);
        Assert.Equal(1, communityArticleRepository.PageCallCount);

        service.InvalidateArticlesCache();

        _ = await service.GetArticlesArchivePageAsync(1, 12);
        _ = await service.GetArticlesArchivePageAsync(2, 12);
        _ = await service.GetLatestArticlesAsync(3);
        _ = await service.GetLatestCommunityArticlesAsync(3);
        _ = await service.GetArticlePublishedCountAsync();

        Assert.Equal(4, articlesRepository.ArchivePageCallCount);
        Assert.Equal(2, articlesRepository.LatestCallCount);
        Assert.Equal(2, articlesRepository.PublishedCountCallCount);
        Assert.Equal(2, communityArticleRepository.PageCallCount);
    }
}
