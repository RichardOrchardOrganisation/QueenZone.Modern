namespace QueenZone.Data;

public sealed class InMemoryForumHoldRepository(
    InMemoryForumWriteRepository store,
    IMemberAccountRepository? members = null,
    IForumModerationLogRepository? logs = null) : IForumHoldRepository
{
    public Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default)
    {
        lock (store.Sync)
        {
            return Task.FromResult<IReadOnlyList<ForumHeldPost>>(store.Posts
                .Where(post => post.HeldAt is not null && post.RejectedAt is null)
                .OrderBy(post => post.HeldAt).ThenBy(post => post.PostId)
                .Skip(Math.Max(0, skip)).Take(Math.Max(0, take))
                .Select(ToHeld)
                .ToList());
        }
    }

    public Task<int> CountHeldAsync(CancellationToken ct = default)
    {
        lock (store.Sync)
        {
            return Task.FromResult(store.Posts.Count(post => post.HeldAt is not null && post.RejectedAt is null));
        }
    }

    public Task<ForumHeldPost?> GetHeldAsync(int postId, CancellationToken ct = default)
    {
        lock (store.Sync)
        {
            var post = store.Posts.SingleOrDefault(item =>
                item.PostId == postId && item.HeldAt is not null && item.RejectedAt is null);
            return Task.FromResult(post is null ? null : ToHeld(post));
        }
    }

    public Task<ForumHoldDecisionResult> ApproveAsync(
        int postId,
        DateTimeOffset approvedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default) =>
        DecideAsync(postId, approvedAt, approve: true, context, ct);

    public Task<ForumHoldDecisionResult> RejectAsync(
        int postId,
        DateTimeOffset rejectedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default) =>
        DecideAsync(postId, rejectedAt, approve: false, context, ct);

    private async Task<ForumHoldDecisionResult> DecideAsync(
        int postId, DateTimeOffset now, bool approve, ForumHoldDecisionContext? context, CancellationToken ct)
    {
        ForumHoldDecisionResult decision;
        Guid? authorId;
        lock (store.Sync)
        {
            if (!TryReadPending(postId, out var post, out var starter, out var unread))
            {
                decision = unread;
                authorId = post?.MemberId;
            }
            else if (approve && AuthorIsSuspended(post.MemberId))
            {
                decision = new ForumHoldDecisionResult(
                    ForumHoldDecisionStatus.AuthorSuspended, post.TopicId, starter);
                authorId = post.MemberId;
            }
            else
            {
                var index = store.Posts.FindIndex(item => item.PostId == postId);
                var threadIndex = store.Threads.FindIndex(thread => thread.TopicId == post.TopicId);
                var thread = store.Threads[threadIndex];
                store.Posts[index] = approve
                    ? post with { IsHidden = false, HeldAt = null, UpdatedAt = now }
                    : post with { RejectedAt = now, UpdatedAt = now };
                if (approve)
                {
                    store.Threads[threadIndex] = thread with
                    {
                        IsHidden = starter ? false : thread.IsHidden,
                        HeldAt = starter ? null : thread.HeldAt,
                        LastPostAt = now,
                        PostCount = thread.PostCount + 1,
                    };
                }
                else if (starter)
                {
                    store.Threads[threadIndex] = thread with { RejectedAt = now };
                }

                decision = new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, post.TopicId, starter);
                authorId = post.MemberId;
            }
        }

        await ApplySideEffectsAsync(decision, context, authorId, now.UtcDateTime, ct);
        return decision;
    }

    private async Task ApplySideEffectsAsync(
        ForumHoldDecisionResult decision,
        ForumHoldDecisionContext? context,
        Guid? authorMemberId,
        DateTime now,
        CancellationToken ct)
    {
        if (decision.Status == ForumHoldDecisionStatus.Success
            && context?.TrustMemberId is Guid trustId
            && members is not null)
        {
            await members.MarkForumTrustedAsync(trustId, now, ct);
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
                ct);
        }
    }

    private bool TryReadPending(
        int postId, out InMemoryForumWritePost post, out bool starter, out ForumHoldDecisionResult unread)
    {
        var index = store.Posts.FindIndex(item => item.PostId == postId);
        if (index < 0)
        {
            post = null!;
            starter = false;
            unread = new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotFound);
            return false;
        }

        post = store.Posts[index];
        if (post.RejectedAt is not null || post.HeldAt is null)
        {
            starter = false;
            unread = new ForumHoldDecisionResult(post.RejectedAt is not null
                ? ForumHoldDecisionStatus.AlreadyRejected : ForumHoldDecisionStatus.NotHeld);
            return false;
        }

        starter = IsStarter(post);
        unread = new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success);
        return true;
    }

    private ForumHeldPost ToHeld(InMemoryForumWritePost post) =>
        new(post.PostId, post.TopicId,
            store.Threads.Single(thread => thread.TopicId == post.TopicId).Subject,
            IsStarter(post), post.Body, post.MemberId, post.DisplayName, post.HeldAt!.Value);

    private bool IsStarter(InMemoryForumWritePost post) =>
        SampleForumData.CreateSeedPosts(post.TopicId).Count == 0
        && !store.Posts.Any(earlier => earlier.TopicId == post.TopicId && earlier.PostId < post.PostId);

    private bool AuthorIsSuspended(Guid authorId)
    {
        if (members is null)
        {
            return false;
        }

        var account = members.FindByIdAsync(authorId).GetAwaiter().GetResult();
        return account?.IsSuspended == true;
    }
}
