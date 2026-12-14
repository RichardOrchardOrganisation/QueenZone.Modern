using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public sealed record ForumHoldEvaluation(bool Hold, bool IsNew);

public sealed class ForumHoldEvaluator(
    IForumWriteRepository writes,
    IOptions<ForumAntiSpamOptions> optionsAccessor,
    ForumLinkExtractor extractor)
{
    public async Task<ForumHoldEvaluation> EvaluateCreateAsync(
        Guid memberId,
        DateTime? accountCreatedAt,
        DateTime? forumTrustedAt,
        string sanitizedBody,
        bool trustedSystemAuthor,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (trustedSystemAuthor)
        {
            return new ForumHoldEvaluation(false, false);
        }

        var options = optionsAccessor.Value;
        var isNew = await ForumMemberTier.IsNewAsync(
            memberId, accountCreatedAt, now, options.NewMember, writes, forumTrustedAt, cancellationToken);
        if (options.NewMember.HoldMode == ForumHoldMode.Off)
        {
            return new ForumHoldEvaluation(false, isNew);
        }

        return new ForumHoldEvaluation(
            ShouldHold(isNew, extractor.ScanNonAllowlistedHosts(sanitizedBody), options), isNew);
    }

    public async Task<bool> ShouldRejectEditAsync(
        ForumMemberContext member,
        string previousBody,
        string newBody,
        bool isAdmin,
        bool alreadyHeld,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var (memberId, accountCreatedAt, forumTrustedAt) = member;
        if (isAdmin || alreadyHeld)
        {
            return false;
        }

        var options = optionsAccessor.Value;
        if (options.NewMember.HoldMode == ForumHoldMode.Off)
        {
            return false;
        }

        var previous = extractor.ScanNonAllowlistedHosts(previousBody);
        var current = extractor.ScanNonAllowlistedHosts(newBody);
        if (previous.TimedOut || current.TimedOut)
        {
            return true;
        }

        if (current.Hosts.Count > options.Established.MaxLinksPerPost)
        {
            return true;
        }

        var isNew = await ForumMemberTier.IsNewAsync(
            memberId, accountCreatedAt, now, options.NewMember, writes, forumTrustedAt, cancellationToken);
        if (!isNew)
        {
            return false;
        }

        return current.Hosts.Except(previous.Hosts, StringComparer.Ordinal).Any();
    }

    internal static bool ShouldHold(bool isNew, ForumLinkScan scan, ForumAntiSpamOptions options) =>
        options.NewMember.HoldMode != ForumHoldMode.Off
        && (scan.TimedOut || ShouldHold(isNew, scan.Hosts.Count, options));

    private static bool ShouldHold(bool isNew, int hostCount, ForumAntiSpamOptions options)
    {
        if (hostCount > options.Established.MaxLinksPerPost)
        {
            return true;
        }

        if (!isNew)
        {
            return false;
        }

        return options.NewMember.HoldMode switch
        {
            ForumHoldMode.Off => false,
            ForumHoldMode.All => true,
            _ => hostCount > options.NewMember.MaxLinksPerPost,
        };
    }
}
