using System.Text.Json;
using static QueenZone.Web.E2E.LiveSiteContentApiJsonAssertions;

namespace QueenZone.Web.E2E;

/// <summary>
/// Discovery and OpenAPI conventions for the public mobile JSON API
/// (<c>/api/v1</c>, issues #726 / #731 / #732 / #734) in the live-site and nightly RealData suites.
/// Anonymous read-only routes only; no auth or admin calls. Sampled ids come from list responses.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
[Category(E2ECategories.ReadOnly)]
public class DiscoveryLiveSiteContentApiTests : LiveSiteContentApiTestBase
{
    private static readonly string[] RequiredOpenApiPaths =
    [
        "/api/v1/content/news",
        "/api/v1/content/news/{id}",
        "/api/v1/content/articles",
        "/api/v1/content/articles/{id}",
        "/api/v1/content/biography",
        "/api/v1/content/biography/{id}",
        "/api/v1/content/discography",
        "/api/v1/content/discography/{id}",
        "/api/v1/content/timeline",
        "/api/v1/content/timeline/{id}",
        "/api/v1/content/freddietribute",
        "/api/v1/content/photos/categories",
        "/api/v1/content/photos/categories/{slug}",
        "/api/v1/content/photos/categories/{slug}/items",
        "/api/v1/content/photos/categories/{slug}/items/{picId}",
        "/api/v1/content/fan-performances",
        "/api/v1/content/fan-performances/{id}",
        "/api/v1/content/fan-performances/{id}/audio",
        "/api/v1/search",
        "/api/v1/forum/categories",
        "/api/v1/forum/categories/{id}",
        "/api/v1/forum/categories/{id}/topics",
        "/api/v1/forum/topics/{id}",
        "/api/v1/forum/topics/{id}/posts",
        "/api/v1/forum/topics/{id}/poll",
        "/api/v1/forum/topics/{id}/poll/vote",
        "/api/v1/forum/topics/{id}/poll/close",
    ];

    [Test]
    public async Task DiscoveryAndOpenApi_MeetShapeAssertionsAsync()
    {
        using var client = CreateHttpClient();
        var failures = new List<string>();

        var discovery = await TryGetJsonAsync(client, "/api/v1", failures);
        if (discovery is { } discoveryDoc)
        {
            AssertString(discoveryDoc, "version", "v1", "/api/v1", failures);
            AssertString(discoveryDoc, "openApi", "/openapi/v1.json", "/api/v1", failures);
            AssertConventions(discoveryDoc, failures);
        }

        var openApi = await TryGetJsonAsync(client, "/openapi/v1.json", failures);
        if (openApi is { } openApiDoc)
        {
            AssertOpenApi(openApiDoc, failures);
        }

        AssertNoFailures(failures, "API discovery/OpenAPI sweep failures:");
    }

    private static void AssertConventions(JsonElement discovery, List<string> failures)
    {
        if (!TryGetObject(discovery, "conventions", "/api/v1", failures, out var conventions))
        {
            return;
        }

        if (TryGetObject(conventions, "json", "/api/v1.conventions", failures, out var json))
        {
            AssertString(json, "propertyNaming", "camelCase", "/api/v1", failures);
        }

        if (TryGetObject(conventions, "errors", "/api/v1.conventions", failures, out var errors))
        {
            AssertString(errors, "mediaType", "application/problem+json", "/api/v1", failures);
        }

        if (TryGetObject(conventions, "pagination", "/api/v1.conventions", failures, out var pagination))
        {
            AssertPaginationFields(pagination, failures);
        }
    }

    private static void AssertPaginationFields(JsonElement pagination, List<string> failures)
    {
        AssertString(pagination, "pageQuery", "page", "/api/v1", failures);
        AssertString(pagination, "pageSizeQuery", "pageSize", "/api/v1", failures);

        if (!TryGetArray(pagination, "responseFields", out var fields))
        {
            failures.Add("/api/v1 conventions.pagination.responseFields must be a JSON array.");
            return;
        }

        var names = fields.EnumerateArray().Select(e => e.GetString()).ToList();
        var expected = new[] { "items", "page", "pageSize", "totalCount", "totalPages" };
        if (!names.SequenceEqual(expected))
        {
            failures.Add(
                $"/api/v1 conventions.pagination.responseFields was [{string.Join(", ", names)}]; " +
                $"expected [{string.Join(", ", expected)}].");
        }
    }

    private static void AssertOpenApi(JsonElement document, List<string> failures)
    {
        if (TryGetObject(document, "info", "/openapi/v1.json", failures, out var info))
        {
            AssertString(info, "version", "v1", "/openapi/v1.json", failures);
        }

        if (!TryGetObject(document, "paths", "/openapi/v1.json", failures, out var paths))
        {
            return;
        }

        foreach (var path in RequiredOpenApiPaths)
        {
            if (!HasOpenApiPath(paths, path))
            {
                failures.Add($"/openapi/v1.json is missing path '{path}'.");
            }
        }
    }
}
