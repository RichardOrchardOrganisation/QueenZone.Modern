using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class FollowingMemberFeedWorkflowTests : MemberMirrorPageTest
{
    [Test]
    public async Task ProfileAndFollowingPageThroughTheSameVisibleActivity()
    {
        var author = await SeedMemberAsync("feed-author");
        var reader = await SeedMemberAsync("feed-reader");
        var profile = $"/members/{author.Id}";
        var expected = await SeedActivityAsync(author);
        await Page.GotoAsync(profile);
        await VerifyPagesAsync(Page, expected, author, feed: false);
        var challenge = await Context.APIRequest.GetAsync("/following", new() { MaxRedirects = 0 });
        Assert.That(challenge.Status, Is.AnyOf(302, 401));

        var own = await OpenAsAsync(author);
        await own.GotoAsync(profile);
        await Expect(own.GetByRole(AriaRole.Button, new() { Name = "Follow", Exact = true })).ToHaveCountAsync(0);
        var member = await OpenAsAsync(reader);
        await VerifyEmptyAsync(member);
        await member.GotoAsync(profile);
        await member.GetByRole(AriaRole.Button, new() { Name = "Follow", Exact = true }).ClickAsync();
        await member.ReloadAsync();
        await Expect(member.GetByRole(AriaRole.Button, new() { Name = "Unfollow" })).ToBeVisibleAsync();

        var returning = await OpenAsAsync(reader);
        await returning.GotoAsync("/following");
        await VerifyPagesAsync(returning, expected, author, feed: true);
        await returning.GotoAsync(profile);
        await returning.GetByRole(AriaRole.Button, new() { Name = "Unfollow" }).ClickAsync();
        await VerifyEmptyAsync(await OpenAsAsync(reader));
        await returning.GetByRole(AriaRole.Button, new() { Name = "Follow", Exact = true }).ClickAsync();
        await Expect(returning.GetByRole(AriaRole.Button, new() { Name = "Unfollow" })).ToBeVisibleAsync();
        await returning.GetByRole(AriaRole.Button, new() { Name = "Block", Exact = true }).ClickAsync();
        await returning.Locator("dialog[open]").GetByRole(AriaRole.Button, new() { Name = "Block" }).ClickAsync();
        await Expect(returning.GetByRole(AriaRole.Button, new() { Name = "Unblock" })).ToBeVisibleAsync();
        await VerifyEmptyAsync(await OpenAsAsync(reader));
    }

    private async Task VerifyEmptyAsync(IPage page)
    {
        await page.GotoAsync("/following");
        await Expect(page.Locator(".qz-member-activity")).ToContainTextAsync("You are not following anyone yet");
        await Expect(page.Locator(".qz-member-activity__item")).ToHaveCountAsync(0);
    }

    private async Task VerifyPagesAsync(IPage page, string[] titles, MemberAccount author, bool feed)
    {
        var items = page.Locator(".qz-member-activity__item");
        for (var offset = 0; offset < titles.Length; offset += 20)
        {
            var slice = titles.Skip(offset).Take(20).ToArray();
            await Expect(items.Locator("h3 a")).ToHaveTextAsync(slice);
            var hrefs = await items.Locator("h3 a").EvaluateAllAsync<string[]>("links => links.map(a => a.getAttribute('href'))");
            Assert.That(hrefs, Is.EqualTo(slice.Select(t => t.EndsWith("-photo", StringComparison.Ordinal) ? "/photography" : "/articles/" + t)));
            if (feed)
            {
                await Expect(items.Locator($"a[href='/members/{author.Id}']")).ToHaveTextAsync(Enumerable.Repeat(author.DisplayName, slice.Length).ToArray());
            }

            if (offset + slice.Length < titles.Length)
            {
                await page.Locator("a.archive-pagination-next").ClickAsync();
                Assert.That(page.Url, Does.EndWith("?pageNumber=2"));
            }
        }

        await Expect(page.Locator("a.archive-pagination-next")).ToHaveCountAsync(0);
    }

    private static async Task<string[]> SeedActivityAsync(MemberAccount author)
    {
        await using var db = RealDataDb.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var titles = new List<string>();
        for (var index = 0; index < 22; index++)
        {
            var title = $"{author.DisplayName}-{index}";
            var timestamp = now.AddMinutes(-index - 1);
            if (index is 1 or 20)
            {
                title += "-photo";
                db.PhotoSubmissions.Add(new PhotoSubmissionEntity
                {
                    Id = Guid.NewGuid(), SubmitterMemberId = author.Id, Title = title, Status = PhotoSubmissionStatus.Approved,
                    SubmittedAt = timestamp.AddDays(-1), ReviewedAt = timestamp, OriginalFileName = title + ".jpg",
                    BlobPath = title, MimeType = "image/jpeg",
                });
            }
            else
            {
                db.ArticleSubmissions.Add(new ArticleSubmissionEntity
                {
                    Id = Guid.NewGuid(), AuthorMemberId = author.Id, Title = title, Slug = title, Body = title,
                    Status = ArticleSubmissionStatus.Published, SubmittedAt = timestamp, PublishedAt = timestamp,
                });
            }

            titles.Add(title);
        }

        var hidden = author.DisplayName + "-private";
        db.ArticleSubmissions.Add(new ArticleSubmissionEntity
        {
            Id = Guid.NewGuid(), AuthorMemberId = author.Id, Title = hidden, Slug = hidden, Body = hidden,
            Status = ArticleSubmissionStatus.Draft, SubmittedAt = now,
        });
        await db.SaveChangesAsync();
        return titles.ToArray();
    }

    protected override async Task CleanupCreatedRowsAsync(IReadOnlyList<string> markers)
    {
        await using var db = RealDataDb.CreateContext();
        foreach (var marker in markers)
        {
            var ids = db.MemberAccounts.Where(m => m.Email == marker + "@example.test").Select(m => m.Id);
            await db.PhotoSubmissions.Where(p => ids.Contains(p.SubmitterMemberId) && p.Title.StartsWith(marker)).ExecuteDeleteAsync();
            await db.ArticleSubmissions.Where(a => ids.Contains(a.AuthorMemberId) && a.Title.StartsWith(marker)).ExecuteDeleteAsync();
        }

        await base.CleanupCreatedRowsAsync(markers);
    }
}
