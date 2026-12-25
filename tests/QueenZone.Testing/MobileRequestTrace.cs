using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace QueenZone.Web;

// Registered only alongside the opt-in, in-memory mobile contract fixture.
// Never copy request URLs, query parameters, exception text or bodies into this trace.
internal sealed partial class MobileRequestTrace(ILogger<MobileRequestTrace> logger) : IStartupFilter
{
    [GeneratedRegex(@"\Aqz-[0-9]{13}-[0-9]{1,8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TraceId();

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(InvokeAsync);
        next(app);
    };

    internal async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) ||
            !request.Path.StartsWithSegments("/api/v1/content") ||
            !request.Headers.TryGetValue("X-QZ-Smoke", out var values) ||
            values.Count != 1 || values[0] is not { Length: <= 25 } id || !TraceId().IsMatch(id))
        {
            await next(context);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        logger.LogInformation("smoke_host id={Id} phase=start", id);
        var completed = false;
        try
        {
            await next(context);
            completed = true;
        }
        finally
        {
            var state = context.RequestAborted.IsCancellationRequested ? "cancelled" : completed ? "completed" : "fault";
            var status = context.Response.HasStarted || completed ? context.Response.StatusCode : 0;
            logger.LogInformation("smoke_host id={Id} phase={Phase} status={Status} elapsedMs={ElapsedMs}",
                id, state, status, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
