using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

public sealed class EfForumWriteRepositoryTests : IAsyncDisposable
{
    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly QueenZoneDbContext dbContext;
    private readonly EfForumWriteRepository repository;
    private readonly List<string> executedSql = [];

    public EfForumWriteRepositoryTests()
    {
        connection.Open();
        var options = new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(new RecordingCommandInterceptor(executedSql))
            .Options;
        dbContext = new QueenZoneDbContext(options);
        dbContext.Database.EnsureCreated();
        CreateModernForumTables();
        repository = new EfForumWriteRepository(dbContext);
    }

    [Fact]
    public async Task EnsureCategoryAsync_CreatesNewsBoardOnce_AndNeverReturnsTheMusic()
    {
        await SeedCategoryAsync();

        var first = await repository.EnsureCategoryAsync(
            NewsForumDiscussion.CategorySlug,
            NewsForumDiscussion.CategoryName);
        var second = await repository.EnsureCategoryAsync(
            NewsForumDiscussion.CategorySlug,
            NewsForumDiscussion.CategoryName);

        Assert.Equal(first, second);
        Assert.NotEqual(1, first);
        var created = await dbContext.ModernForumCategories.SingleAsync(category => category.LegacyForumId == first);
        Assert.Equal(NewsForumDiscussion.CategoryName, created.Name);
        Assert.False(NewsForumDiscussion.IsTheMusic(created.Name));
    }

    [Fact]
    public async Task EnsureCategoryAsync_SkipsSyntheticCategoryLegacyIds()
    {
        await SeedCategoryAsync();
        dbContext.ModernForumCategories.Add(new ModernForumCategoryEntity
        {
            LegacyForumId = 2,
            Name = "Synthetic archive grouping",
            SortOrder = 2,
            IsSynthetic = true,
            ImportedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();

        var categoryId = await repository.EnsureCategoryAsync(
            NewsForumDiscussion.CategorySlug,
            NewsForumDiscussion.CategoryName);

        Assert.Equal(3, categoryId);
        Assert.Equal(NewsForumDiscussion.CategoryName,
            (await dbContext.ModernForumCategories.SingleAsync(category => category.LegacyForumId == categoryId)).Name);
    }

    [Fact]
    public async Task EnsureCategoryAsync_PrefersSlugMatch_ThenCreatesWhenNameDoesNotMatch()
    {
        await SeedCategoryAsync();
        await SeedNamedCategoryAsync(3, "NEWS!");

        var first = await repository.EnsureCategoryAsync(
            NewsForumDiscussion.CategorySlug,
            NewsForumDiscussion.CategoryName);
        var second = await repository.EnsureCategoryAsync(
            NewsForumDiscussion.CategorySlug,
            NewsForumDiscussion.CategoryName);

        Assert.Equal(3, first);
        Assert.Equal(first, second);
        var matched = await dbContext.ModernForumCategories.SingleAsync(category => category.LegacyForumId == first);
        Assert.Equal("NEWS!", matched.Name);
    }

    [Fact]
    public async Task CreateThreadAsync_WritesModernForumThreadAndFirstPostAtomically()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();

        var created = await repository.CreateThreadAsync(new NewForumThread(
            CategoryId: 1,
            AuthorMemberId: member.Id,
            AuthorDisplayName: member.DisplayName,
            Subject: "  A brand new topic  ",
            Body: "<p>Hello forum</p>",
            CreatedAt: DateTimeOffset.Parse("2026-07-10T04:00:00Z")));

        var thread = await dbContext.ModernForumThreads.SingleAsync(thread => thread.LegacyTopicId == created.TopicId);
        var post = await dbContext.ModernForumPosts.SingleAsync(post => post.ThreadId == thread.Id);
        var category = await dbContext.ModernForumCategories.SingleAsync(category => category.LegacyForumId == 1);
        Assert.Equal("A brand new topic", thread.Title);
        Assert.Equal(0, thread.ReplyCount);
        Assert.True(thread.IsLegacyTopicStarter);
        Assert.Equal("<p>Hello forum</p>", post.BodyHtml);
        Assert.Equal(created.TopicId, post.LegacyThreadTopicId);
        Assert.Equal(created.StarterPostId, post.LegacyPostId);
        Assert.Equal(1, category.LegacyPostCount);
        Assert.Equal(new DateTime(2026, 7, 10, 4, 0, 0, DateTimeKind.Utc), category.LastActivityAt);
    }

    [Fact]
    public async Task AllocateNextLegacyIdAsync_UnknownSequenceName_ThrowsArgumentOutOfRangeException()
    {
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repository.AllocateNextLegacyIdAsync(
                "NotARealSequence",
                static (_, _) => Task.FromResult(1),
                CancellationToken.None));

        Assert.Equal("sequenceName", exception.ParamName);
        Assert.Equal("NotARealSequence", exception.ActualValue);
    }

