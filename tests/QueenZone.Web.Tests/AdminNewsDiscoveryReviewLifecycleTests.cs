using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Web.Pages.Admin.NewsDiscovery;
using static QueenZone.Web.Tests.AdminNewsDiscoveryRouteTestContext;

namespace QueenZone.Web.Tests;

public sealed class AdminNewsDiscoveryReviewLifecycleTests : IClassFixture<WebHostVariantCache>, IAsyncLifetime
{
    private readonly VariantWebApplicationFactory factory;
    private readonly AdminNewsDiscoveryRouteTestContext context;

    public AdminNewsDiscoveryReviewLifecycleTests(WebHostVariantCache variants)
    {
        factory = variants.Get(WebHostVariants.IsolatedAdminNewsDiscovery);
        context = new AdminNewsDiscoveryRouteTestContext(factory);
    }

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AnonymousUserCannotAccessDiscoveryReviewQueue()
    {
        var client = context.CreateClient();

        var response = await client.GetAsync("/admin/news-discovery");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedNonAdminCannotAccessDiscoveryReviewQueue()
    {
        var client = context.CreateClient("stranger@example.com");

        var response = await client.GetAsync("/admin/news-discovery");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizedAdminCanReviewRejectAndPromoteWithoutPublishingPublicly()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var queueBody = await client.GetStringAsync("/admin/news-discovery?status=Drafted");
        Assert.Contains("Discovery review candidate", queueBody);
        Assert.Contains("/admin/news-discovery/" + candidateId, queueBody);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains("Discovery review candidate", reviewBody);
        Assert.Contains("https://www.queenonline.com/news/review-candidate", reviewBody);
        Assert.Contains("Mentions Queen tour dates.", reviewBody);
        Assert.Contains("Discovery draft title", reviewBody);

        var publicBeforePromote = await client.GetStringAsync("/news");
        Assert.DoesNotContain("Discovery draft title", publicBeforePromote);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);
        var editPath = promoteResponse.Headers.Location!.OriginalString;
        Assert.Matches("/admin/news/\\d+/edit", editPath);

        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);
        var editBody = await client.GetStringAsync(editPath);
        Assert.Contains("Discovery provenance", editBody);
        Assert.Contains($"/admin/news-discovery/{candidateId}", editBody);

        var publicAfterPromote = await client.GetStringAsync("/news");
        Assert.DoesNotContain("Discovery draft title", publicAfterPromote);

        var previewBody = await client.GetStringAsync($"/admin/news/{articleId}/preview");
        Assert.Contains("Discovery draft title", previewBody);
        Assert.Contains("This draft is hidden from the public archive.", previewBody);

