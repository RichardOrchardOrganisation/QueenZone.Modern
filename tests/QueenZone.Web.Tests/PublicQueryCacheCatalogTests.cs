using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheCatalogTests
{
    [Fact]
    public async Task InvalidateHistoryCache_causes_a_second_on_this_day_repo_hit()
    {
        var historyRepository = new CountingQueenHistoryRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            History = historyRepository,
        };
        var service = fixture.Build();

        await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);
        Assert.Equal(1, historyRepository.OnThisDayCallCount);

        service.InvalidateHistoryCache();

        await service.GetOnThisDayAsync(new DateOnly(2026, 7, 6), 3);

        Assert.Equal(2, historyRepository.OnThisDayCallCount);
    }

    [Fact]
    public async Task AllPublishedHistoryEventsAreCachedUntilInvalidated()
    {
        var historyRepository = new CountingQueenHistoryRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            History = historyRepository,
        };
        var service = fixture.Build();

        var first = await service.GetAllPublishedHistoryEventsAsync();
        var second = await service.GetAllPublishedHistoryEventsAsync();

        Assert.Same(first, second);
        Assert.Equal(1, historyRepository.AllPublishedCallCount);

        service.InvalidateHistoryCache();

        var third = await service.GetAllPublishedHistoryEventsAsync();

        Assert.NotSame(first, third);
        Assert.Equal(2, historyRepository.AllPublishedCallCount);
    }

    [Fact]
    public async Task RandomQuotePicksFromCachedPublishedPool()
    {
        var quoteRepository = new CountingQuoteRepository(
            new QuoteItem(1, "Published one", "Freddie", DateTime.UtcNow, true),
            new QuoteItem(2, "Published two", "Brian", DateTime.UtcNow, true),
            new QuoteItem(3, "Draft", "Roger", DateTime.UtcNow, false));
        using var fixture = new PublicQueryCacheFixture
        {
            Quote = quoteRepository,
        };
        var service = fixture.Build();

        var first = await service.GetRandomPublishedQuoteAsync();
        var second = await service.GetRandomPublishedQuoteAsync();

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(first!.IsPublished);
        Assert.True(second!.IsPublished);
        Assert.Contains(first.Id, new[] { 1, 2 });
        Assert.Contains(second.Id, new[] { 1, 2 });
        Assert.Equal(1, quoteRepository.AllCallCount);

        service.InvalidateQuotesCache();
        _ = await service.GetRandomPublishedQuoteAsync();

        Assert.Equal(2, quoteRepository.AllCallCount);
    }

    [Fact]
    public async Task RandomQuotesAreDistinctPublishedAndShareTheCachedPool()
    {
        var quoteRepository = new CountingQuoteRepository(
            new QuoteItem(1, "Published one", "Freddie", DateTime.UtcNow, true),
            new QuoteItem(2, "Published two", "Brian", DateTime.UtcNow, true),
            new QuoteItem(3, "Draft", "Roger", DateTime.UtcNow, false),
            new QuoteItem(4, "Published three", "John", DateTime.UtcNow, true));
        using var fixture = new PublicQueryCacheFixture
        {
            Quote = quoteRepository,
        };
        var service = fixture.Build();

        var two = await service.GetRandomPublishedQuotesAsync(2);
        var all = await service.GetRandomPublishedQuotesAsync(10);
        _ = await service.GetRandomPublishedQuoteAsync();

        Assert.Equal(2, two.Count);
        Assert.Equal(2, two.Select(quote => quote.Id).Distinct().Count());
        Assert.Equal([1, 2, 4], all.Select(quote => quote.Id).Order());
        Assert.Empty(await service.GetRandomPublishedQuotesAsync(0));
        Assert.Equal(1, quoteRepository.AllCallCount);
    }

    [Fact]
    public async Task RandomQuoteReturnsNullWhenPublishedPoolIsEmpty()
    {
        var quoteRepository = new CountingQuoteRepository(
            new QuoteItem(3, "Draft", "Roger", DateTime.UtcNow, false));
        using var fixture = new PublicQueryCacheFixture
        {
            Quote = quoteRepository,
        };
        var service = fixture.Build();

        Assert.Null(await service.GetRandomPublishedQuoteAsync());
        Assert.Null(await service.GetRandomPublishedQuoteAsync());
        Assert.Equal(1, quoteRepository.AllCallCount);
    }

    [Fact]
    public async Task RandomTriviaPicksFromCachedPublishedPool()
    {
        var triviaRepository = new CountingTriviaRepository(
            new TriviaFactItem(1, "Published one", DateTime.UtcNow, true),
            new TriviaFactItem(2, "Published two", DateTime.UtcNow, true),
            new TriviaFactItem(3, "Draft", DateTime.UtcNow, false));
        using var fixture = new PublicQueryCacheFixture
        {
            Trivia = triviaRepository,
        };
        var service = fixture.Build();

        var first = await service.GetRandomPublishedTriviaAsync();
        var second = await service.GetRandomPublishedTriviaAsync();

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(first!.IsPublished);
        Assert.True(second!.IsPublished);
        Assert.Equal(1, triviaRepository.AllCallCount);

        service.InvalidateTriviaCache();
        _ = await service.GetRandomPublishedTriviaAsync();

        Assert.Equal(2, triviaRepository.AllCallCount);
    }

    [Fact]
    public async Task BiographyChaptersAreCachedUntilInvalidated()
    {
        var biographyRepository = new CacheCountingBiographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Biography = biographyRepository,
        };
        var service = fixture.Build();

        var first = await service.GetBiographyChaptersAsync();
        var second = await service.GetBiographyChaptersAsync();

        Assert.Same(first, second);
        Assert.Equal(1, biographyRepository.ChaptersCallCount);

        service.InvalidateBiographyCache();

        var third = await service.GetBiographyChaptersAsync();

        Assert.NotSame(first, third);
        Assert.Equal(2, biographyRepository.ChaptersCallCount);
    }

    [Fact]
    public async Task DiscographyAlbumsAreCachedUntilInvalidated()
    {
        var discographyRepository = new CountingDiscographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Discography = discographyRepository,
        };
        var service = fixture.Build();

        var first = await service.GetDiscographyAlbumsAsync();
        var second = await service.GetDiscographyAlbumsAsync();

        Assert.Same(first, second);
        Assert.Equal(1, discographyRepository.AlbumsCallCount);

        service.InvalidateDiscographyCache();

        var third = await service.GetDiscographyAlbumsAsync();

        Assert.NotSame(first, third);
        Assert.Equal(2, discographyRepository.AlbumsCallCount);
    }

    [Fact]
    public async Task DiscographyAlbumDetailsAreCachedPerAlbum()
    {
        var repository = new CountingDiscographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Discography = repository,
        };
        var service = fixture.Build();

        var first = await service.GetDiscographyAlbumByIdAsync(1);
        var second = await service.GetDiscographyAlbumByIdAsync(1);
        var other = await service.GetDiscographyAlbumByIdAsync(2);

        Assert.Same(first, second);
        Assert.NotNull(first);
        Assert.Null(other);
        Assert.Equal(2, repository.DetailCallCount);

        var otherAgain = await service.GetDiscographyAlbumByIdAsync(2);
        Assert.Null(otherAgain);
        Assert.Equal(2, repository.DetailCallCount);
    }

    [Fact]
    public async Task SongCatalogue_is_loaded_once_and_shared_by_list_and_slug_lookups()
    {
        var repository = new CountingDiscographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Discography = repository,
        };
        var service = fixture.Build();

        var first = await service.GetSongBySlugAsync("cached-song");
        var second = await service.GetSongBySlugAsync("keep-yourself-alive");
        var missing = await service.GetSongBySlugAsync("not-a-queen-song");
        var missingAgain = await service.GetSongBySlugAsync("not-a-queen-song");
        var songs = await service.GetSongsAsync();

        Assert.NotNull(first);
        Assert.Equal("Cached Song", first.Title);
        Assert.Equal("The lyrics", first.Lyrics);
        Assert.Equal("Credits", first.Appearances[0].Notes);
        Assert.Equal(AlbumCoverUrl.Build("cached.webp"), first.CoverUrl);
        Assert.Null(second);
        Assert.Null(missing);
        Assert.Null(missingAgain);
        Assert.Equal("cached-song", Assert.Single(songs).Slug);
        Assert.Equal(1, repository.CatalogueCallCount);
        Assert.Equal(0, repository.SongBySlugCallCount);
        Assert.Equal(0, repository.SongsListCallCount);

        service.InvalidateDiscographyCache();
        Assert.NotNull(await service.GetSongBySlugAsync("cached-song"));
        Assert.Equal(2, repository.CatalogueCallCount);
    }

    [Fact]
    public async Task DiscographyInvalidation_reloads_album_details()
    {
        var repository = new CountingDiscographyRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Discography = repository,
        };
        var service = fixture.Build();

        var first = await service.GetDiscographyAlbumByIdAsync(1);
        service.InvalidateDiscographyCache();
        var second = await service.GetDiscographyAlbumByIdAsync(1);

        Assert.NotSame(first, second);
        Assert.Equal(2, repository.DetailCallCount);
    }

    [Fact]
    public async Task FreddieSample_WarmCache_DoesNotPickIdsAgain()
    {
        var tributes = new CountingFreddieTributeRepository(
            new FreddieTribute(7, "Maya", "Still shining.", "India", "24 November 2001", "10:00"));
        var photos = new CountingFreddiePhotoRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Photo = photos,
            FreddieTribute = tributes,
        };
        var cache = fixture.Build();

        var first = await cache.GetFeaturedFreddieTributeAsync();
        var second = await cache.GetFeaturedFreddieTributeAsync();
        Assert.Equal(7, first!.Id);
        Assert.Equal(7, second!.Id);
        Assert.Equal(1, tributes.PickCallCount);
        Assert.Equal(2, tributes.ByIdCallCount);

        var firstPhotos = await cache.GetFreddieTributePhotosAsync();
        var secondPhotos = await cache.GetFreddieTributePhotosAsync();
        Assert.Equal(4, firstPhotos.Count);
        Assert.Equal(firstPhotos.Select(item => item.PicId), secondPhotos.Select(item => item.PicId));
        Assert.Equal(1, photos.PickCallCount);
        Assert.Equal(2, photos.ByIdCallCount);
        Assert.Equal(1, photos.CategoriesCallCount);
    }
}
