using System.Net;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Web.Pages.Admin.News;
using static QueenZone.Web.Tests.AdminNewsRouteTestContext;

namespace QueenZone.Web.Tests;

[Collection(AdminNewsDeleteErrorCollection.Name)]
public sealed class AdminNewsDeleteAndProvenanceErrorTests :
    IClassFixture<QueenZoneWebApplicationFactory>,
    IClassFixture<WebHostVariantCache>,
    IAsyncLifetime
{
    private readonly AdminNewsRouteTestContext context;

    public AdminNewsDeleteAndProvenanceErrorTests(QueenZoneWebApplicationFactory factory, WebHostVariantCache variants)
    {
        context = new AdminNewsRouteTestContext(factory, variants);
    }

    public Task InitializeAsync() => context.InitializeAsync();

    public Task DisposeAsync() => context.DisposeAsync();

    [Fact]
    public async Task DeleteForeignKeyViolation_showsErrorMessageOnAdminList()
    {
        var store = CreateDraftStore(3101, "Linked article", "linked-article");
        using var _ = AdminNewsDeleteError.UseForeignKeyViolationClassifier(_ => true);
        context.Isolated.AdminNewsMutations!.DeleteException =
            new DbUpdateException("FK violation", new InvalidOperationException("blocked"));
        var client = context.CreateClient(AdminEmail, store);

        var listBody = await DeleteAndReadAdminListAsync(client, "/admin/news/3101/delete");
        Assert.Contains("could not be deleted", listBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("admin-status--error", listBody);
        Assert.Contains("Linked article", listBody);
    }

    [Fact]
    public async Task DeleteNotFound_showsErrorMessageOnAdminList()
    {
        var store = CreateDraftStore(3102, "Missing on delete", "missing-on-delete");
        context.Isolated.AdminNewsMutations!.DeleteException =
            new InvalidOperationException("News article 3102 was not found.");
        var client = context.CreateClient(AdminEmail, store);

        var listBody = await DeleteAndReadAdminListAsync(client, "/admin/news/3102/delete");
        Assert.Contains("News article 3102 was not found.", listBody);
        Assert.Contains("admin-status--error", listBody);
    }

    [Fact]
    public async Task Delete_continues_when_discovery_link_cleanup_fails()
    {
        var store = CreateDraftStore(3103, "Cleanup failure article", "cleanup-failure");
        context.Isolated.ConfigurableDiscovery!.ClearPromotedNewsLinksHandler = (_, _) =>
            throw new InvalidOperationException("Discovery tables unavailable.");
        var client = context.CreateClient(AdminEmail, store);

        var deleteResponse = await PostActionAsync(client, "/admin/news/3103/delete");
        Assert.Equal(HttpStatusCode.Redirect, deleteResponse.StatusCode);

        var listBody = await client.GetStringAsync("/admin/news");
        Assert.DoesNotContain("Cleanup failure article", listBody);
    }

    [Fact]
    public async Task EditPage_loads_when_provenance_lookup_fails()
    {
        var client = context.CreateClientWithFailingProvenance(4101, "Provenance failure article", "provenance-failure");

        var response = await client.GetAsync("/admin/news/4101/edit");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Edit article", body);
        Assert.Contains("Provenance failure article", body);
        Assert.DoesNotContain("Discovery provenance", body);
    }

    [Fact]
    public async Task EditPost_validation_rerenders_when_provenance_lookup_fails()
    {
        var client = context.CreateClientWithFailingProvenance(4103, "Edit post provenance failure", "edit-post-provenance-failure");

        var response = await PostArticleAsync(
            client,
            "/admin/news/4103/edit",
            "/admin/news/4103",
            CreateArticleFields("", "Excerpt", "Body"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Title is required.", body);
        Assert.Contains("Edit post provenance failure", body);
        Assert.DoesNotContain("Discovery provenance", body);
    }

    [Fact]
    public async Task PreviewPage_loads_when_provenance_lookup_fails()
    {
        var client = context.CreateClientWithFailingProvenance(4102, "Preview provenance failure", "preview-provenance-failure");

        var response = await client.GetAsync("/admin/news/4102/preview");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Preview provenance failure", body);
        Assert.DoesNotContain("Discovery provenance", body);
    }

    [Fact]
    public async Task GetDeleteUrl_redirectsToAdminList()
    {
        var client = context.CreateClient(AdminEmail, new SharedNewsStore());

        var response = await client.GetAsync("/admin/news/3001/delete");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/news", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Delete_missingArticle_redirectsWithMessage()
    {
        var store = CreateDraftStore(3002, "Still here", "still-here");
        var client = context.CreateClient(AdminEmail, store);

        var listBody = await DeleteAndReadAdminListAsync(client, "/admin/news/6999/delete");
        Assert.Contains("News article 6999 was not found.", listBody);
        Assert.Contains("admin-status--error", listBody);
        Assert.Contains("Still here", listBody);
    }

    [Fact]
    public async Task AuthorizedAdminCanDeleteArticle()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                3001,
                "Delete me",
                "delete-me",
                "Delete excerpt",
                "Delete body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);

        var client = context.CreateClient(AdminEmail, store);

        var deleteResponse = await PostActionAsync(client, "/admin/news/3001/delete");
        Assert.Equal(HttpStatusCode.Redirect, deleteResponse.StatusCode);

        var listResponse = await client.GetAsync("/admin/news");
        var listBody = await listResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Delete me", listBody);
    }
}
