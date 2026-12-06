using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace QueenZone.Web.Tests;

public sealed class ForumAntiSpamRouteTests(WebHostVariantCache variants) : IClassFixture<WebHostVariantCache>
{
    [Fact]
    public async Task Api_replies_share_remote_ip_capacity_across_members()
    {
        // The variant host has no peer address; give it loopback so the IP counter has a key.
        using var factory = variants.Get(WebHostVariants.TestingForumIpLimit1)
            .WithWebHostBuilder(builder => builder.ConfigureServices(
                services => services.AddTransient<IStartupFilter, LoopbackPeerStartupFilter>()));
        using var first = CreateClient(factory);
        using var second = CreateClient(factory);
        using var allowed = await first.PostAsJsonAsync("/api/v1/forum/topics/1002/posts", new { body = "First member reply" });
        using var denied = await second.PostAsJsonAsync("/api/v1/forum/topics/1002/posts", new { body = "Second member reply" });
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, denied.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(ForumPostRateLimiter.TenMinuteRetryAfterSeconds), denied.Headers.RetryAfter?.Delta);
        Assert.Contains(ForumPostWriteService.RateLimitedMessage, await denied.Content.ReadAsStringAsync());
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        var memberId = Guid.NewGuid();
        var email = $"{memberId:N}@example.test";
        MemberBearerAccounts.Ensure(factory.Services, memberId, email, "Forum Member");
        using var scope = factory.Services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<MobileAuthTokenIssuer>()
            .IssueAccessToken(memberId, email, "Forum Member");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
