using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using QueenZone.Data;
using QueenZone.Web;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace QueenZone.Web.Tests;

// Owns no hosts: xUnit fixtures retain their existing per-class host lifetime.
internal sealed class AdminNewsRouteTestContext : IAsyncLifetime
{
    internal const string AdminEmail = AdminHttpTestHelpers.AdminEmail;
    private readonly QueenZoneWebApplicationFactory factory;

    internal AdminNewsRouteTestContext(QueenZoneWebApplicationFactory factory, WebHostVariantCache variants)
    {
        this.factory = factory;
        Isolated = variants.Get(WebHostVariants.IsolatedAdminNews);
    }

    internal VariantWebApplicationFactory Isolated { get; }

    public Task InitializeAsync() => Isolated.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    internal SharedNewsStore IsolatedNews => Isolated.AdminNews!;

    internal WebApplicationFactory<Program> CreateFactory(SharedNewsStore store)
    {
        IsolatedNews.Seed(store.GetAllArticles());
        return Isolated;
    }

    internal HttpClient CreateClient(string? email = null, SharedNewsStore? store = null)
    {
        var appFactory = store is null ? factory : CreateFactory(store);
        return CreateClientFromFactory(appFactory, email);
    }

    internal static HttpClient CreateClientFromFactory(WebApplicationFactory<Program> appFactory, string? email) =>
        AdminHttpTestHelpers.CreateClient(appFactory, email);

    internal static Task<HttpResponseMessage> PostArticleAsync(
        HttpClient client,
        string formPath,
        string postPath,
        Dictionary<string, string> fields) =>
        AdminHttpTestHelpers.PostArticleAsync(client, formPath, postPath, fields);

    internal static Task<HttpResponseMessage> PostActionAsync(HttpClient client, string actionPath) =>
        AdminHttpTestHelpers.PostNewsActionAsync(client, actionPath);

    internal static async Task<byte[]> CreateCardPngAsync(int width = 600, int height = 400)
    {
        using var image = new Image<Rgba32>(width, height);
        await using var stream = new MemoryStream();
        await image.SaveAsync(stream, new PngEncoder());
        return stream.ToArray();
    }

    internal async Task AssertImageRejectedAsync(HttpResponseMessage response, params string[] expectedErrors)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        foreach (var error in expectedErrors)
        {
            Assert.Contains(error, body);
        }

        Assert.Empty(IsolatedNews.GetAllArticles());
    }

    internal static Dictionary<string, string> CreateArticleFields(
        string title,
        string excerpt,
        string body,
        string publishedAt = "2026-06-14",
        Dictionary<string, string>? additionalFields = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["title"] = title,
            ["excerpt"] = excerpt,
            ["body"] = body,
            ["publishedAt"] = publishedAt
        };
        if (additionalFields is not null)
        {
            foreach (var field in additionalFields)
            {
                fields.Add(field.Key, field.Value);
            }
        }

        return fields;
    }

    internal static SharedNewsStore CreateDraftStore(int id, string title, string slug) => new(
    [
        new AdminNewsArticle(
            id,
            title,
            slug,
            "Excerpt",
            "Body",
            new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            false,
            DateTime.UtcNow,
            DateTime.UtcNow,
            AdminEmail)
    ]);

    internal HttpClient CreateClientWithFailingProvenance(int id, string title, string slug)
    {
        var store = CreateDraftStore(id, title, slug);
        Isolated.ConfigurableDiscovery!.GetCandidateByPromotedNewsIdHandler = (_, _) =>
            throw new InvalidOperationException("Discovery lookup failed.");
        return CreateClient(AdminEmail, store);
    }

    internal static async Task<string> DeleteAndReadAdminListAsync(HttpClient client, string actionPath)
    {
        var response = await PostActionAsync(client, actionPath);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return await client.GetStringAsync(response.Headers.Location!.OriginalString);
    }

    internal static IEnumerable<AdminNewsArticle> CreateSeedArticles(int count) =>
        Enumerable.Range(1, count).Select(index => new AdminNewsArticle(
            index,
            $"Article {index:D3}",
            $"article-{index}",
            "Excerpt",
            "Body",
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(index),
            null,
            false,
            null,
            null,
            null));
}
