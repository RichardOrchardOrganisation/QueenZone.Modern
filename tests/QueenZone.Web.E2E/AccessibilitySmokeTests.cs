using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

/// <summary>
/// axe-core smoke for curated PR-gate pages: critical always fails; serious
/// fails unless <see cref="AxeSeriousExceptions"/> lists a triaged legacy pair.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.Deterministic)]
[Category(E2ECategories.ReadOnly)]
public class AccessibilitySmokeTests : E2EPageTest
{
    [TestCase("/search?q=archive&type=news")]
    [TestCase("/fan-performances")]
    [TestCase("/messages/compose")]
    [TestCase("/following")]
    public async Task NarrowPages_HaveNoBlockingAxeViolations(string path)
    {
        var options = CuratedLayoutPages.Touch(BaseUrl, CuratedLayoutPages.SmallPhone);
        if (path is "/messages/compose" or "/following")
        {
            options.ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-Member-Id"] = QueenZone.Data.BrowserFixtureMembers.ProfileViewer.Id.ToString(),
            };
        }
        var page = await (await CreateExtraContextAsync(options)).NewPageAsync();
        Assert.That((await page.GotoAsync(path))?.Status, Is.EqualTo(200));
        Assert.That(new Uri(page.Url).PathAndQuery, Is.EqualTo(path));
        await CuratedPageLayoutSmokeTests.AssertShapeAsync(page);
        await AxeAssertions.AssertNoBlockingViolationsAsync(page, new Uri(page.Url).AbsolutePath);
    }

    [Test]
    public async Task Homepage_SkipLink_MovesFocusToMainContent()
    {
        await Page.GotoAsync("/");
        await Expect(Page.GetByText("Latest news")).ToBeVisibleAsync();

        await KeyboardAssertions.AssertSkipLinkMovesFocusToMainAsync(Page);
    }

    [Test]
    public async Task Homepage_HasNoBlockingAxeViolations()
    {
        await Page.GotoAsync("/");
        await Expect(Page.GetByText("Latest news")).ToBeVisibleAsync();

        await AxeAssertions.AssertNoBlockingViolationsAsync(Page, "/");
    }

    [Test]
    public async Task NewsDetail_HasNoBlockingAxeViolations()
    {
        await Page.GotoAsync("/news/1003/queenzone-modernisation-begins");
        await Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "QueenZone modernisation begins",
            Level = 1
        })).ToBeVisibleAsync();

        await AxeAssertions.AssertNoBlockingViolationsAsync(
            Page,
            "/news/1003/queenzone-modernisation-begins");
    }

    [Test]
    public async Task ForumTopic_HasNoBlockingAxeViolations()
    {
        await Page.GotoAsync("/forum/topic/1002/ranking-every-studio-album");
        await Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Ranking every studio album",
            Level = 1
        })).ToBeVisibleAsync();

        await AxeAssertions.AssertNoBlockingViolationsAsync(
            Page,
            "/forum/topic/1002/ranking-every-studio-album");
    }
}
