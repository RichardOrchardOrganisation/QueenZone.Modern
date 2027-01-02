using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public sealed partial class ArchiveEditorialMirrorTests
{
    [Test]
    public async Task HomeWidgetsOpenCurrentDestinations()
    {
        await Page.GotoAsync("/");
        await Expect(Page.Locator(".qz-home-quotes__item blockquote").First).ToBeVisibleAsync();
        await Expect(Page.Locator(".qz-home-quotes__item figcaption").First).ToBeVisibleAsync();
        await VisitHomeLinkAsync("[data-home-ticker] .qz-home-live__item--active a", "/", keyboard: true);
        await VisitHomeLinkAsync("a.qz-home-photos__tile", "/photography/");
        await VisitHomeLinkAsync(".qz-home-forum-now li a", "/forum/topic/");
        await VisitHomeLinkAsync("a[href='/quizzes/sprint'].qz-button", "/quizzes/sprint", keyboard: true);
        await VisitHomeLinkAsync(".qz-home-onthisday a[href='/timeline']", "/timeline");
    }

    private async Task VisitHomeLinkAsync(string selector, string prefix, bool keyboard = false)
    {
        var link = Page.Locator(selector).First;
        await Expect(link).ToBeVisibleAsync();
        var path = await link.GetAttributeAsync("href");
        Assert.That(path, Does.StartWith(prefix).And.Not.StartWith("//"));
        if (keyboard)
        {
            await link.FocusAsync();
            await link.PressAsync("Enter");
        }
        else
        {
            await link.ClickAsync();
        }

        await Expect(Page).ToHaveURLAsync(BaseUrl + path);
        await Expect(Page.Locator("h1").First).ToBeVisibleAsync();
        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + "/");
    }

    [Test]
    public async Task QuoteDraftKeepsEditedTextAndAttribution()
    {
        var marker = NextMarker("quote");
        const string path = "/admin/quotes";
        await using var db = RealDataDb.CreateContext();
        var quotes = db.Quotes.AsNoTracking().Where(q => q.Text.StartsWith(marker));
        try
        {
            await AssertNonAdminDeniedAsync(path);
            var admin = await OpenAdminAsync(path);
            await admin.GetByRole(AriaRole.Link, new() { Name = "Add quote" }).ClickAsync();
            var text = admin.Locator("textarea[name=text]");
            var author = admin.Locator("input[name=whoSaid]");
            var save = admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await text.FillAsync(marker);
            await author.FillAsync("   ");
            await save.ClickAsync();
            await Expect(admin.GetByText("Who said it is required.")).ToBeVisibleAsync();
            Assert.That(await quotes.AnyAsync(), Is.False);
            await author.FillAsync("Fixture writer");
            await admin.Locator("input[type=checkbox][name=isPublished]").UncheckAsync();
            await save.ClickAsync();
            await Expect(admin.GetByText("Added quote from Fixture writer.")).ToBeVisibleAsync();
            var item = await quotes.SingleAsync();
            Assert.That(item.IsPublished, Is.False);
            await admin.GotoAsync($"{path}/{item.QuoteId}/edit");
            var revised = marker + " <test> & café";
            const string attribution = "Writer & Editor";
            await text.FillAsync(revised);
            await author.FillAsync(attribution);
            await admin.Locator("[name=context]").FillAsync("Studio <notes>");
            await save.ClickAsync();
            await Expect(admin.GetByText("Saved quote.")).ToBeVisibleAsync();
            await admin.ReloadAsync();
            await Expect(text).ToHaveValueAsync(revised);
            await Expect(author).ToHaveValueAsync(attribution);
            var stored = await quotes.SingleAsync();
            Assert.That(stored.Text, Is.EqualTo(revised));
            Assert.That(stored.WhoSaid, Is.EqualTo(attribution));
            Assert.That(stored.Context, Is.EqualTo("Studio <notes>"));
            Assert.That(stored.IsPublished, Is.False);
        }
        finally
        {
            await quotes.ExecuteDeleteAsync();
            Assert.That(await quotes.AnyAsync(), Is.False);
        }
    }
}
