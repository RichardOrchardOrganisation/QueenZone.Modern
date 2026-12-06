using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

public sealed class ForumHoldDecisionEffectsTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid AuthorId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task Success_MarksTrustedAndKeepsAuthorOnTheLog()
    {
        var members = await MembersAsync();
        var logs = new InMemoryForumModerationLogRepository();
        var decision = new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, 17, true);

        await ForumHoldDecisionEffects.ApplyAsync(
            decision, Context(17, AuthorId), AuthorId, Now, members, logs, CancellationToken.None);

        Assert.Equal(Now, (await members.FindByIdAsync(AuthorId))!.ForumTrustedAt);
        var entry = Assert.Single(await logs.ListForPostAsync(9));
        Assert.Equal(17, entry.TopicId);
        Assert.Equal(nameof(ForumHoldDecisionStatus.Success), entry.Result);
        Assert.Equal(AuthorId, entry.AuthorMemberId);
    }

    [Fact]
    public async Task AuthorSuspended_KeepsAuthorAndDoesNotTrust()
    {
        var members = await MembersAsync();
        var logs = new InMemoryForumModerationLogRepository();
        var decision = new ForumHoldDecisionResult(ForumHoldDecisionStatus.AuthorSuspended, 17, true);

        await ForumHoldDecisionEffects.ApplyAsync(
            decision, Context(17, AuthorId), AuthorId, Now, members, logs, CancellationToken.None);

        Assert.Null((await members.FindByIdAsync(AuthorId))!.ForumTrustedAt);
        var entry = Assert.Single(await logs.ListForPostAsync(9));
        Assert.Equal(17, entry.TopicId);
        Assert.Equal(nameof(ForumHoldDecisionStatus.AuthorSuspended), entry.Result);
        Assert.Equal(AuthorId, entry.AuthorMemberId);
    }

    [Theory]
    [InlineData(ForumHoldDecisionStatus.NotHeld)]
    [InlineData(ForumHoldDecisionStatus.AlreadyRejected)]
    [InlineData(ForumHoldDecisionStatus.NotFound)]
    [InlineData(ForumHoldDecisionStatus.ConcurrencyConflict)]
    public async Task FailedClaim_LogsTopicIdZeroAndClearsAuthor(ForumHoldDecisionStatus status)
    {
        var members = await MembersAsync();
        var logs = new InMemoryForumModerationLogRepository();
        var decision = new ForumHoldDecisionResult(status, 17, true);

        await ForumHoldDecisionEffects.ApplyAsync(
            decision, Context(17, AuthorId), AuthorId, Now, members, logs, CancellationToken.None);

        Assert.Null((await members.FindByIdAsync(AuthorId))!.ForumTrustedAt);
        var entry = Assert.Single(await logs.ListForPostAsync(9));
        Assert.Equal(0, entry.TopicId);
        Assert.Equal(status.ToString(), entry.Result);
        Assert.Null(entry.AuthorMemberId);
    }

    [Fact]
    public async Task MissingContextOrStores_IsANoOp()
    {
        var members = await MembersAsync();
        var logs = new InMemoryForumModerationLogRepository();
        var success = new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, 17, true);

        await ForumHoldDecisionEffects.ApplyAsync(
            success, null, AuthorId, Now, members, logs, CancellationToken.None);
        await ForumHoldDecisionEffects.ApplyAsync(
            success, Context(17, AuthorId), AuthorId, Now, null, null, CancellationToken.None);

        Assert.Null((await members.FindByIdAsync(AuthorId))!.ForumTrustedAt);
        Assert.Empty(await logs.ListForPostAsync(9));
    }

    private static NewForumModerationLog SeedLog(int topicId, Guid? authorId) =>
        new(9, topicId, ForumModerationActions.ApproveAndTrust, string.Empty, "admin@test.local", Now, authorId);

    private static ForumHoldDecisionContext Context(int topicId, Guid? authorId) =>
        new(SeedLog(topicId, authorId), authorId);

    private static async Task<InMemoryMemberAccountRepository> MembersAsync()
    {
        var members = new InMemoryMemberAccountRepository();
        await members.CreateAsync(new MemberAccount
        {
            Id = AuthorId,
            Email = "author@example.test",
            DisplayName = "Author",
            CreatedAt = Now.AddDays(-1),
        });
        return members;
    }
}
