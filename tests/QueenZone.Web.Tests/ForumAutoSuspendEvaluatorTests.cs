using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumAutoSuspendEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 6, 3, 6, 10, TimeSpan.Zero);
    private static readonly Guid MemberId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task Fires_on_third_link_post_within_window_for_zero_approved_new_member()
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedLinkPostsAsync(writes, 3, Now.AddMinutes(-5));
        Assert.True(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Does_not_fire_after_two_link_posts()
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedLinkPostsAsync(writes, 2, Now.AddMinutes(-5));
        Assert.False(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Does_not_fire_for_established_member()
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedLinkPostsAsync(writes, 3, Now.AddMinutes(-5));
        Assert.False(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-30), approved: 3));
    }

    [Fact]
    public async Task Does_not_fire_when_member_has_an_approved_post()
    {
        var writes = new InMemoryForumWriteRepository();
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "Earlier approved", Now.AddDays(-1)));
        await SeedLinkPostsAsync(writes, 3, Now.AddMinutes(-5));
        Assert.False(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Does_not_fire_when_link_posts_are_outside_the_window()
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedLinkPostsAsync(writes, 3, Now.AddMinutes(-31));
        Assert.False(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Counts_held_and_hidden_link_posts()
    {
        var writes = new InMemoryForumWriteRepository();
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "See https://kinpict.com/1", Now.AddMinutes(-10), Held: true));
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "See https://vidextend.com/2", Now.AddMinutes(-8)));
        await writes.HideAuthorForumContentAsync(MemberId, "Fan");
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "See https://postergenai.com/3", Now.AddMinutes(-1), Held: true));
        Assert.Equal(0, await writes.CountApprovedPostsByMemberAsync(MemberId));
        Assert.True(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Ignores_allowlisted_hosts()
    {
        var writes = new InMemoryForumWriteRepository();
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "Watch https://www.youtube.com/watch?v=abc", Now.AddMinutes(-10), Held: true));
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "Wiki https://en.wikipedia.org/wiki/Queen", Now.AddMinutes(-8), Held: true));
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", "See https://kinpict.com/only-one", Now.AddMinutes(-1), Held: true));
        Assert.False(await ShouldSuspendAsync(writes, Now.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task Unknown_age_and_trusted_members_are_not_new()
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedLinkPostsAsync(writes, 3, Now.AddMinutes(-5));
        Assert.False(await ShouldSuspendAsync(writes, accountCreatedAt: null));
        Assert.False(await ShouldSuspendAsync(
            writes, Now.UtcDateTime.AddDays(-1), forumTrustedAt: Now.UtcDateTime));
    }

    private static ForumAutoSuspendEvaluator Create(IForumWriteRepository writes)
    {
        var options = Options.Create(new ForumAntiSpamOptions());
        return new ForumAutoSuspendEvaluator(writes, options, new ForumLinkExtractor(options));
    }

    private static Task<bool> ShouldSuspendAsync(
        IForumWriteRepository writes,
        DateTime? accountCreatedAt,
        DateTime? forumTrustedAt = null,
        int approved = 0) =>
        SeedApprovedThenEvaluateAsync(writes, accountCreatedAt, forumTrustedAt, approved);

    private static async Task<bool> SeedApprovedThenEvaluateAsync(
        IForumWriteRepository writes,
        DateTime? accountCreatedAt,
        DateTime? forumTrustedAt,
        int approved)
    {
        for (var i = 0; i < approved; i++)
        {
            await writes.CreatePostAsync(new NewForumPost(
                1002, MemberId, "Fan", $"Approved {i}", Now.AddDays(-2)));
        }

        return await Create(writes).ShouldSuspendAsync(
            MemberId, accountCreatedAt, forumTrustedAt, Now);
    }

    private static async Task SeedLinkPostsAsync(
        InMemoryForumWriteRepository writes, int count, DateTimeOffset postedAt)
    {
        string[] hosts = ["kinpict.com", "vidextend.com", "postergenai.com", "imagemotionai.com"];
        for (var i = 0; i < count; i++)
        {
            await writes.CreatePostAsync(new NewForumPost(
                1002, MemberId, "Fan", $"Burst https://{hosts[i % hosts.Length]}/{i}",
                postedAt.AddSeconds(i), Held: true));
        }
    }
}
