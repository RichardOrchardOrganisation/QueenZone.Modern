using Microsoft.Extensions.Logging;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web;

public enum ForumModerationAction
{
    Approve,
    Reject,
    ApproveAndTrust,
    RejectAndSuspend,
}

public sealed record ForumModerationActionResult(
    ForumHoldDecisionStatus Status,
    int TopicId,
    bool IsTopicStarter,
    string Message,
    bool SuspendFailed = false);

public sealed record ForumModerationEffects(
    ForumPostWriteEffects WriteEffects,
    ICoreSitemapService CoreSitemapService);

public sealed partial class ForumModerationService(
    IForumHoldRepository holds,
    IMemberAccountRepository members,
    AdminMemberSuspendService suspendService,
    ForumModerationEffects effects,
    IForumWriteRepository forumWrites,
    TimeProvider timeProvider,
    ILogger<ForumModerationService> logger)
{
    public const int PageSize = 25;

    public static readonly TimeSpan AutoSuspendLookback = TimeSpan.FromDays(7);

    public const string RejectAndSuspendReason = "Rejected from the forum moderation queue.";

    public const string AuthorSuspendedMessage =
        "This author's account is suspended. Reject the post or reinstate the member before approving.";

    public const string AlreadyDecidedMessage =
        "This post was already decided by another moderator.";

    public const string StaleQueueMessage =
        "This post was edited after the queue loaded. Review it again.";

    public const string NotFoundMessage = "That held post was not found.";

    public const string ReinstateSuccessMessage =
        "Member reinstated. Held and rejected posts stay hidden.";

    public const string ReinstateNotFoundMessage =
        "That auto-suspension was not found.";

    public async Task<ForumModerationActionResult> ExecuteAsync(
        int postId,
        ForumModerationAction action,
        string actorEmail,
        DateTimeOffset? expectedUpdatedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var held = await holds.GetHeldAsync(postId, cancellationToken);
        var approve = action is ForumModerationAction.Approve or ForumModerationAction.ApproveAndTrust;
        var context = new ForumHoldDecisionContext(
            new NewForumModerationLog(
                postId, 0, action.ToString(), string.Empty, actorEmail, now, held?.AuthorMemberId),
            action == ForumModerationAction.ApproveAndTrust ? held?.AuthorMemberId : null,
            expectedUpdatedAt);
        var decision = approve
            ? await holds.ApproveAsync(postId, now, context, cancellationToken)
            : await holds.RejectAsync(postId, now, context, cancellationToken);

        var topicId = decision.TopicId;
        var suspendFailed = false;
        if (decision.Status == ForumHoldDecisionStatus.Success)
        {
            if (approve && held is not null)
            {
                await ApplyApprovedEffectsAsync(held, postId, decision.IsTopicStarter, now, cancellationToken);
            }
            else if (action == ForumModerationAction.RejectAndSuspend && held?.AuthorMemberId is Guid suspendedId)
            {
                suspendFailed = await TrySuspendAsync(suspendedId, actorEmail, now, cancellationToken);
            }
        }

        LogDecision(logger, action, decision.Status, postId, topicId, suspendFailed);
        ForumAntiSpamTelemetry.Moderated(action.ToString(), decision.Status.ToString());
        return new ForumModerationActionResult(
            decision.Status, topicId, decision.IsTopicStarter, MessageFor(decision.Status, action, suspendFailed),
            suspendFailed);
    }

    private async Task ApplyApprovedEffectsAsync(
        ForumHeldPost held, int postId, bool starter, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await effects.WriteEffects.UpsertThreadAsync(held.TopicId, held.TopicSubject, now, cancellationToken);
        effects.WriteEffects.InvalidateForumStatsCache();
        if (!starter && held.AuthorMemberId is Guid authorId)
        {
            await effects.WriteEffects.NotifyReplyAsync(
                held.TopicId, postId, authorId, held.TopicSubject, cancellationToken);
        }
    }

    private async Task<bool> TrySuspendAsync(
        Guid memberId, string actorEmail, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var account = await members.FindByIdAsync(memberId, cancellationToken);
        if (account?.IsSuspended == true)
        {
            return false;
        }

        var suspend = await suspendService.SuspendAsync(
            memberId, RejectAndSuspendReason, actorEmail, now.UtcDateTime, cancellationToken);
        var failed = suspend.Status is not AdminMemberSuspendStatus.Succeeded
            and not AdminMemberSuspendStatus.NotFound;
        if (failed)
        {
            Log.SuspendFailed(logger, memberId, suspend.Status.ToString());
        }

        return failed;
    }

    public Task<IReadOnlyList<MemberAccount>> ListRecentAutoSuspensionsAsync(
        CancellationToken cancellationToken = default)
    {
        var since = timeProvider.GetUtcNow() - AutoSuspendLookback;
        return members.ListAutoSuspendedSinceAsync(
            since, ForumPostWriteService.AutoModeratorEmail, cancellationToken);
    }

    public async Task<(bool Found, string Message)> ReinstateAutoSuspendAsync(
        Guid memberId, CancellationToken cancellationToken = default)
    {
        var since = timeProvider.GetUtcNow() - AutoSuspendLookback;
        var listed = await members.ListAutoSuspendedSinceAsync(
            since, ForumPostWriteService.AutoModeratorEmail, cancellationToken);
        if (listed.All(account => account.Id != memberId))
        {
            return (false, ReinstateNotFoundMessage);
        }

        var updated = await members.ReinstateAsync(memberId, cancellationToken);
        if (updated is null)
        {
            return (false, ReinstateNotFoundMessage);
        }

        await forumWrites.UnhideAuthorForumContentAsync(memberId, updated.DisplayName, cancellationToken);
        await effects.CoreSitemapService.InvalidateAsync(cancellationToken);
        ForumAntiSpamTelemetry.Moderated("Reinstate", "Success");
        return (true, ReinstateSuccessMessage);
    }

    private static string MessageFor(
        ForumHoldDecisionStatus status, ForumModerationAction action, bool suspendFailed) =>
        status switch
        {
            ForumHoldDecisionStatus.Success when action == ForumModerationAction.ApproveAndTrust =>
                "Post approved and the member is now trusted.",
            ForumHoldDecisionStatus.Success when action == ForumModerationAction.RejectAndSuspend && suspendFailed =>
                "Post rejected, but the member could not be suspended. Retry from the member page.",
            ForumHoldDecisionStatus.Success when action == ForumModerationAction.RejectAndSuspend =>
                "Post rejected and the member is suspended.",
            ForumHoldDecisionStatus.Success when action == ForumModerationAction.Reject =>
                "Post rejected. It stays hidden.",
            ForumHoldDecisionStatus.Success => "Post approved.",
            ForumHoldDecisionStatus.AuthorSuspended => AuthorSuspendedMessage,
            ForumHoldDecisionStatus.AlreadyRejected or ForumHoldDecisionStatus.NotHeld => AlreadyDecidedMessage,
            ForumHoldDecisionStatus.ConcurrencyConflict => StaleQueueMessage,
            _ => NotFoundMessage,
        };

    private static void LogDecision(
        ILogger logger,
        ForumModerationAction action,
        ForumHoldDecisionStatus status,
        int postId,
        int topicId,
        bool suspendFailed)
    {
        if (status == ForumHoldDecisionStatus.Success && !suspendFailed)
        {
            Log.Decided(logger, action.ToString(), postId, topicId);
            return;
        }

        if (status == ForumHoldDecisionStatus.AuthorSuspended)
        {
            Log.AuthorSuspended(logger, postId, topicId);
            return;
        }

        if (status is ForumHoldDecisionStatus.NotHeld
            or ForumHoldDecisionStatus.AlreadyRejected
            or ForumHoldDecisionStatus.ConcurrencyConflict)
        {
            Log.AlreadyDecided(logger, action.ToString(), status.ToString(), postId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 1201,
            EventName = "ForumModerationDecided",
            Level = LogLevel.Information,
            Message = "Forum moderation {Action} succeeded for post {PostId} in topic {TopicId}.")]
        public static partial void Decided(ILogger logger, string action, int postId, int topicId);

        [LoggerMessage(
            EventId = 1202,
            EventName = "ForumModerationAlreadyDecided",
            Level = LogLevel.Information,
            Message = "Forum moderation {Action} lost the claim for post {PostId} with {Status}.")]
        public static partial void AlreadyDecided(ILogger logger, string action, string status, int postId);

        [LoggerMessage(
            EventId = 1203,
            EventName = "ForumModerationAuthorSuspended",
            Level = LogLevel.Information,
            Message = "Forum moderation refused to approve post {PostId} in topic {TopicId} because the author is suspended.")]
        public static partial void AuthorSuspended(ILogger logger, int postId, int topicId);

        [LoggerMessage(
            EventId = 1204,
            EventName = "ForumModerationSuspendFailed",
            Level = LogLevel.Warning,
            Message = "Forum moderation rejected post but failed to suspend member {MemberId}: {Status}.")]
        public static partial void SuspendFailed(ILogger logger, Guid memberId, string status);
    }
}