    [Fact]
    public async Task CreateThreadAsync_AllocatesMonotonicLegacyIdsAcrossCreates()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();

        var first = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "First", "<p>One</p>", DateTimeOffset.UtcNow));
        var second = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Second", "<p>Two</p>", DateTimeOffset.UtcNow));

        Assert.True(second.TopicId > first.TopicId);
        Assert.True(second.StarterPostId > first.StarterPostId);

        var replyId = await repository.CreatePostAsync(new NewForumPost(
            first.TopicId, member.Id, member.DisplayName, "<p>Reply</p>", DateTimeOffset.UtcNow));
        Assert.True(replyId > second.StarterPostId);
    }

    [Fact]
    public async Task CreateThreadAsync_RollsBack_WhenFirstPostCannotBeInserted()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => repository.CreateThreadAsync(new NewForumThread(
            CategoryId: 1,
            AuthorMemberId: member.Id,
            AuthorDisplayName: member.DisplayName,
            Subject: "Broken topic",
            Body: null!,
            CreatedAt: DateTimeOffset.UtcNow)));

        Assert.Empty(dbContext.ModernForumThreads);
        Assert.Empty(dbContext.ModernForumPosts);
    }

    [Fact]
    public async Task CreatePostAsync_AppendsModernForumPostAndUpdatesThread()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1,
            member.Id,
            member.DisplayName,
            "Started topic",
            "<p>First</p>",
            DateTimeOffset.Parse("2026-07-10T04:00:00Z")));

        var postId = await repository.CreatePostAsync(new NewForumPost(
            created.TopicId,
            member.Id,
            member.DisplayName,
            "<p>Reply</p>",
            DateTimeOffset.Parse("2026-07-10T04:05:00Z")));

        var thread = await dbContext.ModernForumThreads.SingleAsync(thread => thread.LegacyTopicId == created.TopicId);
        var category = await dbContext.ModernForumCategories.SingleAsync(category => category.LegacyForumId == 1);
        Assert.Equal(1, thread.ReplyCount);
        Assert.Equal(new DateTime(2026, 7, 10, 4, 5, 0, DateTimeKind.Utc), thread.LastActivityAt);
        Assert.Equal(2, category.LegacyPostCount);
        Assert.Equal(new DateTime(2026, 7, 10, 4, 5, 0, DateTimeKind.Utc), category.LastActivityAt);
        Assert.Equal("<p>Reply</p>", (await dbContext.ModernForumPosts.SingleAsync(post => post.LegacyPostId == postId)).BodyHtml);
    }

    [Fact]
    public async Task CreateThreadAsync_ThrowsWhenCategoryMissing()
    {
        var member = await SeedMemberAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.CreateThreadAsync(new NewForumThread(
            999,
            member.Id,
            member.DisplayName,
            "Missing category",
            "<p>Body</p>",
            DateTimeOffset.UtcNow)));
    }

    [Fact]
    public async Task CreatePostAsync_ThrowsWhenThreadMissing()
    {
        var member = await SeedMemberAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.CreatePostAsync(new NewForumPost(
            999,
            member.Id,
            member.DisplayName,
            "<p>Reply</p>",
            DateTimeOffset.UtcNow)));
    }

    [Fact]
    public async Task CountMethods_ReturnZeroWhenMemberMissing()
    {
        var memberId = Guid.NewGuid();

        Assert.Equal(0, await repository.CountPostsByMemberSinceAsync(memberId, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(0, await repository.CountApprovedPostsByMemberAsync(memberId));
    }

    [Fact]
    public async Task HidePostsByMemberAsync_HidesAllPostsAndExcludesThemFromCounts_ThenUnhideRestoresThem()
    {
        var spammer = await SeedMemberAsync("spammer@example.com", "Spammer");
        var innocent = await SeedMemberAsync("innocent@example.com", "Innocent");
        await SeedCategoryAsync();

        var thread = await repository.CreateThreadAsync(new NewForumThread(
            1, spammer.Id, spammer.DisplayName, "Spam thread", "<p>Spam 1</p>", DateTimeOffset.UtcNow));
        await repository.CreatePostAsync(new NewForumPost(
            thread.TopicId, spammer.Id, spammer.DisplayName, "<p>Spam 2</p>", DateTimeOffset.UtcNow));
        await repository.CreatePostAsync(new NewForumPost(
            thread.TopicId, innocent.Id, innocent.DisplayName, "<p>Not spam</p>", DateTimeOffset.UtcNow));
        var innocentThread = await repository.CreateThreadAsync(new NewForumThread(
            1, innocent.Id, innocent.DisplayName, "Legitimate thread", "<p>Hello</p>", DateTimeOffset.UtcNow));
        await repository.CreatePostAsync(new NewForumPost(
            innocentThread.TopicId, spammer.Id, spammer.DisplayName, "<p>Spam reply</p>", DateTimeOffset.UtcNow));

        Assert.Equal(3, await repository.CountApprovedPostsByMemberAsync(spammer.Id));

        executedSql.Clear();
        await repository.HideAuthorForumContentAsync(spammer.Id, spammer.DisplayName);
        Assert.DoesNotContain(
            executedSql,
            sql => sql.Contains("RefreshReadStats", StringComparison.OrdinalIgnoreCase));

        await repository.HideAuthorForumContentAsync(spammer.Id, spammer.DisplayName);

        // ExecuteUpdateAsync bypasses the change tracker, so re-query untracked to see the write.
        Assert.All(
            await dbContext.ModernForumPosts.AsNoTracking().Where(p => p.AuthorMemberId == spammer.Id).ToListAsync(),
            post => Assert.True(post.IsHidden));
        Assert.All(
            await dbContext.ModernForumPosts.AsNoTracking().Where(p => p.AuthorMemberId == innocent.Id).ToListAsync(),
            post => Assert.False(post.IsHidden));
        Assert.True((await dbContext.ModernForumThreads.AsNoTracking().SingleAsync(t => t.LegacyTopicId == thread.TopicId)).IsHidden);
        Assert.False((await dbContext.ModernForumThreads.AsNoTracking().SingleAsync(t => t.LegacyTopicId == innocentThread.TopicId)).IsHidden);
        Assert.Equal(0, await repository.CountApprovedPostsByMemberAsync(spammer.Id));
        Assert.Equal(2, await repository.CountApprovedPostsByMemberAsync(innocent.Id));

        await repository.UnhideAuthorForumContentAsync(spammer.Id, spammer.DisplayName);

        Assert.All(
            await dbContext.ModernForumPosts.AsNoTracking().Where(p => p.AuthorMemberId == spammer.Id).ToListAsync(),
            post => Assert.False(post.IsHidden));
        Assert.False((await dbContext.ModernForumThreads.AsNoTracking().SingleAsync(t => t.LegacyTopicId == thread.TopicId)).IsHidden);
        Assert.Equal(3, await repository.CountApprovedPostsByMemberAsync(spammer.Id));
    }

    [Fact]
    public async Task HideAuthorForumContentAsync_IncludesUnlinkedExactName_ButNotAnotherLinkedMember()
    {
        var spammer = await SeedMemberAsync("legacy-spammer@example.com", " Legacy Spammer ");
        var other = await SeedMemberAsync("other@example.com", "Other");
        await SeedCategoryAsync();
        var thread = await repository.CreateThreadAsync(new NewForumThread(
            1, spammer.Id, spammer.DisplayName, "Spam", "<p>starter</p>", DateTimeOffset.UtcNow));
        var unlinkedId = await repository.CreatePostAsync(new NewForumPost(
            thread.TopicId, spammer.Id, "Legacy Spammer", "<p>unlinked</p>", DateTimeOffset.UtcNow));
        var otherId = await repository.CreatePostAsync(new NewForumPost(
            thread.TopicId, other.Id, "Legacy Spammer", "<p>other member</p>", DateTimeOffset.UtcNow));
        await dbContext.ModernForumPosts
            .Where(post => post.LegacyPostId == unlinkedId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.AuthorMemberId, (Guid?)null));

        executedSql.Clear();
        await repository.HideAuthorForumContentAsync(spammer.Id, spammer.DisplayName);
        Assert.DoesNotContain(
            executedSql,
            sql => sql.Contains("RefreshReadStats", StringComparison.OrdinalIgnoreCase));

        Assert.True((await dbContext.ModernForumPosts.AsNoTracking().SingleAsync(p => p.LegacyPostId == unlinkedId)).IsHidden);
        Assert.False((await dbContext.ModernForumPosts.AsNoTracking().SingleAsync(p => p.LegacyPostId == otherId)).IsHidden);
        var summary = await repository.GetAuthorForumContentSummaryAsync(spammer.Id, "legacy spammer");
        Assert.Equal(2, summary.PostCount);
        Assert.Equal(1, summary.ThreadCount);
        Assert.True(summary.IsHidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAuthorForumContentSummaryAsync_CountsLinkedAndUnlinkedPostsWithoutOtherMembers(bool hidden)
    {
        var member = await SeedMemberAsync();
        var other = await SeedMemberAsync("other@example.com", member.DisplayName);
        await SeedCategoryAsync();
        await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, "Former Name", "Linked starter", "Body", DateTimeOffset.UtcNow));
        var legacy = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Legacy starter", "Body", DateTimeOffset.UtcNow));
        var foreign = await repository.CreateThreadAsync(new NewForumThread(
            1, other.Id, member.DisplayName, "Other member", "Body", DateTimeOffset.UtcNow));
        await dbContext.ModernForumPosts.Where(post => post.LegacyPostId == legacy.StarterPostId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.AuthorMemberId, (Guid?)null));
        await dbContext.ModernForumPosts.Where(post => post.LegacyPostId != foreign.StarterPostId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.IsHidden, hidden));
        await dbContext.ModernForumThreads.Where(thread => thread.LegacyTopicId != foreign.TopicId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(thread => thread.IsHidden, hidden));

        var summary = await repository.GetAuthorForumContentSummaryAsync(member.Id, "  forum fan  ");
        Assert.Equal(2, summary.PostCount);
        Assert.Equal(2, summary.ThreadCount);
        Assert.Equal(hidden, summary.IsHidden);

        var unlinked = await repository.GetAuthorForumContentSummaryAsync(null, "forum fan");
        Assert.Equal(1, unlinked.PostCount);
        Assert.Equal(1, unlinked.ThreadCount);
        Assert.Equal(hidden, unlinked.IsHidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAuthorForumContentSummaryAsync_NoMatchingPostsIsNotHidden(bool hasMember)
    {
        var summary = await repository.GetAuthorForumContentSummaryAsync(
            hasMember ? Guid.NewGuid() : null, "Missing Author");
        Assert.Equal(0, summary.PostCount);
        Assert.Equal(0, summary.ThreadCount);
        Assert.False(summary.IsHidden);
    }

    [Fact]
    public void SummaryAuthorPosts_SqlServerUsesDisjointIndexableBranches()
    {
        using var sqlContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer("Server=localhost;Database=QueryShapeOnly;Integrated Security=True;TrustServerCertificate=True")
            .Options);
        var sqlRepository = new EfForumWriteRepository(sqlContext);
        var sql = sqlRepository.SummaryAuthorPosts(Guid.NewGuid(), "Forum Fan")
            .Select(post => new { post.ThreadId, post.IsHidden }).ToQueryString();
        Assert.Contains("UNION ALL", sql, StringComparison.Ordinal);
        Assert.Contains("[AuthorMemberId] IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[AuthorDisplayName] =", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(" OR ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("UPPER(", sql, StringComparison.Ordinal);

        var unlinkedSql = sqlRepository.SummaryAuthorPosts(null, "Forum Fan").ToQueryString();
        Assert.DoesNotContain("UNION", unlinkedSql, StringComparison.Ordinal);
        Assert.Contains("[AuthorMemberId] IS NULL", unlinkedSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateThreadAsync_TruncatesBodyToLegacyColumnLimit()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var longBody = new string('x', 8_100);

        var created = await repository.CreateThreadAsync(new NewForumThread(
            1,
            member.Id,
            member.DisplayName,
            "Long body",
            longBody,
            DateTimeOffset.UtcNow));

        var thread = await dbContext.ModernForumThreads.SingleAsync(thread => thread.LegacyTopicId == created.TopicId);
        var post = await dbContext.ModernForumPosts.SingleAsync(post => post.ThreadId == thread.Id);
        Assert.Equal(8_000, post.BodyHtml.Length);
    }

    [Fact]
    public async Task GetThreadAsync_MapsMissingDatesToMinimum()
    {
        await SeedCategoryAsync();
        dbContext.ModernForumThreads.Add(new ModernForumThreadEntity
        {
            LegacyTopicId = 12345,
            LegacyForumId = 1,
            CategoryId = 1,
            Title = "No dates",
            StartedByDisplayName = "Forum Fan",
            ReplyCount = 0,
            IsSticky = false,
            IsLegacyTopicStarter = true,
            LegacyDiscography = 0,
            StarterAttachCount = 0,
            ImportedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();

        var thread = await repository.GetThreadAsync(12345);

        Assert.NotNull(thread);
        Assert.Equal(DateTimeOffset.MinValue, thread.CreatedAt);
        Assert.Equal(DateTimeOffset.MinValue, thread.LastPostAt);
    }

    [Fact]
    public async Task GetThreadAsync_MapsHiddenState()
    {
        var hiddenAuthor = await SeedMemberAsync();
        var visibleAuthor = await SeedMemberAsync("visible@example.com", "Visible Fan");
        await SeedCategoryAsync();
        var hiddenThread = await repository.CreateThreadAsync(new NewForumThread(
            1, hiddenAuthor.Id, hiddenAuthor.DisplayName, "Hidden thread", "<p>Hidden</p>", DateTimeOffset.UtcNow));
        var visibleThread = await repository.CreateThreadAsync(new NewForumThread(
            1, visibleAuthor.Id, visibleAuthor.DisplayName, "Visible thread", "<p>Visible</p>", DateTimeOffset.UtcNow));

        await repository.HideAuthorForumContentAsync(hiddenAuthor.Id, hiddenAuthor.DisplayName);

        var hidden = await repository.GetThreadAsync(hiddenThread.TopicId);
        var visible = await repository.GetThreadAsync(visibleThread.TopicId);

        Assert.NotNull(hidden);
        Assert.True(hidden.IsHidden);
        Assert.NotNull(visible);
        Assert.False(visible.IsHidden);
    }

    [Fact]
    public async Task GetPostAsync_UsesIndexedThreadIdForArchivedPostPosition_WithoutChangingPost()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var archivedAt = DateTimeOffset.Parse("2009-04-04T12:00:00Z");
        var first = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Archive thread", "<p>Original archive body</p>", archivedAt));
        var other = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Other thread", "<p>Other body</p>", archivedAt));
        var replyId = await repository.CreatePostAsync(new NewForumPost(
            first.TopicId, member.Id, member.DisplayName, "<p>Archived reply</p>", archivedAt.AddMinutes(1)));
        var laterId = await repository.CreatePostAsync(new NewForumPost(
            first.TopicId, member.Id, member.DisplayName, "<p>Later reply</p>", archivedAt.AddMinutes(2)));
        var stored = await dbContext.ModernForumPosts.SingleAsync(post => post.LegacyPostId == replyId);
        stored.AuthorMemberId = null;
        await dbContext.SaveChangesAsync();
        var updatedAt = stored.UpdatedAt;
        executedSql.Clear();

        var post = await repository.GetPostAsync(replyId);

        Assert.NotNull(post);
        Assert.Equal(first.TopicId, post.TopicId);
        Assert.Equal("Archive thread", post.TopicSubject);
        Assert.Equal(2, post.PositionInThread);
        Assert.Null(post.AuthorMemberId);
        Assert.Equal(archivedAt.AddMinutes(1), post.PostedAt);
        Assert.Equal("<p>Archived reply</p>", post.Body);
        var countSql = Assert.Single(executedSql, sql => sql.Contains("COUNT(*)", StringComparison.Ordinal));
        Assert.Contains("\"ThreadId\" =", countSql);
        Assert.DoesNotContain("LegacyThreadTopicId", countSql);
        await dbContext.Entry(stored).ReloadAsync();
        Assert.Equal(updatedAt, stored.UpdatedAt);
        Assert.Equal(0, stored.EditCount);
        Assert.Null(stored.EditedAt);
        Assert.Equal("<p>Archived reply</p>", stored.BodyHtml);
        Assert.Equal(1, (await repository.GetPostAsync(first.StarterPostId))!.PositionInThread);
        Assert.Equal(1, (await repository.GetPostAsync(other.StarterPostId))!.PositionInThread);
        Assert.Equal(3, (await repository.GetPostAsync(laterId))!.PositionInThread);
        Assert.Null(await repository.GetPostAsync(int.MaxValue));
    }

    [Fact]
    public async Task UpdatePostAsync_RejectsEditsAfterWindowExpires()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1,
            member.Id,
            member.DisplayName,
            "Old post",
            "<p>Original</p>",
            DateTimeOffset.UtcNow.AddHours(-3)));

        var result = await repository.UpdatePostAsync(
            created.StarterPostId,
            member.Id,
            "<p>Too late</p>",
            isAdmin: false,
            editWindowMinutes: 60);

        Assert.Equal(ForumPostUpdateStatus.EditWindowExpired, result.Status);
        var post = await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == created.StarterPostId);
        Assert.Equal("<p>Original</p>", post.BodyHtml);
        Assert.Equal(0, post.EditCount);
        Assert.Null(post.EditedAt);
    }

    [Fact]
    public async Task UpdatePostAsync_RejectsNonOwnerWhoIsNotAdmin()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1,
            member.Id,
            member.DisplayName,
            "Owned",
            "<p>Original</p>",
            DateTimeOffset.UtcNow));

        var result = await repository.UpdatePostAsync(
            created.StarterPostId,
            Guid.NewGuid(),
            "<p>Nope</p>",
            isAdmin: false,
            editWindowMinutes: 60);

        Assert.Equal(ForumPostUpdateStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task UpdatePostAsync_AllowsAdminAndPersistsAuthorMemberId()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1,
            member.Id,
            member.DisplayName,
            "Admin target",
            "<p>Original</p>",
            DateTimeOffset.UtcNow.AddDays(-10)));

        var stored = await dbContext.ModernForumPosts.SingleAsync(item => item.LegacyPostId == created.StarterPostId);
        Assert.Equal(member.Id, stored.AuthorMemberId);

        var result = await repository.UpdatePostAsync(
            created.StarterPostId,
            Guid.NewGuid(),
            "<p>Admin rewrite</p>",
            isAdmin: true,
            editWindowMinutes: 60);

        Assert.Equal(ForumPostUpdateStatus.Success, result.Status);
        await dbContext.Entry(stored).ReloadAsync();
        Assert.Equal("<p>Admin rewrite</p>", stored.BodyHtml);
        Assert.Equal(1, stored.EditCount);
        Assert.NotNull(stored.EditedAt);
    }

    [Theory]
    [InlineData(true, 0, ForumPostUpdateStatus.EditingDisabled)]
    [InlineData(true, 60, ForumPostUpdateStatus.EditWindowExpired)]
    [InlineData(false, 0, ForumPostUpdateStatus.Forbidden)]
    [InlineData(false, 60, ForumPostUpdateStatus.Forbidden)]
    public async Task UpdatePostAsync_EligibilityPrecedesConflictAndPreservesStatistics(
        bool isOwner, int window, ForumPostUpdateStatus expectedStatus)
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Discussion", "Original", DateTimeOffset.UtcNow.AddDays(-2)));
        var original = await repository.GetPostAsync(created.StarterPostId);
        var thread = await repository.GetThreadAsync(created.TopicId);
        var category = await dbContext.ModernForumCategories.AsNoTracking().SingleAsync();

        var result = await repository.UpdatePostAsync(created.StarterPostId,
            isOwner ? member.Id : Guid.NewGuid(), "Rejected", false, window, DateTimeOffset.MinValue);

        Assert.Equal(new ForumPostUpdateResult(expectedStatus, created.TopicId, "Discussion"), result);
        Assert.Equal(original, await repository.GetPostAsync(created.StarterPostId));
        Assert.Equal(thread, await repository.GetThreadAsync(created.TopicId));
        var unchanged = await dbContext.ModernForumCategories.AsNoTracking().SingleAsync();
        Assert.Equal(category.LegacyPostCount, unchanged.LegacyPostCount);
        Assert.Equal(category.LastActivityAt, unchanged.LastActivityAt);
        Assert.Equal(category.UpdatedAt, unchanged.UpdatedAt);
        Assert.False(dbContext.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task UpdatePostAsync_StaleTrackedPostReturnsConflictAndReloadsWinner()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Discussion", "Original", DateTimeOffset.UtcNow.AddDays(-2)));
        var original = await repository.GetPostAsync(created.StarterPostId);
        Assert.NotNull(original);
        var winnerTime = DateTime.UtcNow.AddMinutes(-1);
        await dbContext.ModernForumPosts.Where(post => post.LegacyPostId == created.StarterPostId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(post => post.BodyHtml, "Winning edit")
                .SetProperty(post => post.EditCount, 1)
                .SetProperty(post => post.EditedAt, winnerTime)
                .SetProperty(post => post.UpdatedAt, winnerTime));

        var result = await repository.UpdatePostAsync(created.StarterPostId, member.Id,
            "Losing edit", false, -1, original.UpdatedAt);

        Assert.Equal(new ForumPostUpdateResult(ForumPostUpdateStatus.ConcurrencyConflict, created.TopicId, "Discussion"), result);
        var stored = await dbContext.ModernForumPosts.SingleAsync();
        Assert.Equal("Winning edit", stored.BodyHtml);
        Assert.Equal(1, stored.EditCount);
        Assert.Equal(winnerTime, stored.EditedAt);
        Assert.Equal(winnerTime, stored.UpdatedAt);
        Assert.False(dbContext.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task CreateThreadAsync_PollUsesThreadAuthorAndSharesThreadTransaction()
    {
        var member = await SeedMemberAsync();
        await SeedCategoryAsync();
        var createdAt = DateTimeOffset.UtcNow.AddDays(-1);
        var created = await repository.CreateThreadAsync(new NewForumThread(
            1, member.Id, member.DisplayName, "Poll discussion", "Original", createdAt,
            new NewForumPoll("Question?", false, null, null, ["One", "Two"], Guid.NewGuid())));

        var thread = await dbContext.ModernForumThreads.SingleAsync();
        var post = await dbContext.ModernForumPosts.SingleAsync();
        var poll = await dbContext.ForumPolls.SingleAsync();
        Assert.Equal(created.TopicId, thread.LegacyTopicId);
        Assert.Equal(thread.Id, post.ThreadId);
        Assert.Equal(thread.Id, poll.ThreadId);
        Assert.Equal(member.Id, poll.CreatedByMemberId);
        Assert.Equal(createdAt.UtcDateTime, post.UpdatedAt);
        Assert.Equal(createdAt.UtcDateTime, thread.UpdatedAt);
        Assert.Equal(1, (await dbContext.ModernForumCategories.SingleAsync()).LegacyPostCount);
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

    private sealed class RecordingCommandInterceptor(List<string> commands) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            commands.Add(command.CommandText);
            return new ValueTask<InterceptionResult<int>>(result);
        }
    }
}
