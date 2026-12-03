using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfPhotoReadRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public EfPhotoReadRepositoryTests()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE PhotoCategories (
                cat_id INTEGER NOT NULL,
                name TEXT NOT NULL
            );
            CREATE TABLE PhotoItems (
                NAME TEXT NOT NULL,
                DATE_TIME TEXT NOT NULL,
                URL TEXT NOT NULL,
                THUMB_URL TEXT NOT NULL,
                T_HEIGHT INTEGER NOT NULL,
                T_WIDTH INTEGER NOT NULL,
                PIC_WIDTH INTEGER NOT NULL,
                PIC_HEIGHT INTEGER NOT NULL,
                pic_id INTEGER NOT NULL,
                category_name TEXT,
                cat_id INTEGER NOT NULL,
                submitted_by_display_name TEXT
            );
            """);
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task Photo_maps_categories_and_slug()
    {
        var repository = CreateSeededRepository();

        var categories = await repository.GetCategoriesAsync();
        Assert.Single(categories);
        Assert.Equal(3, categories[0].CatId);
        Assert.Equal(3, categories[0].ImageCount);
        Assert.NotNull(categories[0].CoverThumbnailUrl);

        var bySlug = await repository.GetCategoryBySlugAsync("live-1986");
        Assert.NotNull(bySlug);
    }

    [Fact]
    public async Task Photo_pages_in_date_order_with_dimensions()
    {
        var repository = CreateSeededRepository();

        var page = await repository.GetCategoryPageAsync(3, 1, 2);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(11, page.Items[0].PicId);
        Assert.Equal(1920, page.Items[0].PictureWidth);
        Assert.Equal(1080, page.Items[0].PictureHeight);
        Assert.Equal("1920 x 1080", page.Items[0].PictureDimensionsLabel);
        Assert.Equal(10, page.Items[1].PicId);

        var page2 = await repository.GetCategoryPageAsync(3, 2, 2);
        Assert.Single(page2.Items);
        Assert.Equal(9, page2.Items[0].PicId);
        Assert.False(page2.Items[0].HasPictureDimensions);
        Assert.Null(page2.Items[0].PictureDimensionsLabel);
    }

    [Fact]
    public async Task Photo_maps_latest_published_category()
    {
        var repository = CreateSeededRepository();

        var latest = await repository.GetLatestPublishedAsync(2);
        Assert.Equal([11, 10], latest.Select(item => item.PicId));
        Assert.Equal((3, "live-1986"), (latest[0].CatId, latest[0].CategorySlug));
    }

    [Fact]
    public async Task Photo_maps_detail_navigation_and_submitters()
    {
        var repository = CreateSeededRepository();

        var middle = await repository.GetDetailNavigationAsync(3, 10);
        Assert.NotNull(middle);
        Assert.Equal(1, middle.Index);
        Assert.Equal(3, middle.Count);
        Assert.Equal(11, middle.PreviousPicId);
        Assert.Equal(9, middle.NextPicId);
        Assert.Equal("n.jpg", middle.PreviousMedia?.FilePath);
        Assert.Equal(1920, middle.PreviousMedia?.PictureWidth);
        Assert.Equal(1080, middle.PreviousMedia?.PictureHeight);
        Assert.Equal("o.jpg", middle.NextMedia?.FilePath);
        Assert.Equal(0, middle.NextMedia?.PictureWidth);
        Assert.Equal(800, middle.Photo.PictureWidth);
        Assert.Equal(600, middle.Photo.PictureHeight);
        Assert.Equal("YourValentine", middle.Photo.SubmittedByDisplayName);

        var newest = await repository.GetDetailNavigationAsync(3, 11);
        Assert.NotNull(newest);
        Assert.Equal(0, newest.Index);
        Assert.Null(newest.PreviousPicId);
        Assert.Equal(10, newest.NextPicId);
        Assert.Equal("LiveAidFan", newest.Photo.SubmittedByDisplayName);

        var oldest = await repository.GetDetailNavigationAsync(3, 9);
        Assert.NotNull(oldest);
        Assert.Null(oldest.Photo.SubmittedByDisplayName);

        Assert.Null(await repository.GetDetailNavigationAsync(3, 9999));
        Assert.Null(await repository.GetDetailNavigationAsync(99, 11));
    }

    [Fact]
    public async Task Photo_returns_complete_category_and_random_sample()
    {
        var repository = CreateSeededRepository();

        var all = await repository.GetCategoryAllAsync(3);
        Assert.Equal(3, all.Count);

        var randomSample = await repository.GetRandomPublishedInCategoryAsync(3, take: 2);
        Assert.Equal(2, randomSample.Count);
        Assert.All(randomSample, photo => Assert.Equal(3, photo.CatId));
        Assert.Empty(await repository.GetRandomPublishedInCategoryAsync(99, take: 4));
    }

    [Fact]
    public async Task Photo_maps_sitemap_categories()
    {
        var repository = CreateSeededRepository();

        var sitemap = await repository.GetPublishedSitemapCategoriesAsync();
        Assert.Single(sitemap);
        Assert.Equal(3, sitemap[0].CatId);
        Assert.Equal("live-1986", sitemap[0].Slug);
        Assert.Equal(3, sitemap[0].Photos.Count);
        Assert.Equal(11, sitemap[0].Photos[0].PicId);
    }

    private EfPhotoRepository CreateSeededRepository()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            INSERT INTO PhotoCategories (cat_id, name) VALUES (3, 'Live 1986');
            INSERT INTO PhotoItems (NAME, DATE_TIME, URL, THUMB_URL, T_HEIGHT, T_WIDTH, PIC_WIDTH, PIC_HEIGHT, pic_id, category_name, cat_id, submitted_by_display_name)
            VALUES
                ('Newest', '1986-07-12 00:00:00', 'n.jpg', 'n-t.jpg', 100, 150, 1920, 1080, 11, 'Live 1986', 3, 'LiveAidFan'),
                ('Middle', '1986-07-11 00:00:00', 'm.jpg', 'm-t.jpg', 100, 150, 800, 600, 10, 'Live 1986', 3, 'YourValentine'),
                ('Oldest', '1986-07-10 00:00:00', 'o.jpg', 'o-t.jpg', 100, 150, 0, 0, 9, 'Live 1986', 3, NULL);
            """);

        return new EfPhotoRepository(DbContext, PhotoSqlQueries.CreateSqliteFixture());
    }
}
