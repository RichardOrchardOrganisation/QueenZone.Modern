using Microsoft.Playwright;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public sealed class AdminAccessMatrixTests : AdminFeatureProofTest
{
    [Test]
    public async Task GuestAndAdminSchemeAlone_CannotActAsMembers()
    {
        var guest = await (await CreateExtraContextAsync(new() { BaseURL = BaseUrl })).NewPageAsync();
        var attempted = NewFixtureMarker();
        foreach (var actor in new[] { guest, Page })
        {
            await actor.GotoAsync("/account/login");
            foreach (var path in new[] { "/account/settings", "/submit/news", "/messages/compose" })
                await AssertDeniedWithTokenAsync(actor, path, path, 302, BrowserFixtureMembers.AuthenticationOwner.Email, attempted);
        }
        await AssertAdminFeatureAsync("web.admin.newsSuggestions.index");
        await Expect(Page.Locator("tr").Filter(new() { HasText = attempted })).ToHaveCountAsync(0);
    }

    [Test]
    public async Task ReviewerAndMember_AreOutsideTheAdminAllowList()
    {
        await using var reviewer = await SignInReviewerAsync();
        var account = BrowserFixtureMembers.AuthenticationOwner;
        var member = await AsMemberAsync(BrowserFixtureMembers.ProfileViewer);
        var marker = NewFixtureMarker();
        var attempted = NewFixtureMarker();
        var review = reviewer.Pages.Single();
        await Expect(review.GetByRole(AriaRole.Textbox, new() { Name = "Display name" })).ToHaveValueAsync(account.DisplayName);
        await review.GotoAsync("/submit/news");
        await review.GetByLabel("News story URL").FillAsync($"https://example.com/{marker}");
        await review.GetByLabel("Suggested headline").FillAsync(marker);
        await review.GetByText("Submit suggestion", new() { Exact = true }).ClickAsync();
        await Expect(review).ToHaveURLAsync(BaseUrl + "/submit/news/confirmation");
        await AssertAdminFeatureAsync("web.admin.newsSuggestions.index");
        var row = Page.Locator("tr").Filter(new() { HasText = marker });
        var detail = (await row.GetByText("Review").GetAttributeAsync("href"))!;
        var before = await row.InnerTextAsync();
        var memberPath = $"/admin/members/{account.Id}";
        var targets = new[]
        {
            (detail, detail + "/reject", marker),
            (memberPath, memberPath + "/Suspend", account.Email),
            ("/admin/search", "/admin/search?handler=Reindex", "Search index"),
            ("/admin/forum/moderation", "/admin/forum/moderation/1/approve", "admin-forum-moderation-index"),
        };

        var guest = await (await CreateExtraContextAsync(new() { BaseURL = BaseUrl })).NewPageAsync();
        var deniedAdmin = await (await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Test-User-Email"] = "member@test.local" },
        })).NewPageAsync();
        foreach (var actor in new[] { guest, member, review, deniedAdmin })
        {
            await actor.GotoAsync(actor == member || actor == review ? "/submit/news" : "/account/login");
            foreach (var (path, handler, secret) in targets)
                await AssertDeniedWithTokenAsync(actor, path, handler, actor == deniedAdmin ? 403 : 401, secret, attempted);
        }
        await Page.ReloadAsync();
        Assert.That(await row.InnerTextAsync(), Is.EqualTo(before));
        await AssertAdminFeatureAsync("web.admin.members.detail", memberPath);
        await Expect(Page.Locator(".admin-detail-list")).ToContainTextAsync("Active");
        await AssertAdminFeatureAsync("web.admin.search");
        await AssertAdminFeatureAsync("web.admin.forumModeration.index");
    }

    [Test]
    public async Task NonParticipants_CannotReadOrReplyToPrivateMessages()
    {
        var owner = await AsMemberAsync(BrowserFixtureMembers.SettingsAvatarOwner);
        var marker = NewFixtureMarker();
        var attempted = NewFixtureMarker();
        await owner.GotoAsync($"/messages/compose?to={BrowserFixtureMembers.ProfileSubject.Id}");
        await owner.GetByRole(AriaRole.Textbox, new() { Name = "Message", Exact = true }).FillAsync(marker);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Send message" }).ClickAsync();
        await Expect(owner.GetByText(marker)).ToBeVisibleAsync();
        var path = new Uri(owner.Url).AbsolutePath;
        var outsider = await AsMemberAsync(BrowserFixtureMembers.ProfileViewer);
        await using var reviewer = await SignInReviewerAsync();
        foreach (var actor in new[] { outsider, reviewer.Pages.Single() })
        {
            Assert.That((await actor.GotoAsync("/messages/compose"))?.Status, Is.EqualTo(200));
            await AssertDeniedWithTokenAsync(actor, path, path, 404, marker, attempted);
        }
        await owner.ReloadAsync();
        await Expect(owner.GetByText(marker)).ToBeVisibleAsync();
        await Expect(owner.GetByText(attempted)).ToHaveCountAsync(0);
    }

    private async Task<IPage> AsMemberAsync(BrowserFixtureMember member)
    {
        var context = await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-Member-Id"] = member.Id.ToString(),
                ["X-Test-Member-Name"] = member.DisplayName,
            },
        });
        return await context.NewPageAsync();
    }

    private async Task<IBrowserContext> SignInReviewerAsync()
    {
        // Keep synthetic credentials and cookies out of traces.
        var context = await Browser.NewContextAsync(new() { BaseURL = BaseUrl });
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync("/account/login?returnUrl=%2Faccount%2Fsettings");
            await page.GetByText("Other ways to sign in", new() { Exact = true }).ClickAsync();
            await page.GetByLabel("Email", new() { Exact = true }).FillAsync(BrowserFixtureMembers.AuthenticationOwner.Email);
            await page.GetByLabel("Password", new() { Exact = true }).FillAsync(BrowserFixtureMembers.AuthenticationPassword);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await Expect(page).ToHaveURLAsync(BaseUrl + "/account/settings");
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }
}
