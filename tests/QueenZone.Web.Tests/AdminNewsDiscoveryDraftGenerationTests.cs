using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.NewsAgent;
using QueenZone.Web.Pages.Admin.NewsDiscovery;
using static QueenZone.Web.Tests.AdminNewsDiscoveryRouteTestContext;

namespace QueenZone.Web.Tests;

public sealed class AdminNewsDiscoveryDraftGenerationTests : IClassFixture<WebHostVariantCache>, IAsyncLifetime
{
    private readonly VariantWebApplicationFactory factory;
    private readonly AdminNewsDiscoveryRouteTestContext context;

    public AdminNewsDiscoveryDraftGenerationTests(WebHostVariantCache variants)
    {
        factory = variants.Get(WebHostVariants.IsolatedAdminNewsDiscovery);
        context = new AdminNewsDiscoveryRouteTestContext(factory);
    }

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Discovery_source_is_isolated_and_rejects_unknown_articles()
    {
        var source = Assert.IsType<AdminDiscoveryArticleFixture>(factory.Services.GetRequiredService<INewsDiscoveryHttpClient>());
        var html = await source.GetStringAsync("https://www.queenonline.com/news/tour-2026");
        Assert.Contains(AdminDiscoveryArticleFixture.ArticleText, html);
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetAsync("https://example.org/unseeded"));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            source.GetAsync("https://www.queenonline.com/news/tour-2026", new CancellationToken(true)));
    }

    [Fact]
    public async Task AuthorizedAdminCanRegenerateDraftFromReviewPage()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var initialReviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Regenerate draft with AI", initialReviewBody);
        Assert.Contains("data-busy-submit", initialReviewBody);
        Assert.Contains("data-busy-label=\"Regenerating draft\"", initialReviewBody);
        Assert.Contains("data-busy-timer=\"true\"", initialReviewBody);
        Assert.Contains("data-busy-status", initialReviewBody);

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Draft regenerated successfully", reviewBody);
        Assert.Contains("Queen announce 2026 tour", reviewBody);

        var draft = await discoveryRepository.GetDraftByCandidateIdAsync(candidateId);
        Assert.NotNull(draft);
        Assert.Equal("Queen announce 2026 tour", draft.ProposedTitle);
        var evidence = await discoveryRepository.GetCandidateEvidenceAsync(candidateId);
        Assert.Contains(evidence, item => item.Excerpt?.Contains(AdminDiscoveryArticleFixture.ArticleText, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task AuthorizedAdminCanGenerateDraftForDiscoveredCandidateFromReviewPage()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDiscoveredCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var initialReviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Generate draft with AI", initialReviewBody);
        Assert.DoesNotContain("--draft-only", initialReviewBody);
        Assert.Contains("data-busy-label=\"Generating draft\"", initialReviewBody);
        Assert.Contains("data-busy-timer=\"true\"", initialReviewBody);

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Draft generated successfully", reviewBody);
        Assert.Contains("Queen announce 2026 tour", reviewBody);

        var reloaded = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.DoesNotContain("Draft generated successfully", reloaded);
        Assert.Contains("Queen announce 2026 tour", reloaded);

        var draft = await discoveryRepository.GetDraftByCandidateIdAsync(candidateId);
        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(draft);
        Assert.Equal("Queen announce 2026 tour", draft.ProposedTitle);
        Assert.Equal(NewsCandidateStatus.Drafted, candidate!.Status);
    }

    [Fact]
    public async Task RegenerateDraft_reports_error_when_openrouter_is_not_configured()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail, aiClientEnabled: false);

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Draft generation requires OpenRouter configuration", reviewBody);
    }

    [Fact]
    public async Task AuthorizedAdminCanGenerateDraftForRejectedCandidateFromReviewPage()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            discoveryRepository,
            canonicalUrl: "https://www.queenonline.com/news/reject-candidate",
            title: "Reject me",
            excerpt: "Excerpt",
            sourceFeedOrSiteUrl: null,
            relevanceScore: null,
            confidenceScore: null);
        await discoveryRepository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.Rejected));
        var client = context.CreateClient(AdminEmail);

        var initialReviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Generate draft with AI", initialReviewBody);

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Draft generated successfully", reviewBody);
        Assert.Contains("Queen announce 2026 tour", reviewBody);

        var draft = await discoveryRepository.GetDraftByCandidateIdAsync(candidateId);
        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(draft);
        Assert.Equal("Queen announce 2026 tour", draft.ProposedTitle);
        Assert.Equal(NewsCandidateStatus.Drafted, candidate!.Status);
    }

    [Fact]
    public async Task RegenerateDraft_reports_failure_when_ai_returns_invalid_json()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail, draftResponseJson: "{not-json");

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Equal(1, factory.NewsAi!.CompletionCount);
        Assert.Contains("Draft regeneration failed", reviewBody);
    }

    [Fact]
    public async Task RegenerateDraft_reports_when_ai_returns_no_structured_content()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail, draftResponseJson: string.Empty);

        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/regeneratedraft", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Draft regeneration did not produce a new draft", reviewBody);
    }

    [Fact]
    public async Task RegenerateDraft_returns_not_found_for_missing_candidate()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);
        var reviewPage = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        var token = ExtractAntiforgeryToken(reviewPage);

        var response = await client.PostAsync(
            "/admin/news-discovery/99999/regeneratedraft",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AdminNewsDiscoveryPageModel.AntiforgeryTokenFieldName] = token
            }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
