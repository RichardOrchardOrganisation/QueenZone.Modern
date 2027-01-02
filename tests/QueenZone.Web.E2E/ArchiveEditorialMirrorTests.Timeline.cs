using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public sealed partial class ArchiveEditorialMirrorTests
{
    [Test]
    public async Task TimelineEventMovesBetweenDecadesAfterEditing()
    {
        var marker = NextMarker("timeline");
        var title = marker + " event";
        var summary = marker + " history";
        const string source = "https://example.com/history";
        const string path = "/admin/timeline";
        await using var db = RealDataDb.CreateContext();
        var events = db.QueenHistoryEvents.AsNoTracking().Where(e => e.Title.StartsWith(marker));
        try
        {
            await Page.GotoAsync("/");
            await Page.Locator(".qz-home-onthisday a[href='/timeline']").ClickAsync();
            var decade = Page.Locator("section[data-decade]");
            await Expect(decade).ToHaveCountAsync(1);
            var fallback = await decade.GetAttributeAsync("data-decade");
            await Page.GotoAsync("/timeline?decade=invalid");
            await Expect(decade).ToHaveAttributeAsync("data-decade", fallback!);
            await AssertNonAdminDeniedAsync(path);
            var admin = await OpenAdminAsync(path);
            await admin.GetByRole(AriaRole.Link, new() { Name = "Add timeline event" }).ClickAsync();
            var save = admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await admin.Locator("[name=title]").FillAsync(title);
            await admin.Locator("[name=summary]").FillAsync("   ");
            await save.ClickAsync();
            await Expect(admin.Locator(".admin-errors")).ToContainTextAsync("Summary is required.");
            Assert.That(await events.AnyAsync(), Is.False);
            await admin.Locator("[name=summary]").FillAsync(summary);
            await admin.Locator("[name=eventDate]").FillAsync("1986-07-12");
            await admin.Locator("[name=sourceUrl]").FillAsync(source);
            await admin.Locator("[name=isPublished]").CheckAsync();
            await save.ClickAsync();
            await Expect(admin.GetByText($"Added timeline event {title}.")).ToBeVisibleAsync();
            var item = await events.SingleAsync();
            var row = Page.Locator($"#event-{item.Id}");
            await CheckDecadeAsync("1980s", "1986-07-12", row, title);
            await admin.Locator("input[name=q]").FillAsync(marker);
            await admin.GetByRole(AriaRole.Button, new() { Name = "Filter" }).ClickAsync();
            await admin.Locator($"a[href='{path}/{item.Id}/edit']").ClickAsync();
            await AssertNonAdminDeniedAsync($"{path}/{item.Id}");
            var revised = marker + " revised";
            await admin.Locator("[name=title]").FillAsync(revised);
            await admin.Locator("[name=eventDate]").FillAsync("1992-04-20");
            await save.ClickAsync();
            await Expect(admin.GetByText("Saved timeline event.")).ToBeVisibleAsync();
            await Page.ReloadAsync();
            await Expect(row).ToHaveCountAsync(0);
            await CheckDecadeAsync("1990s", "1992-04-20", row, revised);
            await row.GetByRole(AriaRole.Button).ClickAsync();
            await Expect(row.GetByRole(AriaRole.Button)).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(row.Locator(".qz-htl-row__standfirst")).ToHaveTextAsync(summary);
            await Expect(row.GetByRole(AriaRole.Link, new() { Name = "Read more" })).ToHaveAttributeAsync("href", source);
        }
        finally
        {
            await events.ExecuteDeleteAsync();
            Assert.That(await events.AnyAsync(), Is.False);
        }
    }

    private async Task CheckDecadeAsync(string decade, string date, ILocator row, string title)
    {
        var link = Page.Locator($"[data-jump-decade='{decade}']");
        await link.ClickAsync();
        await Expect(Page).ToHaveURLAsync($"{BaseUrl}/timeline?decade={decade}#decade-{decade}");
        await Page.ReloadAsync();
        // Razor marks the current page. The scroll observer can also mark the active decade.
        await Expect(link).ToHaveAttributeAsync("aria-current", new Regex("^(page|true)$"));
        await Expect(Page.Locator("section[data-decade]")).ToHaveAttributeAsync("data-decade", decade);
        await Expect(row.Locator(".qz-htl-row__title")).ToHaveTextAsync(title);
        await Expect(row.Locator("time")).ToHaveAttributeAsync("datetime", date);
        var dates = await Page.Locator("section[data-decade] article time").EvaluateAllAsync<string[]>(
            "nodes => nodes.map(n => n.dateTime)");
        Assert.That(dates, Is.Not.Empty.And.Ordered);
        Assert.That(dates.All(d => d.StartsWith(decade[..3], StringComparison.Ordinal)), Is.True);
    }
}
