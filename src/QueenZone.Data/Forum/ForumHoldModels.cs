namespace QueenZone.Data;

public sealed record ForumHeldPost(
    int PostId, int TopicId, string TopicSubject, bool IsTopicStarter, string Body,
    Guid? AuthorMemberId, string AuthorDisplayName, DateTimeOffset HeldAt,
    DateTimeOffset? UpdatedAt = null);

public enum ForumHoldDecisionStatus
{
    Success,
    NotFound,
    NotHeld,
    AlreadyRejected,
    AuthorSuspended,
    ConcurrencyConflict,
}

public sealed record ForumHoldDecisionResult(
    ForumHoldDecisionStatus Status, int TopicId = 0, bool IsTopicStarter = false);

public sealed record ForumHoldDecisionContext(
    NewForumModerationLog? Log = null,
    Guid? TrustMemberId = null,
    DateTimeOffset? ExpectedUpdatedAt = null);

public interface IForumHoldRepository
{
    Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default);
    Task<int> CountHeldAsync(CancellationToken ct = default);
    Task<ForumHeldPost?> GetHeldAsync(int postId, CancellationToken ct = default);
    Task<ForumHoldDecisionResult> ApproveAsync(
        int postId,
        DateTimeOffset approvedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default);
    Task<ForumHoldDecisionResult> RejectAsync(
        int postId,
        DateTimeOffset rejectedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default);
}

public sealed record NewForumModerationLog(
    int PostId,
    int TopicId,
    string Action,
    string Result,
    string ActorEmail,
    DateTimeOffset OccurredAt,
    Guid? AuthorMemberId = null,
    string? Details = null);

public sealed record ForumModerationLogEntry(
    long Id,
    int PostId,
    int TopicId,
    string Action,
    string Result,
    string ActorEmail,
    DateTimeOffset OccurredAt,
    Guid? AuthorMemberId,
    string? Details);

public interface IForumModerationLogRepository
{
    Task AppendAsync(NewForumModerationLog entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ForumModerationLogEntry>> ListForPostAsync(
        int postId, CancellationToken cancellationToken = default);
}

public static class ForumModerationActions
{
    public const string Approve = "Approve";
    public const string Reject = "Reject";
    public const string ApproveAndTrust = "ApproveAndTrust";
    public const string RejectAndSuspend = "RejectAndSuspend";
}
