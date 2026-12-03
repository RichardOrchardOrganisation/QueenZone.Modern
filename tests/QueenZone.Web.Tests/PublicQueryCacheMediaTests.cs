using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class PublicQueryCacheMediaTests
{
    [Fact]
    public async Task PhotoCategoriesAndPagesAreCachedUntilInvalidated()
    {
        var photoRepository = new CountingPhotoRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            Photo = photoRepository,
        };
        var service = fixture.Build();

        var firstCategories = await service.GetPhotoCategoriesAsync();
        var secondCategories = await service.GetPhotoCategoriesAsync();
        var firstPage = await service.GetPhotoCategoryPageAsync(9, 1, 24);
        var secondPage = await service.GetPhotoCategoryPageAsync(9, 1, 24);
        var firstLatest = await service.GetLatestPhotosAsync(8);
        var secondLatest = await service.GetLatestPhotosAsync(8);

        Assert.Same(firstCategories, secondCategories);
        Assert.Same(firstPage, secondPage);
        Assert.Same(firstLatest, secondLatest);
        Assert.Equal(1, photoRepository.CategoriesCallCount);
        Assert.Equal(1, photoRepository.PageCallCount);
        Assert.Equal(1, photoRepository.LatestCallCount);

        service.InvalidatePhotoCache();

        _ = await service.GetPhotoCategoriesAsync();
        _ = await service.GetPhotoCategoryPageAsync(9, 1, 24);
        _ = await service.GetLatestPhotosAsync(8);

        Assert.Equal(2, photoRepository.CategoriesCallCount);
        Assert.Equal(2, photoRepository.PageCallCount);
        Assert.Equal(2, photoRepository.LatestCallCount);
    }

    [Fact]
    public async Task FanPerformancePagesAreCachedUntilInvalidated()
    {
        var fanPerformanceRepository = new CountingFanPerformanceRepository();
        using var fixture = new PublicQueryCacheFixture
        {
            FanPerformance = fanPerformanceRepository,
        };
        var service = fixture.Build();

        var firstPage = await service.GetFanPerformancePageAsync(1, 20);
        var secondPage = await service.GetFanPerformancePageAsync(1, 20);
        var firstCount = await service.GetFanPerformanceVisibleCountAsync();
        var secondCount = await service.GetFanPerformanceVisibleCountAsync();
        var firstDetail = await service.GetFanPerformanceByIdAsync(187);
        var secondDetail = await service.GetFanPerformanceByIdAsync(187);

        Assert.Same(firstPage, secondPage);
        Assert.Equal(firstCount, secondCount);
        Assert.Same(firstDetail, secondDetail);
        Assert.Equal(1, fanPerformanceRepository.PageCallCount);
        Assert.Equal(1, fanPerformanceRepository.CountCallCount);
        Assert.Equal(1, fanPerformanceRepository.ByIdCallCount);

        service.InvalidateFanPerformanceCache();

        _ = await service.GetFanPerformancePageAsync(1, 20);
        _ = await service.GetFanPerformanceVisibleCountAsync();
        _ = await service.GetFanPerformanceByIdAsync(187);

        Assert.Equal(2, fanPerformanceRepository.PageCallCount);
        Assert.Equal(2, fanPerformanceRepository.CountCallCount);
        Assert.Equal(2, fanPerformanceRepository.ByIdCallCount);
    }
}
