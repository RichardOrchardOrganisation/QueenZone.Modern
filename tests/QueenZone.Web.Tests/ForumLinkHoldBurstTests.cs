using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class ForumLinkHoldBurstTests
{
    // Same gaps as 2026-03-06 03:01:40, :02:14, :04:31, :05:39, :06:10 UTC.
    private static readonly int[] OffsetsSeconds = [0, 34, 171, 239, 270];

    [Fact]
    public async Task Incident_burst_from_new_member_never_publishes()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var factory = CreateFactory(clock);
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(factory, memberId, start.UtcDateTime.AddDays(-1), approved: 0, start);
        using var client = CreateBearerClient(factory, memberId);
        var outcomes = await ReplayAsync(client, clock, start);

        Assert.All(outcomes.Take(3), item =>
        {
            Assert.Equal(HttpStatusCode.Created, item.Status);
            Assert.True(item.Held);
        });
        Assert.All(outcomes.Skip(3), item =>
        {
            Assert.NotEqual(HttpStatusCode.Created, item.Status);
            Assert.False(item.Held);
        });
        Assert.All(outcomes.Skip(3), item =>
            Assert.True(
                item.Status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized,
                $"Post after Rule A should be refused, not {item.Status}."));

        var payload = await ReadVisibleTopicBodiesAsync(client);
        Assert.DoesNotContain("kinpict.com", payload, StringComparison.OrdinalIgnoreCase);
        using var scope = factory.Services.CreateScope();
        Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<IForumHoldRepository>().CountHeldAsync());
        Assert.True((await scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>()
            .FindByIdAsync(memberId))!.IsSuspended);
    }

    [Fact]
    public async Task Incident_burst_from_established_member_stays_visible()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var factory = CreateFactory(clock);
        var memberId = Guid.NewGuid();
        await SeedMemberAsync(factory, memberId, start.UtcDateTime.AddDays(-30), approved: 3, start);
        using var client = CreateBearerClient(factory, memberId);
        var outcomes = await ReplayAsync(client, clock, start);

        Assert.All(outcomes, item =>
        {
            Assert.Equal(HttpStatusCode.Created, item.Status);
            Assert.False(item.Held);
        });

        var payload = await ReadVisibleTopicBodiesAsync(client);
        Assert.Contains("kinpict.com/burst-4", payload, StringComparison.OrdinalIgnoreCase);
        using var scope = factory.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IForumHoldRepository>().CountHeldAsync());
        Assert.False((await scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>()
            .FindByIdAsync(memberId))!.IsSuspended);
    }

    private static WebApplicationFactory<Program> CreateFactory(FakeTimeProvider clock) =>
        new QueenZoneWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));

    private static async Task SeedMemberAsync(
        WebApplicationFactory<Program> factory,
        Guid memberId,
        DateTime createdAt,
        int approved,
        DateTimeOffset start)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>().CreateAsync(new MemberAccount
        {
            Id = memberId,
            Email = $"{memberId:N}@example.test",
            DisplayName = "Burst Member",
            CreatedAt = createdAt,
        });
        var writes = scope.ServiceProvider.GetRequiredService<IForumWriteRepository>();
        for (var i = 0; i < approved; i++)
        {
            await writes.CreatePostAsync(new NewForumPost(
                1002, memberId, "Burst Member", "Earlier approved", start.AddDays(-2)));
        }
    }

    private static HttpClient CreateBearerClient(WebApplicationFactory<Program> factory, Guid memberId)
    {
        using var scope = factory.Services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<MobileAuthTokenIssuer>()
            .IssueAccessToken(memberId, $"{memberId:N}@example.test", "Burst Member");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<IReadOnlyList<(HttpStatusCode Status, bool Held)>> ReplayAsync(
        HttpClient client, FakeTimeProvider clock, DateTimeOffset start)
    {
        var results = new List<(HttpStatusCode Status, bool Held)>();
        for (var i = 0; i < OffsetsSeconds.Length; i++)
        {
            clock.SetUtcNow(start.AddSeconds(OffsetsSeconds[i]));
            using var response = await client.PostAsJsonAsync(
                $"{ForumApiEndpoints.RootPath}/topics/1002/posts",
                new { body = $"Burst https://kinpict.com/burst-{i}" });
            var held = false;
            if (response.StatusCode == HttpStatusCode.Created)
            {
                var dto = await response.Content.ReadFromJsonAsync<ForumPostCreatedDto>();
                held = dto!.Held;
            }

            results.Add((response.StatusCode, held));
        }

        return results;
    }

    // Topic 1002 has more seed posts than ForumRoutes.PostsPageSize, so page=1 never
    // contains the burst replies. Walk every public page instead.
    private static async Task<string> ReadVisibleTopicBodiesAsync(HttpClient client)
    {
        var bodies = new System.Text.StringBuilder();
        for (var page = 1; ; page++)
        {
            using var response = await client.GetAsync(
                $"{ForumApiEndpoints.RootPath}/topics/1002/posts?page={page}");
            response.EnsureSuccessStatusCode();
            using var document = await System.Text.Json.JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync());
            var root = document.RootElement;
            foreach (var item in root.GetProperty("items").EnumerateArray())
            {
                bodies.Append(item.GetProperty("body").GetString());
            }

            var totalPages = root.GetProperty("totalPages").GetInt32();
            if (page >= totalPages)
            {
                return bodies.ToString();
            }
        }
    }
}
