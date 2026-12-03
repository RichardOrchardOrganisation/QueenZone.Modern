using System.Net;
using System.Text.Json;

namespace QueenZone.Web.E2E;

/// <summary>
/// Unknown-path Problem Details instead of HTML for the public mobile JSON API
/// (<c>/api/v1</c>, issues #726 / #731 / #732 / #734) in the live-site and nightly RealData suites.
/// Anonymous read-only routes only; no auth or admin calls. Sampled ids come from list responses.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
[Category(E2ECategories.ReadOnly)]
public class UnknownPathLiveSiteContentApiTests : LiveSiteContentApiTestBase
{
    [Test]
    public async Task UnknownApiPath_ReturnsProblemDetailsNotHtmlAsync()
    {
        using var client = CreateHttpClient();
        using var response = await GetWithLiveSiteRetryAsync(client, "/api/v1/does-not-exist");
        var body = await response.Content.ReadAsStringAsync();
        var mediaType = response.Content.Headers.ContentType?.MediaType;

        Assert.That(
            response.StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound),
            FailurePrefix() + $"/api/v1/does-not-exist: expected HTTP 404, got {(int)response.StatusCode}.");
        Assert.That(
            mediaType,
            Is.EqualTo("application/problem+json"),
            FailurePrefix() + $"/api/v1/does-not-exist: expected application/problem+json, got '{mediaType}'.");
        Assert.That(
            body,
            Does.Not.Contain("Page Not Found"),
            FailurePrefix() + "/api/v1/does-not-exist must not return the HTML not-found page.");

        using var document = JsonDocument.Parse(body);
        var payload = document.RootElement;
        Assert.That(payload.GetProperty("status").GetInt32(), Is.EqualTo(404));
        Assert.That(payload.GetProperty("title").GetString(), Is.EqualTo("Not Found"));
        Assert.That(
            payload.GetProperty("detail").GetString(),
            Does.Contain("/api/v1/does-not-exist"));
    }
}
