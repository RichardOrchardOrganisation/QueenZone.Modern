using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Xml;

namespace QueenZone.Web.E2E;

internal static class SitemapBodyFetcher
{
    internal static string FailureAttributionPrefix() =>
        RealDataMarkers.IsReadOnlyMode() ? "PRODUCTION LIVE-SITE: " : string.Empty;

    public static async Task<IReadOnlyList<string>> FetchAsync(
        HttpClient httpClient,
        string path,
        CancellationToken cancellationToken)
    {
        var result = await FetchWithTransportRetryAsync(httpClient, path, cancellationToken);
        if (result.Reason is null)
        {
            return result.Paths;
        }

        TestContext.Out.WriteLine($"Sitemap discovery: incomplete sitemap body from {path} ({result.Reason}); retrying once");
        cancellationToken.ThrowIfCancellationRequested();
        result = await FetchWithTransportRetryAsync(httpClient, path, cancellationToken);
        if (result.Reason is not null)
        {
            throw new IncompleteSitemapBodyException($"{FailureAttributionPrefix()}incomplete sitemap body from {path}: " +
                $"{result.Bytes} bytes in {result.ElapsedMilliseconds} ms, cf-ray={result.Ray} ({result.Reason})");
        }

        TestContext.Out.WriteLine($"Sitemap discovery: {path} retry succeeded");
        return result.Paths;
    }

    private static Task<FetchResult> FetchWithTransportRetryAsync(
        HttpClient httpClient, string path, CancellationToken cancellationToken) =>
        LiveSiteTransportRetry.RunAsync(
            () => FetchAttemptAsync(httpClient, path, cancellationToken),
            cancellationToken: cancellationToken);

    private static async Task<FetchResult> FetchAttemptAsync(
        HttpClient httpClient, string path, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage? response = null;
        using var body = new MemoryStream();
        try
        {
            response = await httpClient.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            try
            {
                await stream.CopyToAsync(body, cancellationToken);
            }
            catch (HttpIOException ex) when (
                ex.HttpRequestError == HttpRequestError.ResponseEnded &&
                response.StatusCode == HttpStatusCode.OK &&
                response.Content.Headers.ContentLength is long expectedLength && expectedLength != body.Length)
            {
                return new FetchResult([], "Content-Length mismatch", body.Length,
                    stopwatch.ElapsedMilliseconds, Header(response, "cf-ray"));
            }
            // Let HttpContent retain its charset/BOM decoding behaviour while counting actual bytes.
            using var content = new ByteArrayContent(body.ToArray());
            content.Headers.ContentType = response.Content.Headers.ContentType;
            var xml = await content.ReadAsStringAsync(cancellationToken);
            var (paths, reason) = ParseBody(xml, path, response.StatusCode);
            if (response.StatusCode == HttpStatusCode.OK &&
                response.Content.Headers.ContentLength is long expected && expected != body.Length)
            {
                reason = $"Content-Length mismatch (expected {expected})";
            }

            return new FetchResult(paths, reason, body.Length, stopwatch.ElapsedMilliseconds, Header(response, "cf-ray"));
        }
        finally
        {
            stopwatch.Stop();
            TestContext.Out.WriteLine($"Sitemap discovery: completed {path}: status={((int?)response?.StatusCode)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}, " +
                $"{body.Length} bytes in {stopwatch.ElapsedMilliseconds} ms, HTTP={response?.Version.ToString() ?? "none"}, " +
                $"cf-ray={Header(response, "cf-ray")}, date={Header(response, "date")}, cf-cache-status={Header(response, "cf-cache-status")}");
            response?.Dispose();
        }
    }

    private static (IReadOnlyList<string> Paths, string? Reason) ParseBody(string xml, string path, HttpStatusCode status)
    {
        var isIndex = string.Equals(path, "/sitemap.xml", StringComparison.Ordinal);
        IReadOnlyList<string> paths;
        try
        {
            // Parse first so a well-formed but incorrect root still raises FormatException.
            paths = isIndex ? SitemapRouteParser.ParseIndexPaths(xml) : SitemapRouteParser.ParseUrlSetPaths(xml);
        }
        catch (XmlException ex) when (status == HttpStatusCode.OK)
        {
            return ([], $"XmlException: {ex.Message}");
        }

        var ending = isIndex ? "</sitemapindex>" : "</urlset>";
        return (paths, status == HttpStatusCode.OK && !xml.TrimEnd().EndsWith(ending, StringComparison.Ordinal)
            ? $"truncated ending (expected {ending})"
            : null);
    }

    private static string Header(HttpResponseMessage? response, string name) =>
        response is not null && response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "none";

    private sealed record FetchResult(IReadOnlyList<string> Paths, string? Reason, long Bytes, long ElapsedMilliseconds, string Ray);
}
