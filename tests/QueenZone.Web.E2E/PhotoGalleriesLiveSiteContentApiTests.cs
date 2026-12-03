using System.Net.Http;
using System.Text.Json;
using static QueenZone.Web.E2E.LiveSiteContentApiJsonAssertions;

namespace QueenZone.Web.E2E;

/// <summary>
/// Photo galleries and CDN image URLs for the public mobile JSON API
/// (<c>/api/v1</c>, issues #726 / #731 / #732 / #734) in the live-site and nightly RealData suites.
/// Anonymous read-only routes only; no auth or admin calls. Sampled ids come from list responses.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
[Category(E2ECategories.ReadOnly)]
public class PhotoGalleriesLiveSiteContentApiTests : LiveSiteContentApiTestBase
{
    [Test]
    public async Task PhotoGalleries_MeetShapeAssertionsAsync()
    {
        using var client = CreateHttpClient();
        var failures = new List<string>();

        var listPath = $"/api/v1/content/photos/categories?page=1&pageSize={SamplePageSize}";
        var list = await TryGetJsonAsync(client, listPath, failures);
        if (list is null)
        {
            AssertNoFailures(failures, "Photo gallery sweep could not read categories:");
            return;
        }

        AssertPagedEnvelope(list.Value, listPath, failures);
        if (!TryGetFirstItem(list.Value, out var item))
        {
            failures.Add($"{listPath}: expected at least one public photo category.");
            AssertNoFailures(failures, "Photo gallery sweep failures:");
            return;
        }

        AssertRequiredStrings(item, ["name", "slug", "detailPath"], listPath, failures);
        AssertOptionalCdnUrl(item, "coverThumbnailUrl", listPath, failures);

        var slug = item.TryGetProperty("slug", out var slugProperty)
            && slugProperty.ValueKind == JsonValueKind.String
            ? slugProperty.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(slug))
        {
            failures.Add($"{listPath}: first category is missing a slug.");
            AssertNoFailures(failures, "Photo gallery sweep failures:");
            return;
        }

        await AssertPhotoCategoryAsync(client, slug, failures);
        await AssertPhotoItemsAsync(client, slug, failures);

        AssertNoFailures(failures, "Photo gallery sweep failures:");
    }

    private async Task AssertPhotoCategoryAsync(HttpClient client, string slug, List<string> failures)
    {
        var categoryPath = $"/api/v1/content/photos/categories/{slug}";
        var category = await TryGetJsonAsync(client, categoryPath, failures);
        if (category is null)
        {
            return;
        }

        AssertRequiredStrings(category.Value, ["name", "slug", "detailPath"], categoryPath, failures);
        AssertOptionalCdnUrl(category.Value, "coverThumbnailUrl", categoryPath, failures);
    }

    private async Task AssertPhotoItemsAsync(HttpClient client, string slug, List<string> failures)
    {
        var itemsPath = $"/api/v1/content/photos/categories/{slug}/items?page=1&pageSize={SamplePageSize}";
        var photos = await TryGetJsonAsync(client, itemsPath, failures);
        if (photos is null)
        {
            return;
        }

        AssertPagedEnvelope(photos.Value, itemsPath, failures);
        if (!TryGetFirstItem(photos.Value, out var item))
        {
            return;
        }

        AssertRequiredStrings(
            item,
            ["title", "thumbnailUrl", "categorySlug", "detailPath", "categoryPath"],
            itemsPath,
            failures);
        AssertCdnUrl(item, "thumbnailUrl", itemsPath, failures);
        if (item.TryGetProperty("imageUrl", out _))
        {
            failures.Add($"{itemsPath}: list items must not include full 'imageUrl'.");
        }

        if (TryGetPositiveInt(item, "picId", out var picId))
        {
            await AssertPhotoDetailAsync(client, slug, picId, failures);
        }
    }

    private async Task AssertPhotoDetailAsync(HttpClient client, string slug, int picId, List<string> failures)
    {
        var detailPath = $"/api/v1/content/photos/categories/{slug}/items/{picId}";
        var detail = await TryGetJsonAsync(client, detailPath, failures);
        if (detail is null)
        {
            return;
        }

        AssertRequiredStrings(
            detail.Value,
            ["title", "imageUrl", "thumbnailUrl", "detailPath", "categoryPath"],
            detailPath,
            failures);
        AssertCdnUrl(detail.Value, "imageUrl", detailPath, failures);
        AssertCdnUrl(detail.Value, "thumbnailUrl", detailPath, failures);
        if (!TryGetPositiveInt(detail.Value, "picId", out var detailId) || detailId != picId)
        {
            failures.Add($"{detailPath}: 'picId' must equal list id {picId}.");
        }
    }
}
