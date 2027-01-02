using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class MirrorSearchTests : RealDataPageTest
{
    // Requires direct access to the mirror's index. Never select in the LiveSite job.
    protected override bool AllowsWrites => false;

    [Test]
    public async Task FilterAndPageThroughIndexedNews()
    {
        await using var db = RealDataDb.CreateContext();
        var titles = await db.SearchDocuments.AsNoTracking()
            .Where(item => item.ContentType == SiteSearchContentType.News)
            .OrderBy(item => item.SourceKey).Select(item => item.Title).Take(2000).ToListAsync();

        // Prefer a moderately frequent title word over a corpus-wide term like "Queen".
        var term = titles.SelectMany(title => Regex.Matches(title, @"\b[A-Za-z]{6,}\b")
                .Select(match => match.Value.ToLowerInvariant()).Distinct())
            .GroupBy(word => word).Where(group => group.Count() >= 30)
            .OrderBy(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key).FirstOrDefault();
        Assert.That(term, Is.Not.Null, $"Mirror setup requires a term in 30 indexed news titles. Sampled {titles.Count} titles.");
        await SearchPagination.VerifyAsync(Page, term!);
    }

    [Test]
    public async Task LegacySearchPreservesEncodedQueryAndPage()
    {
        const string query = "qznoresults2819 & + café";
        var response = await Page.GotoAsync("/news/search?q=" + Uri.EscapeDataString(query) + "&page=2");
        Assert.That(response?.Request.RedirectedFrom, Is.Not.Null, "Legacy search must redirect to unified search.");
        var redirect = await response!.Request.RedirectedFrom!.ResponseAsync();
        Assert.That(redirect?.Status, Is.EqualTo(301));
        Assert.That(new Uri(Page.Url).PathAndQuery, Is.EqualTo("/search?type=news&q=" + Uri.EscapeDataString(query) + "&page=2"));
        await Expect(Page.GetByLabel("Search query")).ToHaveValueAsync(query);
        await Page.GetByLabel("Search query").FillAsync("qznoresults2819xzy");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("No results found for")).ToBeVisibleAsync();
        await Expect(Page.GetByText("qznoresults2819xzy", new() { Exact = true })).ToBeVisibleAsync();
    }
}

internal static class SearchPagination
{
    public static async Task VerifyAsync(IPage page, string term)
    {
        await page.GotoAsync("/search");
        var query = page.GetByLabel("Search query");
        await query.FillAsync(term);
        await page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        var filters = page.GetByRole(AriaRole.Navigation, new() { Name = "Filter search results by content type" });
        await filters.GetByRole(AriaRole.Link, new() { Name = "News", Exact = true }).ClickAsync();
        var pager = page.GetByRole(AriaRole.Navigation, new() { Name = "Search results pagination" });
        var links = page.Locator("main a:has(h3)");
        var first = await ValidatePageAsync(1);
        Assert.That(await links.Filter(new() { HasText = term }).CountAsync(), Is.Positive,
            "Expected at least one visible match for the indexed word on the first page.");
        await pager.GetByRole(AriaRole.Link, new() { Name = "Next", Exact = true }).ClickAsync();
        var second = await ValidatePageAsync(2);
        Assert.That(second.Intersect(first), Is.Empty, "News results repeated across pages.");

        var title = await links.First.Locator("h3").InnerTextAsync();
        await links.First.ClickAsync();
        Assert.That(new Uri(page.Url).AbsolutePath, Is.EqualTo(second[0]));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(title);
        var canonical = await page.Locator("link[rel=canonical]").GetAttributeAsync("href");
        Assert.That(new Uri(canonical!).AbsolutePath, Is.EqualTo(second[0]));
        await page.GoBackAsync();
        Assert.That(await ValidatePageAsync(2), Is.EqualTo(second));
        await pager.GetByRole(AriaRole.Link, new() { Name = "Previous", Exact = true }).ClickAsync();
        Assert.That(await ValidatePageAsync(1), Is.EqualTo(first));

        async Task<string[]> ValidatePageAsync(int number)
        {
            var url = $"/search?q={term}&type=news" + (number == 1 ? "" : $"&page={number}");
            Assert.That(new Uri(page.Url).PathAndQuery, Is.EqualTo(url));
            await Assertions.Expect(query).ToHaveValueAsync(term);
            await Assertions.Expect(pager.Locator("[aria-current=page]")).ToHaveTextAsync(number.ToString());
            var paths = await links.EvaluateAllAsync<string[]>("nodes => nodes.map(a => a.pathname)");
            Assert.That(paths, Is.Not.Empty);
            Assert.That(paths, Is.All.StartWith("/news/"));
            Assert.That(paths, Is.Unique);
            return paths;
        }
    }
}
