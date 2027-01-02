using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class DiscographyMirrorTests : RealDataPageTest
{
    protected override bool AllowsWrites => false;

    [Test]
    public async Task AlbumTracksMatchLegacyOrderAndOpenSong()
    {
        await Page.GotoAsync("/discography");
        var album = Page.Locator("a.qz-album-card").First;
        var title = await album.Locator(".qz-album-card__title").InnerTextAsync();
        var path = await album.GetAttributeAsync("href");
        Assert.That(path, Does.Match("^/discography/albums/[0-9]+/"));
        var id = int.Parse(path!.Split('/')[3], System.Globalization.CultureInfo.InvariantCulture);
        await album.ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + path);
        await Expect(Page.Locator("h1")).ToHaveTextAsync(title);
        await Expect(Page.Locator("link[rel=canonical]")).ToHaveAttributeAsync("href", new Regex(Regex.Escape(path) + "$"));
        await using var db = RealDataDb.CreateContext();
        var tracks = await db.Database.SqlQuery<string>($"""
            SELECT SONG_TITLE AS [Value] FROM dbo.Q_ALBUM_SONG_T WHERE Q_ALBUM_ID = {id}
            ORDER BY ISNULL(TRACK_NUMBER, 32767), Q_ALBUM_SONG_ID
            """).ToListAsync();
        Assert.That(tracks, Is.Not.Empty);
        var links = Page.Locator(".qz-album-tracklist__title-link");
        await Expect(links).ToHaveTextAsync(tracks);
        var urls = await links.EvaluateAllAsync<string[]>("links => links.map(a => a.getAttribute('href'))");
        Assert.That(urls, Has.All.Matches<string>(url => url.StartsWith("/songs/", StringComparison.Ordinal) && url.Length > 7));
        await links.First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + urls[0]);
        await Expect(Page.Locator("h1")).ToHaveTextAsync(tracks[0]);
        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + path);
        await Page.GetByRole(AriaRole.Link, new() { Name = "All studio albums" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + "/discography");
    }

    [Test]
    public async Task RareDiscographyLinksToItsOriginalForumThread()
    {
        await Page.GotoAsync("/discography");
        await Page.Locator("a.qz-callout[href='/discography/rare-discography']").ClickAsync();
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Rare Discography");
        var thread = Page.Locator("table a[href^='/forum/topic/']").First;
        var title = await thread.InnerTextAsync();
        var path = await thread.GetAttributeAsync("href");
        Assert.That(path, Does.Match("^/forum/topic/[0-9]+/"));
        await thread.ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + path);
        await Expect(Page.Locator("h1")).ToHaveTextAsync(title);
        await Expect(Page.Locator(".qz-forum-post").First).ToBeVisibleAsync();
        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + "/discography/rare-discography");
    }
}
