using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumHoldEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MemberId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task New_member_non_allowlisted_link_is_held()
    {
        var evaluation = await EvaluateCreateAsync(Now.UtcDateTime.AddDays(-1), "See https://kinpict.com/x");
        Assert.True(evaluation.Hold);
        Assert.True(evaluation.IsNew);
    }

    [Theory]
    [InlineData("Visit evil.com.")]
    [InlineData("evil.com.au")]
    [InlineData("evil.com.uk")]
    [InlineData("evil.com.nz")]
    [InlineData("evil.com.Next")]
    [InlineData("go to evil.com.Buy now")]
    [InlineData("evil.com.hk/x")]
    [InlineData("evil.net.cn")]
    public async Task New_member_bare_host_with_trailing_dot_or_extra_label_is_held(string body)
    {
        var evaluation = await EvaluateCreateAsync(Now.UtcDateTime.AddDays(-1), body);
        Assert.True(evaluation.Hold);
        Assert.True(evaluation.IsNew);
    }

    [Fact]
    public async Task Allowlisted_link_is_not_held_for_new_member()
    {
        var evaluation = await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-1), "Watch https://www.youtube.com/watch?v=abc");
        Assert.False(evaluation.Hold);
        Assert.True(evaluation.IsNew);
    }

    [Fact]
    public async Task Trusted_member_link_is_not_held()
    {
        var evaluation = await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-1), "See https://kinpict.com/x", forumTrustedAt: Now.UtcDateTime);
        Assert.False(evaluation.Hold);
        Assert.False(evaluation.IsNew);
    }

    [Fact]
    public async Task Unknown_age_is_established_and_not_held()
    {
        var evaluation = await EvaluateCreateAsync(null, "See https://kinpict.com/x");
        Assert.False(evaluation.Hold);
        Assert.False(evaluation.IsNew);
    }

    [Fact]
    public async Task Established_member_is_held_only_over_max_links()
    {
        var eleven = string.Join(' ', Enumerable.Range(0, 11).Select(i => $"https://spam{i}.example/x"));
        Assert.True((await EvaluateCreateAsync(Now.UtcDateTime.AddDays(-30), eleven, approved: 3)).Hold);
        Assert.False((await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-30), "See https://kinpict.com/x", approved: 3)).Hold);
    }

    [Fact]
    public async Task Hold_mode_all_holds_new_member_without_links()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.HoldMode = ForumHoldMode.All;
        var evaluation = await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-1), "No links here", options: options);
        Assert.True(evaluation.Hold);
    }

    [Fact]
    public async Task System_author_is_never_held()
    {
        var evaluation = await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-1), "https://kinpict.com/x", trustedSystemAuthor: true);
        Assert.False(evaluation.Hold);
    }

    [Fact]
    public async Task Edit_rejects_new_host_for_new_member_and_allows_established()
    {
        Assert.True(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-1), "Hello fans", "Hello https://kinpict.com", isAdmin: false, alreadyHeld: false));
        Assert.False(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-30), "Hello fans", "Hello https://kinpict.com", isAdmin: false, alreadyHeld: false,
            approved: 3));
        Assert.False(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-1), "Hello fans", "Hello https://kinpict.com", isAdmin: true, alreadyHeld: false));
        Assert.False(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-1), "Hello fans", "Hello https://kinpict.com", isAdmin: false, alreadyHeld: true));
    }

    [Fact]
    public async Task Edit_rejects_established_member_over_max_links()
    {
        var eleven = string.Join(' ', Enumerable.Range(0, 11).Select(i => $"https://spam{i}.example/x"));
        Assert.True(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-30), "Hello fans", eleven, isAdmin: false, alreadyHeld: false, approved: 3));
        Assert.False(await ShouldRejectEditAsync(
            Now.UtcDateTime.AddDays(-30), "Hello fans", "Hello https://kinpict.com", isAdmin: false, alreadyHeld: false,
            approved: 3));
    }

    [Fact]
    public void Timed_out_scan_is_held_for_established_members()
    {
        Assert.True(ForumHoldEvaluator.ShouldHold(
            isNew: false, new ForumLinkScan([], TimedOut: true), new ForumAntiSpamOptions()));
    }

    [Fact]
    public void Hold_mode_off_does_not_hold_a_timed_out_scan()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.HoldMode = ForumHoldMode.Off;
        Assert.False(ForumHoldEvaluator.ShouldHold(
            isNew: true, new ForumLinkScan([], TimedOut: true), options));
        Assert.False(ForumHoldEvaluator.ShouldHold(
            isNew: false, new ForumLinkScan(["spam.example"], TimedOut: false), options));
    }

    [Fact]
    public async Task Hold_mode_off_skips_create_scan()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.HoldMode = ForumHoldMode.Off;
        var eleven = string.Join(' ', Enumerable.Range(0, 11).Select(i => $"https://spam{i}.example/x"));
        var evaluation = await EvaluateCreateAsync(
            Now.UtcDateTime.AddDays(-1), eleven, options: options);
        Assert.False(evaluation.Hold);
        Assert.True(evaluation.IsNew);
    }

    [Fact]
    public async Task Edit_hold_mode_off_does_not_reject_new_hosts()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.HoldMode = ForumHoldMode.Off;
        var writes = new InMemoryForumWriteRepository();
        var evaluator = Create(writes, options);
        Assert.False(await evaluator.ShouldRejectEditAsync(
            new ForumMemberContext(MemberId, Now.UtcDateTime.AddDays(-1), null),
            "Hello fans", "Hello https://kinpict.com", isAdmin: false, alreadyHeld: false, Now));
    }

    [Fact]
    public async Task Pathological_body_does_not_throw()
    {
        var body = string.Create(100_000, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = (i & 1) == 0 ? 'a' : '-';
            }
        });
        var evaluation = await EvaluateCreateAsync(Now.UtcDateTime.AddDays(-1), body);
        Assert.False(evaluation.Hold);
    }

    private static ForumHoldEvaluator Create(
        IForumWriteRepository writes, ForumAntiSpamOptions? options = null)
    {
        var antiSpam = Options.Create(options ?? new ForumAntiSpamOptions());
        return new ForumHoldEvaluator(writes, antiSpam, new ForumLinkExtractor(antiSpam));
    }

    private static async Task<ForumHoldEvaluation> EvaluateCreateAsync(
        DateTime? createdAt,
        string body,
        DateTime? forumTrustedAt = null,
        bool trustedSystemAuthor = false,
        int approved = 0,
        ForumAntiSpamOptions? options = null)
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedApprovedAsync(writes, approved);
        return await Create(writes, options).EvaluateCreateAsync(
            MemberId, createdAt, forumTrustedAt, body, trustedSystemAuthor, Now);
    }

    private static async Task<bool> ShouldRejectEditAsync(
        DateTime? createdAt,
        string previous,
        string next,
        bool isAdmin,
        bool alreadyHeld,
        int approved = 0)
    {
        var writes = new InMemoryForumWriteRepository();
        await SeedApprovedAsync(writes, approved);
        return await Create(writes).ShouldRejectEditAsync(
            new ForumMemberContext(MemberId, createdAt, null), previous, next, isAdmin, alreadyHeld, Now);
    }

    private static async Task SeedApprovedAsync(InMemoryForumWriteRepository writes, int approved)
    {
        for (var i = 0; i < approved; i++)
        {
            await writes.CreatePostAsync(new NewForumPost(1002, MemberId, "Fan", "Earlier", Now.AddDays(-2)));
        }
    }
}
