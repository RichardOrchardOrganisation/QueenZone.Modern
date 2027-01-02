using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class ForumModerationWorkflowTests : ForumMirrorPageTest
{
    [Test]
    public async Task MemberReportSurvivesAdminReview()
    {
        var marker = NextMarker("forum-report");
        var author = await PublishAsync(marker, held: false);
        var url = author.Url;
        var reporter = await CreateMemberAsync(marker, "reader");
        var reader = await (await CreateMemberContextAsync(reporter)).NewPageAsync();
        await reader.GotoAsync(url);
        var post = reader.Locator(".qz-forum-post").Filter(new() { HasText = marker });
        var postId = (await post.GetAttributeAsync("id"))![5..];
        await post.GetByRole(AriaRole.Link, new() { Name = "Report post" }).ClickAsync();
        await reader.GetByLabel("Reason").SelectOptionAsync("Other");
        await reader.GetByLabel("Supporting details (optional)").FillAsync(marker);
        await reader.GetByRole(AriaRole.Button, new() { Name = "Submit report" }).ClickAsync();
        await Expect(reader.GetByRole(AriaRole.Status).Filter(new() { HasText = "Report submitted." })).ToBeVisibleAsync();

        await using var db = RealDataDb.CreateContext();
        var report = await db.ForumPostReports.AsNoTracking().SingleAsync(r => r.ReporterMemberId == reporter.Id);
        Assert.That(report.PostId.ToString(), Is.EqualTo(postId));
        await OpenAdminAsync("/admin/forum-reports?status=Open");
        var row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = marker });
        await row.Locator($"a[href='/admin/forum-reports/{report.Id}']").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Blockquote)).ToContainTextAsync(marker);
        await Page.GetByLabel("Status").SelectOptionAsync("Reviewed");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("Marked as Reviewed");
        await Page.ReloadAsync();
        await Expect(Page.GetByLabel("Status")).ToHaveValueAsync("Reviewed");
        await Page.GotoAsync("/admin/forum-reports?status=Reviewed");
        await Expect(row).ToContainTextAsync("Reviewed");
        Assert.That(await db.ForumPostReportAuditLogs.AnyAsync(a => a.ReportId == report.Id), Is.True);

        // Hide-author changes every post by the author. Inspect and cancel only.
        await Page.GotoAsync($"/forum/post/{postId}/hide-author");
        await Expect(Page.Locator("h1")).ToContainTextAsync(marker);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Hide all posts and threads" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Cancel" }).ClickAsync();
        await Expect(Page.Locator(".qz-forum-post")).ToContainTextAsync(marker);
        await reader.ReloadAsync();
        await Expect(post).ToBeVisibleAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyApprovalMakesHeldTopicPublic(bool approve)
    {
        var marker = NextMarker(approve ? "forum-approve" : "forum-reject");
        await PublishAsync(marker, held: true);
        await using var db = RealDataDb.CreateContext();
        var topicId = await db.ModernForumThreads.Where(t => t.Title == marker).Select(t => t.LegacyTopicId).SingleAsync();
        var read = await (await CreateExtraContextAsync()).NewPageAsync();
        var path = $"/forum/topic/{topicId}/{marker}";
        await read.GotoAsync(path);
        await Expect(read.Locator(".qz-forum-post")).ToHaveCountAsync(0);

        await OpenAdminAsync("/admin/forum/moderation");
        var row = Page.GetByTestId("admin-forum-moderation-row").Filter(new() { HasText = marker });
        await Expect(row).ToHaveCountAsync(1);
        var action = approve ? "Approve" : "Reject";
        var form = row.Locator($"form[action$='/{action.ToLowerInvariant()}']");
        var target = await form.GetAttributeAsync("action");
        await using var denied = await Playwright.APIRequest.NewContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Test-User-Email"] = "member@test.local" }
        });
        Assert.That((await denied.PostAsync(target!, new() { MaxRedirects = 0 })).Status, Is.EqualTo(403));
        await row.GetByRole(AriaRole.Button, new() { Name = action, Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync(approve ? "Post approved." : "Post rejected.");
        await Page.ReloadAsync();
        await Expect(row).ToHaveCountAsync(0);
        await read.GotoAsync(path);
        await Expect(read.Locator(".qz-forum-post").Filter(new() { HasText = marker })).ToHaveCountAsync(approve ? 1 : 0);
        var post = await db.ModernForumPosts.SingleAsync(p => p.LegacyThreadTopicId == topicId);
        Assert.That(post.RejectedAt.HasValue, Is.EqualTo(!approve));
        Assert.That(await db.ForumModerationLogs.AnyAsync(a => a.TopicId == topicId), Is.True);
    }

    private async Task<IPage> PublishAsync(string marker, bool held)
    {
        var author = await CreateMemberAsync(marker, "writer");
        var page = await (await CreateMemberContextAsync(author)).NewPageAsync();
        var path = await FindWritableCategoryPathAsync(page);
        await page.GotoAsync(path + "/new-thread");
        await page.GetByLabel("Subject").FillAsync(marker);
        await FillEditorAsync(page, marker + (held ? " example.com" : " discussion"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Create thread" }).ClickAsync();
        await Expect(held ? page.GetByTestId("forum-hold-banner") : page.Locator(".qz-forum-post")).ToBeVisibleAsync();
        return page;
    }

    private async Task OpenAdminAsync(string path)
    {
        await Context.SetExtraHTTPHeadersAsync(new Dictionary<string, string>
        {
            ["X-Test-User-Email"] = Environment.GetEnvironmentVariable("E2E_ADMIN_EMAIL") ?? "admin@test.local",
        });
        await Page.GotoAsync(path);
    }

    protected override async Task CleanupCreatedRowsAsync(IReadOnlyList<string> markers)
    {
        await using var db = RealDataDb.CreateContext();
        foreach (var marker in markers)
        {
            var reports = db.ForumPostReports.Where(r => r.Details == marker);
            await db.ForumPostReportAuditLogs.Where(a => reports.Any(r => r.Id == a.ReportId)).ExecuteDeleteAsync();
            await reports.ExecuteDeleteAsync();
            var topics = db.ModernForumThreads.Where(t => t.Title == marker);
            await db.ForumModerationLogs.Where(a => topics.Any(t => t.LegacyTopicId == a.TopicId)).ExecuteDeleteAsync();
        }

        await base.CleanupCreatedRowsAsync(markers);
        foreach (var marker in markers)
        {
            Assert.That(await db.ForumPostReports.AnyAsync(r => r.Details == marker), Is.False);
            Assert.That(await db.ModernForumThreads.AnyAsync(t => t.Title == marker), Is.False);
            Assert.That(await db.MemberAccounts.AnyAsync(m => m.Email.StartsWith(marker)), Is.False);
        }
    }
}
