using System.Net;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Storage;
using static QueenZone.Web.Tests.AdminNewsRouteTestContext;

namespace QueenZone.Web.Tests;

[Collection(AdminNewsDeleteErrorCollection.Name)]
public sealed class AdminNewsImageAndCropTests :
    IClassFixture<QueenZoneWebApplicationFactory>,
    IClassFixture<WebHostVariantCache>,
    IAsyncLifetime
{
    private readonly AdminNewsRouteTestContext context;

    public AdminNewsImageAndCropTests(QueenZoneWebApplicationFactory factory, WebHostVariantCache variants)
    {
        context = new AdminNewsRouteTestContext(factory, variants);
    }

    public Task InitializeAsync() => context.InitializeAsync();

    public Task DisposeAsync() => context.DisposeAsync();

    [Fact]
    public async Task Placeholder_asset_is_served()
    {
        var client = context.CreateClient();

        var response = await client.GetAsync(NewsArticleImage.PlaceholderPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        var svg = await response.Content.ReadAsStringAsync();
        Assert.Contains("<svg", svg);
    }

    [Fact]
    public async Task ArticleFormAndPreview_show_placeholder_when_no_image()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var newBody = await client.GetStringAsync("/admin/news/new");
        Assert.Contains(NewsArticleImage.PlaceholderPath, newBody);
        Assert.Equal("", new HtmlParser().ParseDocument(newBody).QuerySelector($"img[src=\"{NewsArticleImage.PlaceholderPath}\"]")?.GetAttribute("alt"));

        var createResponse = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Placeholder preview article", "No image set.", "Body without a photo."));

        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
        var editPath = createResponse.Headers.Location!.OriginalString;
        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);

        var editBody = await client.GetStringAsync(editPath);
        Assert.Contains(NewsArticleImage.PlaceholderPath, editBody);
        Assert.Equal("", new HtmlParser().ParseDocument(editBody).QuerySelector($"img[src=\"{NewsArticleImage.PlaceholderPath}\"]")?.GetAttribute("alt"));

        var previewBody = await client.GetStringAsync($"/admin/news/{articleId}/preview");
        Assert.Contains(NewsArticleImage.PlaceholderPath, previewBody);
        Assert.Equal("", new HtmlParser().ParseDocument(previewBody).QuerySelector($"img[src=\"{NewsArticleImage.PlaceholderPath}\"]")?.GetAttribute("alt"));
    }

    [Fact]
    public async Task ArticleFormAndPreview_show_article_image_when_blob_key_is_set()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4301,
                "Article with photo",
                "article-with-photo",
                "Excerpt",
                "Body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail,
                "editors/me/hero.webp")
        ]);
        var client = context.CreateClient(AdminEmail, store);

        var editBody = await client.GetStringAsync("/admin/news/4301/edit");
        Assert.Contains("/ugc/articles/editors/me/hero.webp", editBody);
        Assert.Contains("alt=\"Article preview\"", editBody);
        Assert.DoesNotContain(NewsArticleImage.PlaceholderPath, editBody);

        var previewBody = await client.GetStringAsync("/admin/news/4301/preview");
        Assert.Contains("/ugc/articles/editors/me/hero.webp", previewBody);
        Assert.Contains("alt=\"Article with photo\"", previewBody);
        Assert.DoesNotContain(NewsArticleImage.PlaceholderPath, previewBody);
    }

    [Fact]
    public async Task ArticleForm_includes_card_image_upload_and_crop_controls()
    {
        var client = context.CreateClient(AdminEmail);

        var body = await client.GetStringAsync("/admin/news/new");

        Assert.Contains("enctype=\"multipart/form-data\"", body);
        Assert.Contains("data-busy-submit", body);
        Assert.Contains("data-busy-label=\"Saving…\"", body);
        Assert.Contains("name=\"articleImage\"", body);
        Assert.Contains("data-article-image-crop", body);
        Assert.Contains($"data-min-crop-width=\"{NewsArticleImageProcessor.MinCropWidth}\"", body);
        Assert.Contains($"data-min-crop-height=\"{NewsArticleImageProcessor.MinCropHeight}\"", body);
        Assert.Contains("Crop article image", body);
        Assert.Contains("Drag the photo to position it. Zoom to tighten the crop.", body);
        Assert.Contains("3:2 news-card frame", body);
        Assert.Contains("/js/admin/cropper.min.js", body);
        Assert.Contains("/css/admin/cropper.min.css", body);
        Assert.Contains("/js/admin/article-image-crop.js", body);
        Assert.Contains("Choose from gallery", body);
        Assert.Contains("data-gallery-picker-open", body);
        Assert.Contains("data-gallery-picker-dialog", body);
        Assert.Contains("/admin/news/gallery-picker", body);
        Assert.Contains("/js/admin/article-gallery-picker.js", body);
        Assert.Contains("Gallery originals are never modified.", body);
    }

    [Fact]
    public async Task ArticleImageCropScript_loads_gallery_original_as_blob_object_url()
    {
        var script = await context.CreateClient().GetStringAsync("/js/admin/article-image-crop.js");

        Assert.Contains("queenzone:article-gallery-crop", script);
        Assert.Contains("asBlobObjectUrl", script);
        Assert.Contains("encodeURI", script);
        Assert.Contains("createObjectURL", script);
        Assert.Contains("/admin/news/gallery-original/", script);
        Assert.DoesNotContain("stageImg.src = originalUrl", script);
        Assert.DoesNotContain("preview.src = originalUrl", script);
    }

    [Fact]
    public async Task ArticleImageCropZoom_is_disabled_outside_the_crop_dialog()
    {
        var client = context.CreateClient(AdminEmail);
        var editBody = await client.GetStringAsync("/admin/news/new");
        var script = await client.GetStringAsync("/js/admin/article-image-crop.js");

        Assert.Contains("data-article-image-zoom disabled", editBody);
        Assert.Contains("zoomInput.disabled = false", script);
        Assert.Contains("zoomInput.disabled = true", script);
        Assert.Contains("}, true);", script);
    }

    [Fact]
    public async Task ArticleImageCropScript_pans_photo_under_fixed_three_by_two_card()
    {
        var client = context.CreateClient(AdminEmail);
        var script = await client.GetStringAsync("/js/admin/article-image-crop.js");
        var css = await client.GetStringAsync("/css/site.css");

        Assert.Contains("viewMode: 3", script);
        Assert.Contains("dragMode: \"move\"", script);
        Assert.Contains("cropBoxMovable: false", script);
        Assert.Contains("cropBoxResizable: false", script);
        Assert.Contains("toggleDragModeOnDblclick: false", script);
        Assert.Contains("fillStageCropBox", script);
        Assert.Contains("setDragMode(\"move\")", script);
        Assert.DoesNotContain("viewMode: 2", script);
        Assert.DoesNotContain("cropBoxMovable: true", script);
        Assert.Contains("pointer-events: none", css);
        Assert.Contains(".admin-article-crop .cropper-crop-box", css);
        Assert.Contains(".admin-article-crop .cropper-face", css);
    }

    [Fact]
    public async Task CreateArticle_with_gallery_pick_and_crop_copies_into_ugc_articles()
    {
        var store = new SharedNewsStore();
        var appFactory = context.CreateFactory(store);
        var client = CreateClientFromFactory(appFactory, AdminEmail);

        var createResponse = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Library photo article", "Uses a gallery pick.", "Copied into ugc-articles.", additionalFields: new Dictionary<string, string>
            {
                ["imageBlobKey"] = "editors/me/should-be-replaced.webp",
                ["imageGalleryPicId"] = "101",
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "600",
                ["cropHeight"] = "400"
            }));

        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
        var articleId = AdminHttpTestHelpers.ParseNewsIdFromEditRedirect(createResponse);
        var article = context.IsolatedNews.GetArticle(articleId);
        Assert.NotNull(article);
        Assert.False(string.IsNullOrWhiteSpace(article.ImageBlobKey));
        Assert.False(NewsArticleImage.IsGalleryReference(article.ImageBlobKey));
        Assert.Null(article.ImageGalleryPicId);

        var blobs = appFactory.Services.GetRequiredService<IBlobUploadService>();
        Assert.NotNull(await blobs.OpenReadAsync(BlobUploadContainers.Articles, article.ImageBlobKey!));
        Assert.NotNull(await blobs.OpenReadAsync(
            BlobUploadContainers.Articles,
            UgcProxyPaths.ToThumbBlobName(article.ImageBlobKey!)));
        Assert.Null(await blobs.OpenReadAsync(BlobUploadContainers.Articles, "editors/me/should-be-replaced.webp"));

        var gallery = appFactory.Services.GetRequiredService<IGalleryPhotoBlobService>();
        await using var original = await gallery.OpenReadAsync("brian-may", "img-101.jpg");
        Assert.NotNull(original);

        var previewUrl = NewsArticleImage.ResolveDisplayUrl(article.ImageBlobKey, article.ImageGalleryPicId);
        var editBody = await client.GetStringAsync($"/admin/news/{articleId}/edit");
        Assert.Contains(previewUrl, editBody);
        Assert.Contains("alt=\"Article preview\"", editBody);
        Assert.DoesNotContain(NewsArticleImage.PlaceholderPath, editBody);
        Assert.DoesNotContain("value=\"gallery:101\"", editBody);
    }

    [Fact]
    public async Task CreateArticle_rejects_gallery_pick_without_crop()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Uncropped library photo", "Should stay a draft form.", "Plain text body.", additionalFields: new Dictionary<string, string>
            {
                ["imageGalleryPicId"] = "101"
            }));

        await context.AssertImageRejectedAsync(response, "Apply a 3:2 crop");
    }

    [Fact]
    public async Task CreateArticle_rejects_unknown_gallery_pic()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Missing library photo", "Should stay a draft form.", "Plain text body.", additionalFields: new Dictionary<string, string>
            {
                ["imageGalleryPicId"] = "99999"
            }));

        await context.AssertImageRejectedAsync(response, "That gallery photo was not found.");
    }

    [Fact]
    public async Task EditArticle_replacing_upload_with_gallery_pick_orphans_ugc_not_pic()
    {
        var store = new SharedNewsStore();
        var appFactory = context.CreateFactory(store);
        var client = CreateClientFromFactory(appFactory, AdminEmail);
        var image = await CreateCardPngAsync();

        var createResponse = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Swap to library", "Starts as an upload.", "Then becomes a gallery pick."),
            image,
            "hero.png",
            "image/png");

        var articleId = AdminHttpTestHelpers.ParseNewsIdFromEditRedirect(createResponse);
        var previous = context.IsolatedNews.GetArticle(articleId)!.ImageBlobKey!;
        var blobs = appFactory.Services.GetRequiredService<IBlobUploadService>();
        Assert.NotNull(await blobs.OpenReadAsync(BlobUploadContainers.Articles, previous));

        var saveResponse = await PostArticleAsync(
            client,
            $"/admin/news/{articleId}/edit",
            $"/admin/news/{articleId}",
            CreateArticleFields("Swap to library", "Now a cropped gallery copy.", "Then becomes a gallery pick.", additionalFields: new Dictionary<string, string>
            {
                ["imageBlobKey"] = previous,
                ["imageGalleryPicId"] = "102",
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "600",
                ["cropHeight"] = "400"
            }));

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        var updated = context.IsolatedNews.GetArticle(articleId);
        Assert.NotNull(updated);
        Assert.False(NewsArticleImage.IsGalleryReference(updated.ImageBlobKey));
        Assert.Null(updated.ImageGalleryPicId);
        Assert.NotEqual(previous, updated.ImageBlobKey);
        Assert.Null(await blobs.OpenReadAsync(BlobUploadContainers.Articles, previous));
        Assert.Null(await blobs.OpenReadAsync(BlobUploadContainers.Articles, UgcProxyPaths.ToThumbBlobName(previous)));
        Assert.NotNull(await blobs.OpenReadAsync(BlobUploadContainers.Articles, updated.ImageBlobKey!));

        var gallery = appFactory.Services.GetRequiredService<IGalleryPhotoBlobService>();
        await using var original = await gallery.OpenReadAsync("brian-may", "img-102.jpg");
        Assert.NotNull(original);
    }

    [Fact]
    public async Task CreateArticle_rejects_invalid_gallery_crop()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Bad gallery crop", "Should stay a draft form.", "Plain text body.", additionalFields: new Dictionary<string, string>
            {
                ["imageGalleryPicId"] = "101",
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "100",
                ["cropHeight"] = "100"
            }));

        await context.AssertImageRejectedAsync(response, "selected crop is invalid");
    }

    [Fact]
    public async Task CreateArticle_rejects_too_small_gallery_crop()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Tiny gallery crop", "Should stay a draft form.", "Plain text body.", additionalFields: new Dictionary<string, string>
            {
                ["imageGalleryPicId"] = "101",
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "300",
                ["cropHeight"] = "200"
            }));

        await context.AssertImageRejectedAsync(response, "selected crop is too small", "Zoom out or choose a larger photo.");
    }

    [Fact]
    public async Task EditArticle_keeps_existing_gallery_pointer_without_new_crop()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4402,
                "Legacy gallery pick",
                "legacy-gallery-pick",
                "Excerpt",
                "Body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail,
                "gallery:101",
                101)
        ]);
        var client = context.CreateClient(AdminEmail, store);

        var saveResponse = await PostArticleAsync(
            client,
            "/admin/news/4402/edit",
            "/admin/news/4402",
            CreateArticleFields("Legacy gallery pick", "Title-only edit.", "Body", publishedAt: "2026-06-01", additionalFields: new Dictionary<string, string>
            {
                ["imageBlobKey"] = "gallery:101",
                ["imageGalleryPicId"] = "101"
            }));

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        var updated = context.IsolatedNews.GetArticle(4402);
        Assert.NotNull(updated);
        Assert.Equal("gallery:101", updated.ImageBlobKey);
        Assert.Equal(101, updated.ImageGalleryPicId);
    }

    [Fact]
    public async Task CreateArticle_with_valid_image_stores_ugc_articles_key_and_shows_preview()
    {
        var store = new SharedNewsStore();
        var appFactory = context.CreateFactory(store);
        var client = CreateClientFromFactory(appFactory, AdminEmail);
        var image = await CreateCardPngAsync();

        var createResponse = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Uploaded card image", "Has a cropped photo.", "Body after upload."),
            image,
            "hero.png",
            "image/png",
            new Dictionary<string, string>
            {
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "600",
                ["cropHeight"] = "400"
            });

        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
        var articleId = AdminHttpTestHelpers.ParseNewsIdFromEditRedirect(createResponse);
        var article = context.IsolatedNews.GetArticle(articleId);
        Assert.NotNull(article);
        Assert.False(string.IsNullOrWhiteSpace(article.ImageBlobKey));
        Assert.False(NewsArticleImage.IsGalleryReference(article.ImageBlobKey));
        Assert.Null(article.ImageGalleryPicId);

        var blobs = appFactory.Services.GetRequiredService<IBlobUploadService>();
        var stored = await blobs.OpenReadAsync(BlobUploadContainers.Articles, article.ImageBlobKey!);
        Assert.NotNull(stored);
        var thumb = await blobs.OpenReadAsync(
            BlobUploadContainers.Articles,
            UgcProxyPaths.ToThumbBlobName(article.ImageBlobKey!));
        Assert.NotNull(thumb);

        var previewUrl = NewsArticleImage.ResolveDisplayUrl(article.ImageBlobKey, article.ImageGalleryPicId);
        var editBody = await client.GetStringAsync($"/admin/news/{articleId}/edit");
        Assert.Contains(previewUrl, editBody);
        Assert.Contains("alt=\"Article preview\"", editBody);
        Assert.DoesNotContain(NewsArticleImage.PlaceholderPath, editBody);

        var previewBody = await client.GetStringAsync($"/admin/news/{articleId}/preview");
        Assert.Contains(previewUrl, previewBody);
    }

    [Fact]
    public async Task CreateArticle_rejects_unsupported_image_type()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Bad image type", "Should stay a draft form.", "Plain text body."),
            "not-an-image"u8.ToArray(),
            "notes.txt",
            "text/plain");

        await context.AssertImageRejectedAsync(response, "JPEG, PNG, or WebP");
    }

    [Fact]
    public async Task CreateArticle_rejects_oversized_image()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);
        var bytes = new byte[NewsArticleImageProcessor.MaxUploadBytes + 1];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;

        var response = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Huge image", "Should be rejected.", "Plain text body."),
            bytes,
            "huge.jpg",
            "image/jpeg");

        await context.AssertImageRejectedAsync(response, "bytes or smaller");
    }

    [Fact]
    public async Task CreateArticle_rejects_in_bounds_card_crop_below_minimum()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);
        var image = await CreateCardPngAsync(1800, 600);

        var response = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Tight crop", "Should be rejected.", "Plain text body."),
            image,
            "wide.png",
            "image/png",
            new Dictionary<string, string>
            {
                ["cropX"] = "0",
                ["cropY"] = "0",
                ["cropWidth"] = "300",
                ["cropHeight"] = "200"
            });

        await context.AssertImageRejectedAsync(response, "selected crop is too small", "Zoom out or choose a larger photo.");
    }

    [Fact]
    public async Task EditArticle_replacing_uploaded_image_orphans_old_ugc_articles_blobs()
    {
        var store = new SharedNewsStore();
        var appFactory = context.CreateFactory(store);
        var client = CreateClientFromFactory(appFactory, AdminEmail);
        var first = await CreateCardPngAsync();

        var createResponse = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Replace my photo", "First image.", "Body for replace."),
            first,
            "first.png",
            "image/png");

        var articleId = AdminHttpTestHelpers.ParseNewsIdFromEditRedirect(createResponse);
        var previous = context.IsolatedNews.GetArticle(articleId)!.ImageBlobKey!;
        var blobs = appFactory.Services.GetRequiredService<IBlobUploadService>();
        Assert.NotNull(await blobs.OpenReadAsync(BlobUploadContainers.Articles, previous));

        var second = await CreateCardPngAsync(640, 420);
        var saveResponse = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            $"/admin/news/{articleId}/edit",
            $"/admin/news/{articleId}",
            CreateArticleFields("Replace my photo", "Second image.", "Body for replace.", additionalFields: new Dictionary<string, string>
            {
                ["imageBlobKey"] = previous
            }),
            second,
            "second.png",
            "image/png");

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        var updated = context.IsolatedNews.GetArticle(articleId);
        Assert.NotNull(updated);
        Assert.NotEqual(previous, updated.ImageBlobKey);
        Assert.Null(await blobs.OpenReadAsync(BlobUploadContainers.Articles, previous));
        Assert.Null(await blobs.OpenReadAsync(BlobUploadContainers.Articles, UgcProxyPaths.ToThumbBlobName(previous)));
        Assert.NotNull(await blobs.OpenReadAsync(BlobUploadContainers.Articles, updated.ImageBlobKey!));

        var editBody = await client.GetStringAsync($"/admin/news/{articleId}/edit");
        Assert.Contains(NewsArticleImage.ResolveDisplayUrl(updated.ImageBlobKey, updated.ImageGalleryPicId), editBody);
    }

    [Fact]
    public async Task EditArticle_replacing_gallery_reference_stores_ugc_articles_key()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4401,
                "Gallery pick",
                "gallery-pick",
                "Excerpt",
                "Body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail,
                "gallery:3120",
                3120)
        ]);
        var client = context.CreateClient(AdminEmail, store);
        var image = await CreateCardPngAsync();

        var saveResponse = await AdminHttpTestHelpers.PostArticleMultipartAsync(
            client,
            "/admin/news/4401/edit",
            "/admin/news/4401",
            CreateArticleFields("Gallery pick", "Excerpt", "Body", publishedAt: "2026-06-01", additionalFields: new Dictionary<string, string>
            {
                ["imageBlobKey"] = "gallery:3120",
                ["imageGalleryPicId"] = "3120"
            }),
            image,
            "hero.png",
            "image/png");

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        var updated = context.IsolatedNews.GetArticle(4401);
        Assert.NotNull(updated);
        Assert.False(NewsArticleImage.IsGalleryReference(updated.ImageBlobKey));
        Assert.Null(updated.ImageGalleryPicId);
        Assert.StartsWith("editors/", updated.ImageBlobKey);
        Assert.Contains(
            NewsArticleImage.ResolveDisplayUrl(updated.ImageBlobKey, updated.ImageGalleryPicId),
            await client.GetStringAsync("/admin/news/4401/edit"));
    }
}
