using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace QueenZone.Web.Tests;

public sealed class WebRateLimitRegistrationTests
{
    [Theory]
    [InlineData(QueenZoneRateLimitPolicies.AnonymousWrite, 20, false)]
    [InlineData(QueenZoneRateLimitPolicies.AuthenticatedWrite, 20, true)]
    [InlineData(FanPerformanceRateLimitingOptions.AudioPolicy, 60, true)]
    [InlineData(FanPerformanceRateLimitingOptions.BrowsePolicy, 60, false)]
    [InlineData(QueenZoneRateLimitPolicies.Auth, 30, false)]
    [InlineData(QueenZoneRateLimitPolicies.MemberWrite, 20, true)]
    [InlineData(QueenZoneRateLimitPolicies.Upload, 30, true)]
    [InlineData(QueenZoneRateLimitPolicies.Search, 60, false)]
    public async Task Named_policies_enforce_limits_and_partition_by_member_or_ip(
        string policy, int permitLimit, bool memberPartition)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddQueenZoneRateLimiting(new ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value;
        Assert.Equal(StatusCodes.Status429TooManyRequests, options.RejectionStatusCode);
        Assert.NotNull(options.OnRejected);
        Assert.NotNull(options.GlobalLimiter);
        var app = new ApplicationBuilder(provider);
        app.UseRateLimiter();
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();
        for (var request = 0; request < permitLimit; request++)
        {
            var allowed = CreateContext(provider, policy, "member-a", "203.0.113.1");
            await pipeline(allowed);
            Assert.Equal(StatusCodes.Status204NoContent, allowed.Response.StatusCode);
        }

        // Changing the other dimension must not evade the exhausted partition.
        var blocked = CreateContext(provider, policy,
            memberPartition ? "member-a" : "member-b",
            memberPartition ? "203.0.113.2" : "203.0.113.1");
        await pipeline(blocked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);
        var independent = CreateContext(provider, policy, "member-b", "203.0.113.2");
        await pipeline(independent);
        Assert.Equal(StatusCodes.Status204NoContent, independent.Response.StatusCode);
    }

    [Fact]
    public void Global_limiter_caps_authenticated_mutations_across_members_only()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["RateLimiting:Mutations:AuthenticatedIpPermitLimit"] = "1",
            }).Build();
        var services = new ServiceCollection();
        services.AddQueenZoneRateLimiting(configuration);
        using var provider = services.BuildServiceProvider();
        using var limiter = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value.GlobalLimiter;
        Assert.NotNull(limiter);
        var first = CreateContext(provider, QueenZoneRateLimitPolicies.AuthenticatedWrite, "member-a", "203.0.113.1");
        using var allowed = limiter.AttemptAcquire(first);
        Assert.True(allowed.IsAcquired);
        var second = CreateContext(provider, QueenZoneRateLimitPolicies.AuthenticatedWrite, "member-b", "203.0.113.1");
        using var blocked = limiter.AttemptAcquire(second);
        Assert.False(blocked.IsAcquired);
        second.Request.Method = HttpMethods.Get;
        using var read = limiter.AttemptAcquire(second);
        Assert.True(read.IsAcquired);
        var otherPolicy = CreateContext(provider, QueenZoneRateLimitPolicies.Upload, "member-b", "203.0.113.1");
        using var unrelated = limiter.AttemptAcquire(otherPolicy);
        Assert.True(unrelated.IsAcquired);
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider provider, string policy, string member, string ip)
    {
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = HttpMethods.Post;
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, member)], "test"));
        context.SetEndpoint(new Endpoint(null,
            new EndpointMetadataCollection(new EnableRateLimitingAttribute(policy)), policy));
        return context;
    }
}
