using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

public sealed class EfForumHoldRepositoryTests : IAsyncDisposable
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly SqliteConnection connection = new($"Data Source=holds-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
    private readonly QueenZoneDbContext dbContext;
    private readonly EfForumWriteRepository repository;
    private readonly IForumHoldRepository holds;

    public EfForumHoldRepositoryTests()
    {
        connection.Open();
        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection).Options);
        dbContext.Database.EnsureCreated();
        CreateModernForumTables();
        repository = new EfForumWriteRepository(dbContext);
        holds = new EfForumHoldRepository(dbContext);
    }

    private async Task<ForumThreadCreateResult> CreateThreadAsync(bool held = true)
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        return await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Held topic", "Starter body", CreatedAt, Held: held));
    }

    private async Task<int> CreateReplyAsync(int topicId, DateTimeOffset at, bool held = true)
    {
        var member = await dbContext.MemberAccounts.SingleAsync();
        return await repository.CreatePostAsync(new NewForumPost(
            topicId, member.Id, member.DisplayName, "Reply body", at, Held: held));
    }

    [Fact]
    public async Task HeldThread_DoesNotPublishOrBumpCategory()
    {
        var created = await CreateThreadAsync();
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        var post = await dbContext.ModernForumPosts.SingleAsync();
        var category = await dbContext.ModernForumCategories.SingleAsync();

        Assert.Equal(created.StarterPostId, post.LegacyPostId);
        Assert.True(thread.IsHidden);
        Assert.True(post.IsHidden);
        Assert.Equal(CreatedAt.UtcDateTime, thread.HeldAt);
        Assert.Equal(CreatedAt.UtcDateTime, post.HeldAt);
        Assert.Null(post.RejectedAt);
        Assert.Null(thread.RejectedAt);
        Assert.Equal(0, category.LegacyPostCount);
        Assert.Null(category.LastActivityAt);
        Assert.Equal(CreatedAt.UtcDateTime, thread.LastActivityAt);
        Assert.Equal(0, thread.ReplyCount);
        Assert.Equal(0, await repository.CountApprovedPostsByMemberAsync(post.AuthorMemberId!.Value));
    }

    [Fact]
    public async Task HeldThread_StillCreatesPoll()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Poll", "Starter", CreatedAt,
            new NewForumPoll("Question?", false, null, null, ["One", "Two"], member.Id), Held: true));

        var poll = await dbContext.ForumPolls.SingleAsync();
        Assert.Equal(created.TopicId, poll.LegacyTopicId);
        Assert.Equal(member.Id, poll.CreatedByMemberId);
        Assert.Equal(0, (await dbContext.ModernForumCategories.SingleAsync()).LegacyPostCount);
        Assert.True((await dbContext.ModernForumThreads.SingleAsync()).IsHidden);
    }

    [Fact]
    public async Task PublicRecentThreads_ExcludeHeldThreadUntilApproved()
    {
        var created = await CreateThreadAsync();
        var reader = new ModernForumRepository(dbContext);
        Assert.Empty(await reader.GetRecentThreadsAsync(10));

        await holds.ApproveAsync(created.StarterPostId, CreatedAt.AddDays(1));

        var visible = Assert.Single(await reader.GetRecentThreadsAsync(10));
        Assert.Equal(created.TopicId, visible.TopicId);
    }

    [Fact]
    public async Task HeldReply_DoesNotBumpVisibleThread()
    {
        var created = await CreateThreadAsync(held: false);
        var category = await dbContext.ModernForumCategories.SingleAsync();
        var updatedAt = category.UpdatedAt;
        await CreateReplyAsync(created.TopicId, CreatedAt.AddHours(1));
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        var reply = await dbContext.ModernForumPosts.SingleAsync(post => post.LegacyPostId != created.StarterPostId);

        Assert.True(reply.IsHidden);
        Assert.Equal(CreatedAt.AddHours(1).UtcDateTime, reply.HeldAt);
        Assert.Equal(0, thread.ReplyCount);
        Assert.Equal(CreatedAt.UtcDateTime, thread.LastActivityAt);
        Assert.Equal(CreatedAt.UtcDateTime, thread.UpdatedAt);
        Assert.Equal(1, category.LegacyPostCount);
        Assert.Equal(CreatedAt.UtcDateTime, category.LastActivityAt);
        Assert.Equal(updatedAt, category.UpdatedAt);
    }

    [Fact]
    public async Task Queue_OrdersPagesAndProjectsOnlyPendingHolds()
    {
        var visible = await CreateThreadAsync(held: false);
        var later = await CreateReplyAsync(visible.TopicId, CreatedAt.AddHours(2));
        var earlier = await CreateReplyAsync(visible.TopicId, CreatedAt.AddHours(1));
        var tied = await CreateReplyAsync(visible.TopicId, CreatedAt.AddHours(1));
        var rejected = await CreateReplyAsync(visible.TopicId, CreatedAt);
        await holds.RejectAsync(rejected, CreatedAt.AddDays(1));
        var member = await dbContext.MemberAccounts.SingleAsync();
        var starter = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Pending starter", "Starter", CreatedAt, Held: true));
        dbContext.ChangeTracker.Clear();

        var all = await holds.ListHeldAsync(0, 20);
        Assert.Equal(new[] { starter.StarterPostId, earlier, tied, later }, all.Select(post => post.PostId));
        Assert.Equal(4, await holds.CountHeldAsync());
        Assert.Equal(all.Skip(1).Take(2), await holds.ListHeldAsync(1, 2));
        Assert.Empty(await holds.ListHeldAsync(10, 2));
        Assert.True(all[0].IsTopicStarter);
        Assert.Equal("Pending starter", all[0].TopicSubject);
        Assert.Equal(starter.TopicId, all[0].TopicId);
        Assert.Equal("Starter", all[0].Body);
        Assert.Equal(CreatedAt, all[0].HeldAt);
        Assert.False(all[1].IsTopicStarter);
        Assert.Equal("Reply body", all[1].Body);
        Assert.Equal(member.Id, all[1].AuthorMemberId);
        Assert.Equal(member.DisplayName, all[1].AuthorDisplayName);
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Approve_with_stale_updated_at_leaves_the_post_held()
    {
        var created = await CreateThreadAsync();
        var held = await holds.GetHeldAsync(created.StarterPostId);
        Assert.NotNull(held);
        var stale = await holds.ApproveAsync(
            created.StarterPostId,
            CreatedAt.AddHours(1),
            new ForumHoldDecisionContext(ExpectedUpdatedAt: CreatedAt.AddMinutes(1)));
        Assert.Equal(ForumHoldDecisionStatus.ConcurrencyConflict, stale.Status);
        Assert.NotNull((await holds.GetHeldAsync(created.StarterPostId))?.HeldAt);

        var approved = await holds.ApproveAsync(
            created.StarterPostId,
            CreatedAt.AddHours(1),
            new ForumHoldDecisionContext(ExpectedUpdatedAt: held!.UpdatedAt));
        Assert.Equal(ForumHoldDecisionStatus.Success, approved.Status);
        Assert.Null(await holds.GetHeldAsync(created.StarterPostId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approve_PublishesAndBumpsExactlyOnce(bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt.AddHours(1));
        var approvedAt = CreatedAt.AddDays(1).ToOffset(TimeSpan.FromHours(8));
        var expectedCount = starter ? 1 : 2;

        Assert.Equal(new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, created.TopicId, starter),
            await holds.ApproveAsync(postId, approvedAt));
        dbContext.ChangeTracker.Clear();
        var post = await dbContext.ModernForumPosts.SingleAsync(post => post.LegacyPostId == postId);
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        var category = await dbContext.ModernForumCategories.SingleAsync();
        Assert.False(post.IsHidden);
        Assert.Null(post.HeldAt);
        Assert.Equal(approvedAt.UtcDateTime, post.UpdatedAt);
        Assert.False(thread.IsHidden);
        Assert.Null(thread.HeldAt);
        Assert.Equal(starter ? 0 : 1, thread.ReplyCount);
        Assert.Equal(expectedCount, category.LegacyPostCount);
        Assert.Equal(approvedAt.UtcDateTime, thread.LastActivityAt);
        Assert.Equal(approvedAt.UtcDateTime, thread.UpdatedAt);
        Assert.Equal(approvedAt.UtcDateTime, category.LastActivityAt);
        Assert.Equal(approvedAt.UtcDateTime, category.UpdatedAt);
        Assert.Equal(expectedCount, await repository.CountApprovedPostsByMemberAsync(post.AuthorMemberId!.Value));
        Assert.Equal(ForumHoldDecisionStatus.NotHeld, (await holds.ApproveAsync(postId, approvedAt.AddDays(1))).Status);
        Assert.Equal(expectedCount, category.LegacyPostCount);
        Assert.Equal(starter ? 0 : 1, thread.ReplyCount);
        Assert.Equal(0, await holds.CountHeldAsync());
        Assert.Equal(ForumHoldDecisionStatus.NotFound, (await holds.ApproveAsync(int.MaxValue, approvedAt)).Status);
        var member = await dbContext.MemberAccounts.SingleAsync();
        await repository.HideAuthorForumContentAsync(member.Id, member.DisplayName);
        await repository.UnhideAuthorForumContentAsync(member.Id, member.DisplayName);
        dbContext.ChangeTracker.Clear();
        Assert.False((await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == postId)).IsHidden);
        Assert.False((await dbContext.ModernForumThreads.SingleAsync()).IsHidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reject_KeepsHiddenAndDoesNotBump(bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt);
        var rejectedAt = CreatedAt.AddDays(1);
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        var category = await dbContext.ModernForumCategories.SingleAsync();
        var categoryUpdatedAt = category.UpdatedAt;

        Assert.Equal(new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, created.TopicId, starter),
            await holds.RejectAsync(postId, rejectedAt));
        var post = await dbContext.ModernForumPosts.SingleAsync(post => post.LegacyPostId == postId);
        Assert.True(post.IsHidden);
        Assert.Equal(CreatedAt.UtcDateTime, post.HeldAt);
        Assert.Equal(rejectedAt.UtcDateTime, post.RejectedAt);
        Assert.Equal(starter, thread.IsHidden);
        Assert.Equal(starter ? rejectedAt.UtcDateTime : (DateTime?)null, thread.RejectedAt);
        Assert.Equal(starter ? CreatedAt.UtcDateTime : (DateTime?)null, thread.HeldAt);
        Assert.Equal(starter ? 0 : 1, category.LegacyPostCount);
        Assert.Equal(categoryUpdatedAt, category.UpdatedAt);
        Assert.Equal(0, thread.ReplyCount);
        Assert.Equal(CreatedAt.UtcDateTime, thread.LastActivityAt);
        Assert.Equal(0, await holds.CountHeldAsync());
        Assert.Empty(await holds.ListHeldAsync(0, 20));
        Assert.Equal(ForumHoldDecisionStatus.AlreadyRejected, (await holds.ApproveAsync(postId, rejectedAt)).Status);
        Assert.Equal(ForumHoldDecisionStatus.AlreadyRejected, (await holds.RejectAsync(postId, rejectedAt)).Status);
        Assert.Equal(ForumHoldDecisionStatus.NotFound, (await holds.RejectAsync(int.MaxValue, rejectedAt)).Status);
        if (!starter)
        {
            Assert.Equal(ForumHoldDecisionStatus.NotHeld,
                (await holds.RejectAsync(created.StarterPostId, rejectedAt)).Status);
        }
    }

    [Fact]
    public async Task Reinstate_RestoresOrdinaryContentButNeverPendingOrRejectedContent()
    {
        var ordinary = await CreateThreadAsync(held: false);
        var member = await dbContext.MemberAccounts.SingleAsync();
        var pending = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Pending", "Pending", CreatedAt, Held: true));
        var rejected = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Rejected", "Rejected", CreatedAt, Held: true));
        await holds.RejectAsync(rejected.StarterPostId, CreatedAt.AddHours(1));
        var reply = await CreateReplyAsync(ordinary.TopicId, CreatedAt);
        await repository.HideAuthorForumContentAsync(member.Id, member.DisplayName);
        await repository.UnhideAuthorForumContentAsync(member.Id, member.DisplayName);
        dbContext.ChangeTracker.Clear();

        var posts = await dbContext.ModernForumPosts.ToListAsync();
        Assert.False(posts.Single(post => post.LegacyPostId == ordinary.StarterPostId).IsHidden);
        Assert.All(posts.Where(post => post.LegacyPostId != ordinary.StarterPostId), post => Assert.True(post.IsHidden));
        var threads = await dbContext.ModernForumThreads.ToListAsync();
        Assert.False(threads.Single(thread => thread.LegacyTopicId == ordinary.TopicId).IsHidden);
        Assert.True(threads.Single(thread => thread.LegacyTopicId == pending.TopicId).IsHidden);
        Assert.True(threads.Single(thread => thread.LegacyTopicId == rejected.TopicId).IsHidden);
        Assert.Equal(3, posts.Count(post => post.HeldAt != null));
        Assert.Contains(posts, post => post.LegacyPostId == reply && post.HeldAt != null);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public async Task Decisions_WithTwoPreloadedContexts_OnlyWinnerChangesCounts(
        bool firstApproves, bool secondApproves, bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt);
        await using var other = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection.ConnectionString).Options);
        await other.ModernForumPosts.Include(post => post.Thread!).ThenInclude(thread => thread.Category).LoadAsync();
        await dbContext.ModernForumPosts.Include(post => post.Thread!).ThenInclude(thread => thread.Category).LoadAsync();
        var second = new EfForumHoldRepository(other);
        // Use the creation timestamp too: a same-second token cannot provide decide-once semantics.
        var winner = firstApproves
            ? await holds.ApproveAsync(postId, CreatedAt)
            : await holds.RejectAsync(postId, CreatedAt);
        var loser = secondApproves
            ? await second.ApproveAsync(postId, CreatedAt)
            : await second.RejectAsync(postId, CreatedAt);

        Assert.Equal(ForumHoldDecisionStatus.Success, winner.Status);
        Assert.Equal(firstApproves ? ForumHoldDecisionStatus.NotHeld : ForumHoldDecisionStatus.AlreadyRejected, loser.Status);
        other.ChangeTracker.Clear();
        var post = await other.ModernForumPosts.SingleAsync(item => item.LegacyPostId == postId);
        var thread = await other.ModernForumThreads.SingleAsync();
        var category = await other.ModernForumCategories.SingleAsync();
        Assert.Equal(!firstApproves, post.IsHidden);
        Assert.Equal(firstApproves ? null : (DateTime?)CreatedAt.UtcDateTime, post.RejectedAt);
        Assert.Equal(firstApproves ? null : (DateTime?)CreatedAt.UtcDateTime, post.HeldAt);
        Assert.Equal(!starter && firstApproves ? 1 : 0, thread.ReplyCount);
        Assert.Equal((starter ? 0 : 1) + (firstApproves ? 1 : 0), category.LegacyPostCount);
        Assert.Equal(starter && !firstApproves, thread.IsHidden);
        Assert.Equal(starter && !firstApproves ? (DateTime?)CreatedAt.UtcDateTime : null, thread.RejectedAt);
    }

    [Fact]
    public async Task HeldReplyInHeldThread_IsNotStarterAndCannotUnhideThread()
    {
        var created = await CreateThreadAsync(held: false);
        var reply = await CreateReplyAsync(created.TopicId, CreatedAt.AddMinutes(1));
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        thread.HeldAt = CreatedAt.UtcDateTime;
        thread.IsHidden = true;
        await dbContext.SaveChangesAsync();

        Assert.False(Assert.Single(await holds.ListHeldAsync(0, 10)).IsTopicStarter);
        var result = await holds.ApproveAsync(reply, CreatedAt.AddHours(1));
        Assert.Equal(ForumHoldDecisionStatus.Success, result.Status);
        Assert.False(result.IsTopicStarter);
        await dbContext.Entry(thread).ReloadAsync();
        Assert.True(thread.IsHidden);
        Assert.Equal(CreatedAt.UtcDateTime, thread.HeldAt);
        Assert.Equal(1, thread.ReplyCount);
    }

    [Fact]
    public async Task ListHeld_ClampsNegativeSkipAndReturnsEmptyForNonpositiveTake()
    {
        var created = await CreateThreadAsync();
        Assert.Equal(created.StarterPostId, Assert.Single(await holds.ListHeldAsync(-1, 10)).PostId);
        Assert.Equal(created.StarterPostId, (await holds.GetHeldAsync(created.StarterPostId))!.PostId);
        Assert.Empty(await holds.ListHeldAsync(0, -1));
        Assert.Empty(await holds.ListHeldAsync(-1, 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_RefusesWhenAuthorIsSuspended(bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt.AddHours(1));
        var member = await dbContext.MemberAccounts.SingleAsync();
        member.IsSuspended = true;
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var result = await holds.ApproveAsync(postId, CreatedAt.AddDays(1));
        Assert.Equal(ForumHoldDecisionStatus.AuthorSuspended, result.Status);
        Assert.Equal(created.TopicId, result.TopicId);
        Assert.Equal(starter, result.IsTopicStarter);
        dbContext.ChangeTracker.Clear();
        var post = await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == postId);
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        Assert.True(post.IsHidden);
        Assert.NotNull(post.HeldAt);
        Assert.Null(post.RejectedAt);
        Assert.Equal(starter, thread.IsHidden);
        Assert.Equal(starter ? CreatedAt.UtcDateTime : (DateTime?)null, thread.HeldAt);
        Assert.Equal(postId, (await holds.GetHeldAsync(postId))!.PostId);
        Assert.Equal(1, await holds.CountHeldAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_RollsBackWhenStatsWriteFails(bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt.AddHours(1));
        var failing = new EfForumHoldRepository(dbContext, new ThrowingForumHoldStatsWriter());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => failing.ApproveAsync(postId, CreatedAt.AddDays(1)));
        dbContext.ChangeTracker.Clear();
        var post = await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == postId);
        var thread = await dbContext.ModernForumThreads.SingleAsync();
        Assert.True(post.IsHidden);
        Assert.NotNull(post.HeldAt);
        Assert.Null(post.RejectedAt);
        Assert.Equal(starter, thread.IsHidden);
        Assert.Equal(postId, (await holds.GetHeldAsync(postId))!.PostId);
        Assert.Equal(starter ? 0 : 1, await dbContext.ModernForumCategories.Select(category => category.LegacyPostCount).SingleAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_RollsBackLogAndTrustWhenStatsWriteFails(bool starter)
    {
        var created = await CreateThreadAsync(held: starter);
        var postId = starter ? created.StarterPostId : await CreateReplyAsync(created.TopicId, CreatedAt.AddHours(1));
        var member = await dbContext.MemberAccounts.SingleAsync();
        var logs = new EfForumModerationLogRepository(dbContext);
        var members = new EfMemberAccountRepository(dbContext);
        var failing = new EfForumHoldRepository(
            dbContext, new ThrowingForumHoldStatsWriter(), logs, members);
        var now = CreatedAt.AddDays(1);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => failing.ApproveAsync(
                postId,
                now,
                new ForumHoldDecisionContext(
                    new NewForumModerationLog(
                        postId, created.TopicId, nameof(ForumModerationActions.ApproveAndTrust),
                        string.Empty, "admin@test.local", now, member.Id),
                    member.Id)));
        dbContext.ChangeTracker.Clear();
        Assert.Empty(await logs.ListForPostAsync(postId));
        Assert.Null((await dbContext.MemberAccounts.SingleAsync()).ForumTrustedAt);
        Assert.NotNull((await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == postId)).HeldAt);
    }

    private sealed class ThrowingForumHoldStatsWriter : IForumHoldStatsWriter
    {
        public Task ApplyCreateThreadStatsAsync(
            ModernForumThreadEntity thread, DateTime updatedAt, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("stats");

        public Task ApplyCreatePostStatsAsync(
            long threadId, int legacyTopicId, DateTime updatedAt, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("stats");
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }

    private async Task<MemberAccount> SeedMemberAsync(string email = "fan@example.com", string displayName = "Forum Fan")
    {
        var member = new MemberAccount
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            DisplayName = displayName,
            CreatedAt = DateTime.UtcNow,
        };
        dbContext.MemberAccounts.Add(member);
        await dbContext.SaveChangesAsync();
        return member;
    }

    private async Task SeedCategoryAsync()
    {
        await SeedNamedCategoryAsync(1, "The Music");
    }

    private async Task SeedNamedCategoryAsync(int legacyForumId, string name)
    {
        dbContext.ModernForumCategories.Add(new ModernForumCategoryEntity
        {
            LegacyForumId = legacyForumId,
            Name = name,
            SortOrder = legacyForumId,
            LegacyPostCount = 0,
            ImportedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();
    }

    private void CreateModernForumTables()
    {
        dbContext.Database.ExecuteSqlRaw("""
            CREATE TABLE ModernForumCategory
            (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LegacyForumId INTEGER NOT NULL UNIQUE,
                Name TEXT NOT NULL,
                Description TEXT NULL,
                SortOrder INTEGER NOT NULL,
                LegacyPostCount INTEGER NOT NULL,
                LastActivityAt TEXT NULL,
                IsSynthetic INTEGER NOT NULL DEFAULT 0,
                ImportedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );

            CREATE TABLE ModernForumThread
            (
                HeldAt TEXT NULL,
                RejectedAt TEXT NULL,
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LegacyTopicId INTEGER NOT NULL UNIQUE,
                LegacyForumId INTEGER NOT NULL,
                CategoryId INTEGER NOT NULL,
                Title TEXT NOT NULL,
                StartedByLegacyUserId INTEGER NULL,
                StartedByDisplayName TEXT NOT NULL,
                StartedAt TEXT NULL,
                LastActivityAt TEXT NULL,
                ReplyCount INTEGER NOT NULL,
                IsSticky INTEGER NOT NULL,
                IsLegacyTopicStarter INTEGER NOT NULL,
                LegacyDiscography INTEGER NOT NULL,
                StartedByUserValidated INTEGER NULL,
                IsHidden INTEGER NOT NULL DEFAULT 0,
                StarterAttachment TEXT NULL,
                StarterFileSize TEXT NULL,
                StarterAttachCount INTEGER NOT NULL,
                ImportedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                FOREIGN KEY (CategoryId) REFERENCES ModernForumCategory (Id)
            );

            CREATE TABLE ModernForumPost
            (
                HeldAt TEXT NULL,
                RejectedAt TEXT NULL,
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LegacyPostId INTEGER NOT NULL UNIQUE,
                LegacyThreadTopicId INTEGER NOT NULL,
                ThreadId INTEGER NOT NULL,
                LegacyForumId INTEGER NOT NULL,
                AuthorLegacyUserId INTEGER NULL,
                AuthorDisplayName TEXT NOT NULL,
                AuthorPostCount INTEGER NULL,
                AuthorJoinedAt TEXT NULL,
                BodyHtml TEXT NOT NULL,
                SignatureHtml TEXT NULL,
                PostedAt TEXT NULL,
                LegacyDiscography INTEGER NOT NULL,
                AuthorUserValidated INTEGER NULL,
                Attachment TEXT NULL,
                FileSize TEXT NULL,
                AttachCount INTEGER NOT NULL,
                AuthorMemberId TEXT NULL,
                EditedAt TEXT NULL,
                EditCount INTEGER NOT NULL DEFAULT 0,
                IsHidden INTEGER NOT NULL DEFAULT 0,
                ImportedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                FOREIGN KEY (ThreadId) REFERENCES ModernForumThread (Id)
            );
            """);
    }

}
