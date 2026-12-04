using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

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

    public Task<bool> IsAllowedAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        IsAllowedAsync(memberId, null, ForumClientContext.Unknown, cancellationToken);

    public async Task<bool> IsAllowedAsync(
        Guid memberId, DateTime? accountCreatedAt, ForumClientContext client, CancellationToken cancellationToken = default)
    {
        var isNew = false;
        try
        {
            var now = timeProvider.GetUtcNow();
            var settings = options.Value;
            isNew = await ForumMemberTier.IsNewAsync(memberId, accountCreatedAt, now, settings.NewMember, forumWriteRepository, cancellationToken);
            ForumMemberLimits limits = isNew ? settings.NewMember : settings.Established;
            var key = $"forum-post-rate:{memberId:N}:{isNew}:{now.ToUnixTimeSeconds() / 60}";
            if (cache.TryGetValue<int>(key, out var cachedCount) && cachedCount >= limits.MaxPostsPerMinute)
            {
                return Deny("member_rate", client, isNew);
            }

            var minute = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddMinutes(-1), cancellationToken);
            var tenMinutes = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddMinutes(-10), cancellationToken);
            var hour = await forumWriteRepository.CountPostsByMemberSinceAsync(memberId, now.AddHours(-1), cancellationToken);
            if (minute >= limits.MaxPostsPerMinute || tenMinutes >= limits.MaxPostsPer10Minutes || hour >= limits.MaxPostsPerHour)
            {
                return Deny("member_rate", client, isNew);
            }

            if (!ipCounter.TryRecord(client.Ip, isNew, settings))
            {
                return Deny("ip_rate", client, isNew);
            }

            // Cache only this calendar minute's allowed attempts: a subset of the rolling window.
            cache.Set(key, cachedCount + 1, TimeSpan.FromMinutes(1));
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Forum post rate-limit probe failed for member {MemberId}; denying this post attempt.", memberId);
            return Deny("member_rate", client, isNew);
        }
    }

    private static bool Deny(string reason, ForumClientContext client, bool isNew)
    {
        ForumAntiSpamTelemetry.Denied(reason, client.Route, isNew);
        return false;
    }
}
