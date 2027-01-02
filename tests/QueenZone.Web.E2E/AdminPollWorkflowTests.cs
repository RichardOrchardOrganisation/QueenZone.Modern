using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public sealed class AdminPollWorkflowTests : AdminMemberContentProofTest
{
    [Test]
    public async Task HomePoll_PublishVoteCloseAndHide()
    {
        const string path = "/admin/polls";
        var question = NewFixtureMarker();
        await AssertAdminFeatureAsync("web.admin.polls.list");
        await AssertAdminFeatureAsync("web.admin.polls.create");
        await Page.Locator("[name=question]").FillAsync(question);
        await Page.Locator("[name=optionTexts]").First.FillAsync("First");
        var save = Page.Locator(".admin-form button");
        await save.ClickAsync();
        await Expect(Page.Locator(".admin-errors")).ToContainTextAsync("between 2 and 10");
        await Page.Locator("[name=optionTexts]").Nth(1).FillAsync("Second");
        await save.ClickAsync();
        var row = Page.Locator("tr").Filter(new() { HasText = question });
        await row.Locator("[data-confirm-dialog-open]").ClickAsync();
        await Expect(row.Locator("dialog")).ToBeVisibleAsync();
        await row.Locator("[data-confirm-dialog-cancel]").ClickAsync();
        await Page.ReloadAsync();
        var edit = (await row.Locator("a").GetAttributeAsync("href"))!;
        await AssertAdminFeatureAsync("web.admin.polls.edit", edit);
        await AssertAdminHandlerAccessAsync("web.admin.polls.update", edit[..^5]);
        await Page.Locator("[name=question]").FillAsync(question + " revised");
        await save.ClickAsync();
        await Expect(Page.Locator(".admin-status")).ToContainTextAsync("Saved poll");
        await Page.GetByText("Back to polls").ClickAsync();
        await Expect(row).ToContainTextAsync("revised");
        foreach (var handler in new[] { "", "?handler=Publish", "?handler=Close", "?handler=Hide", "?handler=Delete" })
        {
            await AssertPostAccessAsync(path + handler);
        }

        await row.GetByText("Publish", new() { Exact = true }).ClickAsync();
        await Expect(Page.Locator(".admin-status")).ToContainTextAsync("Published");
        var guest = await HomeAsync(null);
        await Expect(guest.Locator("#home-poll")).ToContainTextAsync("Sign in to vote");
        await Expect(guest.Locator("#home-poll button")).ToHaveCountAsync(0);
        var member = Guid.NewGuid();
        var voter = await HomeAsync(member);
        var repeat = await HomeAsync(member);
        var late = await HomeAsync(Guid.NewGuid());
        await voter.Locator("a[href='#home-poll']").ClickAsync();
        await Expect(voter.Locator("#home-poll h2")).ToHaveTextAsync(question + " revised");
        await voter.Locator("#home-poll button").First.ClickAsync();
        await Expect(voter.Locator("#home-poll")).ToContainTextAsync("You voted");
        await repeat.Locator("#home-poll button").Last.ClickAsync();
        await Expect(repeat.Locator(".qz-poll__error")).ToContainTextAsync("already voted");
        var fresh = await HomeAsync(member);
        await fresh.ReloadAsync();
        await Expect(fresh.Locator(".qz-poll__label--mine")).ToContainTextAsync("First");
        await Expect(fresh.Locator(".qz-poll__pct--mine")).ToHaveTextAsync("1 · 100%");
        await Expect(fresh.Locator("#home-poll button")).ToHaveCountAsync(0);

        await row.GetByText("Close", new() { Exact = true }).ClickAsync();
        await Expect(Page.Locator(".admin-status")).ToContainTextAsync("Closed");
        await late.Locator("#home-poll button").Last.ClickAsync();
        await Expect(late.Locator(".qz-poll__error")).ToContainTextAsync("closed");
        await Expect(late.Locator("#home-poll")).ToContainTextAsync("1 vote");
        await Expect(late.Locator("a[href='#home-poll']")).ToContainTextAsync("Poll results");
        await row.GetByText("Hide", new() { Exact = true }).ClickAsync();
        await Expect(Page.Locator(".admin-status")).ToContainTextAsync("Hidden");
        await Expect((await HomeAsync(null)).Locator("#home-poll, a[href='#home-poll']")).ToHaveCountAsync(0);
    }

    private async Task<IPage> HomeAsync(Guid? id)
    {
        var context = await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = id is null ? null : new Dictionary<string, string>
            {
                ["X-Test-Member-Id"] = id.Value.ToString(),
                ["X-Test-Member-Name"] = "Poll member",
            },
        });
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync("/");
        Assert.That(response?.Status, Is.EqualTo(200));
        return page;
    }
}
