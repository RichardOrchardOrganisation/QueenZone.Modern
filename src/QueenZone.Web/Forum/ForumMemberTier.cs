using QueenZone.Data;

namespace QueenZone.Web;

public static class ForumMemberTier
{
    public static async Task<bool> IsNewAsync(
        Guid memberId, DateTime? accountCreatedAt, DateTimeOffset now,
        ForumNewMemberLimits options, IForumWriteRepository repository,
        DateTime? forumTrustedAt = null, CancellationToken cancellationToken = default)
    {
        if (forumTrustedAt is not null)
        {
            return false;
        }

        if (accountCreatedAt is null)
        {
            return false;
        }

        if (now.UtcDateTime - DateTime.SpecifyKind(accountCreatedAt.Value, DateTimeKind.Utc) < TimeSpan.FromDays(options.AccountAgeDays))
        {
            return true;
        }

        return await repository.CountApprovedPostsByMemberAsync(
            memberId, options.MinApprovedPosts, cancellationToken) < options.MinApprovedPosts;
    }
}
