using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed partial class ArchiveEditorialMirrorTests : RealDataPageTest
{
    private async Task<IPage> OpenAdminAsync(string path)
    {
        var context = await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-User-Email"] = Environment.GetEnvironmentVariable("E2E_ADMIN_EMAIL") ?? "admin@test.local",
            },
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        return page;
    }

    private async Task AssertNonAdminDeniedAsync(string path)
    {
        var response = await Context.APIRequest.PostAsync(path, new()
        {
            Headers = new Dictionary<string, string> { ["X-Test-User-Email"] = "member@test.local" },
            MaxRedirects = 0,
        });
        Assert.That(response.Status, Is.EqualTo(403));
    }
}
