using System.Data;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed class EfForumHoldRepository : IForumHoldRepository
{
    private readonly QueenZoneDbContext dbContext;
    private readonly IForumHoldStatsWriter stats;
    private readonly IForumModerationLogRepository? logs;
    private readonly IMemberAccountRepository? members;

    public EfForumHoldRepository(QueenZoneDbContext dbContext)
        : this(dbContext, new EfForumReadStatsWriter(dbContext), new EfForumModerationLogRepository(dbContext), null)
    {
    }

    public EfForumHoldRepository(
        QueenZoneDbContext dbContext,
        IForumModerationLogRepository logs,
        IMemberAccountRepository members)
        : this(dbContext, new EfForumReadStatsWriter(dbContext), logs, members)
    {
    }

    internal EfForumHoldRepository(
        QueenZoneDbContext dbContext,
        IForumHoldStatsWriter stats,
        IForumModerationLogRepository? logs = null,
        IMemberAccountRepository? members = null)
    {
        this.dbContext = dbContext;
        this.stats = stats;
        this.logs = logs;
        this.members = members;
    }

    private IQueryable<ModernForumPostEntity> HeldPosts =>
        dbContext.ModernForumPosts.AsNoTracking().Where(post => post.HeldAt != null && post.RejectedAt == null);

    public async Task<IReadOnlyList<ForumHeldPost>> ListHeldAsync(int skip, int take, CancellationToken ct = default) =>
        take <= 0 ? [] : await ProjectHeld(HeldPosts.OrderBy(post => post.HeldAt).ThenBy(post => post.Id)
            .Skip(Math.Max(0, skip)).Take(take)).ToListAsync(ct);

    public Task<int> CountHeldAsync(CancellationToken ct = default) => HeldPosts.CountAsync(ct);

    public async Task<ForumHeldPost?> GetHeldAsync(int postId, CancellationToken ct = default) =>
        await ProjectHeld(HeldPosts.Where(post => post.LegacyPostId == postId)).SingleOrDefaultAsync(ct);

    public Task<ForumHoldDecisionResult> ApproveAsync(
        int postId,
        DateTimeOffset approvedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default) =>
        DecideAsync(postId, approvedAt.UtcDateTime, approve: true, context, ct);

    public Task<ForumHoldDecisionResult> RejectAsync(
        int postId,
        DateTimeOffset rejectedAt,
        ForumHoldDecisionContext? context = null,
        CancellationToken ct = default) =>
        DecideAsync(postId, rejectedAt.UtcDateTime, approve: false, context, ct);

    private IQueryable<ForumHeldPost> ProjectHeld(IQueryable<ModernForumPostEntity> posts) =>
        posts.Select(post => new ForumHeldPost(
            post.LegacyPostId, post.LegacyThreadTopicId, post.Thread!.Title,
            !dbContext.ModernForumPosts.Any(earlier => earlier.ThreadId == post.ThreadId
                && earlier.LegacyPostId < post.LegacyPostId), post.BodyHtml, post.AuthorMemberId,
            post.AuthorDisplayName, LegacyDateTime.ToOffset(post.HeldAt),
            LegacyDateTime.ToOffset(post.UpdatedAt)));

    private async Task<ForumHoldDecisionResult> DecideAsync(
        int postId, DateTime now, bool approve, ForumHoldDecisionContext? context, CancellationToken ct)
    {
        try
        {
            return await QueenZoneDbTransactions.ExecuteAsync(dbContext, IsolationLevel.ReadCommitted,
                innerCt => ClaimAndDecideAsync(postId, now, approve, context, innerCt), ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotHeld);
        }
    }

    private async Task<ForumHoldDecisionResult> ClaimAndDecideAsync(
        int postId, DateTime now, bool approve, ForumHoldDecisionContext? context, CancellationToken ct)
    {
        var existing = await dbContext.ModernForumPosts.AsNoTracking()
            .SingleOrDefaultAsync(post => post.LegacyPostId == postId, ct);
        if (existing is null)
        {
            return await CompleteAsync(
                new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotFound), context, null, now, ct);
        }

        if (existing.RejectedAt is not null)
        {
            return await CompleteAsync(
                new ForumHoldDecisionResult(ForumHoldDecisionStatus.AlreadyRejected), context, existing.AuthorMemberId, now, ct);
        }

        if (existing.HeldAt is null)
        {
            return await CompleteAsync(
                new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotHeld), context, existing.AuthorMemberId, now, ct);
        }

        var starter = !await dbContext.ModernForumPosts.AnyAsync(earlier =>
            earlier.ThreadId == existing.ThreadId && earlier.LegacyPostId < existing.LegacyPostId, ct);
        IQueryable<ModernForumPostEntity> claim = dbContext.ModernForumPosts.Where(post =>
            post.LegacyPostId == postId && post.HeldAt != null && post.RejectedAt == null
            && (!approve || post.AuthorMemberId == null
                || !dbContext.MemberAccounts.Any(account => account.Id == post.AuthorMemberId && account.IsSuspended)));
        if (context?.ExpectedUpdatedAt is DateTimeOffset expected)
        {
            var expectedUtc = expected.UtcDateTime;
            claim = claim.Where(post => post.UpdatedAt == expectedUtc);
        }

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
            return await CompleteAsync(
                await ReadFailedClaimAsync(postId, approve, starter, context, ct), context, existing.AuthorMemberId, now, ct);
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

        if (approve)
        {
            await ApprovePostAsync(post, starter, now, ct);
        }
        else if (starter)
        {
            post.Thread.RejectedAt = now;
            await dbContext.SaveChangesAsync(ct);
        }

        var success = new ForumHoldDecisionResult(
            ForumHoldDecisionStatus.Success, post.LegacyThreadTopicId, starter);
        await CompleteAsync(success, context, post.AuthorMemberId, now, ct);
        if (approve)
        {
            await ApplyApprovedStatsAsync(post, starter, now, ct);
        }

        return success;
    }

    private async Task<ForumHoldDecisionResult> ReadFailedClaimAsync(
        int postId, bool approve, bool starter, ForumHoldDecisionContext? context, CancellationToken ct)
    {
        var current = await dbContext.ModernForumPosts.AsNoTracking()
            .SingleOrDefaultAsync(post => post.LegacyPostId == postId, ct);
        if (current is null)
        {
            return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotFound);
        }

        if (current.RejectedAt is not null)
        {
            return new ForumHoldDecisionResult(ForumHoldDecisionStatus.AlreadyRejected);
        }

        if (current.HeldAt is not null
            && context?.ExpectedUpdatedAt is DateTimeOffset expected
            && LegacyDateTime.ToOffset(current.UpdatedAt) != expected)
        {
            return new ForumHoldDecisionResult(
                ForumHoldDecisionStatus.ConcurrencyConflict, current.LegacyThreadTopicId, starter);
        }

        if (approve && current.AuthorMemberId is Guid authorId
            && await dbContext.MemberAccounts.AsNoTracking()
                .AnyAsync(account => account.Id == authorId && account.IsSuspended, ct))
        {
            return new ForumHoldDecisionResult(
                ForumHoldDecisionStatus.AuthorSuspended, current.LegacyThreadTopicId, starter);
        }

        return new ForumHoldDecisionResult(ForumHoldDecisionStatus.NotHeld);
    }

    private async Task<ForumHoldDecisionResult> CompleteAsync(
        ForumHoldDecisionResult decision,
        ForumHoldDecisionContext? context,
        Guid? authorMemberId,
        DateTime now,
        CancellationToken ct)
    {
        await ForumHoldDecisionEffects.ApplyAsync(
            decision, context, authorMemberId, now, members, logs, ct);
        return decision;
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
    }

    private Task ApplyApprovedStatsAsync(
        ModernForumPostEntity post, bool starter, DateTime now, CancellationToken ct) =>
        starter
            ? stats.ApplyCreateThreadStatsAsync(post.Thread!, now, ct)
            : stats.ApplyCreatePostStatsAsync(post.Thread!.Id, post.Thread.LegacyTopicId, now, ct);
}
