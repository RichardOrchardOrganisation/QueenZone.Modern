using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using static QueenZone.Web.Tests.AdminNewsRouteTestContext;

namespace QueenZone.Web.Tests;

[Collection(AdminNewsDeleteErrorCollection.Name)]
public sealed class AdminNewsAccessAndLifecycleTests :
    IClassFixture<QueenZoneWebApplicationFactory>,
    IClassFixture<WebHostVariantCache>,
    IAsyncLifetime
{
    private readonly AdminNewsRouteTestContext context;

    public AdminNewsAccessAndLifecycleTests(QueenZoneWebApplicationFactory factory, WebHostVariantCache variants)
    {
        context = new AdminNewsRouteTestContext(factory, variants);
    }

    public Task InitializeAsync() => context.InitializeAsync();

    public Task DisposeAsync() => context.DisposeAsync();

    [Fact]
    public async Task AnonymousUserCannotAccessAdminRoutes()
    {
        var client = context.CreateClient();

        var response = await client.GetAsync("/admin/news");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedNonAdminCannotAccessAdminRoutes()
    {
        var client = context.CreateClient("stranger@example.com");

        var response = await client.GetAsync("/admin/news");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminRootRendersDashboard()
    {
        var client = context.CreateClient(AdminEmail);

        var response = await client.GetAsync("/admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Dashboard", body);
    }

    [Fact]
    public async Task AuthorizedAdminCanCreatePreviewPublishAndUnpublishArticle()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var createResponse = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Admin created article", "Created from the admin workflow.", "Plain text body for the new article.", additionalFields: new Dictionary<string, string>
            {
                ["sourceUrl"] = "https://example.com/admin-source"
            }));

        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
        var editPath = createResponse.Headers.Location!.OriginalString;
        Assert.Matches("/admin/news/\\d+/edit", editPath);

        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);

        var previewBody = await client.GetStringAsync($"/admin/news/{articleId}/preview");
        Assert.Contains("Admin created article", previewBody);
        Assert.Contains("Plain text body for the new article.", previewBody);
        Assert.Contains("Source: <a href=\"https://example.com/admin-source\"", previewBody);
        Assert.Contains(">https://example.com/admin-source</a>", previewBody);
        Assert.Contains("This draft is hidden from the public archive.", previewBody);

        var publicBeforePublish = await client.GetAsync("/news");
        var publicBodyBeforePublish = await publicBeforePublish.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Admin created article", publicBodyBeforePublish);

        var beforePublishDate = DateTime.UtcNow.Date;
        var publishResponse = await PostActionAsync(client, $"/admin/news/{articleId}/publish");
        Assert.Equal(HttpStatusCode.Redirect, publishResponse.StatusCode);

        var publishedArticle = context.IsolatedNews.GetArticle(articleId);
        Assert.NotNull(publishedArticle);
        Assert.True(publishedArticle.IsPublished);
        Assert.InRange(publishedArticle.PublishedAt.Date, beforePublishDate, DateTime.UtcNow.Date);

        var publicBodyAfterPublish = await client.GetStringAsync("/news");
        Assert.Contains("Admin created article", publicBodyAfterPublish);
        Assert.Contains($"/news/{articleId}/admin-created-article", publicBodyAfterPublish);

        var unpublishResponse = await PostActionAsync(client, $"/admin/news/{articleId}/unpublish");
        Assert.Equal(HttpStatusCode.Redirect, unpublishResponse.StatusCode);

        var publicBodyAfterUnpublish = await client.GetStringAsync("/news");
        Assert.DoesNotContain("Admin created article", publicBodyAfterUnpublish);
    }

    [Fact]
    public async Task ValidationFailuresAreReturnedForInvalidDraft()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("", "", "<p>Rich text body is now allowed</p>", publishedAt: "", additionalFields: new Dictionary<string, string>
            {
                ["sourceUrl"] = "javascript:alert(1)"
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Title is required.", body);
        Assert.Contains("Excerpt is required.", body);
        Assert.DoesNotContain("Article body must be plain text.", body);
        Assert.Contains("Publication date is required.", body);
        Assert.Contains("Source URL must be a safe http or https link.", body);
    }

    [Fact]
    public async Task HtmlBodyIsSavedAndRenderedAsHtml()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var createResponse = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Rich text article", "Article with bold text.", "<p><strong>bold content</strong></p>"));

        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);
        Assert.DoesNotContain("Article body must be plain text.", createResponse.Headers.Location?.OriginalString ?? string.Empty);

        var editPath = createResponse.Headers.Location!.OriginalString;
        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);

        var editBody = await client.GetStringAsync($"/admin/news/{articleId}/edit");
        Assert.DoesNotContain("Article body must be plain text.", editBody);

        var publishResponse = await PostActionAsync(client, $"/admin/news/{articleId}/publish");
        Assert.Equal(HttpStatusCode.Redirect, publishResponse.StatusCode);

        var detailSlug = "rich-text-article";
        var detailBody = await client.GetStringAsync($"/news/{articleId}/{detailSlug}");
        Assert.Contains("<strong>bold content</strong>", detailBody);
        Assert.DoesNotContain("&lt;strong&gt;", detailBody);
    }

    [Fact]
    public async Task CreatePostWithoutAntiforgeryTokenReturnsBadRequest()
    {
        var client = context.CreateClient(AdminEmail, new SharedNewsStore());

        var response = await client.PostAsync(
            "/admin/news",
            new FormUrlEncodedContent(CreateArticleFields("Missing token article", "Missing token excerpt", "Missing token body")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DuplicateSlugIsRejected()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                2001,
                "Existing article",
                "shared-slug",
                "Existing excerpt",
                "Existing body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);

        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            new Dictionary<string, string>
            {
                ["title"] = "Another article",
                ["slug"] = "shared-slug",
                ["excerpt"] = "Another excerpt",
                ["body"] = "Another body",
                ["publishedAt"] = "2026-06-15"
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Slug is already in use by another article.", body);
    }

    [Fact]
    public async Task DuplicateSlugOnEditIsRejected()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                2002,
                "Existing article",
                "shared-edit-slug",
                "Existing excerpt",
                "Existing body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail),
            new AdminNewsArticle(
                2003,
                "Editable article",
                "editable-slug",
                "Editable excerpt",
                "Editable body",
                new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);

        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/2003/edit",
            "/admin/news/2003",
            new Dictionary<string, string>
            {
                ["title"] = "Editable article",
                ["slug"] = "shared-edit-slug",
                ["excerpt"] = "Editable excerpt",
                ["body"] = "Editable body",
                ["publishedAt"] = "2026-06-02"
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Slug is already in use by another article.", body);
    }

    [Fact]
    public async Task DuplicateSlugOnPublishIsRejected()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                2004,
                "Published collision owner",
                "publish-collision-slug",
                "Owner excerpt",
                "Owner body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                true,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail),
            new AdminNewsArticle(
                2005,
                "Draft with colliding slug",
                "publish-collision-slug",
                "Draft excerpt",
                "Draft body",
                new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);

        var client = context.CreateClient(AdminEmail, store);

        var publishResponse = await PostActionAsync(client, "/admin/news/2005/publish");
        Assert.Equal(HttpStatusCode.Redirect, publishResponse.StatusCode);
        Assert.Equal("/admin/news/2005/edit", publishResponse.Headers.Location!.OriginalString);

        var editBody = await client.GetStringAsync("/admin/news/2005/edit");
        Assert.Contains("Slug is already in use by another article.", editBody);
        Assert.Contains("admin-status--error", editBody);
    }

    [Fact]
    public async Task AuthorizedAdminCanOpenEditPage()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4001,
                "Editable article",
                "editable-article",
                "Editable excerpt",
                "Editable body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);

        var client = context.CreateClient(AdminEmail, store);

        var response = await client.GetAsync("/admin/news/4001/edit");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Edit article", body);
        Assert.Contains("Editable article", body);
        Assert.Contains("admin-form-panel", body);
        Assert.DoesNotContain("<h1>Edit: Editable article</h1>", body);
    }

    [Fact]
    public async Task AuthorizedAdminCanSaveEditedArticle()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4002,
                "Before save",
                "before-save",
                "Original excerpt",
                "Original body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);
        var client = context.CreateClient(AdminEmail, store);

        var saveResponse = await PostArticleAsync(
            client,
            "/admin/news/4002/edit",
            "/admin/news/4002",
            new Dictionary<string, string>
            {
                ["title"] = "After save",
                ["slug"] = "after-save",
                ["excerpt"] = "Saved excerpt",
                ["body"] = "Saved body text",
                ["publishedAt"] = "2026-06-15"
            });

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        Assert.Equal("/admin/news/4002/edit", saveResponse.Headers.Location!.OriginalString);

        var editBody = await client.GetStringAsync("/admin/news/4002/edit");
        Assert.Contains("After save", editBody);
        Assert.Contains("Saved body text", editBody);
        Assert.DoesNotContain("Original body", editBody);
    }

    [Fact]
    public async Task OverlongTitleIsRejected()
    {
        var store = new SharedNewsStore();
        var client = context.CreateClient(AdminEmail, store);

        var response = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields(new string('x', NewsValidation.MaxTitleLength + 1), "Excerpt", "Body"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains($"Title must be {NewsValidation.MaxTitleLength} characters or fewer.", body);
    }

    [Fact]
    public async Task AdminNewsList_is_paginated()
    {
        var store = new SharedNewsStore(CreateSeedArticles(55));
        var client = context.CreateClient(AdminEmail, store);

        var firstPage = await client.GetStringAsync("/admin/news");
        Assert.Contains("Showing 1&ndash;50 of 55 articles", firstPage);
        Assert.Contains("Article 055", firstPage);
        Assert.Contains("Article 006", firstPage);
        Assert.DoesNotContain("Article 005", firstPage);
        Assert.Contains("href=\"/admin/news/page/2\"", firstPage);

        var secondPage = await client.GetStringAsync("/admin/news/page/2");
        Assert.Contains("Showing 51&ndash;55 of 55 articles", secondPage);
        Assert.Contains("Article 005", secondPage);
        Assert.Contains("Article 001", secondPage);
        Assert.DoesNotContain("Article 006", secondPage);
        Assert.Contains("href=\"/admin/news\"", secondPage);

        var invalidPage = await client.GetAsync("/admin/news/page/99");
        Assert.Equal(HttpStatusCode.Redirect, invalidPage.StatusCode);
        Assert.Equal("/admin/news/page/2", invalidPage.Headers.Location!.OriginalString);

        var zeroPage = await client.GetAsync("/admin/news/page/0");
        Assert.Equal(HttpStatusCode.Redirect, zeroPage.StatusCode);
        Assert.Equal("/admin/news", zeroPage.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task EditDraft_can_save_when_publish_action_is_on_page()
    {
        var store = new SharedNewsStore(
        [
            new AdminNewsArticle(
                4205,
                "Draft to edit",
                "draft-to-edit",
                "Draft excerpt",
                "Draft body",
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                null,
                false,
                DateTime.UtcNow,
                DateTime.UtcNow,
                AdminEmail)
        ]);
        var client = context.CreateClient(AdminEmail, store);

        var saveResponse = await PostArticleAsync(
            client,
            "/admin/news/4205/edit",
            "/admin/news/4205",
            CreateArticleFields("Draft to edit updated", "Updated excerpt", "Updated body", publishedAt: "2026-06-15"));

        Assert.Equal(HttpStatusCode.Redirect, saveResponse.StatusCode);
        Assert.Equal("/admin/news/4205/edit", saveResponse.Headers.Location!.OriginalString);

        var editBody = await client.GetStringAsync("/admin/news/4205/edit");
        Assert.Contains("Draft to edit updated", editBody);
        Assert.Contains("Updated body", editBody);
        Assert.Contains("Publish", editBody);
    }

    [Fact]
    public async Task PublishAndEditActionsAreAudited()
    {
        var store = new SharedNewsStore();
        var appFactory = context.CreateFactory(store);
        var client = CreateClientFromFactory(appFactory, AdminEmail);

        var createResponse = await PostArticleAsync(
            client,
            "/admin/news/new",
            "/admin/news",
            CreateArticleFields("Audited article", "Audit excerpt", "Audit body"));

        var editPath = createResponse.Headers.Location!.OriginalString;
        var articleId = int.Parse(editPath.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);

        await using var scope = appFactory.Services.CreateAsyncScope();
        var auditRepository = scope.ServiceProvider.GetRequiredService<INewsAuditRepository>();
        var createAudit = await auditRepository.GetByNewsIdAsync(articleId);
        Assert.Contains(createAudit, entry => entry.Action == "create");

        await PostActionAsync(client, $"/admin/news/{articleId}/publish");

        var publishAudit = await auditRepository.GetByNewsIdAsync(articleId);
        Assert.Contains(publishAudit, entry => entry.Action == "publish");
        Assert.Contains(publishAudit, entry => entry.ActorEmail == AdminEmail);
    }
}
