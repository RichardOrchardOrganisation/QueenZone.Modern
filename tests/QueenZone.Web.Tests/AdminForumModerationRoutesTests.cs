using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;
using QueenZone.Web.Pages.Admin.Forum.Moderation;

namespace QueenZone.Web.Tests;

public sealed partial class AdminForumModerationRoutesTests : IClassFixture<QueenZoneWebApplicationFactory>
{
    private const string AdminEmail = "admin@test.local";
    private static readonly DateTimeOffset HeldAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly QueenZoneWebApplicationFactory factory;

    public AdminForumModerationRoutesTests(QueenZoneWebApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task Get_RequiresAdminAuthentication()
    {
        using var anonymous = factory.CreateAnonymousClient(allowAutoRedirect: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/admin/forum/moderation")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync("/admin/forum/moderation/1/approve", null)).StatusCode);

        using var stranger = factory.CreateAdminClient("stranger@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync("/admin/forum/moderation")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await stranger.PostAsync("/admin/forum/moderation/1/reject", null)).StatusCode);

        using var admin = factory.CreateAdminClient(AdminEmail);
        var body = await admin.GetStringAsync("/admin/forum/moderation");
        Assert.Contains("data-testid=\"admin-forum-moderation-index\"", body);
        Assert.Contains("data-testid=\"admin-forum-moderation-auto-suspend\"", body);
        Assert.Contains("Forum moderation", body);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync(
                $"/admin/forum/moderation/members/{Guid.NewGuid()}/reinstate", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await stranger.PostAsync(
                $"/admin/forum/moderation/members/{Guid.NewGuid()}/reinstate", null)).StatusCode);
    }

    [Fact]
    public async Task Queue_ListsHeldPostAndApprovesIt()
    {
        var author = await CreateMemberAsync("Held approve author");
        var created = await CreateHeldThreadAsync(author, "Held approve body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        queue = System.Net.WebUtility.HtmlDecode(queue);
        Assert.Contains("Held approve body", queue);
        Assert.Contains("Held approve author", queue);
        Assert.Contains("Thread starter", queue);
        Assert.Contains($"/admin/forum/moderation/{created.StarterPostId}/approve", queue);
        Assert.Contains("Approve and trust", queue);
        Assert.Contains("name=\"ExpectedUpdatedAt\"", queue);
        Assert.Contains(ForumHoldReason.Duplicate, queue);

        using var approved = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/approve",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);
        Assert.Equal("/admin/forum/moderation", approved.Headers.Location!.OriginalString);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Post approved.", after);
        Assert.DoesNotContain("Held approve body", after);
        Assert.False((await Writes().GetThreadAsync(created.TopicId))!.IsHidden);
        var logs = await Logs().ListForPostAsync(created.StarterPostId);
        var entry = Assert.Single(logs);
        Assert.Equal(nameof(ForumModerationAction.Approve), entry.Action);
        Assert.Equal(nameof(ForumHoldDecisionStatus.Success), entry.Result);
        Assert.Equal(AdminEmail, entry.ActorEmail);
        Assert.Equal(author.Id, entry.AuthorMemberId);
    }

    [Fact]
    public async Task Queue_RejectsHeldPostAndKeepsItHidden()
    {
        var author = await CreateMemberAsync("Held reject author");
        var created = await CreateHeldThreadAsync(author, "Held reject body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        using var rejected = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/reject",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, rejected.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Post rejected. It stays hidden.", after);
        Assert.DoesNotContain("Held reject body", after);
        Assert.True((await Writes().GetThreadAsync(created.TopicId))!.IsHidden);
        var logs = await Logs().ListForPostAsync(created.StarterPostId);
        Assert.Equal(nameof(ForumModerationAction.Reject), Assert.Single(logs).Action);
    }

    [Fact]
    public async Task ApproveAndTrust_SetsForumTrustedAt()
    {
        var author = await CreateMemberAsync("Held trust author");
        var created = await CreateHeldThreadAsync(author, "Held trust body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        using var trusted = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/approveAndTrust",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, trusted.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Post approved and the member is now trusted.", after);
        var account = await Members().FindByIdAsync(author.Id);
        Assert.NotNull(account!.ForumTrustedAt);
        Assert.Equal(nameof(ForumModerationAction.ApproveAndTrust),
            Assert.Single(await Logs().ListForPostAsync(created.StarterPostId)).Action);
    }

    [Fact]
    public async Task RejectAndSuspend_SuspendsAuthor()
    {
        var author = await CreateMemberAsync("Held suspend author");
        var created = await CreateHeldThreadAsync(author, "Held suspend body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        using var suspended = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/rejectAndSuspend",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, suspended.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Post rejected and the member is suspended.", after);
        Assert.True((await Members().FindByIdAsync(author.Id))!.IsSuspended);
        Assert.Equal(nameof(ForumModerationAction.RejectAndSuspend),
            Assert.Single(await Logs().ListForPostAsync(created.StarterPostId)).Action);
    }

    [Fact]
    public async Task ConcurrentLoser_IsLoggedAndDoesNotUnhide()
    {
        var author = await CreateMemberAsync("Held loser author");
        var created = await CreateHeldThreadAsync(author, "Held loser body");
        using var winner = factory.CreateAdminClient(AdminEmail);
        using var loser = factory.CreateAdminClient(AdminEmail);
        var queue = await winner.GetStringAsync("/admin/forum/moderation");
        using var first = await winner.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/approve",
            Form(queue));
        using var second = await loser.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/reject",
            Form(await loser.GetStringAsync("/admin/forum/moderation")));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await loser.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains(ForumModerationService.AlreadyDecidedMessage, after);
        Assert.False((await Writes().GetThreadAsync(created.TopicId))!.IsHidden);
        var logs = await Logs().ListForPostAsync(created.StarterPostId);
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, log => log.Result == nameof(ForumHoldDecisionStatus.Success)
            && log.Action == nameof(ForumModerationAction.Approve));
        Assert.Contains(logs, log => log.Result == nameof(ForumHoldDecisionStatus.NotHeld)
            && log.Action == nameof(ForumModerationAction.Reject)
            && log.TopicId == 0
            && log.AuthorMemberId is null);
    }

    [Fact]
    public async Task Approve_RefusesSuspendedAuthorAndKeepsThreadHidden()
    {
        var author = await CreateMemberAsync("Held suspended author");
        await Members().SuspendAsync(author.Id, "spam", AdminEmail, DateTime.UtcNow);
        var created = await CreateHeldThreadAsync(author, "Held suspended body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Held suspended body", queue);
        Assert.Contains(ForumModerationService.AuthorSuspendedMessage, queue);
        Assert.DoesNotContain($"/admin/forum/moderation/{created.StarterPostId}/approve\"", queue);
        Assert.Contains($"/admin/forum/moderation/{created.StarterPostId}/reject", queue);

        using var approved = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/approve",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);
        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains(ForumModerationService.AuthorSuspendedMessage, after);
        Assert.Contains("Held suspended body", after);
        Assert.True((await Writes().GetThreadAsync(created.TopicId))!.IsHidden);
        Assert.Null((await Members().FindByIdAsync(author.Id))!.ForumTrustedAt);
        Assert.Equal(nameof(ForumHoldDecisionStatus.AuthorSuspended),
            Assert.Single(await Logs().ListForPostAsync(created.StarterPostId)).Result);
    }

    [Fact]
    public async Task RejectAndSuspend_WhenAuthorAlreadySuspended_RejectsWithoutChangingSuspension()
    {
        var author = await CreateMemberAsync("Already suspended author");
        await Members().SuspendAsync(author.Id, "prior", AdminEmail, DateTime.UtcNow);
        var created = await CreateHeldThreadAsync(author, "Already suspended body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        using var rejected = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/rejectAndSuspend",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, rejected.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Post rejected and the member is suspended.", after);
        var account = await Members().FindByIdAsync(author.Id);
        Assert.True(account!.IsSuspended);
        Assert.Equal("prior", account.SuspendedReason);
        Assert.DoesNotContain("Already suspended body", after);
    }

    [Fact]
    public async Task Queue_ListsHeldReplyAndTrustedAuthor()
    {
        var author = await CreateMemberAsync("Trusted reply author");
        await Members().MarkForumTrustedAsync(author.Id, HeldAt.UtcDateTime);
        var created = await CreateHeldThreadAsync(author, "Trusted starter body");
        var replyId = await Writes().CreatePostAsync(new NewForumPost(
            created.TopicId, author.Id, author.DisplayName, "Trusted reply body", HeldAt.AddMinutes(1), Held: true));
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Trusted starter body", queue);
        Assert.Contains("Trusted reply body", queue);
        Assert.Contains("Trusted", queue);
        Assert.Contains($"data-post-id=\"{created.StarterPostId}\"", queue);
        Assert.Contains($"data-post-id=\"{replyId}\"", queue);
        Assert.Contains($"/admin/forum/moderation/{replyId}/approve", queue);
    }

    [Fact]
    public async Task Queue_PaginatesHeldPosts()
    {
        var holds = factory.Services.GetRequiredService<IForumHoldRepository>();
        var createdIds = new List<int>();
        try
        {
            for (var i = 0; i < ForumModerationService.PageSize + 1; i++)
            {
                var created = await CreateHeldThreadAsync(
                    await CreateMemberAsync($"Paged author {i}"), $"Paged body {i}");
                createdIds.Add(created.StarterPostId);
            }

            using var admin = factory.CreateAdminClient(AdminEmail);
            var page1 = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
            Assert.Contains("Page 1 of ", page1);
            Assert.Contains("/admin/forum/moderation?pageNumber=2", page1);
            Assert.DoesNotContain("/admin/forum/moderation?pageNumber=1", page1);

            var last = System.Net.WebUtility.HtmlDecode(
                await admin.GetStringAsync("/admin/forum/moderation?pageNumber=99"));
            Assert.Contains($"Paged body {ForumModerationService.PageSize}", last);
            Assert.Contains("/admin/forum/moderation?pageNumber=", last);
        }
        finally
        {
            foreach (var postId in createdIds)
            {
                await holds.RejectAsync(postId, HeldAt.AddHours(1));
            }
        }
    }

    [Fact]
    public void QueueRow_ExposesActionFlagsFromAuthorState()
    {
        var memberId = Guid.NewGuid();
        var memberPost = new ForumHeldPost(1, 2, "Topic", true, "Body", memberId, "Fan", HeldAt);
        var suspended = new ForumModerationQueueRow(memberPost, null, true, false, ForumHoldReason.Link);
        Assert.False(suspended.ShowApprove);
        Assert.False(suspended.ShowApproveAndTrust);
        Assert.False(suspended.ShowRejectAndSuspend);
        Assert.Equal("Suspended", suspended.AuthorFlag);
        Assert.Equal($"/admin/members/{memberId}", suspended.AuthorMemberHref);
        Assert.Equal(ForumHoldReason.Link, suspended.HoldReason);

        var trusted = new ForumModerationQueueRow(memberPost, null, false, true, ForumHoldReason.Duplicate);
        Assert.True(trusted.ShowApprove);
        Assert.True(trusted.ShowApproveAndTrust);
        Assert.True(trusted.ShowRejectAndSuspend);
        Assert.Equal("Trusted", trusted.AuthorFlag);

        var legacy = new ForumModerationQueueRow(
            new ForumHeldPost(3, 2, "Topic", false, "Body", null, "Archive", HeldAt),
            null, false, false, ForumHoldReason.Duplicate);
        Assert.True(legacy.ShowApprove);
        Assert.False(legacy.ShowApproveAndTrust);
        Assert.False(legacy.ShowRejectAndSuspend);
        Assert.Null(legacy.AuthorMemberHref);
        Assert.Null(legacy.AuthorFlag);
    }

    [Fact]
    public async Task Approve_with_stale_updated_at_keeps_the_post_in_the_queue()
    {
        var author = await CreateMemberAsync("Stale approve author");
        var created = await CreateHeldThreadAsync(author, "Stale approve body");
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        var expectedUpdatedAt = ExtractExpectedUpdatedAt(queue);
        var post = await Writes().GetPostAsync(created.StarterPostId);
        Assert.NotNull(post);
        var edited = await Writes().UpdatePostAsync(
            created.StarterPostId, author.Id, "Edited while queued", false, -1, post!.UpdatedAt);
        Assert.Equal(ForumPostUpdateStatus.Success, edited.Status);

        using var stale = await admin.PostAsync(
            $"/admin/forum/moderation/{created.StarterPostId}/approve",
            Form(queue, expectedUpdatedAt));
        Assert.Equal(HttpStatusCode.Redirect, stale.StatusCode);
        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains(ForumModerationService.StaleQueueMessage, after);
        Assert.Contains("Edited while queued", after);
        Assert.Equal(created.StarterPostId, (await factory.Services.GetRequiredService<IForumHoldRepository>()
            .GetHeldAsync(created.StarterPostId))!.PostId);
    }

    [Fact]
    public async Task AutoSuspendList_RequiresAdminAndReinstatesWithoutPublishingHeldPosts()
    {
        var author = await CreateMemberAsync("Auto suspend author");
        var created = await CreateHeldThreadAsync(author, "See https://kinpict.com/held-reason");
        await Members().SuspendAsync(
            author.Id,
            "Auto-flagged: new member with zero approved posts made 3 link posts within 30 minutes.",
            ForumPostWriteService.AutoModeratorEmail,
            DateTime.UtcNow);

        using var anonymous = factory.CreateAnonymousClient(allowAutoRedirect: false);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync(
                $"/admin/forum/moderation/members/{author.Id}/reinstate", null)).StatusCode);

        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains("Auto suspend author", queue);
        Assert.Contains("See https://kinpict.com/held-reason", queue);
        Assert.Contains(ForumHoldReason.Link, queue);
        Assert.Contains($"data-testid=\"admin-forum-moderation-auto-suspend-row\"", queue);
        Assert.Contains($"/admin/forum/moderation/members/{author.Id}/reinstate", queue);

        using var reinstated = await admin.PostAsync(
            $"/admin/forum/moderation/members/{author.Id}/reinstate",
            Form(queue));
        Assert.Equal(HttpStatusCode.Redirect, reinstated.StatusCode);
        Assert.Equal("/admin/forum/moderation", reinstated.Headers.Location!.OriginalString);

        var after = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/forum/moderation"));
        Assert.Contains(ForumModerationService.ReinstateSuccessMessage, after);
        Assert.Contains("No auto-suspensions in the last 7 days.", after);
        Assert.DoesNotContain($"/admin/forum/moderation/members/{author.Id}/reinstate", after);
        Assert.Contains("Auto suspend author", after);
        Assert.False((await Members().FindByIdAsync(author.Id))!.IsSuspended);
        Assert.True((await Writes().GetThreadAsync(created.TopicId))!.IsHidden);
        Assert.NotNull(await factory.Services.GetRequiredService<IForumHoldRepository>()
            .GetHeldAsync(created.StarterPostId));
    }

    [Fact]
    public async Task MissingPost_ReturnsNotFound()
    {
        using var admin = factory.CreateAdminClient(AdminEmail);
        var queue = await admin.GetStringAsync("/admin/forum/moderation");
        using var missing = await admin.PostAsync("/admin/forum/moderation/2147483646/approve", Form(queue));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var get = await admin.GetAsync("/admin/forum/moderation/2147483646/approve");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    private async Task<MemberAccount> CreateMemberAsync(string displayName)
    {
        var id = Guid.NewGuid();
        return await Members().CreateAsync(new MemberAccount
        {
            Id = id,
            Email = $"{id:N}@example.test",
            NormalizedEmail = $"{id:N}@example.test".ToUpperInvariant(),
            DisplayName = displayName,
            CreatedAt = DateTime.UtcNow,
        });
    }

    private Task<ForumThreadCreateResult> CreateHeldThreadAsync(MemberAccount author, string body) =>
        Writes().CreateThreadAsync(new NewForumThread(
            1, author.Id, author.DisplayName, body + " topic", body, HeldAt, Held: true));

    private IMemberAccountRepository Members() =>
        factory.Services.GetRequiredService<IMemberAccountRepository>();

    private IForumWriteRepository Writes() =>
        factory.Services.GetRequiredService<IForumWriteRepository>();

    private IForumModerationLogRepository Logs() =>
        factory.Services.GetRequiredService<IForumModerationLogRepository>();

    private static FormUrlEncodedContent Form(string html, string? expectedUpdatedAt = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractAntiforgeryToken(html),
        };
        if (expectedUpdatedAt is not null)
        {
            fields["ExpectedUpdatedAt"] = expectedUpdatedAt;
        }

        return new FormUrlEncodedContent(fields);
    }

    private static string ExtractExpectedUpdatedAt(string html)
    {
        var match = ExpectedUpdatedAtRegex().Match(html);
        Assert.True(match.Success, "ExpectedUpdatedAt was not found.");
        return match.Groups["value"].Value;
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = AntiforgeryTokenRegex().Match(html);
        Assert.True(match.Success, "Antiforgery token was not found.");
        return match.Groups["token"].Value;
    }

    [GeneratedRegex("""name="__RequestVerificationToken"[^>]*value="(?<token>[^"]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AntiforgeryTokenRegex();

    [GeneratedRegex("""name="ExpectedUpdatedAt"[^>]*value="(?<value>[^"]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ExpectedUpdatedAtRegex();
}
