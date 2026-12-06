using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class InMemoryForumHoldRepositoryTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Author = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private readonly InMemoryForumWriteRepository writes = new();

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task HeldContent_StaysHiddenUntilApprovedAndDecidesOnce(bool starter, bool approve)
    {
        var holds = new InMemoryForumHoldRepository(writes);
        var created = await writes.CreateThreadAsync(NewThread(starter));
        var postId = starter ? created.StarterPostId : await writes.CreatePostAsync(new NewForumPost(
            created.TopicId, Author, "Fan", "Reply", CreatedAt.AddMinutes(1), Held: true));
        var before = await writes.GetThreadAsync(created.TopicId);
        Assert.NotNull(before);
        Assert.Equal(starter ? 0 : 1, before.PostCount);
        Assert.Equal(CreatedAt, before.LastPostAt);
        Assert.Equal(starter ? 0 : 1, await writes.CountApprovedPostsByMemberAsync(Author));
        await writes.UnhideAuthorForumContentAsync(Author, "Fan");
        Assert.DoesNotContain(writes.GetPostsForTopic(created.TopicId), post => post.PostId == postId);
        Assert.Equal(starter, (await writes.GetThreadAsync(created.TopicId))!.IsHidden);
        var pending = Assert.Single(await holds.ListHeldAsync(-1, 10));
        Assert.Equal(starter, pending.IsTopicStarter);
        Assert.Equal(postId, pending.PostId);
        Assert.Equal(1, await holds.CountHeldAsync());
        Assert.Empty(await holds.ListHeldAsync(0, -1));
        Assert.Empty(await holds.ListHeldAsync(0, 0));
        Assert.Empty(await holds.ListHeldAsync(1, 10));

        var now = CreatedAt.AddHours(1);
        var result = approve ? await holds.ApproveAsync(postId, now) : await holds.RejectAsync(postId, now);
        Assert.Equal(new ForumHoldDecisionResult(ForumHoldDecisionStatus.Success, created.TopicId, starter), result);
        var expected = approve ? ForumHoldDecisionStatus.NotHeld : ForumHoldDecisionStatus.AlreadyRejected;
        Assert.Equal(expected, (await holds.ApproveAsync(postId, now)).Status);
        Assert.Equal(expected, (await holds.RejectAsync(postId, now)).Status);
        await writes.UnhideAuthorForumContentAsync(Author, "Fan");
        var after = await writes.GetThreadAsync(created.TopicId);
        Assert.NotNull(after);
        Assert.Equal(before.PostCount + (approve ? 1 : 0), after.PostCount);
        Assert.Equal(approve ? now : CreatedAt, after.LastPostAt);
        Assert.Equal(starter && !approve, after.IsHidden);
        Assert.Equal(starter && !approve ? now : (DateTimeOffset?)null, after.RejectedAt);
        Assert.Equal(approve, writes.GetPostsForTopic(created.TopicId).Any(post => post.PostId == postId));
        Assert.Equal(before.PostCount + (approve ? 1 : 0), await writes.CountApprovedPostsByMemberAsync(Author));
        Assert.Equal(0, await holds.CountHeldAsync());
        Assert.Empty(await holds.ListHeldAsync(0, 10));
        Assert.Equal(ForumHoldDecisionStatus.NotFound, (await holds.ApproveAsync(int.MaxValue, now)).Status);
        Assert.Equal(ForumHoldDecisionStatus.NotFound, (await holds.RejectAsync(int.MaxValue, now)).Status);
    }

    [Fact]
    public async Task ConcurrentApprovals_OnlyPublishOnce()
    {
        var created = await writes.CreateThreadAsync(NewThread(true));
        var first = new InMemoryForumHoldRepository(writes);
        var second = new InMemoryForumHoldRepository(writes);
        var results = await Task.WhenAll(
            Task.Run(() => first.ApproveAsync(created.StarterPostId, CreatedAt)),
            Task.Run(() => second.ApproveAsync(created.StarterPostId, CreatedAt)));
        Assert.Single(results, result => result.Status == ForumHoldDecisionStatus.Success);
        Assert.Single(results, result => result.Status == ForumHoldDecisionStatus.NotHeld);
        Assert.Equal(1, (await writes.GetThreadAsync(created.TopicId))!.PostCount);
    }

    [Fact]
    public async Task ReplyInHeldThread_DoesNotUnhideStarter()
    {
        var created = await writes.CreateThreadAsync(NewThread(true));
        var reply = await writes.CreatePostAsync(new NewForumPost(
            created.TopicId, Author, "Fan", "Reply", CreatedAt, Held: true));
        var holds = new InMemoryForumHoldRepository(writes);
        Assert.False((await holds.ListHeldAsync(0, 10)).Single(post => post.PostId == reply).IsTopicStarter);
        Assert.False((await holds.ApproveAsync(reply, CreatedAt)).IsTopicStarter);
        Assert.True((await writes.GetThreadAsync(created.TopicId))!.IsHidden);
        Assert.Equal(created.StarterPostId, Assert.Single(await holds.ListHeldAsync(0, 10)).PostId);
    }

    [Fact]
    public async Task ReplyToSeedTopic_IsNotStarter()
    {
        const int topicId = 1002;
        var before = await writes.GetThreadAsync(topicId);
        Assert.NotEqual(DateTimeOffset.MinValue, before!.LastPostAt);
        var reply = await writes.CreatePostAsync(new NewForumPost(topicId, Author, "Fan", "Reply", CreatedAt, Held: true));
        var holds = new InMemoryForumHoldRepository(writes);
        Assert.Equal(before.LastPostAt, (await writes.GetThreadAsync(topicId))!.LastPostAt);
        Assert.Equal(before.PostCount, (await writes.GetThreadAsync(topicId))!.PostCount);
        Assert.Equal(reply, (await holds.GetHeldAsync(reply))!.PostId);
        Assert.False(Assert.Single(await holds.ListHeldAsync(0, 10)).IsTopicStarter);
        Assert.False((await holds.ApproveAsync(reply, CreatedAt)).IsTopicStarter);
        Assert.Null(await holds.GetHeldAsync(reply));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_RefusesWhenAuthorIsSuspended(bool starter)
    {
        var members = new InMemoryMemberAccountRepository();
        await members.CreateAsync(new QueenZone.Data.Entities.MemberAccount
        {
            Id = Author,
            Email = "fan@example.test",
            DisplayName = "Fan",
            CreatedAt = CreatedAt.UtcDateTime,
            IsSuspended = true,
        });
        var holds = new InMemoryForumHoldRepository(writes, members);
        var created = await writes.CreateThreadAsync(NewThread(starter));
        var postId = starter ? created.StarterPostId : await writes.CreatePostAsync(new NewForumPost(
            created.TopicId, Author, "Fan", "Reply", CreatedAt.AddMinutes(1), Held: true));

        var result = await holds.ApproveAsync(postId, CreatedAt.AddHours(1));
        Assert.Equal(ForumHoldDecisionStatus.AuthorSuspended, result.Status);
        Assert.Equal(created.TopicId, result.TopicId);
        Assert.Equal(starter, result.IsTopicStarter);
        Assert.Equal(starter, (await writes.GetThreadAsync(created.TopicId))!.IsHidden);
        Assert.Equal(postId, (await holds.GetHeldAsync(postId))!.PostId);
        Assert.DoesNotContain(writes.GetPostsForTopic(created.TopicId), post => post.PostId == postId && !post.IsHidden);
    }

    [Fact]
    public async Task Approve_with_stale_updated_at_leaves_the_post_held()
    {
        var holds = new InMemoryForumHoldRepository(writes);
        var created = await writes.CreateThreadAsync(NewThread(true));
        var held = await holds.GetHeldAsync(created.StarterPostId);
        Assert.NotNull(held);
        var stale = await holds.ApproveAsync(
            created.StarterPostId,
            CreatedAt.AddHours(1),
            new ForumHoldDecisionContext(ExpectedUpdatedAt: CreatedAt.AddMinutes(1)));
        Assert.Equal(ForumHoldDecisionStatus.ConcurrencyConflict, stale.Status);
        Assert.Equal(created.StarterPostId, (await holds.GetHeldAsync(created.StarterPostId))!.PostId);

        var approved = await holds.ApproveAsync(
            created.StarterPostId,
            CreatedAt.AddHours(1),
            new ForumHoldDecisionContext(ExpectedUpdatedAt: held!.UpdatedAt));
        Assert.Equal(ForumHoldDecisionStatus.Success, approved.Status);
        Assert.Null(await holds.GetHeldAsync(created.StarterPostId));
    }

    [Fact]
    public async Task InMemoryHost_RegistersHoldsOverTheSameWriteStore()
    {
        using var provider = new ServiceCollection().AddQueenZoneInMemoryData().BuildServiceProvider();
        var write = provider.GetRequiredService<IForumWriteRepository>();
        var holds = provider.GetRequiredService<IForumHoldRepository>();
        var created = await write.CreateThreadAsync(NewThread(true));
        Assert.Equal(created.StarterPostId, Assert.Single(await holds.ListHeldAsync(0, 10)).PostId);
        Assert.Equal(ForumHoldDecisionStatus.Success, (await holds.ApproveAsync(created.StarterPostId, CreatedAt)).Status);
        Assert.False((await write.GetThreadAsync(created.TopicId))!.IsHidden);
    }

    private static NewForumThread NewThread(bool held) =>
        new(1, Author, "Fan", "Held topic", "Body", CreatedAt, Held: held);
}
