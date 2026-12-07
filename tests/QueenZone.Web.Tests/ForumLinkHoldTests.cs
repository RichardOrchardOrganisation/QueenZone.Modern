using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class ForumLinkHoldTests : IClassFixture<QueenZoneWebApplicationFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly QueenZoneWebApplicationFactory factory;

    public ForumLinkHoldTests(QueenZoneWebApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task New_member_link_topic_is_held_and_redirects_to_category_banner()
    {
        var memberId = Guid.NewGuid();
        var subject = $"Held link topic {memberId:N}";
        await SeedMemberAsync(memberId, "Held topic author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateMemberClient(memberId, "Held topic author");
        var form = await client.GetStringAsync("/forum/c/the-music/new-thread");
        using var response = await client.PostAsync("/forum/c/the-music/new-thread", Form(form, new()
        {
            ["Subject"] = subject,
            ["Body"] = "<p>See https://kinpict.com/gallery</p>",
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/forum/1/the-music", response.Headers.Location!.OriginalString);
        var category = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/forum/1/the-music"));
        Assert.Contains("data-testid=\"forum-hold-banner\"", category);
        Assert.Contains(ForumPostWriteService.HeldForReviewMessage, category);
        Assert.DoesNotContain(subject, category);

        using var topic = await client.GetAsync(ForumRoutes.GetTopicCanonicalPath(await HeldTopicIdAsync(subject), subject));
        Assert.Equal(HttpStatusCode.NotFound, topic.StatusCode);
    }

    [Fact]
    public async Task New_member_link_reply_is_held_without_post_anchor()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Held reply author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateMemberClient(memberId, "Held reply author");
        var page = await client.GetStringAsync("/forum/topic/1002/ranking-every-studio-album");
        using var response = await client.PostAsync(
            "/forum/topic/1002/ranking-every-studio-album",
            Form(page, new() { ["Body"] = "<p>See https://kinpict.com/reply</p>" }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("#post-", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var topic = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(response.Headers.Location));
        Assert.Contains("data-testid=\"forum-hold-banner\"", topic);
        Assert.DoesNotContain("kinpict.com/reply", topic);
    }

    [Fact]
    public async Task Trusted_and_established_members_publish_links()
    {
        var trustedId = Guid.NewGuid();
        await SeedMemberAsync(trustedId, "Trusted link author", DateTime.UtcNow.AddDays(-1));
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>()
                .MarkForumTrustedAsync(trustedId, DateTime.UtcNow);
        }

        using var trustedClient = CreateMemberClient(trustedId, "Trusted link author");
        var trustedForm = await trustedClient.GetStringAsync("/forum/c/the-music/new-thread");
        using var trusted = await trustedClient.PostAsync("/forum/c/the-music/new-thread", Form(trustedForm, new()
        {
            ["Subject"] = "Trusted link topic xx",
            ["Body"] = "<p>See https://kinpict.com/trusted</p>",
        }));
        Assert.Equal(HttpStatusCode.Redirect, trusted.StatusCode);
        Assert.StartsWith("/forum/topic/", trusted.Headers.Location!.OriginalString, StringComparison.Ordinal);

        var establishedId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            await ForumEstablishedMemberFixture.SeedAsync(scope.ServiceProvider, establishedId);
        }

        using var establishedClient = CreateMemberClient(establishedId, "Established Member");
        var establishedForm = await establishedClient.GetStringAsync("/forum/c/the-music/new-thread");
        using var established = await establishedClient.PostAsync("/forum/c/the-music/new-thread", Form(establishedForm, new()
        {
            ["Subject"] = "Established link topic xx",
            ["Body"] = "<p>See https://kinpict.com/established</p>",
        }));
        Assert.Equal(HttpStatusCode.Redirect, established.StatusCode);
        Assert.StartsWith("/forum/topic/", established.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_member_edit_adding_a_link_is_unprocessable()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Edit link author", DateTime.UtcNow.AddDays(-1));
        using var scope = factory.Services.CreateScope();
        var writes = scope.ServiceProvider.GetRequiredService<IForumWriteRepository>();
        var created = await writes.CreateThreadAsync(new NewForumThread(
            1, memberId, "Edit link author", "Editable topic xx", "No links yet", DateTimeOffset.UtcNow));
        using var client = CreateMemberClient(memberId, "Edit link author");
        var form = await client.GetStringAsync($"/forum/post/{created.StarterPostId}/edit");
        using var response = await client.PostAsync($"/forum/post/{created.StarterPostId}/edit", Form(form, new()
        {
            ["TopicId"] = created.TopicId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Body"] = "<p>Now with https://kinpict.com/edit</p>",
        }));

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        var body = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(ForumPostWriteService.NewMemberEditAddsLinkMessage, body);
        Assert.Equal("No links yet", (await writes.GetPostAsync(created.StarterPostId))!.Body);
    }

    [Fact]
    public async Task Api_exact_duplicate_returns_conflict()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Dup api author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateBearerClient(memberId, "Dup api author");
        const string body = "please buy these official queen merch posters today from fans now";
        using var first = await client.PostAsJsonAsync(
            $"{ForumApiEndpoints.RootPath}/topics/1002/posts", new { body });
        using var second = await client.PostAsJsonAsync(
            $"{ForumApiEndpoints.RootPath}/topics/1002/posts", new { body });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(ForumPostWriteService.DuplicateMessage, json.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Web_exact_duplicate_returns_conflict_on_the_form()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Dup web author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateMemberClient(memberId, "Dup web author");
        const string body = "<p>please buy these official queen merch posters today from fans now</p>";
        async Task<HttpResponseMessage> PostAsync()
        {
            var page = await client.GetStringAsync("/forum/topic/1002/ranking-every-studio-album");
            return await client.PostAsync(
                "/forum/topic/1002/ranking-every-studio-album",
                Form(page, new() { ["Body"] = body }));
        }

        using var first = await PostAsync();
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        using var second = await PostAsync();
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var html = System.Net.WebUtility.HtmlDecode(await second.Content.ReadAsStringAsync());
        Assert.Contains(ForumPostWriteService.DuplicateMessage, html);
    }

    [Fact]
    public async Task Web_exact_duplicate_new_thread_returns_conflict_on_the_form()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Dup thread author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateMemberClient(memberId, "Dup thread author");
        const string body = "<p>please buy these official queen merch posters today from fans now</p>";
        async Task<HttpResponseMessage> PostAsync(string subject)
        {
            var page = await client.GetStringAsync("/forum/c/the-music/new-thread");
            return await client.PostAsync("/forum/c/the-music/new-thread", Form(page, new()
            {
                ["Subject"] = subject,
                ["Body"] = body,
            }));
        }

        using var first = await PostAsync($"Dup thread one {memberId:N} xx");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        using var second = await PostAsync($"Dup thread two {memberId:N} xx");
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var html = System.Net.WebUtility.HtmlDecode(await second.Content.ReadAsStringAsync());
        Assert.Contains(ForumPostWriteService.DuplicateMessage, html);
    }

    [Fact]
    public async Task Api_returns_additive_held_true_on_201()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Api held author", DateTime.UtcNow.AddDays(-1));
        using var client = CreateBearerClient(memberId, "Api held author");
        using var createdResponse = await client.PostAsJsonAsync(
            $"{ForumApiEndpoints.RootPath}/categories/1/topics",
            new { title = "Api held topic xx", body = "See https://kinpict.com/api" });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<ForumTopicCreatedDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.True(created!.Held);
        using var topic = await client.GetAsync($"{ForumApiEndpoints.RootPath}/topics/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, topic.StatusCode);

        using var replyResponse = await client.PostAsJsonAsync(
            $"{ForumApiEndpoints.RootPath}/topics/1002/posts",
            new { body = "See https://kinpict.com/api-reply" });
        Assert.Equal(HttpStatusCode.Created, replyResponse.StatusCode);
        var reply = await replyResponse.Content.ReadFromJsonAsync<ForumPostCreatedDto>(JsonOptions);
        Assert.True(reply!.Held);
        using var json = JsonDocument.Parse(await replyResponse.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("held").GetBoolean());
    }

    [Fact]
    public async Task Suspended_author_cannot_create_a_web_post()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Suspended web author", DateTime.UtcNow.AddDays(-1), isSuspended: true);
        using var client = CreateMemberClient(memberId, "Suspended web author");
        var form = await client.GetStringAsync("/forum/c/the-music/new-thread");
        using var response = await client.PostAsync("/forum/c/the-music/new-thread", Form(form, new()
        {
            ["Subject"] = "Suspended topic xx",
            ["Body"] = "<p>Should not publish</p>",
        }));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Suspended_author_cannot_create_an_api_post()
    {
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(memberId, "Suspended api author", DateTime.UtcNow.AddDays(-1), isSuspended: true);
        using var client = CreateBearerClient(memberId, "Suspended api author");
        using var response = await client.PostAsJsonAsync(
            $"{ForumApiEndpoints.RootPath}/topics/1002/posts",
            new { body = "Should not publish" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task SeedMemberAsync(Guid memberId, string displayName, DateTime createdAt, bool isSuspended = false)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>().CreateAsync(new MemberAccount
        {
            Id = memberId,
            Email = $"{memberId:N}@example.test",
            DisplayName = displayName,
            CreatedAt = createdAt,
            IsSuspended = isSuspended,
        });
    }

    private async Task<int> HeldTopicIdAsync(string subject)
    {
        using var scope = factory.Services.CreateScope();
        var held = await scope.ServiceProvider.GetRequiredService<IForumHoldRepository>().ListHeldAsync(0, 200);
        return held.Single(item => item.TopicSubject == subject).TopicId;
    }

    private HttpClient CreateMemberClient(Guid memberId, string displayName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add(TestMemberAuthHandler.MemberIdHeader, memberId.ToString());
        client.DefaultRequestHeaders.Add(TestMemberAuthHandler.DisplayNameHeader, displayName);
        return client;
    }

    private HttpClient CreateBearerClient(Guid memberId, string displayName)
    {
        using var scope = factory.Services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<MobileAuthTokenIssuer>()
            .IssueAccessToken(memberId, $"{memberId:N}@example.test", displayName);
        var client = factory.CreateAnonymousClient(allowAutoRedirect: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static FormUrlEncodedContent Form(string html, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = ExtractAntiforgeryToken(html);
        return new FormUrlEncodedContent(fields);
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html,
            """name="__RequestVerificationToken"[^>]*value="(?<token>[^"]+)""",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.True(match.Success, "Antiforgery token was not found.");
        return match.Groups["token"].Value;
    }
}
