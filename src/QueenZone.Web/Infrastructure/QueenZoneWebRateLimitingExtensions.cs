using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace QueenZone.Web;

internal static class QueenZoneWebRateLimitingExtensions
{
    internal static IServiceCollection AddConfiguredWebRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<FanPerformanceRateLimitingOptions>()
            .Bind(configuration.GetSection(FanPerformanceRateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FanPerformanceRateLimitingOptions>, FanPerformanceRateLimitingOptionsValidator>();
        services.AddOptions<AuthRateLimitingOptions>()
            .Bind(configuration.GetSection(AuthRateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthRateLimitingOptions>, AuthRateLimitingOptionsValidator>();
        services.AddOptions<MutationRateLimitingOptions>()
            .Bind(configuration.GetSection(MutationRateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<MutationRateLimitingOptions>,
            MutationRateLimitingOptionsValidator>();
        services.AddSingleton<MobileAuthAccountRateLimiter>();
        services.AddSingleton<MobileAuthReplayRecoveryLimiter>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = AuthRateLimitRejection.WriteAsync;

            AddMutationPolicies(limiter);
            AddFanPerformancePolicies(limiter);
            AddMemberAndPublicPolicies(limiter);
        });

        return services;
    }

    // IPv6 is grouped by /64, the block one subscriber controls (same rule as the forum counters).
    internal static string GetClientIpPartition(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } ip ? ForumClientIp.Normalize(ip).ToString() : "unknown";

    private static string GetMemberOrIpPartition(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? context.User.FindFirstValue(ClaimTypes.Name)
        ?? GetClientIpPartition(context);

    private static void AddMutationPolicies(RateLimiterOptions limiter)
    {
        // ASP.NET Core composes the global limiter with an endpoint policy.
        // Return a no-op partition for every route except an endpoint that has
        // explicitly opted into AuthenticatedWrite. This provides a coarse
        // cross-account IP safety net while the named endpoint policy remains
        // member-partitioned for fairness.
        limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<MutationRateLimitingOptions>>().Value;
            return MutationRateLimitPartitions.AuthenticatedIpSafetyNet(context, opts);
        });

        limiter.AddPolicy(QueenZoneRateLimitPolicies.AnonymousWrite, context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<MutationRateLimitingOptions>>().Value;
            return MutationRateLimitPartitions.AnonymousWrite(context, opts);
        });

        limiter.AddPolicy(QueenZoneRateLimitPolicies.AuthenticatedWrite, context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<MutationRateLimitingOptions>>().Value;
            return MutationRateLimitPartitions.AuthenticatedWrite(context, opts);
        });
    }

    private static void AddFanPerformancePolicies(RateLimiterOptions limiter)
    {
        limiter.AddPolicy(FanPerformanceRateLimitingOptions.AudioPolicy, context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<FanPerformanceRateLimitingOptions>>().Value;
            return RateLimitPartition.GetSlidingWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = opts.AudioPermitLimit,
                    Window = TimeSpan.FromSeconds(opts.AudioSlidingWindowSeconds),
                    SegmentsPerWindow = Math.Max(1, opts.AudioSlidingWindowSeconds / 60),
                    QueueLimit = 0,
                });
        });

        limiter.AddPolicy(FanPerformanceRateLimitingOptions.BrowsePolicy, context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<FanPerformanceRateLimitingOptions>>().Value;
            return RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = opts.BrowsePermitLimit,
                    Window = TimeSpan.FromSeconds(opts.BrowseWindowSeconds),
                    QueueLimit = 0,
                });
        });
    }

    private static void AddMemberAndPublicPolicies(RateLimiterOptions limiter)
    {
        // Auth challenges (OAuth start + /api/v1/auth) — IP only; per-member mobile
        // caps live in MobileAuthAccountRateLimiter. Soft trust in X-Forwarded-For
        // behind Cloudflare. Process-local; correct on a single B1 worker.
        limiter.AddPolicy(QueenZoneRateLimitPolicies.Auth, context =>
        {
            var opts = context.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitingOptions>>().Value;
            return RateLimitPartition.GetFixedWindowLimiter(
                GetClientIpPartition(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = opts.IpPermitLimit,
                    Window = TimeSpan.FromMinutes(opts.IpWindowMinutes),
                    QueueLimit = 0,
                });
        });

        // Member submissions — prefer member id, fall back to IP.
        limiter.AddPolicy(QueenZoneRateLimitPolicies.MemberWrite, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetMemberOrIpPartition(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

        // Uploads (editor image, avatar) — member-centric.
        limiter.AddPolicy(QueenZoneRateLimitPolicies.Upload, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetMemberOrIpPartition(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

        // Public search — IP partition (soft).
        limiter.AddPolicy(QueenZoneRateLimitPolicies.Search, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetClientIpPartition(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
    }
}