        var promotedCandidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(promotedCandidate);
        Assert.Equal(NewsCandidateStatus.PromotedToArticle, promotedCandidate.Status);
        Assert.Equal(articleId, promotedCandidate.PromotedNewsId);
    }

    [Fact]
    public async Task DeletePromotedArticle_clears_discovery_link()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        var articleId = int.Parse(promoteResponse.Headers.Location!.OriginalString.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);

        var deleteResponse = await PostAdminNewsActionAsync(client, $"/admin/news/{articleId}/delete");
        Assert.Equal(HttpStatusCode.Redirect, deleteResponse.StatusCode);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Null(candidate.PromotedNewsId);
    }

    [Fact]
    public async Task RejectActionWithoutAntiforgeryTokenReturnsBadRequest()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var response = await client.PostAsync(
            $"/admin/news-discovery/{candidateId}/reject",
            new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizedAdminCanRejectCandidate()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var rejectResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/reject", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, rejectResponse.StatusCode);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.Rejected, candidate.Status);
    }

    [Fact]
    public async Task AuthorizedAdminCanIgnoreDuplicateCandidate()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var (firstId, secondId) = await NewsDiscoveryTestSeeder.SeedDuplicatePairAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var ignoreResponse = await PostActionAsync(client, $"/admin/news-discovery/{secondId}/ignoreduplicate", secondId);
        Assert.Equal(HttpStatusCode.Redirect, ignoreResponse.StatusCode);

        var ignored = await discoveryRepository.GetCandidateByIdAsync(secondId);
        Assert.NotNull(ignored);
        Assert.Equal(NewsCandidateStatus.IgnoredDuplicate, ignored.Status);
        Assert.Equal(firstId, ignored.DuplicateOfCandidateId);
    }

    [Fact]
    public async Task AuthorizedAdminCanPromoteNeedsReviewCandidateWithAttribution()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateWithDraftAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);

        var editPath = promoteResponse.Headers.Location!.OriginalString;
        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);
        var previewBody = await client.GetStringAsync($"/admin/news/{articleId}/preview");
        Assert.Contains("Needs-review draft title", previewBody);
        Assert.Contains("Source: Queen Online", previewBody);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.PromotedToArticle, candidate.Status);
    }

    [Fact]
    public async Task AuthorizedAdminCanEditDraftAndMoveCandidateToDrafted()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateWithDraftAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var editPage = await client.GetStringAsync($"/admin/news-discovery/{candidateId}/edit-draft");
        Assert.Contains("Needs-review draft title", editPage);
        Assert.Contains($"action=\"/admin/news-discovery/{candidateId}/edit-draft\"", editPage);
        Assert.Contains("qz-rte", editPage);
        Assert.Contains("name=\"form.body\"", editPage);
        Assert.Contains("/js/editor/rich-text-editor.js", editPage);
        Assert.Contains("data-af-token", editPage);

        var saveResponse = await PostDraftEditAsync(
            client,
            candidateId,
            new Dictionary<string, string>
            {
                ["form.title"] = "Edited discovery draft",
                ["form.slug"] = "edited-discovery-draft",
                ["form.excerpt"] = "Edited excerpt.",
                ["form.body"] = "Edited body text.",
                ["form.attributionText"] = "Edited attribution.",
                ["form.sourceNotes"] = "Edited source notes.",
                ["form.confidenceNotes"] = "Edited confidence notes.",
                ["form.suggestedPublishAt"] = "2026-07-15"
            });
        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        Assert.Equal($"/admin/news-discovery/{candidateId}", saveResponse.Headers.Location!.OriginalString);

        var draft = await discoveryRepository.GetDraftByCandidateIdAsync(candidateId);
        Assert.NotNull(draft);
        Assert.Equal("Edited discovery draft", draft.ProposedTitle);
        Assert.Equal("Edited body text.", draft.ProposedBody);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.Drafted, candidate.Status);
    }

    [Fact]
    public async Task EditDraftSanitizesRichTextBodyBeforeSaving()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateWithDraftAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var saveResponse = await PostDraftEditAsync(
            client,
            candidateId,
            new Dictionary<string, string>
            {
                ["form.title"] = "Rich discovery draft",
                ["form.slug"] = "rich-discovery-draft",
                ["form.excerpt"] = "Edited excerpt.",
                ["form.body"] = """<p><strong>Edited</strong> body.</p><script>alert("x")</script>""",
                ["form.attributionText"] = "",
                ["form.sourceNotes"] = "",
                ["form.confidenceNotes"] = "",
                ["form.suggestedPublishAt"] = "2026-07-15"
            });

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);

        var draft = await discoveryRepository.GetDraftByCandidateIdAsync(candidateId);
        Assert.NotNull(draft);
        Assert.Contains("<strong>Edited</strong>", draft.ProposedBody);
        Assert.DoesNotContain("<script", draft.ProposedBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EditDraftValidationFailuresAreReturnedForInvalidForm()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateWithDraftAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        var response = await PostDraftEditAsync(
            client,
            candidateId,
            new Dictionary<string, string>
            {
                ["form.title"] = "",
                ["form.excerpt"] = "",
                ["form.body"] = ""
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Title is required.", body);
        Assert.Contains("Excerpt is required.", body);
        Assert.Contains("Body is required.", body);
    }

    [Fact]
    public async Task ReviewAndEditDraftReturnNotFoundForMissingCandidate()
    {
        var client = context.CreateClient(AdminEmail);

        var reviewResponse = await client.GetAsync("/admin/news-discovery/99999");
        Assert.Equal(HttpStatusCode.NotFound, reviewResponse.StatusCode);

        var editResponse = await client.GetAsync("/admin/news-discovery/99999/edit-draft");
        Assert.Equal(HttpStatusCode.NotFound, editResponse.StatusCode);
    }

    [Fact]
    public async Task RejectActionReturnsNotFoundForMissingCandidate()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);
        var reviewPage = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        var token = ExtractAntiforgeryToken(reviewPage);

        var response = await client.PostAsync(
            "/admin/news-discovery/99999/reject",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [AdminNewsDiscoveryPageModel.AntiforgeryTokenFieldName] = token
            }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ReviewPageShowsDuplicateLinkWhenConfigured()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var (firstId, secondId) = await NewsDiscoveryTestSeeder.SeedDuplicatePairAsync(discoveryRepository);
        await discoveryRepository.TryUpdateCandidateStatusAsync(
            secondId,
            new NewsCandidateStatusUpdate(
                NewsCandidateStatus.IgnoredDuplicate,
                DuplicateOfCandidateId: firstId));
        var client = context.CreateClient(AdminEmail);

        var body = await client.GetStringAsync($"/admin/news-discovery/{secondId}");
        Assert.Contains($"Candidate #{firstId}", body);
        Assert.Contains("Original Queen story", body);
    }
}
