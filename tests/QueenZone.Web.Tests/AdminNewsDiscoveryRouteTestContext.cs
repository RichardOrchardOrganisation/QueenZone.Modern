using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using QueenZone.Data;
using QueenZone.Web.Pages.Admin.NewsDiscovery;

namespace QueenZone.Web.Tests;

// Owns no hosts; each fixture retains its cached isolated variant and reset lifecycle.
internal sealed partial class AdminNewsDiscoveryRouteTestContext(VariantWebApplicationFactory factory)
{
    internal const string AdminEmail = "admin@test.local";
    internal const string SampleDraftJson = ConfigurableNewsAiClient.SampleDraftJson;

    internal void FailStatusUpdate(NewsCandidateStatus status)
    {
        factory.ConfigurableDiscovery!.TryUpdateCandidateStatusHandler = (_, update, _) =>
            Task.FromResult(update.Status != status);
    }

    internal static Task<int> SeedRejectCandidateAsync(INewsDiscoveryRepository repository) =>
        NewsDiscoveryTestSeeder.SeedNeedsReviewCandidateAsync(
            repository,
            canonicalUrl: "https://www.queenonline.com/news/reject-candidate",
            title: "Reject me",
            excerpt: "Excerpt",
            sourceFeedOrSiteUrl: null,
            relevanceScore: null,
            confidenceScore: null);

    internal static NewsAgentDraftUpsert CreateDraft(string title, string slug, string excerpt) => new(
        title,
        slug,
        excerpt,
        "Draft body for review queue.",
        null,
        null,
        null,
        DateTime.UtcNow.Date,
        null);

    internal HttpClient CreateClient(
        string? email = null,
        string? draftResponseJson = null,
        bool aiClientEnabled = true)
    {
        if (draftResponseJson is not null)
        {
            factory.NewsAi!.Content = draftResponseJson;
        }

        factory.NewsAi!.IsEnabled = aiClientEnabled;
        return CreateClientFromFactory(factory, email);
    }

    private static HttpClient CreateClientFromFactory(WebApplicationFactory<Program> appFactory, string? email)
    {
        var client = appFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false
        });

        if (!string.IsNullOrWhiteSpace(email))
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserEmailHeader, email);
        }

        return client;
    }

    internal static async Task<HttpResponseMessage> PostActionAsync(HttpClient client, string actionPath, int candidateId)
    {
        var reviewPage = await client.GetStringAsync($"/admin/news-discovery/{candidateId}");
        var token = ExtractAntiforgeryToken(reviewPage);
        return await client.PostAsync(actionPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [AdminNewsDiscoveryPageModel.AntiforgeryTokenFieldName] = token
        }));
    }

    internal static async Task<HttpResponseMessage> PostAdminNewsActionAsync(HttpClient client, string actionPath)
    {
        var listPage = await client.GetStringAsync("/admin/news");
        var token = ExtractAntiforgeryToken(listPage);
        return await client.PostAsync(actionPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [QueenZone.Web.Pages.Admin.News.AdminNewsPageModel.AntiforgeryTokenFieldName] = token
        }));
    }

    internal static async Task<HttpResponseMessage> PostIndexActionAsync(
        HttpClient client,
        string actionPath,
        Dictionary<string, string> fields,
        string indexPath = "/admin/news-discovery")
    {
        var indexPage = await client.GetStringAsync(indexPath);
        fields[AdminNewsDiscoveryPageModel.AntiforgeryTokenFieldName] = ExtractAntiforgeryToken(indexPage);
        return await client.PostAsync(actionPath, new FormUrlEncodedContent(fields));
    }

    internal static async Task<HttpResponseMessage> PostDraftEditAsync(
        HttpClient client,
        int candidateId,
        Dictionary<string, string> fields)
    {
        var formPage = await client.GetStringAsync($"/admin/news-discovery/{candidateId}/edit-draft");
        fields[AdminNewsDiscoveryPageModel.AntiforgeryTokenFieldName] = ExtractAntiforgeryToken(formPage);
        return await client.PostAsync($"/admin/news-discovery/{candidateId}/edit-draft", new FormUrlEncodedContent(fields));
    }

    internal static string ExtractAntiforgeryToken(string html)
    {
        var match = AntiforgeryTokenRegex().Match(html);
        Assert.True(match.Success, "Antiforgery token was not found in the form.");
        return match.Groups["token"].Value;
    }

    [GeneratedRegex("""name="__RequestVerificationToken" value="(?<token>[^"]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AntiforgeryTokenRegex();
}
