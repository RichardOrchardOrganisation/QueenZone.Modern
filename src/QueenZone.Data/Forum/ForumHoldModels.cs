namespace QueenZone.Data;

public sealed record ForumHeldPost(
    int PostId, int TopicId, string TopicSubject, bool IsTopicStarter, string Body,
    Guid? AuthorMemberId, string AuthorDisplayName, DateTimeOffset HeldAt);

public enum ForumHoldDecisionStatus
{
    Success,
    NotFound,
    NotHeld,
    AlreadyRejected,
}

public sealed record ForumHoldDecisionResult(
    ForumHoldDecisionStatus Status, int TopicId = 0, bool IsTopicStarter = false);

public interface IForumHoldRepository
{
    Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default);
    Task<int> CountHeldAsync(CancellationToken ct = default);
    Task<ForumHoldDecisionResult> ApproveAsync(int postId, DateTimeOffset approvedAt, CancellationToken ct = default);
    Task<ForumHoldDecisionResult> RejectAsync(int postId, DateTimeOffset rejectedAt, CancellationToken ct = default);
}
