using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

/// <summary>
/// Production-shaped host with <see cref="PublicOutputCacheOptions.MaximumBodySize"/> set below
/// a real public HTML page so the oversize-body path can be asserted without a 1 MB payload.
/// </summary>
public sealed class TinyOutputCacheBodyWebApplicationFactory : ProductionWebApplicationFactory
{
    public const long MaximumBodySize = 64;

    public CountingArticlesRepository Articles { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        var maximumBodySizeKey =
            $"{PublicOutputCacheOptions.SectionName}:{nameof(PublicOutputCacheOptions.MaximumBodySize)}";
        builder.UseSetting(maximumBodySizeKey, MaximumBodySize.ToString());
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [maximumBodySizeKey] = MaximumBodySize.ToString(),
            }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IArticlesRepository>();
            services.AddSingleton<IArticlesRepository>(Articles);
        });
    }
}

public sealed class PublicOutputCacheSizeLimitTests : IClassFixture<TinyOutputCacheBodyWebApplicationFactory>
{
    private readonly TinyOutputCacheBodyWebApplicationFactory factory;

    public PublicOutputCacheSizeLimitTests(TinyOutputCacheBodyWebApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public void Bound_options_apply_size_limits_to_output_cache()
    {
        var configured = factory.Services.GetRequiredService<IOptions<PublicOutputCacheOptions>>().Value;
        var outputCache = factory.Services.GetRequiredService<IOptions<OutputCacheOptions>>().Value;

        Assert.Equal(PublicOutputCacheOptions.DefaultSizeLimit, configured.SizeLimit);
        Assert.Equal(TinyOutputCacheBodyWebApplicationFactory.MaximumBodySize, configured.MaximumBodySize);
        Assert.Equal(configured.SizeLimit, outputCache.SizeLimit);
        Assert.Equal(configured.MaximumBodySize, outputCache.MaximumBodySize);
    }

    [Fact]
    public async Task Oversized_html_is_served_successfully_but_not_cached()
    {
        var outputCache = factory.Services.GetRequiredService<IOutputCacheStore>();
        await outputCache.EvictByTagAsync(PublicOutputCachePolicies.PublicHtmlTag, CancellationToken.None);
        factory.Articles.Reset();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var first = await client.GetAsync("/articles");
        var firstBody = await first.Content.ReadAsStringAsync();
        var callsAfterFirst = factory.Articles.FeedKeysCallCount + factory.Articles.ByIdsCallCount;

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(
            firstBody.Length > TinyOutputCacheBodyWebApplicationFactory.MaximumBodySize,
            "The page must exceed MaximumBodySize so the cap, not the happy path, is under test.");
        Assert.Contains("Cached archive article", firstBody);
        Assert.True(callsAfterFirst > 0, "First request should invoke the articles repository.");

        using var second = await client.GetAsync("/articles");
        var secondBody = await second.Content.ReadAsStringAsync();
        var callsAfterSecond = factory.Articles.FeedKeysCallCount + factory.Articles.ByIdsCallCount;

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains("Cached archive article", secondBody);
        Assert.True(
            callsAfterSecond > callsAfterFirst,
            "A body over MaximumBodySize must be served uncached, not as an error.");
    }
}
