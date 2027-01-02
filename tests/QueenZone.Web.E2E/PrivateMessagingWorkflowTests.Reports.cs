using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public partial class PrivateMessagingWorkflowTests
{
    [Test]
    public async Task ReportedReplyExposesOnlyTheModerationSnapshot()
    {
        var reporter = await CreateMemberAsync("reporter");
        var sender = await CreateMemberAsync("reply");
        var outsider = await CreateMemberAsync("outsider");
        await Context.SetExtraHTTPHeadersAsync(HeadersFor(reporter));
        var other = await (await CreateExtraContextAsync(new() { BaseURL = BaseUrl, ExtraHTTPHeaders = HeadersFor(sender) })).NewPageAsync();
        var opening = reporter.Marker + " outside the context window";
        var preceding = reporter.Marker + " earlier";
        var recent = reporter.Marker + " recent";
        var reply = sender.Marker + " reported answer";
        var later = sender.Marker + " subsequent private text";
        await Page.GotoAsync($"/messages/compose?to={sender.Id}");
        await Page.GetByRole(AriaRole.Textbox, new() { Name = "Message", Exact = true }).FillAsync(opening);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Send message" }).ClickAsync();
        await Expect(Page.Locator("article").Filter(new() { HasText = opening })).ToBeVisibleAsync();
        var conversation = Page.Url;
        await ReplyAsync(Page, preceding);
        await ReplyAsync(Page, recent);
        await other.GotoAsync(conversation);
        await ReplyAsync(other, reply);
        await ReplyAsync(other, later);
        await Page.GotoAsync(conversation);
        var message = Page.Locator("article").Filter(new() { HasText = reply });
        await message.GetByRole(AriaRole.Button, new() { Name = "Report message" }).ClickAsync();
        await Page.Locator("dialog[open]").GetByRole(AriaRole.Button, new() { Name = "Report message" }).ClickAsync();
        await Expect(message.GetByText("Reported", new() { Exact = true })).ToBeVisibleAsync();

        await using var db = RealDataDb.CreateContext();
        var query = db.PrivateMessageReports.AsNoTracking().Where(r => r.ReporterMemberId == reporter.Id);
        var report = await query.SingleAsync();
        Assert.That(report.ReportedMemberId, Is.EqualTo(sender.Id));
        Assert.That(report.MessageBodySnapshot, Is.EqualTo(reply));
        const string queue = "/admin/private-messages";
        var detail = $"{queue}/{report.Id}";
        var unrelated = await CreateExtraContextAsync(new() { BaseURL = BaseUrl, ExtraHTTPHeaders = HeadersFor(outsider) });
        var thread = await unrelated.APIRequest.GetAsync(conversation);
        Assert.That(thread.Status, Is.EqualTo(404));
        var denied = await unrelated.APIRequest.GetAsync(detail, new() { MaxRedirects = 0 });
        Assert.That(denied.Status, Is.AnyOf(401, 403, 302));
        Assert.That(await denied.TextAsync(), Does.Not.Contain(reply));

        // The mirror queue may list other reports. Never capture those sessions in a trace.
        var options = new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-User-Email"] = Environment.GetEnvironmentVariable("E2E_ADMIN_EMAIL") ?? "admin@test.local",
            },
        };
        await using var first = await Browser.NewContextAsync(options);
        var admin = await first.NewPageAsync();
        await admin.GotoAsync(queue + "?status=Open");
        var row = admin.GetByRole(AriaRole.Row).Filter(new() { HasText = reporter.DisplayName });
        await Expect(row).ToContainTextAsync(sender.DisplayName);
        await row.Locator($"a[href='{detail}']").ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Blockquote)).ToHaveTextAsync(reply);
        var evidence = admin.GetByTestId("admin-private-messages-detail");
        await Expect(evidence).ToContainTextAsync(reporter.DisplayName);
        await Expect(evidence).ToContainTextAsync(preceding);
        await Expect(evidence).ToContainTextAsync(recent);
        await Expect(evidence).Not.ToContainTextAsync(opening);
        await Expect(evidence).Not.ToContainTextAsync(later);
        await admin.GetByLabel("Status").SelectOptionAsync("Reviewed");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync("Marked as Reviewed");

        await using var fresh = await Browser.NewContextAsync(options);
        var reviewer = await fresh.NewPageAsync();
        await reviewer.GotoAsync(queue + "?status=Reviewed");
        await reviewer.Locator($"a[href='{detail}']").ClickAsync();
        await Expect(reviewer.GetByLabel("Status")).ToHaveValueAsync("Reviewed");
        await Expect(reviewer.GetByRole(AriaRole.Blockquote)).ToHaveTextAsync(reply);
        Assert.That((await query.SingleAsync()).Status, Is.EqualTo("Reviewed"));
        Assert.That(await db.PrivateMessageReportAuditLogs.CountAsync(a => a.ReportId == report.Id), Is.GreaterThanOrEqualTo(3));
    }

    private async Task ReplyAsync(IPage page, string body)
    {
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Reply", Exact = true }).FillAsync(body);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send reply" }).ClickAsync();
        await Expect(page.Locator("article").Filter(new() { HasText = body })).ToBeVisibleAsync();
    }
}
