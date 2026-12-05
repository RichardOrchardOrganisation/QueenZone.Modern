using System.Data;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed class EfForumHoldRepository(QueenZoneDbContext dbContext) : IForumHoldRepository
{
    private IQueryable<ModernForumPostEntity> HeldPosts =>
        dbContext.ModernForumPosts.AsNoTracking().Where(post => post.HeldAt != null && post.RejectedAt == null);

    public async Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default) =>
        take <= 0 ? [] : await HeldPosts.OrderBy(post => post.HeldAt).ThenBy(post => post.Id)
            .Skip(Math.Max(0, skip)).Take(take)
            .Select(post => new ForumHeldPost(
                post.LegacyPostId, post.LegacyThreadTopicId, post.Thread!.Title,
                !dbContext.ModernForumPosts.Any(earlier => earlier.ThreadId == post.ThreadId
                    && earlier.LegacyPostId < post.LegacyPostId), post.BodyHtml, post.AuthorMemberId,
                post.AuthorDisplayName, LegacyDateTime.ToOffset(post.HeldAt)))
            .ToListAsync(ct);

    public Task<int> CountHeldAsync(CancellationToken ct = default) => HeldPosts.CountAsync(ct);

    public Task<ForumHoldDecisionResult> ApproveAsync(
        int postId, DateTimeOffset approvedAt, CancellationToken ct = default) =>
        DecideAsync(postId, approvedAt.UtcDateTime, approve: true, ct);

    public Task<ForumHoldDecisionResult> RejectAsync(
        int postId, DateTimeOffset rejectedAt, CancellationToken ct = default) =>
        DecideAsync(postId, rejectedAt.UtcDateTime, approve: false, ct);

    private async Task<ForumHoldDecisionResult> DecideAsync(int postId, DateTime now, bool approve, CancellationToken ct)
    {
        try
        {
            return await QueenZoneDbTransactions.ExecuteAsync(dbContext, IsolationLevel.ReadCommitted,
                innerCt => ClaimAndDecideAsync(postId, now, approve, innerCt), ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotHeld);
        }
    }

    private async Task<ForumHoldDecisionResult> ClaimAndDecideAsync(
        int postId, DateTime now, bool approve, CancellationToken ct)
    {
        var claim = dbContext.ModernForumPosts.Where(post =>
            post.LegacyPostId == postId && post.HeldAt != null && post.RejectedAt == null);
        var affected = approve
            ? await claim.ExecuteUpdateAsync(setters => setters
                .SetProperty(post => post.IsHidden, false)
                .SetProperty(post => post.HeldAt, (DateTime?)null)
                .SetProperty(post => post.UpdatedAt, now), ct)
            : await claim.ExecuteUpdateAsync(setters => setters
                .SetProperty(post => post.RejectedAt, now)
                .SetProperty(post => post.UpdatedAt, now), ct);
        if (affected != 1)
        {
            var existing = await dbContext.ModernForumPosts.AsNoTracking()
                .SingleOrDefaultAsync(post => post.LegacyPostId == postId, ct);
            return new ForumHoldDecisionResult(existing is null ? ForumHoldDecisionStatus.NotFound
                : existing.RejectedAt is not null ? ForumHoldDecisionStatus.AlreadyRejected
                : ForumHoldDecisionStatus.NotHeld);
        }

        var post = await dbContext.ModernForumPosts.Include(item => item.Thread!)
            .ThenInclude(thread => thread.Category)
            .SingleAsync(item => item.LegacyPostId == postId, ct);
        // Set-based claims bypass tracking. Refresh even entities loaded by an earlier caller.
        await dbContext.Entry(post).ReloadAsync(ct);
        await dbContext.Entry(post.Thread!).ReloadAsync(ct);
        if (post.Thread!.Category is { } category)
        {
            await dbContext.Entry(category).ReloadAsync(ct);
        }

        // Post order is immutable and independent of hold state.
        var starter = !await dbContext.ModernForumPosts.AnyAsync(earlier =>
            earlier.ThreadId == post.ThreadId && earlier.LegacyPostId < post.LegacyPostId, ct);
        if (approve)
        {
            await ApprovePostAsync(post, starter, now, ct);
        }
        else if (starter)
        {
            post.Thread.RejectedAt = now;
            await dbContext.SaveChangesAsync(ct);
        }

        return new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, post.LegacyThreadTopicId, starter);
    }

    private async Task ApprovePostAsync(ModernForumPostEntity post, bool starter, DateTime now, CancellationToken ct)
    {
        var thread = post.Thread!;
        if (starter)
        {
            thread.IsHidden = false;
            thread.HeldAt = null;
        }
        else
        {
            thread.ReplyCount += 1;
        }

        thread.LastActivityAt = thread.UpdatedAt = now;
        if (thread.Category is { } category)
        {
            category.LegacyPostCount += 1;
            category.LastActivityAt = category.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(ct);
        var stats = new EfForumReadStatsWriter(dbContext);
        if (starter)
        {
            await stats.ApplyCreateThreadStatsAsync(thread, now, ct);
        }
        else
        {
            await stats.ApplyCreatePostStatsAsync(thread.Id, thread.LegacyTopicId, now, ct);
        }
    }
}
