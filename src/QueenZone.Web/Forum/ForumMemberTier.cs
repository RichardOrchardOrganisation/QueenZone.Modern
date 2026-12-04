using QueenZone.Data;

namespace QueenZone.Web;

public static class ForumMemberTier
{
    public static async Task<bool> IsNewAsync(
        Guid memberId, DateTime? accountCreatedAt, DateTimeOffset now,
        ForumNewMemberLimits options, IForumWriteRepository repository, CancellationToken cancellationToken = default)
    {
        // PR 2 adds ForumTrustedAt; trusted system authors already bypass the caller.
        if (accountCreatedAt is null)
        {
            return false;
        }

        if (now.UtcDateTime - DateTime.SpecifyKind(accountCreatedAt.Value, DateTimeKind.Utc) < TimeSpan.FromDays(options.AccountAgeDays))
        {
            return true;
        }

        return await repository.CountApprovedPostsByMemberAsync(memberId, cancellationToken) < options.MinApprovedPosts;
    }
}
