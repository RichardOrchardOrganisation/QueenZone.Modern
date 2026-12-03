using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using static QueenZone.Web.Tests.AdminNewsDiscoveryRouteTestContext;

namespace QueenZone.Web.Tests;

public sealed class AdminNewsDiscoveryIndexTests : IClassFixture<WebHostVariantCache>, IAsyncLifetime
{
    private readonly VariantWebApplicationFactory factory;
    private readonly AdminNewsDiscoveryRouteTestContext context;

    public AdminNewsDiscoveryIndexTests(WebHostVariantCache variants)
    {
        factory = variants.Get(WebHostVariants.IsolatedAdminNewsDiscovery);
        context = new AdminNewsDiscoveryRouteTestContext(factory);
    }

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task IndexFiltersByTrustTierAndHasDraft()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var filteredBody = await client.GetStringAsync("/admin/news-discovery?trustTier=Primary&hasDraft=true");
        Assert.Contains("Discovery review candidate", filteredBody);
        Assert.Contains($"/admin/news-discovery/{candidateId}", filteredBody);

        var emptyBody = await client.GetStringAsync("/admin/news-discovery?trustTier=Secondary&hasDraft=true");
        Assert.Contains("No candidates match the current filters.", emptyBody);
    }

    [Fact]
    public async Task IndexIgnoreActionRejectsCandidateAndHidesItFromDefaultQueue()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://www.queenonline.com/news/list-ignore",
            title: "List ignore candidate",
            excerpt: "Excerpt",
            sourceFeedOrSiteUrl: null);
        var client = context.CreateClient(AdminEmail);

        var indexBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.Contains("List ignore candidate", indexBody);
        Assert.Contains("Ignore / remove from queue", indexBody);

        var response = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=ignore",
            new Dictionary<string, string> { ["id"] = candidateId.ToString(System.Globalization.CultureInfo.InvariantCulture) });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/news-discovery", response.Headers.Location!.OriginalString);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.Rejected, candidate.Status);

        var defaultBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.DoesNotContain("List ignore candidate", defaultBody);
        Assert.Contains("Ignored candidate", defaultBody);

        var rejectedBody = await client.GetStringAsync("/admin/news-discovery?status=Rejected");
        Assert.Contains("List ignore candidate", rejectedBody);
    }

    [Fact]
    public async Task IndexBulkIgnoreRejectsAllCurrentlyListedCandidates()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var primaryId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://www.queenonline.com/news/bulk-ignore-primary",
            title: "Bulk ignore primary",
            excerpt: "Excerpt",
            sourceKey: "bulk-primary",
            sourceName: "Bulk Primary",
            sourceFeedOrSiteUrl: null,
            trustTier: NewsDiscoveryTrustTier.Primary);
        var secondaryId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://www.queenonline.com/news/bulk-ignore-secondary",
            title: "Bulk ignore secondary",
            excerpt: "Excerpt",
            sourceKey: "bulk-secondary",
            sourceName: "Bulk Secondary",
            sourceFeedOrSiteUrl: null,
            trustTier: NewsDiscoveryTrustTier.Secondary);
        var client = context.CreateClient(AdminEmail);

        var filteredBody = await client.GetStringAsync("/admin/news-discovery?trustTier=Primary");
        Assert.Contains("Bulk ignore primary", filteredBody);
        Assert.DoesNotContain("Bulk ignore secondary", filteredBody);
        Assert.Contains("Ignore this page / remove from queue", filteredBody);

        var response = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=ignorelisted",
            new Dictionary<string, string> { ["trustTier"] = "Primary" },
            "/admin/news-discovery?trustTier=Primary");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/news-discovery?trustTier=Primary", response.Headers.Location!.OriginalString);

        var primary = await discoveryRepository.GetCandidateByIdAsync(primaryId);
        var secondary = await discoveryRepository.GetCandidateByIdAsync(secondaryId);
        Assert.NotNull(primary);
        Assert.NotNull(secondary);
        Assert.Equal(NewsCandidateStatus.Rejected, primary.Status);
        Assert.Equal(NewsCandidateStatus.NeedsReview, secondary.Status);

        var defaultBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.DoesNotContain("Bulk ignore primary", defaultBody);
        Assert.Contains("Bulk ignore secondary", defaultBody);
        Assert.Contains("Ignored 1 listed candidate", defaultBody);
    }

    [Fact]
    public async Task DiscoveryIndex_pages_candidates_and_preserves_filters()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var baseTime = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);

        await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://example.com/filter-one",
            title: "Filter page one",
            discoveredAt: baseTime.AddMinutes(3));
        await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://example.com/filter-two",
            title: "Filter page two",
            discoveredAt: baseTime.AddMinutes(2));
        await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://example.com/filter-three",
            title: "Filter page three",
            discoveredAt: baseTime.AddMinutes(1));

        var client = context.CreateClient(AdminEmail);

        var firstPage = await client.GetStringAsync("/admin/news-discovery?status=NeedsReview&pageSize=2");
        Assert.Contains("Filter page one", firstPage);
        Assert.Contains("Filter page two", firstPage);
        Assert.DoesNotContain("Filter page three", firstPage);
        Assert.Contains("Showing 1–2 of 3 candidates", firstPage);
        Assert.Contains("page=2", firstPage);
        Assert.Contains("status=NeedsReview", firstPage);
        Assert.Contains("pageSize=2", firstPage);

        var secondPage = await client.GetStringAsync("/admin/news-discovery?status=NeedsReview&pageSize=2&page=2");
        Assert.Contains("Filter page three", secondPage);
        Assert.DoesNotContain("Filter page one", secondPage);
        Assert.Contains("Showing 3–3 of 3 candidates", secondPage);
    }

    [Fact]
    public async Task DiscoveryIndex_clamps_page_size_and_redirects_out_of_range_page()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            title: "Clamped page candidate");
        var client = context.CreateClient(AdminEmail);

        var clampedPage = await client.GetStringAsync("/admin/news-discovery?status=NeedsReview&pageSize=500");
        Assert.Contains("Clamped page candidate", clampedPage);

        var outOfRangeResponse = await client.GetAsync("/admin/news-discovery?status=NeedsReview&page=99");
        Assert.Equal(HttpStatusCode.Redirect, outOfRangeResponse.StatusCode);
        Assert.Equal("/admin/news-discovery?status=NeedsReview", outOfRangeResponse.Headers.Location!.OriginalString);
    }
}
