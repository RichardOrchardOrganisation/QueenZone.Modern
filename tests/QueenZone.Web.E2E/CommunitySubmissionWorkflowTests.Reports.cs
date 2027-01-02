using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public partial class CommunitySubmissionWorkflowTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task PerformanceReportChangesAccessOnlyWhenHidden(bool hide)
    {
        var owner = await CreateMemberAsync(hide ? "stage-hide" : "stage-keep");
        var title = owner.Marker + " recording";
        var admin = await SubmitForReviewAsync(owner, title);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Approve", Exact = true }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync("approved and published");
        await using var db = RealDataDb.CreateContext();
        var submission = await db.FanPerformanceSubmissions.SingleAsync(s => s.Title == title);
        var stage = submission.PromotedStageId!.Value;
        var reporter = await CreateMemberAsync(hide ? "listener-hide" : "listener-keep");
        var reports = db.FanPerformanceReports.Where(r => r.StageId == stage && r.ReporterMemberId == reporter.Id);
        try
        {
            await Page.GotoAsync("/fan-performances");
            var track = Page.Locator($"li[data-qz-stage-id='{stage}']");
            await Expect(track).ToContainTextAsync(title);
            var audio = await track.Locator("audio").GetAttributeAsync("src");
            Assert.That(audio, Does.StartWith($"/fan-performances/{stage}/audio"));
            await track.GetByRole(AriaRole.Link, new() { Name = "Report this performance" }).ClickAsync();
            var reportUrl = Page.Url;
            var visitor = await CreateExtraContextAsync();
            var redirect = await visitor.APIRequest.GetAsync(reportUrl, new() { MaxRedirects = 0 });
            Assert.That(redirect.Status, Is.EqualTo(302));
            Assert.That(redirect.Headers["location"], Does.Contain("/account/login"));

            await Page.GetByLabel("Reason").EvaluateAsync("field => field.form.noValidate = true");
            var send = Page.GetByRole(AriaRole.Button, new() { Name = "Send report" });
            await send.ClickAsync();
            await Expect(Page.GetByText("A reason is required.")).ToBeVisibleAsync();
            Assert.That(await reports.AnyAsync(), Is.False);

            await Page.GetByLabel("Reason").FillAsync(reporter.Marker);
            await send.ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("admin team will review");
            await Page.GotoAsync(reportUrl);
            await Page.GetByLabel("Reason").FillAsync(reporter.Marker + " duplicate");
            await send.ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("already reported");
            var report = await reports.AsNoTracking().SingleAsync();
            Assert.That(report.Reason, Is.EqualTo(reporter.Marker));

            const string queue = "/admin/fan-performance-reports";
            await admin.GotoAsync(queue + "?status=Open");
            var row = admin.GetByRole(AriaRole.Row).Filter(new() { HasText = title });
            await Expect(row).ToContainTextAsync(reporter.DisplayName);
            await row.Locator($"a[href='{queue}/{report.Id}']").ClickAsync();
            await Expect(admin.Locator(".admin-detail-list")).ToContainTextAsync("Open");
            var action = hide ? "hide" : "dismiss";
            var denied = await Context.APIRequest.PostAsync($"{queue}/{report.Id}/{action}", new()
            {
                Headers = new Dictionary<string, string> { [AdminEmailHeader] = reporter.Email },
                MaxRedirects = 0,
            });
            Assert.That(denied.Status, Is.EqualTo(403));

            if (hide)
            {
                await admin.GetByRole(AriaRole.Button, new() { Name = "Hide and resolve" }).ClickAsync();
                await admin.Locator("dialog[open]").GetByRole(AriaRole.Button, new() { Name = "Hide and resolve" }).ClickAsync();
            }
            else
            {
                await admin.GetByRole(AriaRole.Button, new() { Name = "Dismiss without hiding" }).ClickAsync();
            }

            var status = hide ? "Resolved" : "Dismissed";
            await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync(hide ? "marked the report resolved" : "Dismissed the report");
            await admin.ReloadAsync();
            await Expect(admin.Locator(".admin-detail-list")).ToContainTextAsync(status);
            await admin.GotoAsync(queue);
            await Expect(row).ToHaveCountAsync(0);
            await admin.GetByLabel("Status").SelectOptionAsync(status);
            await admin.GetByRole(AriaRole.Button, new() { Name = "Filter" }).ClickAsync();
            await Expect(row).ToContainTextAsync(status);
            Assert.That((await reports.SingleAsync()).ReviewedBy, Is.EqualTo(AdminEmail));

            await Page.GotoAsync("/fan-performances");
            await Page.ReloadAsync();
            await Expect(track).ToHaveCountAsync(hide ? 0 : 1);
            Assert.That((await Page.GotoAsync(reportUrl))?.Status, Is.EqualTo(hide ? 404 : 200));
            Assert.That((await Context.APIRequest.GetAsync(audio!)).Status, Is.EqualTo(hide ? 404 : 200));
        }
        finally
        {
            await reports.ExecuteDeleteAsync();
            Assert.That(await reports.AnyAsync(), Is.False);
        }
    }
}
