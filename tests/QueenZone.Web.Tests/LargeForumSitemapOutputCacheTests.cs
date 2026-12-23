using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Web.Sitemap;
using Xunit.Abstractions;

namespace QueenZone.Web.Tests;

public sealed class LargeForumSitemapWebApplicationFactory : ProductionWebApplicationFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IForumRepository>();
            services.AddSingleton<IForumRepository, LargeSitemapForumRepository>();
        });
    }
}

public sealed class LargeForumSitemapOutputCacheTests(
    LargeForumSitemapWebApplicationFactory factory,
    ITestOutputHelper output) : IClassFixture<LargeForumSitemapWebApplicationFactory>
{
    [Fact]
    public async Task Sitemap_exceeding_default_cache_body_limit_is_complete_on_repeated_requests()
    {
        var options = factory.Services.GetRequiredService<IOptions<OutputCacheOptions>>().Value;
        Assert.Equal(PublicOutputCacheOptions.DefaultMaximumBodySize, options.MaximumBodySize);

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        // Exercise the uncompressed output-cache body limit, regardless of compression support.
        client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));

        for (var request = 1; request <= 2; request++)
        {
            using var response = await client.GetAsync("/sitemap-forum-1.xml");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(response.Content.Headers.ContentEncoding);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            var body = Encoding.UTF8.GetString(bytes);

            Assert.EndsWith("</urlset>", body.Trim());
            XNamespace sitemap = "http://www.sitemaps.org/schemas/sitemap/0.9";
            var locations = XDocument.Parse(body).Descendants(sitemap + "loc").Count();
            Assert.Equal(ForumSitemapLimits.MaxUrlsPerFile, locations);
            Assert.True(
                bytes.Length > PublicOutputCacheOptions.DefaultMaximumBodySize,
                $"The uncompressed sitemap must exceed the default cache cap; got {bytes.Length} bytes.");
            if (response.Content.Headers.ContentLength is { } contentLength)
            {
                Assert.Equal((long)bytes.Length, contentLength);
            }

            output.WriteLine($"Request {request}: HTTP 200, {locations} URLs, {bytes.Length} UTF-8 bytes, complete urlset.");
        }
    }
}
