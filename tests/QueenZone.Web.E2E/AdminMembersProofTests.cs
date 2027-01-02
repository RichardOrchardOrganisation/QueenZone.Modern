using Microsoft.Playwright;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public class AdminMembersProofTests : AdminMemberContentProofTest
{
    [Test]
    public Task Index_ProvesAnonymousMemberAndAdminAccess() =>
        AssertAdminFeatureAsync("web.admin.members.index", "/admin/members");

    [TestCase("Suspend")]
    [TestCase("Reinstate")]
    [TestCase("HideForumContent")]
    [TestCase("UnhideForumContent")]
    public Task MemberHandlers_RejectUnauthorisedRequests(string handler) =>
        AssertPostAccessAsync($"/admin/members/{Guid.NewGuid()}/{handler}");

    [Test]
    public async Task MemberReview_ProvesDetailAndCancelsHideWithoutMutation()
    {
        const string name = "E2E Active Author";
        await AssertAdminFeatureAsync("web.admin.members.index");
        await Page.Locator("#member-search").FillAsync(name);
        await Page.Locator("#member-search").PressAsync("Enter");
        var row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = name });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row).ToContainTextAsync("Active");
        var review = row.GetByRole(AriaRole.Link, new() { Name = "Review" });
        var path = (await review.GetAttributeAsync("href"))!;
        var id = Guid.Parse(path.Split('/')[^1]);
        var topic = await CreateTopicAsync(id, name);
        await review.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true })).ToBeVisibleAsync();
        await AssertAdminFeatureAsync("web.admin.members.detail", path);
        await Expect(Page.Locator(".admin-detail-list")).ToContainTextAsync("e2e0a000000040008000000000000009@e2e.queenzone.local");
        await Expect(Page.Locator(".admin-detail-list")).ToContainTextAsync("Active");
        await Expect(Page.GetByText("1 posts and 1 started threads match this author.", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.Locator("form[action$='/Reinstate'], form[action$='/UnhideForumContent']")).ToHaveCountAsync(0);
        var suspend = Page.Locator($"form[action='{path}/Suspend']");
        await Expect(suspend.Locator("textarea[name=Reason]")).ToHaveAttributeAsync("required", "");
        await Expect(suspend.GetByRole(AriaRole.Button, new() { Name = "Suspend member" })).ToBeVisibleAsync();
        await AssertAdminFeatureAsync("web.admin.members.action", path);
        await ProveCancelAsync($"form[action='{path}/HideForumContent']", "member-hide-confirmation");
        await Expect(Page.Locator(".admin-detail-list")).ToContainTextAsync("Active");
        await Expect(Page.GetByText("1 posts and 1 started threads match this author.", new() { Exact = true })).ToBeVisibleAsync();
        await topic.ReloadAsync();
        await Expect(topic.Locator(".qz-forum-post").Filter(new() { HasText = name })).ToBeVisibleAsync();
    }

    [Test]
    public async Task SuspendedAuthor_OffersOnlyReinstateAndUnhide()
    {
        await Page.GotoAsync("/admin/members");
        const string name = "E2E Suspended Author";
        await Page.Locator("#member-search").FillAsync(name);
        await Page.Locator(".admin-search-form button").ClickAsync();
        await Page.Locator("tr").Filter(new() { HasText = name }).Locator("a").ClickAsync();
        await Expect(Page.Locator("h1")).ToHaveTextAsync(name);
        await Expect(Page.Locator("form[action$='/Reinstate'] button")).ToBeVisibleAsync();
        await Expect(Page.Locator("form[action$='/UnhideForumContent'] button")).ToBeVisibleAsync();
        await Expect(Page.Locator("form[action$='/Suspend'], form[action$='/HideForumContent']")).ToHaveCountAsync(0);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".admin-detail-list")).ToContainTextAsync("Suspended");
    }

    [Test]
    public async Task Reviewer_RejectsMismatchesAndCancelsPasswordRemoval()
    {
        const string path = "/admin/reviewer-accounts";
        var account = BrowserFixtureMembers.AuthenticationOwner;
        await AssertAdminFeatureAsync("web.admin.reviewers.list");
        await AssertPostAccessAsync(path);
        var row = Page.Locator("tr").Filter(new() { HasText = account.Email });
        await Expect(row).ToContainTextAsync(account.DisplayName);
        var edit = (await row.Locator("a").GetAttributeAsync("href"))!;
        Assert.That(edit, Is.EqualTo($"{path}/{account.Id}"));
        await AssertAdminFeatureAsync("web.admin.reviewers.edit", edit);
        await AssertPostAccessAsync(edit);
        await AssertPostAccessAsync(edit + "?handler=Delete");

        // Never capture password fields or POST data in a trace, proof or failure screenshot.
        await using var privateContext = await Browser.NewContextAsync(ContextOptions());
        var form = await privateContext.NewPageAsync();
        await form.GotoAsync(path);
        var name = NewFixtureMarker();
        await form.Locator("#Input_Email").FillAsync(name + "@example.com");
        await form.Locator("#Input_DisplayName").FillAsync(name);
        await RejectMismatchAsync("Password", "Add account");
        await Expect(form.Locator("tr").Filter(new() { HasText = name })).ToHaveCountAsync(0);
        await form.Locator("tr").Filter(new() { HasText = account.Email }).Locator("a").ClickAsync();
        await Expect(form.Locator("#Input_Email")).ToHaveValueAsync(account.Email);
        await RejectMismatchAsync("NewPassword", "Save changes");
        await form.GotoAsync(edit);
        var submitted = false;
        form.Request += (_, request) => submitted |= request.Method == "POST";
        await form.Locator("[data-confirm-dialog-open]").ClickAsync();
        await Expect(form.Locator("[data-confirm-dialog]")).ToBeVisibleAsync();
        await form.Locator("[data-confirm-dialog-cancel]").ClickAsync();
        await Expect(form.Locator("[data-confirm-dialog]")).Not.ToBeVisibleAsync();
        await form.GotoAsync(path);
        Assert.That(submitted, Is.False);
        await Expect(form.Locator("tr").Filter(new() { HasText = account.Email })).ToContainTextAsync(account.DisplayName);

        async Task RejectMismatchAsync(string field, string submit)
        {
            var toggle = form.Locator("[data-password-visibility]");
            var first = form.Locator("#Input_" + field);
            var second = form.Locator("#Input_Confirm" + field);
            await toggle.CheckAsync();
            await Expect(first).ToHaveAttributeAsync("type", "text");
            await Expect(second).ToHaveAttributeAsync("type", "text");
            await toggle.UncheckAsync();
            await Expect(first).ToHaveAttributeAsync("type", "password");
            await Expect(second).ToHaveAttributeAsync("type", "password");
            await first.FillAsync(Guid.NewGuid().ToString("N"));
            await second.FillAsync(Guid.NewGuid().ToString("N"));
            await form.GetByRole(AriaRole.Button, new() { Name = submit }).ClickAsync();
            await Expect(form.GetByText("Passwords do not match.")).ToBeVisibleAsync();
        }
    }
}
