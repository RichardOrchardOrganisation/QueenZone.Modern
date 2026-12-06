namespace QueenZone.Data;

internal static class ForumHoldDecisionEffects
{
    public static async Task ApplyAsync(
        ForumHoldDecisionResult decision,
        ForumHoldDecisionContext? context,
        Guid? authorMemberId,
        DateTime now,
        IMemberAccountRepository? members,
        IForumModerationLogRepository? logs,
        CancellationToken cancellationToken)
    {
        if (decision.Status == ForumHoldDecisionStatus.Success
            && context?.TrustMemberId is Guid trustId
            && members is not null)
        {
            await members.MarkForumTrustedAsync(trustId, now, cancellationToken);
        }

        if (context?.Log is { } log && logs is not null)
        {
            var keepAuthor = decision.Status is ForumHoldDecisionStatus.Success
                or ForumHoldDecisionStatus.AuthorSuspended;
            await logs.AppendAsync(
                log with
                {
                    TopicId = keepAuthor ? decision.TopicId : 0,
                    Result = decision.Status.ToString(),
                    AuthorMemberId = keepAuthor ? authorMemberId : null,
                },
                cancellationToken);
        }
    }
}
