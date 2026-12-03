using System.Net;
using static QueenZone.Web.Tests.AdminNewsRouteTestContext;

namespace QueenZone.Web.Tests;

[Collection(AdminNewsDeleteErrorCollection.Name)]
public sealed class AdminNewsGalleryPickerTests :
    IClassFixture<QueenZoneWebApplicationFactory>,
    IClassFixture<WebHostVariantCache>,
    IAsyncLifetime
{
    private readonly AdminNewsRouteTestContext context;

    public AdminNewsGalleryPickerTests(QueenZoneWebApplicationFactory factory, WebHostVariantCache variants)
    {
        context = new AdminNewsRouteTestContext(factory, variants);
    }

    public Task InitializeAsync() => context.InitializeAsync();

    public Task DisposeAsync() => context.DisposeAsync();

    [Fact]
    public async Task GalleryPickerScript_dispatches_same_origin_original_for_crop()
    {
        var script = await context.CreateClient().GetStringAsync("/js/admin/article-gallery-picker.js");

        Assert.Contains("queenzone:article-gallery-crop", script);
        Assert.Contains("/admin/news/gallery-original/", script);
        Assert.DoesNotContain("preview.src = imageUrl", script);
        Assert.DoesNotContain("galleryIdInput.value = picId", script);
    }

    [Fact]
    public async Task GalleryPicker_requires_admin()
    {
        var anonymous = context.CreateClient();
        var anonymousResponse = await anonymous.GetAsync("/admin/news/gallery-picker");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        var stranger = context.CreateClient("stranger@example.com");
        var forbidden = await stranger.GetAsync("/admin/news/gallery-picker");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task GalleryPicker_lists_seed_photos_with_thumb_filename_date_and_category()
    {
        var client = context.CreateClient(AdminEmail);

        var body = await client.GetStringAsync("/admin/news/gallery-picker");

        Assert.Contains("img-101.jpg", body);
        Assert.Contains("1986-07-12", body);
        Assert.Contains("Brian May", body);
        Assert.Contains("https://cdn.queenzone.org/brian-may/img-101-t.jpg", body);
        Assert.Contains("data-gallery-pick", body);
        Assert.Contains("data-pic-id=\"101\"", body);
        Assert.Contains("data-original-url=\"/admin/news/gallery-original/101\"", body);
        Assert.Contains("name=\"catId\"", body);
        Assert.Contains("name=\"q\"", body);
        Assert.Contains("Soundcheck, Wembley", body);
    }

    [Fact]
    public async Task GalleryPicker_excludes_photos_with_unbackfilled_legacy_dimensions()
    {
        var client = context.CreateClient(AdminEmail);

        var category = await client.GetStringAsync("/admin/news/gallery-picker?catId=9");

        Assert.Contains("img-101.jpg", category);
        Assert.Contains("img-102.jpg", category);
        Assert.DoesNotContain("img-103.jpg", category);
        Assert.DoesNotContain("No photos matched", category);
    }

    [Fact]
    public async Task GalleryPicker_filters_by_category_and_search()
    {
        var client = context.CreateClient(AdminEmail);

        var category = await client.GetStringAsync("/admin/news/gallery-picker?catId=9");
        Assert.Contains("img-101.jpg", category);
        Assert.Contains("img-102.jpg", category);
        Assert.DoesNotContain("img-201.jpg", category);

        var search = await client.GetStringAsync("/admin/news/gallery-picker?q=Wembley");
        Assert.Contains("img-102.jpg", search);
        Assert.Contains("img-201.jpg", search);
        Assert.DoesNotContain("img-101.jpg", search);
    }

    [Fact]
    public async Task GalleryPicker_paginates_seed_gallery()
    {
        var client = context.CreateClient(AdminEmail);

        var first = await client.GetStringAsync("/admin/news/gallery-picker");
        Assert.Contains("Page 1 of 2", first);
        Assert.Contains("pageNumber=2", first);
        Assert.Contains("img-202.jpg", first);
        Assert.DoesNotContain("img-203.jpg", first);

        var second = await client.GetStringAsync("/admin/news/gallery-picker?pageNumber=2");
        Assert.Contains("Page 2 of 2", second);
        Assert.Contains("img-203.jpg", second);
        Assert.DoesNotContain("img-202.jpg", second);
    }

    [Fact]
    public async Task GalleryOriginal_requires_admin_and_streams_seed_original()
    {
        var anonymous = context.CreateClient();
        var anonymousResponse = await anonymous.GetAsync("/admin/news/gallery-original/101");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        var stranger = context.CreateClient("stranger@example.com");
        var forbidden = await stranger.GetAsync("/admin/news/gallery-original/101");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var missing = await context.CreateClient(AdminEmail).GetAsync("/admin/news/gallery-original/99999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var client = context.CreateClient(AdminEmail);
        var response = await client.GetAsync("/admin/news/gallery-original/101");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 0);
    }
}
