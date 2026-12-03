using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using static QueenZone.Web.Tests.AdminNewsDiscoveryRouteTestContext;

namespace QueenZone.Web.Tests;

public sealed class AdminNewsDiscoveryPromoteRejectErrorTests : IClassFixture<WebHostVariantCache>, IAsyncLifetime
{
    private readonly VariantWebApplicationFactory factory;
    private readonly AdminNewsDiscoveryRouteTestContext context;

    public AdminNewsDiscoveryPromoteRejectErrorTests(WebHostVariantCache variants)
    {
        factory = variants.Get(WebHostVariants.IsolatedAdminNewsDiscovery);
        context = new AdminNewsDiscoveryRouteTestContext(factory);
    }

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Promote_with_overlong_title_shows_validation_error()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        await discoveryRepository.UpsertDraftAsync(candidateId, CreateDraft(
            new string('x', NewsValidation.MaxTitleLength + 1),
            "overlong-title",
            "Draft excerpt for review queue."));
        var client = context.CreateClient(AdminEmail);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);
        Assert.Equal($"/admin/news-discovery/{candidateId}", promoteResponse.Headers.Location!.OriginalString);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains($"Title must be {NewsValidation.MaxTitleLength} characters or fewer.", reviewBody);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.Drafted, candidate.Status);
        Assert.Null(candidate.PromotedNewsId);
    }

    [Fact]
    public async Task Promote_with_overlong_excerpt_shows_validation_error()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        await discoveryRepository.UpsertDraftAsync(candidateId, CreateDraft(
            "Draft title",
            "draft-title",
            new string('x', NewsValidation.MaxExcerptLength + 1)));
        var client = context.CreateClient(AdminEmail);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);
        Assert.Equal($"/admin/news-discovery/{candidateId}", promoteResponse.Headers.Location!.OriginalString);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains($"Excerpt must be {NewsValidation.MaxExcerptLength} characters or fewer.", reviewBody);

        var candidate = await discoveryRepository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal(NewsCandidateStatus.Drafted, candidate.Status);
        Assert.Null(candidate.PromotedNewsId);
    }

    [Fact]
    public async Task Promote_with_overlong_source_url_shows_validation_error()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var longUrl = "https://www.queenonline.com/news/" + new string('a', NewsValidation.MaxSourceUrlLength);
        var sourceId = await discoveryRepository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "long-url-source",
            "Long URL Source",
            "https://example.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var candidateId = await discoveryRepository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            longUrl,
            "Long URL candidate",
            discoveredAt,
            "Excerpt",
            discoveredAt));
        await discoveryRepository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(
                NewsCandidateStatus.NeedsReview,
                RelevanceScore: 0.9m,
                ConfidenceScore: 0.8m));
        await discoveryRepository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.Drafted));
        await discoveryRepository.UpsertDraftAsync(candidateId, new NewsAgentDraftUpsert(
            "Valid title",
            "valid-title",
            "Draft excerpt",
            "Draft body",
            null,
            null,
            null,
            discoveredAt.Date,
            null));

        var client = context.CreateClient(AdminEmail);
        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);
        Assert.Equal($"/admin/news-discovery/{candidateId}", promoteResponse.Headers.Location!.OriginalString);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains($"Source URL must be {NewsValidation.MaxSourceUrlLength} characters or fewer.", reviewBody);
    }

    [Fact]
    public async Task Promote_with_overlong_ai_slug_caps_slug_before_creating_draft()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        await discoveryRepository.UpsertDraftAsync(candidateId, CreateDraft(
            "Draft title with verbose generated slug",
            new string('a', NewsSlug.MaxLength + 50),
            "Draft excerpt for review queue."));
        var client = context.CreateClient(AdminEmail);

        var promoteResponse = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/promote", candidateId);

        Assert.Equal(HttpStatusCode.Redirect, promoteResponse.StatusCode);
        var editPath = promoteResponse.Headers.Location!.OriginalString;
        Assert.Matches("/admin/news/\\d+/edit", editPath);

        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);
        var article = factory.AdminNews!.GetArticle(articleId);
        Assert.NotNull(article);
        Assert.Equal(NewsSlug.MaxLength, article.Slug!.Length);
    }

    [Fact]
    public async Task RejectActionRedirectsWhenCandidateCannotBeRejectedAgain()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/reject", candidateId);
        var secondReject = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/reject", candidateId);

        Assert.Equal(HttpStatusCode.Redirect, secondReject.StatusCode);
        Assert.Equal($"/admin/news-discovery/{candidateId}", secondReject.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task RejectActionShowsErrorWhenStatusUpdateFails()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        context.FailStatusUpdate(NewsCandidateStatus.Rejected);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "reject",
            "could not be marked as rejected");
    }

    [Fact]
    public async Task IgnoreDuplicateActionShowsErrorWhenAlreadyIgnored()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var (_, secondId) = await NewsDiscoveryTestSeeder.SeedDuplicatePairAsync(discoveryRepository);
        await discoveryRepository.TryUpdateCandidateStatusAsync(
            secondId,
            new NewsCandidateStatusUpdate(
                NewsCandidateStatus.IgnoredDuplicate,
                DuplicateOfCandidateId: 1));
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, secondId, "ignoreduplicate",
            "already been ignored as a duplicate");
    }

    [Fact]
    public async Task IgnoreDuplicateActionShowsErrorWhenStatusUpdateFails()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await SeedRejectCandidateAsync(discoveryRepository);
        context.FailStatusUpdate(NewsCandidateStatus.IgnoredDuplicate);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "ignoreduplicate",
            "could not be marked as a duplicate");
    }

    [Fact]
    public async Task PromoteActionShowsErrorWhenDraftIsMissing()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        factory.ConfigurableDiscovery!.GetDraftByCandidateIdHandler = (_, _) =>
            Task.FromResult<NewsAgentDraft?>(null);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            "Generate or save a draft before promoting");
    }

    [Fact]
    public async Task PromoteActionShowsConflictMessage_WhenConcurrencyExceptionIsThrown()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        factory.ConfigurableDiscovery!.TryUpdateCandidateStatusHandler = (_, _, _) =>
            throw new OptimisticConcurrencyException();
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            OptimisticConcurrencyException.UserMessage);
    }

    [Fact]
    public async Task PromoteActionShowsErrorWhenCandidateIsNotDrafted()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDiscoveredCandidateWithDraftAsync(discoveryRepository);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            "Only drafted candidates can be promoted");
    }

    [Fact]
    public async Task PromoteActionShowsErrorWhenDraftAcknowledgementFails()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateWithDraftAsync(discoveryRepository);
        context.FailStatusUpdate(NewsCandidateStatus.Drafted);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            "could not be marked as drafted before promotion");
    }

    [Fact]
    public async Task PromoteActionShowsErrorWhenCandidateStatusUpdateFails()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        context.FailStatusUpdate(NewsCandidateStatus.PromotedToArticle);
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            "Promotion failed while updating the discovery candidate");
    }

    [Fact]
    public async Task PromoteActionShowsErrorWhenCreateDraftFails()
    {
        var discoveryRepository = factory.Services.GetRequiredService<INewsDiscoveryRepository>();
        var candidateId = await NewsDiscoveryTestSeeder.SeedDraftedCandidateAsync(discoveryRepository);
        factory.AdminNewsMutations!.CreateException =
            new InvalidOperationException("Simulated create failure.");
        var client = context.CreateClient(AdminEmail);

        await AssertActionShowsReviewMessageAsync(
            client, candidateId, "promote",
            "Promotion failed while creating the admin draft");
    }

    private static async Task AssertActionShowsReviewMessageAsync(
        HttpClient client, int candidateId, string action, string expectedMessage)
    {
        var response = await PostActionAsync(client, $"/admin/news-discovery/{candidateId}/{action}", candidateId);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var reviewBody = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        Assert.Contains(expectedMessage, reviewBody);
    }
}
