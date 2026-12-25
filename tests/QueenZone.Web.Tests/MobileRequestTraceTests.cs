using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class MobileRequestTraceTests
{
    private const string Id = "qz-1798187493000-42";

    private static DefaultHttpContext Request(string id = Id)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/content/news/1003";
        context.Request.QueryString = new QueryString("?q=private");
        context.Request.Headers.Authorization = "Bearer private";
        context.Request.Headers["X-QZ-Smoke"] = id;
        return context;
    }

    [Theory]
    [InlineData("GET", "/api/v1/content/news", "private")]
    [InlineData("GET", "/api/v1/content/news", "qz-1798187493000-42 private")]
    [InlineData("POST", "/api/v1/content/news", Id)]
    [InlineData("GET", "/api/v1/me", Id)]
    public async Task Ignores_unrelated_or_malformed_requests(string method, string path, string id)
    {
        var context = Request(id);
        context.Request.Path = path;
        context.Request.Method = method;
        var logger = new Capture();
        await new MobileRequestTrace(logger).InvokeAsync(context, _ =>
        {
            context.Response.StatusCode = 204;
            return Task.CompletedTask;
        });
        Assert.Equal(204, context.Response.StatusCode);
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public async Task Stalled_request_has_a_start_then_a_correlated_status_without_private_data()
    {
        var logger = new Capture();
        var context = Request();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new MobileRequestTrace(logger).InvokeAsync(context, async c =>
        {
            await release.Task;
            c.Response.StatusCode = 503;
        });
        Assert.Equal($"smoke_host id={Id} phase=start", Assert.Single(logger.Messages));
        release.SetResult();
        await pending;
        Assert.Equal(2, logger.Messages.Count);
        Assert.StartsWith($"smoke_host id={Id} phase=completed status=503 elapsedMs=", logger.Messages[1]);
        Assert.All(logger.Messages, message => Assert.DoesNotContain("private", message));
    }

    [Theory]
    [InlineData(true, "cancelled")]
    [InlineData(false, "fault")]
    public async Task Logs_interruption_without_swallowing_the_exception(bool cancelled, string state)
    {
        var logger = new Capture();
        var context = Request();
        context.RequestAborted = new CancellationToken(cancelled);
        await Assert.ThrowsAsync<IOException>(() => new MobileRequestTrace(logger).InvokeAsync(context,
            _ => throw new IOException("private")));
        Assert.Contains($"phase={state} status=0", logger.Messages[1]);
        Assert.DoesNotContain("private", logger.Messages[1]);
    }

    private sealed class Capture : ILogger<MobileRequestTrace>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
