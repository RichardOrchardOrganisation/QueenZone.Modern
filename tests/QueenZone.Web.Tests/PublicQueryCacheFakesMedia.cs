using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

internal sealed class CountingFanPerformanceRepository : IFanPerformanceRepository
{
    public int PageCallCount { get; private set; }

    public int CountCallCount { get; private set; }

    public int ByIdCallCount { get; private set; }

    public Task<IReadOnlyList<FanPerformance>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        PageCallCount++;
        return Task.FromResult<IReadOnlyList<FanPerformance>>(SampleFanPerformanceData.CreateSeedPerformances());
    }

    public Task<int> GetVisibleCountAsync(CancellationToken cancellationToken = default)
    {
        CountCallCount++;
        return Task.FromResult(4);
    }

    public Task<FanPerformance?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        ByIdCallCount++;
        return Task.FromResult(SampleFanPerformanceData.CreateSeedPerformances().FirstOrDefault(item => item.Id == id));
    }
}

internal class CountingPhotoRepository : IPhotoRepository
{
    public int CategoriesCallCount { get; protected set; }

    public int PageCallCount { get; private set; }

    public virtual Task<IReadOnlyList<PhotoCategory>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        CategoriesCallCount++;
        return Task.FromResult<IReadOnlyList<PhotoCategory>>(
        [
            new PhotoCategory(9, "Brian May", "brian-may", 3, "https://cdn.queenzone.org/brian-may/cover.jpg"),
        ]);
    }

    public Task<PhotoCategory?> GetCategoryBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PhotoCategoryPage> GetCategoryPageAsync(
        int catId,
        int page,
        int pageSize,
        PhotoListFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        PageCallCount++;
        return Task.FromResult(new PhotoCategoryPage(
            "Brian May",
            [
                new PhotoItem(
                    101,
                    catId,
                    "Brian May",
                    "brian-may",
                    $"page-{page}",
                    "https://cdn.queenzone.org/brian-may/a.jpg",
                    "https://cdn.queenzone.org/brian-may/a-t.jpg",
                    150,
                    150,
                    1920,
                    1080,
                    1986,
                    new DateTime(1986, 7, 12)),
            ],
            3));
    }

    public Task<PhotoDetailNavigation?> GetDetailNavigationAsync(
        int catId,
        int picId,
        PhotoListFilter? filter = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PhotoItem>> GetCategoryAllAsync(int catId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PhotoItem>> GetRandomPublishedInCategoryAsync(
        int catId,
        int take,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public virtual Task<IReadOnlyList<int>> PickRandomPublishedPhotoIdsAsync(
        int catId,
        int take,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public virtual Task<IReadOnlyList<PhotoItem>> GetPublishedByIdsAsync(
        int catId,
        IReadOnlyList<int> picIds,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PhotoSitemapCategory>> GetPublishedSitemapCategoriesAsync(
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public int LatestCallCount { get; private set; }

    public Task<IReadOnlyList<PhotoItem>> GetLatestPublishedAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        LatestCallCount++;
        return Task.FromResult<IReadOnlyList<PhotoItem>>([]);
    }
}

internal sealed class CountingFreddiePhotoRepository : CountingPhotoRepository
{
    public int PickCallCount { get; private set; }

    public int ByIdCallCount { get; private set; }

    public override Task<IReadOnlyList<PhotoCategory>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        CategoriesCallCount++;
        return Task.FromResult<IReadOnlyList<PhotoCategory>>(
        [
            new PhotoCategory(18, "Freddie Mercury", "freddie-mercury", 4, null),
        ]);
    }

    public override Task<IReadOnlyList<int>> PickRandomPublishedPhotoIdsAsync(
        int catId,
        int take,
        CancellationToken cancellationToken = default)
    {
        PickCallCount++;
        IReadOnlyList<int> ids = [301, 302, 303, 304];
        return Task.FromResult(ids);
    }

    public override Task<IReadOnlyList<PhotoItem>> GetPublishedByIdsAsync(
        int catId,
        IReadOnlyList<int> picIds,
        CancellationToken cancellationToken = default)
    {
        ByIdCallCount++;
        IReadOnlyList<PhotoItem> items = picIds
            .Select(id => new PhotoItem(
                id,
                catId,
                "Freddie Mercury",
                "freddie-mercury",
                $"Photo {id}",
                $"https://cdn.queenzone.org/freddie-mercury/{id}.jpg",
                $"https://cdn.queenzone.org/freddie-mercury/{id}-t.jpg",
                100,
                100,
                800,
                600,
                1986,
                new DateTime(1986, 7, 12)))
            .ToList();
        return Task.FromResult(items);
    }
}
