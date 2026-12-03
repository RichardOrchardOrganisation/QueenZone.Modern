using System.Net.Http;
using System.Text.Json;
using static QueenZone.Web.E2E.LiveSiteContentApiJsonAssertions;

namespace QueenZone.Web.E2E;

/// <summary>
/// Content list envelopes and sampled details for the public mobile JSON API
/// (<c>/api/v1</c>, issues #726 / #731 / #732 / #734) in the live-site and nightly RealData suites.
/// Anonymous read-only routes only; no auth or admin calls. Sampled ids come from list responses.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
[Category(E2ECategories.ReadOnly)]
public class ContentListsLiveSiteContentApiTests : LiveSiteContentApiTestBase
{
    private static readonly ContentListSpec[] ContentLists =
    [
        new(
            ListPath: "/api/v1/content/news",
            DetailPathTemplate: "/api/v1/content/news/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["title", "publishedAt", "detailPath"],
            RequiredDetailStrings: ["title", "body", "publishedAt", "detailPath"]),
        new(
            ListPath: "/api/v1/content/articles",
            DetailPathTemplate: "/api/v1/content/articles/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["title", "publishedAt", "detailPath"],
            RequiredDetailStrings: ["title", "body", "publishedAt", "detailPath"]),
        new(
            ListPath: "/api/v1/content/biography",
            DetailPathTemplate: "/api/v1/content/biography/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["title", "summary", "detailPath"],
            RequiredDetailStrings: ["title", "body", "detailPath"]),
        new(
            ListPath: "/api/v1/content/discography",
            DetailPathTemplate: "/api/v1/content/discography/{0}",
            IdProperty: "albumId",
            RequiredItemStrings: ["name", "detailPath"],
            RequiredDetailStrings: ["name", "artistName"]),
        new(
            ListPath: "/api/v1/content/timeline",
            DetailPathTemplate: "/api/v1/content/timeline/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["title", "summary", "eventDate", "formattedDate", "category", "categoryLabel"],
            RequiredDetailStrings: ["title", "summary", "eventDate", "formattedDate", "category", "categoryLabel"]),
        new(
            ListPath: "/api/v1/content/freddietribute",
            DetailPathTemplate: null,
            IdProperty: "id",
            RequiredItemStrings: ["name", "thought", "dateText"],
            RequiredDetailStrings: []),
        new(
            ListPath: "/api/v1/content/fan-performances",
            DetailPathTemplate: "/api/v1/content/fan-performances/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["title", "performedBy", "dateAdded", "detailPath", "audioPath"],
            RequiredDetailStrings: ["title", "performedBy", "dateAdded", "detailPath", "audioPath"]),
        new(
            ListPath: "/api/v1/forum/categories",
            DetailPathTemplate: "/api/v1/forum/categories/{0}",
            IdProperty: "id",
            RequiredItemStrings: ["name", "detailPath"],
            RequiredDetailStrings: ["name", "detailPath"]),
    ];

    [Test]
    public async Task ContentListsAndSampledDetails_MeetShapeAssertionsAsync()
    {
        using var client = CreateHttpClient();
        var failures = new List<string>();

        foreach (var spec in ContentLists)
        {
            await AssertContentListAsync(client, spec, failures);
        }

        AssertNoFailures(failures, "Content API sweep failures:");
    }

    private async Task AssertContentListAsync(HttpClient client, ContentListSpec spec, List<string> failures)
    {
        var listPath = $"{spec.ListPath}?page=1&pageSize={SamplePageSize}";
        var list = await TryGetJsonAsync(client, listPath, failures);
        if (list is null)
        {
            return;
        }

        AssertPagedEnvelope(list.Value, listPath, failures);
        if (!list.Value.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        if (items.GetArrayLength() == 0)
        {
            failures.Add($"{listPath}: expected at least one item in the public archive list.");
            return;
        }

        var item = items[0];
        AssertRequiredStrings(item, spec.RequiredItemStrings, listPath, failures);

        if (!TryGetPositiveInt(item, spec.IdProperty, out var id))
        {
            failures.Add($"{listPath}: first item is missing a positive integer '{spec.IdProperty}'.");
            return;
        }

        if (spec.DetailPathTemplate is null)
        {
            return;
        }

        var detailPath = string.Format(spec.DetailPathTemplate, id);
        var detail = await TryGetJsonAsync(client, detailPath, failures);
        if (detail is null)
        {
            return;
        }

        AssertContentDetail(detail.Value, spec, detailPath, id, failures);
    }

    private static void AssertContentDetail(
        JsonElement detail, ContentListSpec spec, string detailPath, int id, List<string> failures)
    {
        if (!TryGetPositiveInt(detail, spec.IdProperty, out var detailId) || detailId != id)
        {
            failures.Add($"{detailPath}: '{spec.IdProperty}' must equal list id {id}.");
        }

        AssertRequiredStrings(detail, spec.RequiredDetailStrings, detailPath, failures);

        if (spec.ListPath.EndsWith("/discography", StringComparison.Ordinal)
            && !TryGetArray(detail, "songs", out _))
        {
            failures.Add($"{detailPath}: 'songs' must be a JSON array.");
        }
    }

    private sealed record ContentListSpec(
        string ListPath,
        string? DetailPathTemplate,
        string IdProperty,
        string[] RequiredItemStrings,
        string[] RequiredDetailStrings);
}
