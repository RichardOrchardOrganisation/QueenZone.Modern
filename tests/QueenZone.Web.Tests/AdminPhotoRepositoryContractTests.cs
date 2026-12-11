using QueenZone.Data;

namespace QueenZone.Web.Tests;

public abstract class AdminPhotoRepositoryContractTests
{
    protected abstract IAdminPhotoRepository Repository { get; }
    protected abstract IPhotoRepository PublicRepository { get; }
    private const string Editor = "editor@example.test";
    private static readonly DateTime Date = new(1986, 7, 12);
    private static AdminPhotoCreateRequest Request(string title = "Wembley", int cat = 9, bool visible = true) =>
        new(cat, title, "guitar", 1986, Date, visible, "/gallery/photo.jpg", "/gallery/thumb.jpg", 150, 100, 1920, 1080);
    private static AdminPhotoConcurrencyToken Token(AdminPhotoItem item) =>
        new(item.Title, item.Keywords, item.Year, item.DateTime, item.CatId, item.IsVisible);

    [Fact]
    public async Task Create_update_hide_and_delete_round_trip_through_admin_and_public_reads()
    {
        var id = await Repository.CreateAsync(Request(), Editor);
        Assert.True(id > 0);
        var created = await Repository.GetByIdAsync(id);
        Assert.NotNull(created);
        Assert.Equal("Wembley", created.Title);
        Assert.Equal(9, created.CatId);
        Assert.Equal("/gallery/photo.jpg", created.LegacyUrl);
        Assert.Equal("/gallery/thumb.jpg", created.LegacyThumbUrl);
        Assert.Equal((150, 100, 1920, 1080), (created.ThumbWidth, created.ThumbHeight, created.PictureWidth, created.PictureHeight));
        Assert.Equal(1986, created.Year);
        Assert.True(created.IsVisible);
        Assert.Contains(await PublicRepository.GetCategoryAllAsync(9), p => p.PicId == id);
        await Repository.UpdateAsync(id, new("Updated", "stage", 1985, Date.AddDays(-1), 11), Editor);
        var updated = (await Repository.GetByIdAsync(id))!;
        Assert.Equal(("Updated", "stage", 1985, Date.AddDays(-1), 11),
            (updated.Title, updated.Keywords, updated.Year, updated.DateTime, updated.CatId));
        Assert.DoesNotContain(await PublicRepository.GetCategoryAllAsync(9), p => p.PicId == id);
        Assert.Contains(await PublicRepository.GetCategoryAllAsync(11), p => p.PicId == id);
        await Repository.SetVisibilityAsync(id, false, Editor);
        Assert.False((await Repository.GetByIdAsync(id))!.IsVisible);
        Assert.DoesNotContain(await PublicRepository.GetCategoryAllAsync(11), p => p.PicId == id);
        Assert.Null(await PublicRepository.GetDetailNavigationAsync(11, id));
        Assert.Empty(await PublicRepository.GetPublishedByIdsAsync(11, [id]));
        Assert.DoesNotContain(await PublicRepository.GetLatestPublishedAsync(24), p => p.PicId == id);
        Assert.DoesNotContain((await PublicRepository.GetPublishedSitemapCategoriesAsync()).SelectMany(c => c.Photos), p => p.PicId == id);
        await Repository.DeleteAsync(id, Editor);
        Assert.Null(await Repository.GetByIdAsync(id));
    }

    [Fact]
    public async Task Admin_pages_include_hidden_filter_fields_and_clamp_bounds()
    {
        var first = await Repository.CreateAsync(Request("Red Special"), Editor);
        var hidden = await Repository.CreateAsync(Request("Hidden", 11, false) with { Year = 1975, Keywords = "drums" }, Editor);
        var all = await Repository.GetPageAsync(new(), 1, 10);
        Assert.Equal(2, all.TotalCount);
        Assert.Equal([hidden, first], all.Items.Select(p => p.PicId));
        foreach (var filter in new[] { new AdminPhotoListFilter(CatId: 11), new(IsVisible: false), new(Year: 1975), new(Search: "drums"), new(Search: "Hidden") })
        {
            var page = await Repository.GetPageAsync(filter, 1, 10);
            Assert.Equal(1, page.TotalCount);
            Assert.Equal(hidden, Assert.Single(page.Items).PicId);
        }
        Assert.Equal(first, Assert.Single((await Repository.GetPageAsync(new(IsVisible: true), 1, 10)).Items).PicId);
        Assert.Empty((await Repository.GetPageAsync(new(CatId: 9, IsVisible: false), 1, 10)).Items);
        var clamped = await Repository.GetPageAsync(new(), 0, 0);
        Assert.Equal((1, 1, 2), (clamped.Page, clamped.PageSize, clamped.TotalCount));
        Assert.Equal(hidden, Assert.Single(clamped.Items).PicId);
        Assert.Equal(first, Assert.Single((await Repository.GetPageAsync(new(), 2, 1)).Items).PicId);
        Assert.Equal(200, (await Repository.GetPageAsync(new(), 1, 999)).PageSize);
    }

