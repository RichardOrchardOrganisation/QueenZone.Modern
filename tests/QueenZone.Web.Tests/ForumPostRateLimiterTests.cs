using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumPostRateLimiterTests
{
    [Fact]
    public async Task IsAllowedAsync_DeniesAttempt_WhenRateLimitProbeFails()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var limiter = new ForumPostRateLimiter(
            new ThrowingForumWriteRepository(),
            cache,
            TimeProvider.System,
            NullLogger<ForumPostRateLimiter>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ForumAntiSpamOptions()),
            new ForumPostIpCounter(TimeProvider.System));

        var allowed = await limiter.IsAllowedAsync(Guid.NewGuid());

        // Fail-closed: database outage must not open a spam window.
        Assert.False(allowed);
    }

    [Fact]
    public async Task Tier_probe_failure_denies_but_young_and_unknown_accounts_skip_approved_probe()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var repository = new ThrowingForumWriteRepository { FailRateProbe = false };
        var limiter = new ForumPostRateLimiter(repository, cache, TimeProvider.System,
            NullLogger<ForumPostRateLimiter>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ForumAntiSpamOptions()),
            new ForumPostIpCounter(TimeProvider.System));

        Assert.False(await limiter.IsAllowedAsync(Guid.NewGuid(), DateTime.UtcNow.AddDays(-8), ForumClientContext.Unknown));
        Assert.True(await limiter.IsAllowedAsync(Guid.NewGuid(), DateTime.UtcNow.AddDays(-1), ForumClientContext.Unknown));
        Assert.True(await limiter.IsAllowedAsync(Guid.NewGuid()));
    }

    private sealed class ThrowingForumWriteRepository : IForumWriteRepository
    {
        public bool FailRateProbe { get; init; } = true;

        public Task<ForumThreadCreateResult> CreateThreadAsync(
            NewForumThread thread,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CreatePostAsync(
            NewForumPost post,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForumEditablePost?> GetPostAsync(
            int postId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForumPostUpdateResult> UpdatePostAsync(
            int postId,
            Guid editorMemberId,
            string sanitisedBody,
            bool isAdmin,
            int editWindowMinutes,
            DateTimeOffset? expectedUpdatedAt = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForumWriteThread?> GetThreadAsync(
            int topicId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CountPostsByMemberSinceAsync(
            Guid memberId,
            DateTimeOffset since,
            CancellationToken cancellationToken = default) =>
            FailRateProbe ? throw new TimeoutException("Rate-limit probe timed out.") : Task.FromResult(0);

        public Task<int> CountApprovedPostsByMemberAsync(
            Guid memberId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task HideAuthorForumContentAsync(Guid? memberId, string displayName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UnhideAuthorForumContentAsync(Guid? memberId, string displayName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> EnsureCategoryAsync(
            string slug,
            string name,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
