using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace QueenZone.Web;

// One TestHost per device run. Maestro arms the next launch or URL delivery.
// Only the device reads the grant. No credential travels through Maestro.
internal sealed class MobileSmokeSession(TimeProvider clock) : IStartupFilter
{
    private readonly object gate = new();
    private string? token;
    private string? armedFor;
    private DateTimeOffset deadline;

    public void Initialize(MobileApiContractFixture fixture)
    {
        lock (gate)
        {
            armedFor = null;
            token = fixture.Environment == QueenZoneEnvironments.Testing
                && fixture.Member.Id == MobileApiContractHost.MemberId.ToString("D")
                && !string.IsNullOrWhiteSpace(fixture.Member.AccessToken)
                ? fixture.Member.AccessToken : null;
        }
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(HandleAsync);
        next(app);
    };

    private static bool IsDeviceRequest(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
        && context.Request.Host.Host is "127.0.0.1" or "10.0.2.2"
        && HttpMethods.IsPost(context.Request.Method)
        && !context.Request.Headers.ContainsKey("Origin")
        && context.Request.Headers["X-QZ-Smoke"] == "1";

    internal async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (!request.Path.StartsWithSegments("/__smoke/session", out var action))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        if (!IsDeviceRequest(context))
            return;

        var delivery = request.Headers["X-QZ-Delivery"].ToString();
        if (delivery is not ("launch" or "link"))
            return;

        string grant;
        lock (gate)
        {
            if (token is null)
                return;
            if (action == "/arm" && request.Host.Host == "127.0.0.1")
            {
                armedFor = delivery;
                deadline = clock.GetUtcNow().AddSeconds(60);
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
            if (action != "/consume")
                return;
            if (armedFor != delivery || clock.GetUtcNow() >= deadline)
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
            armedFor = null;
            grant = token;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        await context.Response.WriteAsJsonAsync(new { environment = QueenZoneEnvironments.Testing, accessToken = grant });
    }
}