    [Fact]
    public async Task Category_and_blob_reads_return_referenced_names()
    {
        Assert.Equal(["Brian May", "Roger Taylor"], (await Repository.GetCategoriesAsync()).Select(c => c.Name));
        Assert.Equal(new AdminPhotoCategory(9, "Brian May", "brian-may"), await Repository.GetCategoryByIdAsync(9));
        Assert.Null(await Repository.GetCategoryByIdAsync(999));
        Assert.Empty(await Repository.GetReferencedBlobUrlsAsync());
        await Repository.CreateAsync(Request(), Editor);
        await Repository.CreateAsync(Request(cat: 11), Editor);
        Assert.Equal(["/gallery/photo.jpg", "/gallery/thumb.jpg"], (await Repository.GetReferencedBlobUrlsAsync()).Order());
    }

    [Fact]
    public async Task Create_with_unknown_category_throws()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Repository.CreateAsync(Request(cat: 999), Editor));
        Assert.Equal("Category 999 was not found.", error.Message);
    }

    [Fact]
    public async Task Update_with_unknown_category_throws_and_preserves_stored_category()
    {
        var id = await Repository.CreateAsync(Request(cat: 9), Editor);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Repository.UpdateAsync(id, new("Updated", "stage", 1985, Date, 999), Editor));
        Assert.Equal("Category 999 was not found.", error.Message);
        var saved = await Repository.GetByIdAsync(id);
        Assert.NotNull(saved);
        Assert.Equal(9, saved.CatId);
    }

    [Fact]
    public async Task Missing_photos_throw_for_writes_and_read_as_null()
    {
        Assert.Null(await Repository.GetByIdAsync(999));
        var update = await Assert.ThrowsAsync<InvalidOperationException>(() => Repository.UpdateAsync(999, new("Missing", null, 1986, Date, 9), Editor));
        var visibility = await Assert.ThrowsAsync<InvalidOperationException>(() => Repository.SetVisibilityAsync(999, false, Editor));
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(() => Repository.DeleteAsync(999, Editor));
        Assert.Equal("Photo 999 was not found.", update.Message);
        Assert.Equal(update.Message, visibility.Message);
        Assert.Equal(update.Message, delete.Message);
    }

    [Fact]
    public async Task Stale_edit_and_visibility_tokens_preserve_first_writer_state()
    {
        var id = await Repository.CreateAsync(Request(), Editor);
        var original = Token((await Repository.GetByIdAsync(id))!);
        await Repository.UpdateAsync(id, new("First writer", "stage", 1985, Date, 9), Editor, original);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => Repository.UpdateAsync(id, new("Stale", null, 1980, Date, 11), Editor, original));
        var saved = (await Repository.GetByIdAsync(id))!;
        Assert.Equal("First writer", saved.Title);
        Assert.Equal("stage", saved.Keywords);
        Assert.Equal(9, saved.CatId);
        await Repository.UpdateAsync(id, new("Fresh writer", "stage", 1985, Date, 9), Editor, Token(saved));
        await Repository.SetVisibilityAsync(id, false, Editor, expectedIsVisible: true);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => Repository.SetVisibilityAsync(id, true, Editor, expectedIsVisible: true));
        Assert.False((await Repository.GetByIdAsync(id))!.IsVisible);
        Assert.Equal("Fresh writer", (await Repository.GetByIdAsync(id))!.Title);
        await Repository.SetVisibilityAsync(id, true, Editor, expectedIsVisible: false);
        Assert.True((await Repository.GetByIdAsync(id))!.IsVisible);
    }
}

public sealed class InMemoryAdminPhotoRepositoryContractTests : AdminPhotoRepositoryContractTests
{
    private readonly SharedPhotoStore store = new([new(9, "Brian May", []), new(11, "Roger Taylor", [])]);
    protected override IAdminPhotoRepository Repository { get; }
    protected override IPhotoRepository PublicRepository { get; }
    public InMemoryAdminPhotoRepositoryContractTests()
    {
        Repository = new InMemoryAdminPhotoRepository(store);
        PublicRepository = new InMemoryPhotoRepository(store);
    }
}
