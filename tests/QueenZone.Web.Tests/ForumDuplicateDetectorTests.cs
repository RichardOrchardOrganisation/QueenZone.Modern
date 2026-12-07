using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumDuplicateDetectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MemberId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private const string LongBody =
        "please buy these official queen merch posters today from fans now";

    [Fact]
    public void Normalize_strips_tags_scheme_and_punctuation()
    {
        var normalized = ForumDuplicateDetector.Normalize(
            "<p>See HTTPS://www.Example.com/path, folks!</p>");
        Assert.Equal("see example com path folks", normalized);
    }

    [Fact]
    public void Short_bodies_are_ignored()
    {
        Assert.True(ForumDuplicateDetector.Normalize("Thanks all!").Length
            < ForumDuplicateDetector.MinNormalizedLength);
    }

    [Fact]
    public void Jaccard_of_identical_shingles_is_one()
    {
        var shingles = ForumDuplicateDetector.WordShingles(
            ForumDuplicateDetector.Normalize(LongBody));
        Assert.Equal(1, ForumDuplicateDetector.Jaccard(shingles, shingles));
        Assert.Equal(0, ForumDuplicateDetector.Jaccard(shingles, new HashSet<string>()));
        Assert.Empty(ForumDuplicateDetector.WordShingles("only two"));
    }

    [Fact]
    public void Host_reuse_treats_timeouts_as_a_match_and_ignores_empty_scans()
    {
        var timedOut = new ForumLinkScan(["!"], TimedOut: true);
        var kinpict = new ForumLinkScan(["kinpict.com"], TimedOut: false);
        var empty = new ForumLinkScan([], TimedOut: false);
        var other = new ForumLinkScan(["spam.example"], TimedOut: false);

        Assert.True(ForumDuplicateDetector.ReusesHost(timedOut, [empty]));
        Assert.True(ForumDuplicateDetector.ReusesHost(kinpict, [timedOut]));
        Assert.True(ForumDuplicateDetector.ReusesHost(kinpict, [other, kinpict]));
        Assert.False(ForumDuplicateDetector.ReusesHost(empty, [kinpict]));
        Assert.False(ForumDuplicateDetector.ReusesHost(kinpict, [other]));
    }

    [Fact]
    public async Task Exact_match_inside_ten_minutes_is_rejected_for_everyone()
    {
        var detector = await CreateWithPostAsync(LongBody, Now.AddMinutes(-5));
        var decision = await detector.EvaluateCreateAsync(MemberId, LongBody, isNew: false, Now);
        Assert.Equal(ForumDuplicateKind.Exact, decision.Kind);
        Assert.False(decision.ShouldHold);
    }

    [Fact]
    public async Task Exact_match_outside_ten_minutes_is_not_rejected()
    {
        var detector = await CreateWithPostAsync(LongBody, Now.AddMinutes(-11));
        var decision = await detector.EvaluateCreateAsync(MemberId, LongBody, isNew: false, Now);
        Assert.Equal(ForumDuplicateKind.None, decision.Kind);
    }

    [Fact]
    public async Task Near_duplicate_holds_new_members_and_allows_established()
    {
        var previous = LongBody;
        var current = "please buy these official queen merch posters today from fans shop";
        var detector = await CreateWithPostAsync(previous, Now.AddMinutes(-30));
        var held = await detector.EvaluateCreateAsync(MemberId, current, isNew: true, Now);
        var allowed = await detector.EvaluateCreateAsync(MemberId, current, isNew: false, Now);
        Assert.Equal(ForumDuplicateKind.Near, held.Kind);
        Assert.True(held.ShouldHold);
        Assert.Equal(ForumDuplicateKind.None, allowed.Kind);
    }

    [Fact]
    public async Task Link_host_reuse_holds_new_members_only()
    {
        const string first = "Check this gallery at https://kinpict.com/one unique wording here";
        const string second = "Totally different sentence about https://kinpict.com/two tonight";
        var detector = await CreateWithPostAsync(first, Now.AddHours(-2));
        var held = await detector.EvaluateCreateAsync(MemberId, second, isNew: true, Now);
        var allowed = await detector.EvaluateCreateAsync(MemberId, second, isNew: false, Now);
        Assert.Equal(ForumDuplicateKind.LinkHostReuse, held.Kind);
        Assert.Equal(ForumDuplicateKind.None, allowed.Kind);
    }

    [Fact]
    public async Task Short_body_is_not_a_duplicate()
    {
        var detector = await CreateWithPostAsync("Thanks!", Now.AddMinutes(-1));
        var decision = await detector.EvaluateCreateAsync(MemberId, "Thanks!", isNew: true, Now);
        Assert.Equal(ForumDuplicateKind.None, decision.Kind);
    }

    [Fact]
    public async Task Hold_mode_off_still_rejects_exact_but_skips_near_hold()
    {
        var options = new ForumAntiSpamOptions();
        options.NewMember.HoldMode = ForumHoldMode.Off;
        var current = "please buy these official queen merch posters today from fans shop";
        var detector = await CreateWithPostAsync(LongBody, Now.AddMinutes(-5), options);
        var exact = await detector.EvaluateCreateAsync(MemberId, LongBody, isNew: true, Now);
        var near = await detector.EvaluateCreateAsync(MemberId, current, isNew: true, Now);
        Assert.Equal(ForumDuplicateKind.Exact, exact.Kind);
        Assert.Equal(ForumDuplicateKind.None, near.Kind);

        const string first = "Check this gallery at https://kinpict.com/one unique wording here";
        const string second = "Totally different sentence about https://kinpict.com/two tonight";
        var hostDetector = await CreateWithPostAsync(first, Now.AddHours(-2), options);
        var reused = await hostDetector.EvaluateCreateAsync(MemberId, second, isNew: true, Now);
        Assert.Equal(ForumDuplicateKind.None, reused.Kind);
    }

    [Fact]
    public async Task Default_repository_recent_list_is_empty()
    {
        IForumWriteRepository writes = new LockedForumWriteRepository();
        Assert.Empty(await writes.ListRecentPostsByMemberAsync(MemberId, Now, 20));
    }

    [Fact]
    public async Task Hidden_and_held_posts_count_toward_duplicates()
    {
        var writes = new InMemoryForumWriteRepository();
        await writes.CreatePostAsync(new NewForumPost(
            1002, MemberId, "Fan", LongBody, Now.AddMinutes(-2), Held: true));
        var detector = Create(writes);
        var decision = await detector.EvaluateCreateAsync(MemberId, LongBody, isNew: true, Now);
        Assert.Equal(ForumDuplicateKind.Exact, decision.Kind);
    }

    private static ForumDuplicateDetector Create(
        IForumWriteRepository writes, ForumAntiSpamOptions? options = null)
    {
        var antiSpam = Options.Create(options ?? new ForumAntiSpamOptions());
        return new ForumDuplicateDetector(writes, antiSpam, new ForumLinkExtractor(antiSpam));
    }

    private static async Task<ForumDuplicateDetector> CreateWithPostAsync(
        string body, DateTimeOffset postedAt, ForumAntiSpamOptions? options = null)
    {
        var writes = new InMemoryForumWriteRepository();
        await writes.CreatePostAsync(new NewForumPost(1002, MemberId, "Fan", body, postedAt));
        return Create(writes, options);
    }
}
