using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheCrossFamilyInvalidationTests
{
    [Fact]
    public async Task InvalidateNewsCache_does_not_evict_forum_or_history_cache()
    {
        var newsRepository = new CountingNewsRepository();
        var forumRepository = new CountingForumRepository();
        var historyRepository = new CountingQueenHistoryRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Forum = forumRepository,
            History = historyRepository,
        };
        var service = fixture.Build();

        await service.GetLatestNewsAsync(5);
        await service.GetForumCategoriesAsync();
        await service.GetForumThreadCountAsync();
        await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        await service.GetAroundThisDayAsync(new DateOnly(2026, 7, 6), 7, 3);

        service.InvalidateNewsCache();

        await service.GetLatestNewsAsync(5);
        await service.GetForumCategoriesAsync();
        await service.GetForumThreadCountAsync();
        await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        await service.GetAroundThisDayAsync(new DateOnly(2026, 7, 6), 7, 3);

        Assert.Equal(2, newsRepository.LatestCallCount);
        Assert.Equal(1, forumRepository.CategoriesCallCount);
        Assert.Equal(1, forumRepository.ThreadCountCallCount);
        Assert.Equal(1, historyRepository.OnThisDayCallCount);
        Assert.Equal(1, historyRepository.AroundThisDayCallCount);
    }

    [Fact]
    public async Task InvalidateNewsCache_does_not_evict_article_published_count_cache()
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
        await service.GetArticlePublishedCountAsync();

        service.InvalidateNewsCache();

        await service.GetNewsPublishedCountAsync();
        await service.GetArticlePublishedCountAsync();

        Assert.Equal(2, newsRepository.PublishedCountCallCount);
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task InvalidateArticleCountCache_evicts_article_published_count_only()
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
        await service.GetArticlePublishedCountAsync();
        await service.GetArticlePublishedCountAsync();
        Assert.Equal(1, articlesRepository.PublishedCountCallCount);

        service.InvalidateArticleCountCache();

        await service.GetArticlePublishedCountAsync();
        await service.GetNewsPublishedCountAsync();

        Assert.Equal(2, articlesRepository.PublishedCountCallCount);
        Assert.Equal(1, newsRepository.PublishedCountCallCount);
    }

    [Fact]
    public async Task CatalogInvalidation_does_not_evict_unrelated_families()
    {
        var newsRepository = new CountingNewsRepository();
        var quoteRepository = new CountingQuoteRepository(
            new QuoteItem(1, "Published", "Freddie", DateTime.UtcNow, true));
        var triviaRepository = new CountingTriviaRepository(
            new TriviaFactItem(1, "Published", DateTime.UtcNow, true));
        var biographyRepository = new CacheCountingBiographyRepository();
        var discographyRepository = new CountingDiscographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            News = newsRepository,
            Quote = quoteRepository,
            Trivia = triviaRepository,
            Biography = biographyRepository,
            Discography = discographyRepository,
        };
        var service = fixture.Build();

        await service.GetLatestNewsAsync(5);
        await service.GetRandomPublishedQuoteAsync();
        await service.GetRandomPublishedTriviaAsync();
        await service.GetBiographyChaptersAsync();
        await service.GetDiscographyAlbumsAsync();

        service.InvalidateQuotesCache();

        await service.GetLatestNewsAsync(5);
        await service.GetRandomPublishedQuoteAsync();
        await service.GetRandomPublishedTriviaAsync();
        await service.GetBiographyChaptersAsync();
        await service.GetDiscographyAlbumsAsync();

        Assert.Equal(1, newsRepository.LatestCallCount);
        Assert.Equal(2, quoteRepository.AllCallCount);
        Assert.Equal(1, triviaRepository.AllCallCount);
        Assert.Equal(1, biographyRepository.ChaptersCallCount);
        Assert.Equal(1, discographyRepository.AlbumsCallCount);
    }
}
