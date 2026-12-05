namespace QueenZone.Data;

public sealed class InMemoryForumHoldRepository(InMemoryForumWriteRepository store) : IForumHoldRepository
{
    public Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default)
    {
        lock (store.Sync)
        {
            return Task.FromResult<IReadOnlyList<ForumHeldPost>>(store.Posts
                .Where(post => post.HeldAt is not null && post.RejectedAt is null)
                .OrderBy(post => post.HeldAt).ThenBy(post => post.PostId)
                .Skip(Math.Max(0, skip)).Take(Math.Max(0, take))
                .Select(post => new ForumHeldPost(post.PostId, post.TopicId,
                    store.Threads.Single(thread => thread.TopicId == post.TopicId).Subject,
                    IsStarter(post), post.Body, post.MemberId, post.DisplayName, post.HeldAt!.Value))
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

    public Task<ForumHoldDecisionResult> ApproveAsync(int postId, DateTimeOffset approvedAt, CancellationToken ct = default) =>
        DecideAsync(postId, approvedAt, approve: true);

    public Task<ForumHoldDecisionResult> RejectAsync(int postId, DateTimeOffset rejectedAt, CancellationToken ct = default) =>
        DecideAsync(postId, rejectedAt, approve: false);

    private Task<ForumHoldDecisionResult> DecideAsync(int postId, DateTimeOffset now, bool approve)
    {
        lock (store.Sync)
        {
            var index = store.Posts.FindIndex(post => post.PostId == postId);
            if (index < 0)
            {
                return Task.FromResult(new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotFound));
            }

            var post = store.Posts[index];
            if (post.RejectedAt is not null || post.HeldAt is null)
            {
                return Task.FromResult(new ForumHoldDecisionResult(post.RejectedAt is not null
                    ? ForumHoldDecisionStatus.AlreadyRejected : ForumHoldDecisionStatus.NotHeld));
            }

            var starter = IsStarter(post);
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

            return Task.FromResult(new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, post.TopicId, starter));
        }
    }

    private bool IsStarter(InMemoryForumWritePost post) =>
        SampleForumData.CreateSeedPosts(post.TopicId).Count == 0
        && !store.Posts.Any(earlier => earlier.TopicId == post.TopicId && earlier.PostId < post.PostId);
}
