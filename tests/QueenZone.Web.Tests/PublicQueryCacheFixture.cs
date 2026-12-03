using Microsoft.Extensions.Caching.Memory;
using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal sealed class PublicQueryCacheFixture : IDisposable
{
    public MemoryCache MemoryCache { get; } = new(new MemoryCacheOptions());

    public INewsRepository News { get; init; } = new CountingNewsRepository();

    public IArticlesRepository Articles { get; init; } = new CacheCountingArticlesRepository();

    public IArticleRepository CommunityArticles { get; init; } = new CountingCommunityArticleRepository();

    public IForumRepository Forum { get; init; } = new CountingForumRepository();

    public IQueenHistoryRepository History { get; init; } = new CountingQueenHistoryRepository();

    public IPhotoRepository Photo { get; init; } = new CountingPhotoRepository();

    public ILiveActivityQueryService LiveActivityQuery { get; init; } = new CountingLiveActivityQueryService();

    public IFanPerformanceRepository FanPerformance { get; init; } = new CountingFanPerformanceRepository();

    public IQuoteRepository Quote { get; init; } = new CountingQuoteRepository();

    public ITriviaRepository Trivia { get; init; } = new CountingTriviaRepository();

    public IBiographyRepository Biography { get; init; } = new CacheCountingBiographyRepository();

    public IDiscographyRepository Discography { get; init; } = new CountingDiscographyRepository();

    public IFreddieTributeRepository FreddieTribute { get; init; } = new UnusedFreddieTributeRepository();

    public PublicQueryCacheOptions Options { get; init; } = new PublicQueryCacheOptions();

    // Build distinct scoped services over the same owned cache and dependencies.
    public PublicQueryCacheService Build()
    {
        var store = new PublicQueryCacheStore(MemoryCache, Microsoft.Extensions.Options.Options.Create(Options));
        return new PublicQueryCacheService(
            new PublicEditorialQueryCache(
                store,
                News,
                Articles,
                CommunityArticles),
            new PublicForumQueryCache(
                store,
                Forum,
                LiveActivityQuery),
            new PublicCatalogQueryCache(
                store,
                History,
                Quote,
                Trivia,
                Biography,
                Discography,
                FreddieTribute),
            new PublicMediaQueryCache(
                store,
                Photo,
                FanPerformance));
    }

    public void Dispose() => MemoryCache.Dispose();
}
