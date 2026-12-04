using System.Data;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed class EfForumHoldRepository(QueenZoneDbContext dbContext) : IForumHoldRepository
{
    private IQueryable<ModernForumPostEntity> HeldPosts =>
        dbContext.ModernForumPosts.AsNoTracking().Where(post => post.HeldAt != null && post.RejectedAt == null);

    public async Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default) =>
        await HeldPosts.OrderBy(post => post.HeldAt).ThenBy(post => post.Id)
            .Skip(skip).Take(take)
            .Select(post => new ForumHeldPost(
                post.LegacyPostId, post.LegacyThreadTopicId, post.Thread!.Title,
                post.Thread.HeldAt != null, post.BodyHtml, post.AuthorMemberId,
                post.AuthorDisplayName, LegacyDateTime.ToOffset(post.HeldAt)))
            .ToListAsync(ct);

    public Task<int> CountHeldAsync(CancellationToken ct = default) => HeldPosts.CountAsync(ct);

    public Task<ForumHoldDecisionResult> ApproveAsync(
        int postId, DateTimeOffset approvedAt, CancellationToken ct = default) =>
        DecideAsync(postId, approvedAt.UtcDateTime, approve: true, ct);

    public Task<ForumHoldDecisionResult> RejectAsync(
        int postId, DateTimeOffset rejectedAt, CancellationToken ct = default) =>
        DecideAsync(postId, rejectedAt.UtcDateTime, approve: false, ct);

    private Task<ForumHoldDecisionResult> DecideAsync(int postId, DateTime now, bool approve, CancellationToken ct) =>
        QueenZoneDbTransactions.ExecuteAsync(dbContext, IsolationLevel.ReadCommitted, async innerCt =>
        {
            var post = await dbContext.ModernForumPosts.Include(item => item.Thread!)
                .ThenInclude(thread => thread.Category)
                .SingleOrDefaultAsync(item => item.LegacyPostId == postId, innerCt);
            if (post?.Thread is null)
            {
                return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotFound);
            }

            if (post.HeldAt is null || post.RejectedAt is not null)
            {
                return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotHeld);
            }

            var starter = post.Thread.HeldAt is not null;
            if (approve)
            {
                await ApprovePostAsync(post, starter, now, innerCt);
            }
            else
            {
                post.RejectedAt = now;
                if (starter)
                {
                    post.Thread.RejectedAt = now;
                }

                await dbContext.SaveChangesAsync(innerCt);
            }

            return new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, post.LegacyThreadTopicId, starter);
        }, ct);

    private async Task ApprovePostAsync(ModernForumPostEntity post, bool starter, DateTime now, CancellationToken ct)
    {
        var thread = post.Thread!;
        post.IsHidden = false;
        post.HeldAt = null;
        post.UpdatedAt = now;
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
