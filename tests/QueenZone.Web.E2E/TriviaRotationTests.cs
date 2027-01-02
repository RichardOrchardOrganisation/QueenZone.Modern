using Microsoft.Playwright;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public sealed class TriviaRotationTests : E2EPageTest
{
    [Test]
    public async Task NextRendersAPublishedSampleFact()
    {
        var expected = SampleTriviaData.CreateSeedFacts().Where(f => f.IsPublished).Select(f => f.Text).ToArray();
        await Page.GotoAsync("/trivia");
        var fact = Page.Locator(".qz-trivia__text");
        Assert.That(await fact.TextContentAsync(), Is.AnyOf(expected));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Next fact" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + "/trivia?handler=Next");
        Assert.That(await fact.TextContentAsync(), Is.AnyOf(expected));
    }
}
