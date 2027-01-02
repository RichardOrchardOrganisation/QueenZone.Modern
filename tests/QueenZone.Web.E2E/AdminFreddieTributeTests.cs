using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public sealed class AdminFreddieTributeTests : AdminFeatureProofTest
{
    [TestCase(1366, 850)]
    [TestCase(390, 844)]
    public async Task CancelDeleteLeavesSampleTributeIntact(int width, int height)
    {
        await Page.SetViewportSizeAsync(width, height);
        await AssertAdminFeatureAsync("web.admin.freddieTributes.index", "/admin/freddie-tributes?q=Maya");
        await AssertAllAdminHandlerAccessAsync("web.admin.freddieTributes.action", "/admin/freddie-tributes/1012");
        var form = Page.Locator("form[action='/admin/freddie-tributes/1012/delete']");
        var trigger = form.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true });
        var submitted = false;
        Page.Request += (_, request) => submitted |= request.Method == "POST" && request.Url.EndsWith("/delete", StringComparison.Ordinal);
        await trigger.ClickAsync();
        var dialog = form.Locator("dialog[open]");
        await Expect(dialog.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Delete tribute #1012?");
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" })).ToBeInViewportAsync();
        await Page.ScreenshotAsync(new() { Path = Path.Combine(E2EArtifactPaths.EnsureDirectory(), $"tribute-cancel-{width}.png") });
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(trigger).ToBeFocusedAsync();
        await Page.ReloadAsync();
        await Expect(trigger).ToBeVisibleAsync();
        Assert.That(submitted, Is.False);
    }
}
