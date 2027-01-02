using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public sealed class AdminDiscoveryReviewTests : AdminMemberContentProofTest
{
    private const string Root = "/admin/news-discovery";
    private int posts;

    [SetUp]
    public async Task BlockEditorialWrites()
    {
        posts = 0;
        await Page.RouteAsync("**/admin/news-discovery**", async route =>
        {
            if (route.Request.Method == "GET")
                await route.ContinueAsync();
            else
            {
                Interlocked.Increment(ref posts);
                await route.AbortAsync();
            }
        });
    }

    [TearDown]
    public void AssertNoEditorialWrites() => Assert.That(posts, Is.Zero);

    [Test]
    public async Task Review_FollowsEvidenceAndDiscardsInvalidChanges()
    {
        await AssertAdminFeatureAsync("web.admin.discovery.queue");
        foreach (var handler in new[] { "QueueRun", "QueueUrlIngestion", "Ignore", "IgnoreListed" })
            await AssertPostAccessAsync($"{Root}?handler={handler}");
        await CancelAsync(Page.Locator("form[action$='=ignorelisted']"));
        var row = Page.Locator("tr").Filter(new() { HasText = "Fixture discovery source" });
        await row.GetByText("Review", new() { Exact = true }).ClickAsync();
        var path = new Uri(Page.Url).AbsolutePath;
        await AssertAdminFeatureAsync("web.admin.discovery.review", path);
        await AssertAllAdminHandlerAccessAsync("web.admin.discovery.action", path);
        await Expect(Page.Locator("h1")).ToContainTextAsync("#" + path.Split('/').Last());
        await Expect(Page.GetByText("Fixture evidence", new() { Exact = true })).ToHaveAttributeAsync("href", "https://example.org/editorial-review");
        await Expect(Page.GetByText("Evidence excerpt")).ToBeVisibleAsync();
        await CancelAsync(Page.Locator("form[action$='/reject']"));
        await Page.GetByText("Edit draft", new() { Exact = true }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + path + "/edit-draft");
        await AssertAdminFeatureAsync("web.admin.discovery.edit", path + "/edit-draft");
        await AssertPostAccessAsync(path + "/edit-draft");
        var title = Page.Locator("[name='form.title']");
        await Expect(title).ToHaveValueAsync("Review fixture title");
        await title.ClearAsync();
        await Page.GetByText("Save draft", new() { Exact = true }).ClickAsync();
        await Expect(Page.Locator("[name='form.title']:invalid")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(title).ToHaveValueAsync("Review fixture title");
    }

    [Test]
    public async Task Guidance_CancelPublishRollbackAndRestorePreservesHistory()
    {
        await Page.GotoAsync(Root);
        await Page.GetByText("Editorial guidance", new() { Exact = true }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + Root + "/prompt-settings");
        await AssertAdminFeatureAsync("web.admin.discovery.guidance");
        foreach (var handler in new[] { "SaveDraft", "Publish", "Rollback", "RestoreDefault" })
            await AssertPostAccessAsync($"{Root}/prompt-settings?handler={handler}");
        var draft = Page.Locator("#guidance-draft");
        await Expect(draft.Locator("form.admin-form [name=type]")).ToHaveValueAsync("Draft");
        await Expect(draft.GetByText("Publish draft")).ToBeDisabledAsync();
        var triage = Page.Locator("#guidance-triage");
        await Expect(triage.Locator("form.admin-form [name=type]")).ToHaveValueAsync("Triage");
        var text = triage.Locator("textarea[name=content]");
        await Expect(text).ToHaveValueAsync("Proposed guidance");
        await Expect(triage).ToContainTextAsync("Revision 2 published");
        await text.FillAsync("Unsaved change");
        var history = triage.Locator("details").Filter(new() { HasText = "Revision history" });
        await history.Locator("summary").ClickAsync();
        await Expect(history.Locator("table tbody tr")).ToHaveCountAsync(3);
        await CancelAsync(triage.Locator("form[action$='=Publish']"));
        await CancelAsync(history.Locator("tr").Filter(new() { Has = Page.Locator("td:first-child:text-is(\"1\")") }).Locator("form"));
        await CancelAsync(triage.Locator("form[action$='=RestoreDefault']"));
        await Page.ReloadAsync();
        await Expect(triage).ToContainTextAsync("Revision 2 published");
        await Expect(text).ToHaveValueAsync("Proposed guidance");
        await Expect(history.Locator("table tbody tr")).ToHaveCountAsync(3);
    }

    private async Task CancelAsync(ILocator form)
    {
        var confirm = form.Locator("[name=confirm]");
        if (await confirm.CountAsync() > 0)
            await confirm.CheckAsync();
        await form.Locator("[data-confirm-dialog-open]").ClickAsync();
        await Expect(form.Locator("dialog")).ToBeVisibleAsync();
        await form.Locator("[data-confirm-dialog-cancel]").ClickAsync();
        await Expect(form.Locator("dialog")).Not.ToBeVisibleAsync();
    }
}
