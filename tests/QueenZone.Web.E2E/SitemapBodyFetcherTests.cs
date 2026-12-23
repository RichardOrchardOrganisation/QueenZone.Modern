using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
[Category(E2ECategories.ReadOnly)]
public class SitemapBodyFetcherTests
{
    private const string ChildPath = "/sitemap-forum-3.xml";
    private const string CutBody = "<urlset><url><loc>/forum/topic/1";
    private const string FullBody = "<urlset><url><loc>/forum/topic/1</loc></url></urlset>";

    [TestCase(true)]
    [TestCase(false)]
    public async Task FetchAsync_IncompleteBody_RetriesOnceThenFails(bool chunked)
    {
        await using var server = new SitemapStubServer(chunked, CutBody);
        using var client = server.CreateClient();

        string? message = null;
        try
        {
            await SitemapBodyFetcher.FetchAsync(client, ChildPath, server.Token);
        }
        catch (IncompleteSitemapBodyException ex)
        {
            message = ex.Message;
        }

        if (message is null)
        {
            Assert.Fail("Expected FetchAsync to throw an IncompleteSitemapBodyException.");
        }

        Assert.That(message, Does.Contain("incomplete sitemap body from " + ChildPath));
        Assert.That(message, Does.Contain($"{Encoding.UTF8.GetByteCount(CutBody)} bytes"));
        Assert.That(message, Does.Contain(" ms, cf-ray=stub-ray"));
        Assert.That(server.RequestCount, Is.EqualTo(2));
    }

    [Test]
    public async Task FetchAsync_IncompleteThenValid_ReturnsPathsAfterOneRetry()
    {
        await using var server = new SitemapStubServer(true, CutBody, FullBody);
        using var client = server.CreateClient();

        var paths = await SitemapBodyFetcher.FetchAsync(client, ChildPath, server.Token);

        Assert.That(paths, Is.EqualTo(new[] { "/forum/topic/1" }));
        Assert.That(server.RequestCount, Is.EqualTo(2));
    }

    [TestCase(ChildPath, FullBody, "/forum/topic/1")]
    [TestCase("/sitemap.xml", "<sitemapindex><sitemap><loc>/sitemap-forum-3.xml</loc></sitemap></sitemapindex>", ChildPath)]
    public async Task FetchAsync_ValidBody_ReturnsPathsWithoutRetry(string path, string body, string expected)
    {
        await using var server = new SitemapStubServer(false, body);
        using var client = server.CreateClient();

        var paths = await SitemapBodyFetcher.FetchAsync(client, path, server.Token);

        Assert.That(paths, Is.EqualTo(new[] { expected }));
        Assert.That(server.RequestCount, Is.EqualTo(1));
    }

    [TestCase("<urlset><url></urlset>", "XmlException")]
    [TestCase("<urlset />", "truncated ending")]
    public async Task FetchAsync_InvalidBody_RetriesOnceThenFails(string body, string reason)
    {
        await using var server = new SitemapStubServer(false, body);
        using var client = server.CreateClient();

        string? message = null;
        try
        {
            await SitemapBodyFetcher.FetchAsync(client, ChildPath, server.Token);
        }
        catch (IncompleteSitemapBodyException ex)
        {
            message = ex.Message;
        }

        if (message is null)
        {
            Assert.Fail("Expected FetchAsync to throw an IncompleteSitemapBodyException.");
        }

        Assert.That(message, Does.Contain(reason));
        Assert.That(server.RequestCount, Is.EqualTo(2));
    }

    [Test]
    public async Task FetchAsync_WrongRoot_PreservesFormatExceptionWithoutRetry()
    {
        await using var server = new SitemapStubServer(false, FullBody);
        using var client = server.CreateClient();

        var exception = Assert.ThrowsAsync<FormatException>(async () =>
            await SitemapBodyFetcher.FetchAsync(client, "/sitemap.xml", server.Token));

        Assert.That(exception!.Message, Does.Contain("Expected sitemap root 'sitemapindex'"));
        Assert.That(server.RequestCount, Is.EqualTo(1));
    }

    [Test]
    public async Task FetchAsync_ContentLengthExceedsReceivedBytes_RetriesOnceThenFails()
    {
        await using var server = new SitemapStubServer(false, FullBody) { DeclaredLength = 1000 };
        using var client = server.CreateClient();

        string? message = null;
        try
        {
            await SitemapBodyFetcher.FetchAsync(client, ChildPath, server.Token);
        }
        catch (IncompleteSitemapBodyException ex)
        {
            message = ex.Message;
        }

        if (message is null)
        {
            Assert.Fail("Expected FetchAsync to throw an IncompleteSitemapBodyException.");
        }

        Assert.That(message, Does.Contain("incomplete sitemap body from " + ChildPath));
        Assert.That(message, Does.Contain("Content-Length mismatch"));
        Assert.That(message, Does.Contain($"{Encoding.UTF8.GetByteCount(FullBody)} bytes"));
        Assert.That(server.RequestCount, Is.EqualTo(2));
    }

    [Test]
    public async Task FetchAsync_NonSuccess_PreservesHttpRequestExceptionWithoutRetry()
    {
        await using var server = new SitemapStubServer(false, CutBody) { StatusCode = 503 };
        using var client = server.CreateClient();

        var exception = Assert.ThrowsAsync<HttpRequestException>(async () =>
            await SitemapBodyFetcher.FetchAsync(client, ChildPath, server.Token));

        Assert.That(exception!.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(server.RequestCount, Is.EqualTo(1));
    }

    private sealed class SitemapStubServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));
        private readonly Task serving;
        private int requestCount;

        public SitemapStubServer(bool chunked, params string[] bodies)
        {
            listener.Start();
            serving = ServeAsync(chunked, bodies);
        }

        public int? DeclaredLength { get; init; }
        public int StatusCode { get; init; } = 200;
        public CancellationToken Token => cancellation.Token;
        public int RequestCount => Volatile.Read(ref requestCount);

        public HttpClient CreateClient() => new()
        {
            BaseAddress = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}"),
            Timeout = TimeSpan.FromSeconds(5),
        };

        public async ValueTask DisposeAsync()
        {
            await cancellation.CancelAsync();
            try
            {
                await serving;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Cancellation releases the pending accept when the test has finished.
            }
            finally
            {
                listener.Stop();
                cancellation.Dispose();
            }
        }

        private async Task ServeAsync(bool chunked, string[] bodies)
        {
            while (!Token.IsCancellationRequested)
            {
                using var connection = await listener.AcceptTcpClientAsync(Token);
                await using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                while (await reader.ReadLineAsync(Token) is { Length: > 0 })
                {
                    // Consume the request headers before returning the controlled HTTP framing.
                }

                var attempt = Interlocked.Increment(ref requestCount);
                var body = bodies[Math.Min(attempt - 1, bodies.Length - 1)];
                var framing = chunked ? "Transfer-Encoding: chunked\r\n" : string.Empty;
                if (DeclaredLength is int length)
                {
                    framing += $"Content-Length: {length}\r\n";
                }

                var payload = chunked
                    ? Encoding.UTF8.GetByteCount(body).ToString("X", CultureInfo.InvariantCulture) + "\r\n" + body + "\r\n0\r\n\r\n"
                    : body;
                var response = $"HTTP/1.1 {StatusCode} Stub\r\nConnection: close\r\nContent-Type: application/xml; charset=utf-8\r\n" +
                    "cf-ray: stub-ray\r\nDate: Wed, 23 Dec 2026 00:00:00 GMT\r\ncf-cache-status: HIT\r\n" + framing + "\r\n" + payload;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(response), Token);
            }
        }
    }
}
