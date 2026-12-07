using System.Collections.Frozen;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed class EfForumWriteRepository(QueenZoneDbContext dbContext) : IForumWriteRepository
{
    private const int BodyHtmlMaxLength = 8000;
    internal const string TopicIdSequence = "ForumLegacyTopicIdSeq";
    internal const string PostIdSequence = "ForumLegacyPostIdSeq";
    internal const string LegacyForumIdUniqueConstraintName = EfForumCategoryWriter.LegacyForumIdUniqueConstraintName;

    private static readonly FrozenSet<string> KnownLegacyIdSequences =
        FrozenSet.ToFrozenSet([TopicIdSequence, PostIdSequence], StringComparer.Ordinal);

    public Task<ForumThreadCreateResult> CreateThreadAsync(NewForumThread thread, CancellationToken cancellationToken = default)
    {
        // Explicit transactions under EnableRetryOnFailure must run inside the execution strategy
        // so Azure SQL transient failures can retry the whole unit of work (see QueenZoneSqlServerOptions).
        // Join an ambient idempotency transaction when present so the receipt commits with the thread.
        return QueenZoneDbTransactions.ExecuteAsync(
            dbContext,
            IsolationLevel.ReadCommitted,
            async innerCt =>
        {
            var now = ToUtcDateTime(thread.CreatedAt);

            var category = await dbContext.ModernForumCategories
                .SingleOrDefaultAsync(item => item.LegacyForumId == thread.CategoryId && !item.IsSynthetic, innerCt);
            if (category is null)
            {
                throw new InvalidOperationException("Forum category not found.");
            }

            var topicId = await AllocateNextTopicIdAsync(innerCt);
            var postId = await AllocateNextPostIdAsync(innerCt);

            var forumThread = CreateThreadEntity(thread, category, topicId, now);
            var firstPost = CreateStarterPostEntity(thread, forumThread, postId, now);

            dbContext.ModernForumThreads.Add(forumThread);
            dbContext.ModernForumPosts.Add(firstPost);

            if (thread.Poll is not null)
            {
                var poll = EfForumPollRepository.BuildPollEntity(
                    forumThread,
                    thread.Poll with { CreatedByMemberId = thread.AuthorMemberId },
                    thread.CreatedAt);
                dbContext.ForumPolls.Add(poll);
            }

            if (!thread.Held)
            {
                category.LegacyPostCount += 1;
                category.LastActivityAt = now;
                category.UpdatedAt = now;
            }

            await dbContext.SaveChangesAsync(innerCt);

            if (!thread.Held)
            {
                await new EfForumReadStatsWriter(dbContext).ApplyCreateThreadStatsAsync(forumThread, now, innerCt);
            }
            return new ForumThreadCreateResult(topicId, postId);
        },
            cancellationToken);
    }

    private static ModernForumThreadEntity CreateThreadEntity(
        NewForumThread thread, ModernForumCategoryEntity category, int topicId, DateTime now)
    {
        return new ModernForumThreadEntity
        {
            LegacyTopicId = topicId,
            LegacyForumId = category.LegacyForumId,
            CategoryId = category.Id,
            Title = thread.Subject.Trim(),
            StartedByDisplayName = thread.AuthorDisplayName.Trim(),
            StartedAt = now,
            LastActivityAt = now,
            ReplyCount = 0,
            IsSticky = false,
            IsLegacyTopicStarter = true,
            LegacyDiscography = 0,
            StartedByUserValidated = true,
            StarterAttachCount = 0,
            ImportedAt = now,
            UpdatedAt = now,
            IsHidden = thread.Held,
            HeldAt = thread.Held ? now : null,
        };
    }

    private static ModernForumPostEntity CreateStarterPostEntity(
        NewForumThread thread, ModernForumThreadEntity forumThread, int postId, DateTime now)
    {
        return new ModernForumPostEntity
        {
            LegacyPostId = postId,
            LegacyThreadTopicId = forumThread.LegacyTopicId,
            Thread = forumThread,
            LegacyForumId = forumThread.LegacyForumId,
            AuthorMemberId = thread.AuthorMemberId,
            AuthorDisplayName = thread.AuthorDisplayName.Trim(),
            BodyHtml = TruncateBody(thread.Body),
            PostedAt = now,
            LegacyDiscography = 0,
            AuthorUserValidated = true,
            AttachCount = 0,
            EditCount = 0,
            ImportedAt = now,
            UpdatedAt = now,
            IsHidden = thread.Held,
            HeldAt = thread.Held ? now : null,
        };
    }

    public Task<int> CreatePostAsync(NewForumPost post, CancellationToken cancellationToken = default)
    {
        return QueenZoneDbTransactions.ExecuteAsync(
            dbContext,
            IsolationLevel.ReadCommitted,
            async innerCt =>
        {
            var now = ToUtcDateTime(post.CreatedAt);

            var thread = await dbContext.ModernForumThreads
                .Include(item => item.Category)
                .SingleOrDefaultAsync(item => item.LegacyTopicId == post.TopicId, innerCt);
            if (thread is null)
            {
                throw new InvalidOperationException("Forum thread not found.");
            }

            var postId = await AllocateNextPostIdAsync(innerCt);
            dbContext.ModernForumPosts.Add(new ModernForumPostEntity
            {
                LegacyPostId = postId,
                LegacyThreadTopicId = thread.LegacyTopicId,
                ThreadId = thread.Id,
                LegacyForumId = thread.LegacyForumId,
                AuthorMemberId = post.AuthorMemberId,
                AuthorDisplayName = post.AuthorDisplayName.Trim(),
                BodyHtml = TruncateBody(post.Body),
                PostedAt = now,
                LegacyDiscography = thread.LegacyDiscography,
                AuthorUserValidated = true,
                AttachCount = 0,
                EditCount = 0,
                ImportedAt = now,
                UpdatedAt = now,
                IsHidden = post.Held,
                HeldAt = post.Held ? now : null,
            });

            if (!post.Held)
            {
                thread.ReplyCount += 1;
                thread.LastActivityAt = now;
                thread.UpdatedAt = now;
                if (thread.Category is not null)
                {
                    thread.Category.LegacyPostCount += 1;
                    thread.Category.LastActivityAt = now;
                    thread.Category.UpdatedAt = now;
                }
            }

            await dbContext.SaveChangesAsync(innerCt);
            if (!post.Held)
            {
                await new EfForumReadStatsWriter(dbContext).ApplyCreatePostStatsAsync(thread.Id, thread.LegacyTopicId, now, innerCt);
            }
            return postId;
        },
            cancellationToken);
    }

    public async Task<ForumEditablePost?> GetPostAsync(int postId, CancellationToken cancellationToken = default)
    {
        var row = await dbContext.ModernForumPosts
            .AsNoTracking()
            .Where(post => post.LegacyPostId == postId)
            .Select(post => new
            {
                post.LegacyPostId,
                post.ThreadId,
                post.LegacyThreadTopicId,
                TopicSubject = post.Thread!.Title,
                post.BodyHtml,
                post.AuthorMemberId,
                post.AuthorDisplayName,
                post.PostedAt,
                post.EditedAt,
                post.EditCount,
                post.UpdatedAt,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var position = await dbContext.ModernForumPosts
            .AsNoTracking()
            .CountAsync(
                post => post.ThreadId == row.ThreadId && post.LegacyPostId <= postId,
                cancellationToken);

        return new ForumEditablePost(
            row.LegacyPostId,
            row.LegacyThreadTopicId,
            row.TopicSubject,
            row.BodyHtml,
            row.AuthorMemberId,
            row.AuthorDisplayName,
            LegacyDateTime.ToOffset(row.PostedAt),
            row.EditedAt.HasValue ? LegacyDateTime.ToOffset(row.EditedAt) : null,
            row.EditCount,
            Math.Max(1, position),
            LegacyDateTime.ToOffset(row.UpdatedAt));
    }

    public Task<ForumPostUpdateResult> UpdatePostAsync(
        int postId,
        Guid editorMemberId,
        string sanitisedBody,
        bool isAdmin,
        int editWindowMinutes,
        DateTimeOffset? expectedUpdatedAt = null,
        CancellationToken cancellationToken = default)
        => UpdatePostAsync(new PostEditRequest(postId, editorMemberId, sanitisedBody, isAdmin,
            editWindowMinutes, expectedUpdatedAt), cancellationToken);

    private readonly record struct PostEditRequest(
        int PostId,
        Guid EditorMemberId,
        string Body,
        bool IsAdmin,
        int EditWindowMinutes,
        DateTimeOffset? ExpectedUpdatedAt);

    private async Task<ForumPostUpdateResult> UpdatePostAsync(PostEditRequest request, CancellationToken cancellationToken)
    {
        var post = await dbContext.ModernForumPosts
            .Include(item => item.Thread)
            .SingleOrDefaultAsync(item => item.LegacyPostId == request.PostId, cancellationToken);
        if (post?.Thread is null)
        {
            return new ForumPostUpdateResult(ForumPostUpdateStatus.NotFound);
        }

        var rejection = GetEditRejection(post, request);
        if (rejection is { } status)
        {
            return new ForumPostUpdateResult(status, post.LegacyThreadTopicId, post.Thread.Title);
        }

        if (HasEditConflict(post, request.ExpectedUpdatedAt))
        {
            return new ForumPostUpdateResult(ForumPostUpdateStatus.ConcurrencyConflict, post.LegacyThreadTopicId, post.Thread.Title);
        }

        var result = await PersistEditAsync(post, request, cancellationToken);
        return new ForumPostUpdateResult(result, post.LegacyThreadTopicId, post.Thread.Title);
    }

    private static ForumPostUpdateStatus? GetEditRejection(ModernForumPostEntity post, PostEditRequest request)
    {
        var postedAt = LegacyDateTime.ToOffset(post.PostedAt);
        if (ForumPostEditRules.CanEdit(post.AuthorMemberId, request.EditorMemberId, request.IsAdmin,
            postedAt, request.EditWindowMinutes, DateTimeOffset.UtcNow))
        {
            return null;
        }

        if (post.AuthorMemberId != request.EditorMemberId)
        {
            return ForumPostUpdateStatus.Forbidden;
        }

        if (request.EditWindowMinutes == 0)
        {
            return ForumPostUpdateStatus.EditingDisabled;
        }

        return request.EditWindowMinutes > 0 && DateTimeOffset.UtcNow > postedAt.AddMinutes(request.EditWindowMinutes)
            ? ForumPostUpdateStatus.EditWindowExpired
            : ForumPostUpdateStatus.Forbidden;
    }

    private static bool HasEditConflict(ModernForumPostEntity post, DateTimeOffset? expectedUpdatedAt) =>
        expectedUpdatedAt is DateTimeOffset expected && LegacyDateTime.ToOffset(post.UpdatedAt) != expected;

    private async Task<ForumPostUpdateStatus> PersistEditAsync(
        ModernForumPostEntity post, PostEditRequest request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (request.ExpectedUpdatedAt is DateTimeOffset original)
        {
            dbContext.Entry(post).Property(item => item.UpdatedAt).OriginalValue = original.UtcDateTime;
        }

        post.BodyHtml = TruncateBody(request.Body);
        post.EditedAt = now;
        post.EditCount += 1;
        post.UpdatedAt = now;
        try
        {
            await QueenZoneConcurrency.SaveChangesAsync(dbContext, cancellationToken);
        }
        catch (OptimisticConcurrencyException)
        {
            return ForumPostUpdateStatus.ConcurrencyConflict;
        }

        return ForumPostUpdateStatus.Success;
    }

    public async Task<ForumWriteThread?> GetThreadAsync(int topicId, CancellationToken cancellationToken = default) =>
        await dbContext.ModernForumThreads
            .AsNoTracking()
            .Where(thread => thread.LegacyTopicId == topicId)
            .Select(thread => new ForumWriteThread(
                thread.LegacyTopicId,
                thread.LegacyForumId,
                thread.Title,
                thread.StartedAt.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(thread.StartedAt.Value, DateTimeKind.Utc)) : DateTimeOffset.MinValue,
                thread.LastActivityAt.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(thread.LastActivityAt.Value, DateTimeKind.Utc)) : DateTimeOffset.MinValue,
                thread.ReplyCount + 1,
                IsLocked: false,
                HasPoll: false,
                IsHidden: thread.IsHidden))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<int> CountPostsByMemberSinceAsync(Guid memberId, DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        var sinceUtc = ToUtcDateTime(since);
        return await dbContext.ModernForumPosts
            .AsNoTracking()
            .CountAsync(
                post => post.AuthorMemberId == memberId && post.PostedAt >= sinceUtc,
                cancellationToken);
    }

    public async Task<IReadOnlyList<ForumMemberRecentPost>> ListRecentPostsByMemberAsync(
        Guid memberId, DateTimeOffset since, int take, CancellationToken cancellationToken = default)
    {
        if (take <= 0)
        {
            return [];
        }

        var sinceUtc = ToUtcDateTime(since);
        var rows = await dbContext.ModernForumPosts
            .AsNoTracking()
            .Where(post => post.AuthorMemberId == memberId && post.PostedAt >= sinceUtc)
            .OrderByDescending(post => post.PostedAt)
            .Take(take)
            .Select(post => new { post.BodyHtml, post.PostedAt })
            .ToListAsync(cancellationToken);

        return rows.ConvertAll(row => new ForumMemberRecentPost(
            row.BodyHtml ?? string.Empty,
            LegacyDateTime.ToOffset(row.PostedAt)));
    }

    public Task<int> CountApprovedPostsByMemberAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        CountApprovedPostsCoreAsync(memberId, take: null, cancellationToken);

    public Task<int> CountApprovedPostsByMemberAsync(
        Guid memberId, int take, CancellationToken cancellationToken = default) =>
        CountApprovedPostsCoreAsync(memberId, take, cancellationToken);

    private async Task<int> CountApprovedPostsCoreAsync(
        Guid memberId, int? take, CancellationToken cancellationToken)
    {
        if (take is <= 0)
        {
            return 0;
        }

        var query = dbContext.ModernForumPosts
            .AsNoTracking()
            .Where(post => post.AuthorMemberId == memberId && !post.IsHidden);
        if (take is int limit)
        {
            query = query.Take(limit);
        }

        return await query.CountAsync(cancellationToken);
    }

    public async Task<ForumAuthorContentSummary> GetAuthorForumContentSummaryAsync(
        Guid? memberId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        var name = displayName.Trim();
        var posts = SummaryAuthorPosts(memberId, name);
        var postCount = await posts.CountAsync(cancellationToken);
        var visiblePosts = await posts.AnyAsync(post => !post.IsHidden, cancellationToken);

        var threadIds = await StartedThreadIds(memberId, name, cancellationToken);
        var threadCount = threadIds.Count;
        var visibleThreads = threadIds.Count > 0 && await dbContext.ModernForumThreads
            .AnyAsync(thread => threadIds.Contains(thread.Id) && !thread.IsHidden, cancellationToken);
        return new ForumAuthorContentSummary(memberId, name, postCount, threadCount,
            postCount + threadCount > 0 && !visiblePosts && !visibleThreads);
    }

    public async Task<ForumAuthorContentSummary?> FindNoAccountForumAuthorAsync(
        string displayName,
        CancellationToken cancellationToken = default)
    {
        var summary = await GetAuthorForumContentSummaryAsync(null, displayName, cancellationToken);
        return summary.PostCount == 0 && summary.ThreadCount == 0 ? null : summary;
    }

    public async Task HideAuthorForumContentAsync(
        Guid? memberId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        var name = displayName.Trim();

        // Set-based UPDATEs by AuthorMemberId (plus unlinked exact-name posts). Do not
        // materialize starter ids and .Contains() them — that IN-list plan timed out on
        // the 1M+ post archive. Do not refresh all forum read stats here: that full
        // MERGE belongs after import/reconciliation, not on an admin POST.
        await StartedAuthorThreads(memberId, name)
            .Where(thread => !thread.IsHidden)
            .ExecuteUpdateAsync(setters => setters.SetProperty(thread => thread.IsHidden, true), cancellationToken);

        await AuthorPosts(memberId, name)
            .Where(post => !post.IsHidden)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.IsHidden, true), cancellationToken);
    }

    public async Task UnhideAuthorForumContentAsync(
        Guid? memberId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        var name = displayName.Trim();

        await StartedAuthorThreads(memberId, name)
            .Where(thread => thread.IsHidden && thread.HeldAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(thread => thread.IsHidden, false), cancellationToken);

        await AuthorPosts(memberId, name)
            .Where(post => post.IsHidden && post.HeldAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.IsHidden, false), cancellationToken);
    }

    // SQL Server's column collation (SQL_Latin1_General_CP1_CI_AS) is already case-insensitive
    // and imported display names are already trimmed, so on SQL Server we compare directly
    // against the raw column: wrapping it in Trim()/ToUpper() makes the predicate non-sargable,
    // forcing a full scan of the 1M+ row forum archive on every search miss. SQLite (used by the
    // in-memory test suite) defaults to a case-sensitive binary collation, so it still needs the
    // explicit ToUpper() for correctness — those tables are tiny in tests, so it costs nothing there.
    private bool UseSargableDisplayNameComparison => dbContext.Database.IsSqlServer();

    private IQueryable<ModernForumPostEntity> AuthorPosts(Guid? memberId, string displayName)
    {
        var name = displayName.Trim();
        if (UseSargableDisplayNameComparison)
        {
            return dbContext.ModernForumPosts.Where(post => memberId.HasValue
                ? post.AuthorMemberId == memberId.Value
                    || (post.AuthorMemberId == null && post.AuthorDisplayName == name)
                : post.AuthorMemberId == null && post.AuthorDisplayName == name);
        }

        var normalizedName = name.ToUpperInvariant();
        return dbContext.ModernForumPosts.Where(post => memberId.HasValue
            ? post.AuthorMemberId == memberId.Value
                || (post.AuthorMemberId == null && post.AuthorDisplayName.ToUpper() == normalizedName)
            : post.AuthorMemberId == null && post.AuthorDisplayName.ToUpper() == normalizedName);
    }

    // Keep the linked-member and unlinked-name reads separate so SQL Server can seek
    // each author index instead of choosing an archive scan for the OR predicate.
    // The branches are disjoint; Concat translates to UNION ALL without deduplication.
    // Mutation queries retain AuthorPosts because ExecuteUpdate cannot target a union.
    internal IQueryable<ModernForumPostEntity> SummaryAuthorPosts(Guid? memberId, string displayName)
    {
        var unlinkedPosts = AuthorPosts(null, displayName);
        if (memberId is not { } id)
        {
            return unlinkedPosts;
        }

        return dbContext.ModernForumPosts.Where(post => post.AuthorMemberId == id)
            .Concat(unlinkedPosts);
    }

    // Threads this author started: their AuthorMemberId (or unlinked exact-name) post is
    // the starter. Composed as IQueryable so hide/unhide stay one set-based UPDATE.
    private IQueryable<ModernForumThreadEntity> StartedAuthorThreads(Guid? memberId, string displayName) =>
        dbContext.ModernForumThreads.Where(thread =>
            AuthorPosts(memberId, displayName).Any(post =>
                post.ThreadId == thread.Id
                && !dbContext.ModernForumPosts.Any(earlier =>
                    earlier.ThreadId == post.ThreadId && earlier.LegacyPostId < post.LegacyPostId)));

    // Materializes each stage instead of composing one deeply nested query: embedding these
    // correlated-subquery-heavy pieces via .Contains() against unmaterialized IQueryables (as
    // before) let SQL Server's optimizer fall back to a plan that re-scanned the 1M+ row forum
    // archive per candidate, timing out on the production database. Running each stage as its
    // own simple, sargable query and combining the (small) id lists in memory keeps every
    // individual query fast. Used by the summary read path only — hide/unhide must not use this.
    private async Task<IReadOnlyList<long>> StartedThreadIds(
        Guid? memberId, string displayName, CancellationToken cancellationToken)
    {
        var name = displayName.Trim();

        // Thread ids where the author's own post is that thread's starter post.
        var matchingStarterThreadIds = await SummaryAuthorPosts(memberId, displayName)
            .Where(post => !dbContext.ModernForumPosts.Any(earlier =>
                earlier.ThreadId == post.ThreadId && earlier.LegacyPostId < post.LegacyPostId))
            .Select(post => post.ThreadId)
            .ToListAsync(cancellationToken);

        // Narrow to threads whose recorded starter name matches (the much smaller
        // ModernForumThreads table, ~90K rows) before checking which of those threads have an
        // unlinked starter post, instead of scanning every unlinked post in the 1M+ row forum
        // archive to find starters and only filtering by name afterward.
        var candidateThreadIdsQuery = UseSargableDisplayNameComparison
            ? dbContext.ModernForumThreads.Where(thread => thread.StartedByDisplayName == name)
            : dbContext.ModernForumThreads.Where(thread => thread.StartedByDisplayName.ToUpper() == name.ToUpperInvariant());
        var candidateThreadIds = await candidateThreadIdsQuery.Select(thread => thread.Id).ToListAsync(cancellationToken);

        var unlinkedStarterThreadIds = candidateThreadIds.Count == 0
            ? []
            : await dbContext.ModernForumPosts
                .Where(post => post.AuthorMemberId == null && candidateThreadIds.Contains(post.ThreadId))
                .Where(post => !dbContext.ModernForumPosts.Any(earlier =>
                    earlier.ThreadId == post.ThreadId && earlier.LegacyPostId < post.LegacyPostId))
                .Select(post => post.ThreadId)
                .ToListAsync(cancellationToken);

        return matchingStarterThreadIds.Union(unlinkedStarterThreadIds).ToList();
    }

    private async Task<int> AllocateNextTopicIdAsync(CancellationToken cancellationToken) =>
        await AllocateNextLegacyIdAsync(
            TopicIdSequence,
            static async (db, ct) =>
                (await db.ModernForumThreads.MaxAsync(thread => (int?)thread.LegacyTopicId, ct) ?? 0) + 1,
            cancellationToken);

    private async Task<int> AllocateNextPostIdAsync(CancellationToken cancellationToken) =>
        await AllocateNextLegacyIdAsync(
            PostIdSequence,
            static async (db, ct) =>
                (await db.ModernForumPosts.MaxAsync(post => (int?)post.LegacyPostId, ct) ?? 0) + 1,
            cancellationToken);

    internal async Task<int> AllocateNextLegacyIdAsync(
        string sequenceName,
        Func<QueenZoneDbContext, CancellationToken, Task<int>> fallback,
        CancellationToken cancellationToken)
    {
        if (!KnownLegacyIdSequences.Contains(sequenceName))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequenceName),
                sequenceName,
                "Unknown forum legacy id sequence.");
        }

        if (!IsSqlServer())
        {
            return await fallback(dbContext, cancellationToken);
        }

        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT NEXT VALUE FOR dbo.[{sequenceName}]";
        if (dbContext.Database.CurrentTransaction is { } transaction)
        {
            command.Transaction = transaction.GetDbTransaction();
        }

        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is null or DBNull)
        {
            return await fallback(dbContext, cancellationToken);
        }

        return Convert.ToInt32(result);
    }

    private bool IsSqlServer() =>
        string.Equals(dbContext.Database.ProviderName, "Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal);

    private static DateTime ToUtcDateTime(DateTimeOffset value) =>
        value.UtcDateTime;

    public Task<int> EnsureCategoryAsync(string slug, string name, CancellationToken cancellationToken = default) =>
        new EfForumCategoryWriter(dbContext).EnsureCategoryAsync(slug, name, cancellationToken);

    internal static bool IsLegacyForumIdUniqueViolation(DbUpdateException exception) =>
        EfForumCategoryWriter.IsLegacyForumIdUniqueViolation(exception);

    private static string TruncateBody(string body) =>
        body.Length <= BodyHtmlMaxLength ? body : body[..BodyHtmlMaxLength];
}
