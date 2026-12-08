using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public sealed class ForumAutoSuspendEvaluator(
    IForumWriteRepository writes,
    IOptions<ForumAntiSpamOptions> optionsAccessor,
    ForumLinkExtractor extractor)
{
    public const int RecentPostLimit = 20;

    public async Task<bool> ShouldSuspendAsync(
        Guid memberId,
        DateTime? accountCreatedAt,
        DateTime? forumTrustedAt,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var options = optionsAccessor.Value.NewMember;
        var isNew = await ForumMemberTier.IsNewAsync(
            memberId, accountCreatedAt, now, options, writes, forumTrustedAt, cancellationToken);
        if (!isNew)
        {
            return false;
        }

        var approved = await writes.CountApprovedPostsByMemberAsync(memberId, 1, cancellationToken);
        if (approved > 0)
        {
            return false;
        }

        var recent = await writes.ListRecentPostsByMemberAsync(
            memberId, now - TimeSpan.FromMinutes(options.RuleAWindowMinutes), RecentPostLimit, cancellationToken);
        var count = 0;
        foreach (var post in recent)
        {
            if (!IsLinkPost(post.Body))
            {
                continue;
            }

            count++;
            if (count >= options.RuleALinkPosts)
            {
                return true;
            }
        }

        return false;
    }

    public static string Reason(ForumNewMemberLimits options) =>
        $"Auto-flagged: new member with zero approved posts made {options.RuleALinkPosts} "
        + $"link posts within {options.RuleAWindowMinutes} minutes.";

    internal bool IsLinkPost(string body)
    {
        var scan = extractor.ScanNonAllowlistedHosts(body);
        return scan.TimedOut || scan.Hosts.Count > 0;
    }
}
