using System.Net;
using Microsoft.AspNetCore.Http;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class MobileSmokeSessionTests
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly MobileApiContractFixture Fixture = MobileApiContractHost.BuildFixture(
        "http://127.0.0.1:5098", new MobileApiContractSeed("sample", "other", "suspended", 1, Guid.Empty, 2, 3));

    private static async Task<HttpResponse> Send(MobileSmokeSession session, string action, string delivery = "launch",
        string host = "127.0.0.1", bool remote = false, string method = "POST", bool browser = false)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote ? IPAddress.Parse("192.0.2.1") : IPAddress.Loopback;
        context.Request.Path = "/__smoke/session/" + action;
        context.Request.Host = new HostString(host, 5098);
        context.Request.Method = method;
        context.Request.Headers["X-QZ-Smoke"] = "1";
        context.Request.Headers["X-QZ-Delivery"] = delivery;
        if (browser)
            context.Request.Headers.Origin = "https://example.org";
        context.Response.Body = new MemoryStream();
        await session.HandleAsync(context, _ => throw new InvalidOperationException());
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        return context.Response;
    }

    [Fact]
    public async Task Unrelated_routes_pass_through_without_changing_headers()
    {
        var session = new MobileSmokeSession(new Clock());
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/me";
        await session.HandleAsync(context, next =>
        {
            next.Response.StatusCode = 401;
            return Task.CompletedTask;
        });
        Assert.Equal(401, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Cache-Control"));
    }

    [Fact]
    public async Task Only_one_matching_device_request_can_consume_a_grant()
    {
        var clock = new Clock();
        var session = new MobileSmokeSession(clock);
        session.Initialize(Fixture);
        Assert.Equal(204, (await Send(session, "consume")).StatusCode);
        Assert.Equal(204, (await Send(session, "arm", "link")).StatusCode);
        Assert.Equal(204, (await Send(session, "consume")).StatusCode);
        var response = await Send(session, "consume", "link", "10.0.2.2");
        Assert.Equal(200, response.StatusCode);
        response.Body.Position = 0;
        using var reader = new StreamReader(response.Body);
        var body = await reader.ReadToEndAsync();
        Assert.Contains("\"accessToken\":\"sample\"", body);
        Assert.DoesNotContain("other", body);
        Assert.Equal(204, (await Send(session, "consume", "link")).StatusCode);
        await Send(session, "arm");
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Equal(204, (await Send(session, "consume")).StatusCode);
    }

    [Fact]
    public async Task Missing_or_invalid_fixture_and_foreign_requests_fail_closed()
    {
        var session = new MobileSmokeSession(new Clock());
        Assert.Equal(404, (await Send(session, "arm")).StatusCode);
        session.Initialize(Fixture with { Environment = "Production" });
        Assert.Equal(404, (await Send(session, "arm")).StatusCode);
        session.Initialize(Fixture with { Member = Fixture.OtherMember });
        Assert.Equal(404, (await Send(session, "arm")).StatusCode);
        session.Initialize(Fixture with { Member = Fixture.Member with { AccessToken = " " } });
        Assert.Equal(404, (await Send(session, "arm")).StatusCode);
        session.Initialize(Fixture);
        Assert.Equal(404, (await Send(session, "unknown")).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", host: "10.0.2.2")).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", remote: true)).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", browser: true)).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", host: "example.org")).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", method: "GET")).StatusCode);
        Assert.Equal(404, (await Send(session, "arm", "unexpected")).StatusCode);
        Assert.Equal(204, (await Send(session, "consume")).StatusCode);
    }
}
