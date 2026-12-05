using QueenZone.Data;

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

public sealed class ForumModerationService(
    IForumHoldRepository holds,
    IForumModerationLogRepository logs,
    IMemberAccountRepository members,
    AdminMemberSuspendService suspendService,
    TimeProvider timeProvider)
{
    public const int PageSize = 25;

    public const string RejectAndSuspendReason = "Rejected from the forum moderation queue.";

    public const string AuthorSuspendedMessage =
        "This author's account is suspended. Reject the post or reinstate the member before approving.";

    public const string AlreadyDecidedMessage =
        "This post was already decided by another moderator.";

    public const string NotFoundMessage = "That held post was not found.";

    public async Task<ForumModerationActionResult> ExecuteAsync(
        int postId,
        ForumModerationAction action,
        string actorEmail,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var held = await holds.GetHeldAsync(postId, cancellationToken);
        var approve = action is ForumModerationAction.Approve or ForumModerationAction.ApproveAndTrust;
        var decision = approve
            ? await holds.ApproveAsync(postId, now, cancellationToken)
            : await holds.RejectAsync(postId, now, cancellationToken);

        var topicId = decision.TopicId != 0 ? decision.TopicId : held?.TopicId ?? 0;
        var authorMemberId = held?.AuthorMemberId;
        var suspendFailed = false;
        if (decision.Status == ForumHoldDecisionStatus.Success)
        {
            if (action == ForumModerationAction.ApproveAndTrust && authorMemberId is Guid trustedId)
            {
                await members.MarkForumTrustedAsync(trustedId, now.UtcDateTime, cancellationToken);
            }
            else if (action == ForumModerationAction.RejectAndSuspend && authorMemberId is Guid suspendedId)
            {
                var suspend = await suspendService.SuspendAsync(
                    suspendedId, RejectAndSuspendReason, actorEmail, now.UtcDateTime, cancellationToken);
                suspendFailed = suspend.Status is not AdminMemberSuspendStatus.Succeeded
                    and not AdminMemberSuspendStatus.NotFound;
            }
        }

        await AppendLogAsync(
            postId, topicId, action, decision.Status, actorEmail, now, authorMemberId, cancellationToken);
        return new ForumModerationActionResult(
            decision.Status, topicId, decision.IsTopicStarter, MessageFor(decision.Status, action, suspendFailed),
            suspendFailed);
    }

    private async Task AppendLogAsync(
        int postId,
        int topicId,
        ForumModerationAction action,
        ForumHoldDecisionStatus result,
        string actorEmail,
        DateTimeOffset now,
        Guid? authorMemberId,
        CancellationToken cancellationToken)
    {
        await logs.AppendAsync(
            new NewForumModerationLog(
                postId,
                topicId,
                action.ToString(),
                result.ToString(),
                actorEmail,
                now,
                authorMemberId),
            cancellationToken);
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
            _ => NotFoundMessage,
        };
}
