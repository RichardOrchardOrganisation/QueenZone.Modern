using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public partial class CommunitySubmissionWorkflowTests
{
    [Test]
    public async Task ApprovedPerformancePlaysOnlyForMembers()
    {
        var member = await CreateMemberAsync("fan-play");
        var title = member.Marker + " playback";
        var admin = await SubmitForReviewAsync(member, title);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Approve", Exact = true }).ClickAsync();
        await Expect(admin.GetByText("Fan performance approved and published.")).ToBeVisibleAsync();

        await Page.GotoAsync("/account/my-submissions?tab=performances");
        await Page.ReloadAsync();
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = title })).ToContainTextAsync("Approved");

        await using var db = RealDataDb.CreateContext();
        var submission = await db.FanPerformanceSubmissions.SingleAsync(s => s.Title == title);
        Assert.That(submission.SubmitterMemberId, Is.EqualTo(member.Id));
        Assert.That(submission.PromotedStageId, Is.Not.Null);
        Assert.That(submission.BlobPath, Is.Null.Or.Empty);
        var id = submission.PromotedStageId!.Value;
        var file = $"{submission.Id:N}.mp3";
        var count = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM dbo.Q_STAGE_T WHERE Q_STAGE_ID = {id} AND URL = {file} AND TITLE = {title} AND PERFORMED_BY = {member.DisplayName} AND DISPLAY = 1").SingleAsync();
        Assert.That(count, Is.EqualTo(1));

        var row = await LocatePerformanceAsync(Page, id, title);
        await Page.ReloadAsync();
        await Expect(row.Locator($"a[href='/members/{member.Id}']")).ToHaveTextAsync(member.DisplayName);
        var play = row.Locator("[data-qz-stage-play]");
        var audio = row.Locator("audio");
        var path = await audio.GetAttributeAsync("src");
        Assert.That(path, Does.StartWith($"/fan-performances/{id}/audio"));
        var stream = await Page.RunAndWaitForResponseAsync(() => play.ClickAsync(),
            response => response.Url == new Uri(new Uri(BaseUrl), path!).AbsoluteUri);
        Assert.That(stream.Status, Is.AnyOf(200, 206));
        Assert.That(stream.Headers["content-type"], Does.StartWith("audio/"));
        await Page.WaitForFunctionAsync(
            "a => a.readyState >= 2 && Number.isFinite(a.duration) && !a.paused && a.currentTime > 0.15",
            await audio.ElementHandleAsync(), new() { Timeout = 10000 });
        await play.ClickAsync();
        await Expect(play).ToHaveAttributeAsync("aria-pressed", "false");
        Assert.That(await audio.EvaluateAsync<bool>("a => a.paused && !a.ended"), Is.True);

        var visitor = await CreateExtraContextAsync();
        var publicPage = await visitor.NewPageAsync();
        await publicPage.GotoAsync(Page.Url);
        var publicRow = publicPage.Locator($"li[data-qz-stage-id='{id}']");
        await Expect(publicRow.GetByRole(AriaRole.Link, new() { Name = "Sign in to play " + title })).ToBeVisibleAsync();
        await Expect(publicRow.Locator("audio, button[data-qz-stage-play]")).ToHaveCountAsync(0);
        var denied = await visitor.APIRequest.GetAsync(path!, new() { MaxRedirects = 0 });
        Assert.That(denied.Status, Is.AnyOf(401, 302));
        var missing = await Context.APIRequest.GetAsync("/fan-performances/-1/audio");
        Assert.That(missing.Status, Is.EqualTo(404));
    }

    private async Task<ILocator> LocatePerformanceAsync(IPage page, int id, string title)
    {
        await page.GotoAsync("/fan-performances");
        var row = page.Locator($"li[data-qz-stage-id='{id}']");
        var visited = new HashSet<string>();
        while (await row.CountAsync() == 0)
        {
            Assert.That(visited.Add(page.Url), Is.True, "Fan stage pagination cycle");
            var next = page.Locator("a.archive-pagination-next");
            await Expect(next).ToBeVisibleAsync();
            await next.ClickAsync();
        }

        await Expect(row.Locator("h2")).ToHaveTextAsync(title);
        return row;
    }
}
