using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using static QueenZone.Web.Tests.AdminNewsDiscoveryRouteTestContext;

namespace QueenZone.Web.Tests;

public sealed class AdminNewsDiscoveryTriageIngestionTests : IClassFixture<WebHostVariantCache>, IAsyncLifetime
{
    private readonly VariantWebApplicationFactory factory;
    private readonly AdminNewsDiscoveryRouteTestContext context;

    public AdminNewsDiscoveryTriageIngestionTests(WebHostVariantCache variants)
    {
        factory = variants.Get(WebHostVariants.IsolatedAdminNewsDiscovery);
        context = new AdminNewsDiscoveryRouteTestContext(factory);
    }

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AuthorizedAdminCanQueueOneTriageRunAndSeeItsStatus()
    {
        var client = context.CreateClient(AdminEmail);
        var repository = factory.Services.GetRequiredService<INewsAgentRunRequestRepository>();

        var indexBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.Contains("Queue news gathering", indexBody);
        Assert.Contains("Submit article URL", indexBody);
        Assert.Contains("Force triage", indexBody);
        Assert.Contains("Drafts are generated only when you select an individual candidate", indexBody);

        var firstResponse = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=queuerun",
            []);
        var secondResponse = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=queuerun",
            []);
        var recent = await repository.ListRecentAsync();

        Assert.Equal(HttpStatusCode.Redirect, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, secondResponse.StatusCode);
        var request = Assert.Single(recent);
        Assert.Equal(AdminEmail, request.RequestedBy);
        Assert.Equal(NewsAgentRunRequestStatus.Pending, request.Status);

        var statusBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.Contains("already pending", statusBody);
        Assert.Contains(AdminEmail, statusBody);
        Assert.Contains("Recent runner requests (1)", statusBody);
        Assert.Contains("processing-history records, not news articles", statusBody);
    }

    [Fact]
    public async Task AuthorizedAdminCanQueueUrlIngestionDefaultingToTriageOnly()
    {
        var client = context.CreateClient(AdminEmail);
        var repository = factory.Services.GetRequiredService<INewsAgentRunRequestRepository>();

        var response = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=queueurlingestion",
            new Dictionary<string, string>
            {
                ["ArticleUrl"] = "https://www.queenonline.com/news/manual-url",
                ["UrlIngestionAction"] = "triage"
            });
        var recent = await repository.ListRecentAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var request = Assert.Single(recent);
        Assert.Equal(NewsAgentRunRequestKind.UrlIngestion, request.Kind);
        Assert.Equal("https://www.queenonline.com/news/manual-url", request.ArticleUrl);
        Assert.False(request.GenerateDraft);

        var statusBody = await client.GetStringAsync("/admin/news-discovery");
        Assert.Contains("no draft generation", statusBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AuthorizedAdminCanQueueUrlIngestionWithExplicitDraftOverride()
    {
        var client = context.CreateClient(AdminEmail);
        var repository = factory.Services.GetRequiredService<INewsAgentRunRequestRepository>();

        var response = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=queueurlingestion",
            new Dictionary<string, string>
            {
                ["ArticleUrl"] = "https://www.queenonline.com/news/manual-url-draft",
                ["UrlIngestionAction"] = "triage-and-draft"
            });
        var request = Assert.Single(await repository.ListRecentAsync());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(request.GenerateDraft);
        Assert.Equal(NewsAgentRunRequestKind.UrlIngestion, request.Kind);
    }

    [Theory]
    [InlineData("http://127.0.0.1/secret")]
    [InlineData("http://[64:ff9b::a9fe:a9fe]/")]
    [InlineData("http://[2002:a9fe:a9fe::1]/")]
    [InlineData("http://224.0.0.1/")]
    public async Task UrlIngestion_rejects_private_urls_without_queueing(string url)
    {
        var client = context.CreateClient(AdminEmail);
        var repository = factory.Services.GetRequiredService<INewsAgentRunRequestRepository>();

        var response = await PostIndexActionAsync(
            client,
            "/admin/news-discovery?handler=queueurlingestion",
            new Dictionary<string, string>
            {
                ["ArticleUrl"] = url,
                ["UrlIngestionAction"] = "triage"
            });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(await repository.ListRecentAsync());
        var body = await client.GetStringAsync("/admin/news-discovery");
        Assert.Contains("blocked", body, StringComparison.OrdinalIgnoreCase);
    }
}
