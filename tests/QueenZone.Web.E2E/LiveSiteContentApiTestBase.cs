using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace QueenZone.Web.E2E;

/// <summary>Shared read-only HTTP transport for the public API shape sweeps.</summary>
public abstract class LiveSiteContentApiTestBase : RealDataPageTest
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    protected override bool AllowsWrites => false;

    protected HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = RequestTimeout,
        };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    protected Uri ToAbsoluteUri(string path)
    {
        var root = BaseUrl.TrimEnd('/');
        return new Uri(root + path);
    }

    protected Task<HttpResponseMessage> GetWithLiveSiteRetryAsync(HttpClient client, string path) =>
        LiveSiteTransportRetry.RunAsync(() => client.GetAsync(ToAbsoluteUri(path)));

    protected async Task<JsonElement?> TryGetJsonAsync(
        HttpClient client,
        string path,
        List<string> failures)
    {
        HttpResponseMessage response;
        try
        {
            response = await GetWithLiveSiteRetryAsync(client, path);
        }
        catch (Exception ex)
        {
            failures.Add($"{path}: request failed ({ex.GetType().Name}: {ex.Message}).");
            return null;
        }

        using (response)
        {
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var body = await response.Content.ReadAsStringAsync();

            if (response.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{path}: expected HTTP 200, got {(int)response.StatusCode} {response.StatusCode}.");
                return null;
            }

            if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"{path}: expected application/json, got '{mediaType}'.");
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                failures.Add($"{path}: body is not JSON ({ex.Message}).");
                return null;
            }
        }
    }

    protected static string FailurePrefix() =>
        RealDataMarkers.IsReadOnlyMode() ? "PRODUCTION LIVE-SITE: " : string.Empty;

    protected static void AssertNoFailures(List<string> failures, string message) =>
        Assert.That(
            failures,
            Is.Empty,
            FailurePrefix() + message + Environment.NewLine +
            string.Join(Environment.NewLine, failures));
}
