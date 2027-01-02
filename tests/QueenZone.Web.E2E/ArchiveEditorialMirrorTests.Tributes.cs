using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public sealed partial class ArchiveEditorialMirrorTests
{
    [Test]
    public async Task TributeModerationPreservesTextAndArchiveNavigation()
    {
        var marker = NextMarker("tribute");
        var thought = $"{marker} café & <memories> \"forever\"";
        const string path = "/freddie-mercury-tribute";
        const string queue = "/admin/freddie-tributes";
        await using var db = RealDataDb.CreateContext();
        var ids = db.Database.SqlQuery<int>($"SELECT ID AS [Value] FROM dbo.FREDDIE_T WHERE Name = {marker} AND Thought = {thought}");
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO dbo.FREDDIE_T (Name, Thought, Freddie_Date, DISPLAY) VALUES ({marker}, {thought}, '24 November 2001', 1)");
            var id = await ids.SingleAsync();
            var publicRow = Page.Locator($"#tribute-{id}");
            await Page.GotoAsync(path);
            await Expect(Page.Locator("link[rel=canonical]")).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex(path + "$"));
            await Expect(publicRow.Locator(".qz-tribute-row__thought")).ToHaveTextAsync(thought);
            await Expect(publicRow.Locator("memories")).ToHaveCountAsync(0);
            await Page.Locator("a.archive-pagination-next").ClickAsync();
            await Expect(Page).ToHaveURLAsync(BaseUrl + path + "/page/2");
            await Expect(Page.Locator("link[rel=canonical]")).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex(path + "/page/2$"));
            await Expect(Page.Locator(".qz-tribute-row").First).ToBeVisibleAsync();
            await Expect(publicRow).ToHaveCountAsync(0);
            await Page.Locator("a.archive-pagination-prev").ClickAsync();
            await Expect(Page).ToHaveURLAsync(BaseUrl + path);
            await Expect(publicRow).ToBeVisibleAsync();
            Assert.That((await Page.GotoAsync(path + "/page/999999"))?.Status, Is.EqualTo(404));

            await AssertNonAdminDeniedAsync($"{queue}/{id}/hide");
            var filter = $"{queue}?q={marker}";
            var admin = await OpenAdminAsync(filter);
            var stale = await admin.Context.NewPageAsync();
            await stale.GotoAsync(filter);
            var hide = $"form[action='{queue}/{id}/hide'] button";
            await admin.Locator(hide).ClickAsync();
            await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync($"#{id} hidden");
            var hidden = await (await CreateExtraContextAsync()).NewPageAsync();
            Assert.That((await hidden.GotoAsync(path))?.Status, Is.EqualTo(200));
            await Expect(hidden.Locator(".qz-tribute-row").First).ToBeVisibleAsync();
            await Expect(hidden.Locator($"#tribute-{id}")).ToHaveCountAsync(0);
            await stale.Locator(hide).ClickAsync();
            await Expect(stale.GetByRole(AriaRole.Status)).ToContainTextAsync("changed by someone else");
            await admin.GotoAsync(filter + "&visibility=hidden");
            await admin.Locator($"form[action='{queue}/{id}/show'] button").ClickAsync();
            await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync($"#{id} restored");
            var visitor = await (await CreateExtraContextAsync()).NewPageAsync();
            await visitor.GotoAsync(path);
            await Expect(visitor.Locator($"#tribute-{id} .qz-tribute-row__thought")).ToHaveTextAsync(thought);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM dbo.FREDDIE_T WHERE Name = {marker} AND Thought = {thought}");
            Assert.That(await ids.AnyAsync(), Is.False);
        }
    }
}
