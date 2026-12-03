using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal class CountingQueenHistoryRepository : IQueenHistoryRepository
{
    public int OnThisDayCallCount { get; private set; }

    public int AroundThisDayCallCount { get; private set; }

    public int AllPublishedCallCount { get; private set; }

    public virtual Task<IReadOnlyList<QueenHistoryEvent>> GetOnThisDayAsync(DateOnly date, int count, CancellationToken cancellationToken = default)
    {
        OnThisDayCallCount++;
        return Task.FromResult<IReadOnlyList<QueenHistoryEvent>>([CreateEvent($"on-this-day:{date:yyyy-MM-dd}:{count}")]);
    }

    public virtual Task<IReadOnlyList<QueenHistoryEvent>> GetAroundThisDayAsync(
        DateOnly date,
        int dayWindow,
        int count,
        CancellationToken cancellationToken = default)
    {
        AroundThisDayCallCount++;
        return Task.FromResult<IReadOnlyList<QueenHistoryEvent>>(
            [CreateEvent($"around-this-day:{date:yyyy-MM-dd}:{dayWindow}:{count}")]);
    }

    public Task<IReadOnlyList<QueenHistoryEvent>> GetAllPublishedAsync(CancellationToken cancellationToken = default)
    {
        AllPublishedCallCount++;
        return Task.FromResult<IReadOnlyList<QueenHistoryEvent>>([CreateEvent("all-published")]);
    }

    private static QueenHistoryEvent CreateEvent(string title) =>
        new(
            1,
            title,
            "Cached history summary.",
            new DateTime(1985, 7, 13, 0, 0, 0, DateTimeKind.Utc),
            QueenHistoryDatePrecision.ExactDate,
            QueenHistoryEventCategory.Concert,
            100,
            QueenHistoryEventSourceType.Curated,
            "cached-history",
            null,
            true);
}

internal class CountingQuoteRepository(params QuoteItem[] quotes) : IQuoteRepository
{
    public int AllCallCount { get; private set; }

    public virtual Task<IReadOnlyList<QuoteItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        AllCallCount++;
        return Task.FromResult<IReadOnlyList<QuoteItem>>(quotes);
    }

    public Task<QuoteItem?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(quotes.FirstOrDefault(quote => quote.Id == id));

    public Task<QuoteItem?> GetRandomPublishedAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<int> CreateAsync(AdminQuoteDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task UpdateAsync(int id, AdminQuoteDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task SetPublishedAsync(int id, bool isPublished, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class CountingTriviaRepository(params TriviaFactItem[] facts) : ITriviaRepository
{
    public int AllCallCount { get; private set; }

    public Task<IReadOnlyList<TriviaFactItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        AllCallCount++;
        return Task.FromResult<IReadOnlyList<TriviaFactItem>>(facts);
    }

    public Task<TriviaFactItem?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(facts.FirstOrDefault(fact => fact.Id == id));

    public Task<TriviaFactItem?> GetRandomPublishedAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<int> CreateAsync(AdminTriviaDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task UpdateAsync(int id, AdminTriviaDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task SetPublishedAsync(int id, bool isPublished, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class CacheCountingBiographyRepository : IBiographyRepository
{
    private readonly BiographyChapterItem chapter = new(
        1,
        "Cached chapter",
        "Cached summary.",
        "Cached body.",
        1,
        new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc));

    public int ChaptersCallCount { get; private set; }

    public Task<IReadOnlyList<BiographyChapterItem>> GetChaptersAsync(CancellationToken cancellationToken = default)
    {
        ChaptersCallCount++;
        return Task.FromResult<IReadOnlyList<BiographyChapterItem>>([chapter]);
    }

    public Task<BiographyChapterItem?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult<BiographyChapterItem?>(id == chapter.Id ? chapter : null);

    public Task<BiographyChapterNav> GetAdjacentChaptersAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BiographyChapterNav(null, null));

    public Task<int> CreateAsync(AdminBiographyDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task UpdateAsync(int id, AdminBiographyDraft draft, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class CountingDiscographyRepository : IDiscographyRepository
{
    private readonly AlbumSummary album = new(1, "Cached album", "cached-album", 1975, null);

    private readonly AlbumDetail albumDetail = new(
        1,
        "Cached album",
        "cached-album",
        1975,
        "Queen",
        null,
        null,
        [new AlbumSong(10, "Cached Song", false, "The lyrics", "Credits", AlbumCoverUrl.Build("cached.webp"))],
        new DateTime(1975, 11, 21));

    public int AlbumsCallCount { get; private set; }

    public int DetailCallCount { get; private set; }

    public int CatalogueCallCount { get; private set; }

    public int SongsListCallCount { get; private set; }

    public int SongBySlugCallCount { get; private set; }

    public Task<IReadOnlyList<AlbumSummary>> GetAlbumsAsync(CancellationToken cancellationToken = default)
    {
        AlbumsCallCount++;
        return Task.FromResult<IReadOnlyList<AlbumSummary>>([album]);
    }

    public Task<AlbumDetail?> GetAlbumByIdAsync(int albumId, CancellationToken cancellationToken = default)
    {
        DetailCallCount++;
        return Task.FromResult<AlbumDetail?>(albumId == 1
            ? albumDetail with { Songs = [.. albumDetail.Songs] }
            : null);
    }

    public Task<IReadOnlyList<SongTrackSource>> GetActiveAlbumTracksAsync(
        CancellationToken cancellationToken = default)
    {
        CatalogueCallCount++;
        return Task.FromResult(SongCatalog.TracksFromAlbums([albumDetail]));
    }

    public Task<IReadOnlyList<SongSummary>> GetSongsAsync(CancellationToken cancellationToken = default)
    {
        SongsListCallCount++;
        return SongCatalog.GetSongsAsync(this, cancellationToken);
    }

    public Task<SongDetail?> GetSongBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        SongBySlugCallCount++;
        return SongCatalog.GetSongBySlugAsync(this, slug, cancellationToken);
    }
}

internal sealed class UnusedFreddieTributeRepository : IFreddieTributeRepository
{
    public Task<FreddieTributePage> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<FreddieTribute?> GetRandomAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<int?> PickRandomVisibleIdAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<FreddieTribute?> GetVisibleByIdAsync(int id, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class CountingFreddieTributeRepository(FreddieTribute tribute) : IFreddieTributeRepository
{
    public int PickCallCount { get; private set; }

    public int ByIdCallCount { get; private set; }

    public Task<FreddieTributePage> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<FreddieTribute?> GetRandomAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<int?> PickRandomVisibleIdAsync(CancellationToken cancellationToken = default)
    {
        PickCallCount++;
        return Task.FromResult<int?>(tribute.Id);
    }

    public Task<FreddieTribute?> GetVisibleByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        ByIdCallCount++;
        return Task.FromResult<FreddieTribute?>(id == tribute.Id ? tribute : null);
    }
}
