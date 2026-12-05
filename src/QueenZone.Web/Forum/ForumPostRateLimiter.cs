using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public readonly record struct ForumPostRateLimitDecision(bool Allowed, int RetryAfterSeconds)
{
    public static ForumPostRateLimitDecision Allow() => new(true, 0);

    public static ForumPostRateLimitDecision Deny(int retryAfterSeconds) =>
        new(false, Math.Max(1, retryAfterSeconds));
}

/// <summary>Checks rolling member windows before atomically checking and recording the IP attempt.</summary>
public sealed class ForumPostRateLimiter(
    IForumWriteRepository forumWriteRepository,
    IMemoryCache cache,
    TimeProvider timeProvider,
    ILogger<ForumPostRateLimiter> logger,
    IOptions<ForumAntiSpamOptions> options,
    ForumPostIpCounter ipCounter)
{
    public const int MaxPostsPerMinute = 5;

    public const int MinuteRetryAfterSeconds = 60;

    public const int TenMinuteRetryAfterSeconds = 600;

    public const int HourRetryAfterSeconds = 3600;

    public Task<bool> IsAllowedAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        IsAllowedAsync(memberId, null, ForumClientContext.Unknown, cancellationToken);

    public async Task<bool> IsAllowedAsync(
        Guid memberId, DateTime? accountCreatedAt, ForumClientContext client, CancellationToken cancellationToken = default) =>
        (await EvaluateAsync(memberId, accountCreatedAt, client, forumTrustedAt: null, cancellationToken)).Allowed;

    public async Task<ForumPostRateLimitDecision> EvaluateAsync(
        Guid memberId,
        DateTime? accountCreatedAt,
        ForumClientContext client,
        DateTime? forumTrustedAt,
        CancellationToken cancellationToken = default)
    {
        var isNew = false;
        try
        {
            var now = timeProvider.GetUtcNow();
            var settings = options.Value;
            isNew = await ForumMemberTier.IsNewAsync(
                memberId, accountCreatedAt, now, settings.NewMember, forumWriteRepository,
                forumTrustedAt, cancellationToken);
            ForumMemberLimits limits = isNew ? settings.NewMember : settings.Established;
            var key = $"forum-post-rate:{memberId:N}:{isNew}:{now.ToUnixTimeSeconds() / 60}";
            if (cache.TryGetValue<int>(key, out var cachedCount) && cachedCount >= limits.MaxPostsPerMinute)
            {
                return Deny("member_rate", client, isNew, MinuteRetryAfterSeconds);
            }

            var minute = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddMinutes(-1), cancellationToken);
            var tenMinutes = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddMinutes(-10), cancellationToken);
            var hour = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddHours(-1), cancellationToken);
            if (minute >= limits.MaxPostsPerMinute)
            {
                return Deny("member_rate", client, isNew, MinuteRetryAfterSeconds);
            }

            if (tenMinutes >= limits.MaxPostsPer10Minutes)
            {
                return Deny("member_rate", client, isNew, TenMinuteRetryAfterSeconds);
            }

            if (hour >= limits.MaxPostsPerHour)
            {
                return Deny("member_rate", client, isNew, HourRetryAfterSeconds);
            }

            if (!ipCounter.TryRecord(client.Ip, isNew, settings))
            {
                return Deny("ip_rate", client, isNew, TenMinuteRetryAfterSeconds);
            }

            // Cache only this calendar minute's allowed attempts: a subset of the rolling window.
            cache.Set(key, cachedCount + 1, TimeSpan.FromMinutes(1));
            return ForumPostRateLimitDecision.Allow();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Forum post rate-limit probe failed for member {MemberId}; denying this post attempt.", memberId);
            return Deny("member_rate", client, isNew, MinuteRetryAfterSeconds);
        }
    }

    private static ForumPostRateLimitDecision Deny(string reason, ForumClientContext client, bool isNew, int retryAfterSeconds)
    {
        ForumAntiSpamTelemetry.Denied(reason, client.Route, isNew);
        return ForumPostRateLimitDecision.Deny(retryAfterSeconds);
    }
}
