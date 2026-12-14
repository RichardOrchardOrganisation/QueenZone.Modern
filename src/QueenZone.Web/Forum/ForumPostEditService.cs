using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;

namespace QueenZone.Web;

public sealed record ForumPostEditActor(Guid MemberId, bool IsAdmin);

public sealed record ForumPostEditResult(
    ForumPostUpdateStatus Status,
    string SanitizedBody,
    int TopicId = 0,
    string TopicSubject = "",
    int PositionInThread = 1);

public sealed record ForumEditHoldServices(
    IForumHoldRepository Holds,
    ForumHoldEvaluator HoldEvaluator);

public sealed class ForumPostEditService(
    IForumWriteRepository forumWriteRepository,
    UgcHtml ugcHtml,
    ForumPostWriteEffects writeEffects,
    IOptions<ForumOptions> forumOptions,
    IMemberAccountRepository members,
    ForumEditHoldServices holdServices,
    TimeProvider timeProvider)
{
    public async Task<ForumPostEditResult> EditAsync(
        int topicId,
        int postId,
        ForumPostEditActor actor,
        string? body,
        DateTimeOffset? expectedUpdatedAt,
        CancellationToken cancellationToken,
        ForumClientContext? client = null)
    {
        _ = client;
        var sanitizedBody = ugcHtml.Sanitize(body ?? string.Empty);
        if (string.IsNullOrWhiteSpace(sanitizedBody))
        {
            return new(ForumPostUpdateStatus.ValidationFailed, sanitizedBody);
        }

        var post = await forumWriteRepository.GetPostAsync(postId, cancellationToken);
        if (post is null || post.TopicId != topicId)
        {
            return new(ForumPostUpdateStatus.NotFound, sanitizedBody);
        }

        var alreadyHeld = await holdServices.Holds.GetHeldAsync(post.PostId, cancellationToken) is not null;
        if (alreadyHeld && expectedUpdatedAt is null)
        {
            return new(
                ForumPostUpdateStatus.ConcurrencyConflict, sanitizedBody, post.TopicId, post.TopicSubject, post.PositionInThread);
        }

        if (await ShouldRejectLinkEditAsync(post, actor, sanitizedBody, alreadyHeld, cancellationToken))
        {
            return new(ForumPostUpdateStatus.LinksNotAllowed, sanitizedBody, post.TopicId, post.TopicSubject, post.PositionInThread);
        }

        var result = await forumWriteRepository.UpdatePostAsync(
            postId, actor.MemberId, sanitizedBody, actor.IsAdmin,
            forumOptions.Value.PostEditWindowMinutes, expectedUpdatedAt, cancellationToken);
        if (result.Status == ForumPostUpdateStatus.Success)
        {
            writeEffects.InvalidateForumStatsCache();
        }

        return new(result.Status, sanitizedBody, post.TopicId, post.TopicSubject, post.PositionInThread);
    }

    private async Task<bool> ShouldRejectLinkEditAsync(
        ForumEditablePost post,
        ForumPostEditActor actor,
        string sanitizedBody,
        bool alreadyHeld,
        CancellationToken cancellationToken)
    {
        var account = await members.FindByIdAsync(actor.MemberId, cancellationToken);
        return await holdServices.HoldEvaluator.ShouldRejectEditAsync(
            new ForumMemberContext(actor.MemberId, account?.CreatedAt, account?.ForumTrustedAt),
            post.Body,
            sanitizedBody,
            actor.IsAdmin,
            alreadyHeld,
            timeProvider.GetUtcNow(),
            cancellationToken);
    }
}
