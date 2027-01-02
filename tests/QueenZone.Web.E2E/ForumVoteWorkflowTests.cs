using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class ForumVoteWorkflowTests : ForumMirrorPageTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task TopicPollCountsOnlyValidBallots(bool multiple)
    {
        E2EConnectionGuard.EnsureSafe(Environment.GetEnvironmentVariable("ConnectionStrings__QueenZoneLegacy"));
        var marker = NextMarker(multiple ? "multi" : "single");
        var author = await CreateMemberAsync(marker, "author");
        var first = await CreateMemberAsync(marker, "first");
        var second = await CreateMemberAsync(marker, "second");
        var owner = await (await SignInAsync(author)).NewPageAsync();
        var url = await PublishPollAsync(owner, marker, multiple);

        await Page.GotoAsync(url);
        await Expect(Page.Locator("#poll a")).ToHaveTextAsync("Sign in to vote");
        await Expect(Page.Locator("#poll input[name^=option]")).ToHaveCountAsync(0);

        var voter = await SignInAsync(first);
        var ballot = await voter.NewPageAsync();
        var stale = await voter.NewPageAsync();
        await ballot.GotoAsync(url);
        await stale.GotoAsync(url);

        if (multiple)
        {
            await Expect(ballot.Locator("#poll")).ToContainTextAsync("max 2");
            await RejectAsync(ballot, ["Red", "Green", "Blue"], 400, "max_choices");
            await ballot.GotoAsync(url);
        }

        await VoteAsync(ballot, multiple ? ["Red", "Green"] : ["Red"]);
        await Expect(ballot).ToHaveURLAsync(url + "#poll");
        await RejectAsync(stale, ["Blue"], 409, "already_voted");

        var other = await (await SignInAsync(second)).NewPageAsync();
        await other.GotoAsync(url);
        await VoteAsync(other, ["Blue"]);
        await Expect(other.Locator("#poll .qz-poll__label--mine")).ToContainTextAsync("Blue");

        var returning = await CreateExtraContextAsync(new() { BaseURL = BaseUrl, StorageState = await voter.StorageStateAsync() });
        var revisiting = await returning.NewPageAsync();
        await revisiting.GotoAsync(url);
        await revisiting.ReloadAsync();
        await Expect(revisiting.Locator("#poll .qz-poll__meta").First).ToHaveTextAsync("2 votes");
        await Expect(revisiting.Locator("#poll .qz-poll__label--mine"))
            .ToContainTextAsync(multiple ? new[] { "Red", "Green" } : new[] { "Red" });
        await Expect(revisiting.Locator("#poll .qz-poll__pct"))
            .ToContainTextAsync(new[] { "1 ·", multiple ? "1 ·" : "0 ·", "1 ·" });

        var late = await owner.Context.NewPageAsync();
        await late.GotoAsync(url);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Close poll" }).ClickAsync();
        await Expect(owner.Locator("#poll .qz-poll__badge")).ToHaveTextAsync("Closed");
        await RejectAsync(late, ["Red"], 400, "closed");
        await Page.ReloadAsync();
        await Expect(Page.Locator("#poll .qz-poll__badge")).ToHaveTextAsync("Closed");
        await Expect(Page.Locator("#poll a")).ToHaveCountAsync(0);

        await using var db = RealDataDb.CreateContext();
        var poll = await db.ForumPolls.SingleAsync(p => p.Question == marker);
        Assert.That(poll.ClosedAt, Is.Not.Null);
        var votes = await db.ForumPollVotes.Where(v => v.PollId == poll.Id)
            .Select(v => new { v.MemberAccountId, v.Option!.OptionText }).ToListAsync();
        Assert.That(votes, Has.Count.EqualTo(multiple ? 3 : 2));
        Assert.That(votes.Where(v => v.MemberAccountId == first.Id).Select(v => v.OptionText),
            Is.EquivalentTo(multiple ? new[] { "Red", "Green" } : new[] { "Red" }));
        Assert.That(votes.Single(v => v.MemberAccountId == second.Id).OptionText, Is.EqualTo("Blue"));
    }

    // Use the same cookie identity for the Razor GET and the antiforgery-protected poll endpoint.
    // Keep password entry out of the captured trace.
    private async Task<IBrowserContext> SignInAsync(MemberContext member)
    {
        await using var db = RealDataDb.CreateContext();
        var account = await db.MemberAccounts.SingleAsync(m => m.Id == member.Id);
        var password = Guid.NewGuid().ToString("N") + "!Aa1";
        account.PasswordHash = new PasswordHasher<MemberAccount>().HashPassword(account, password);
        await db.SaveChangesAsync();

        await using var login = await Browser.NewContextAsync(new() { BaseURL = BaseUrl });
        var page = await login.NewPageAsync();
        await page.GotoAsync("/account/login?returnUrl=/forum");
        await page.GetByText("Other ways to sign in", new() { Exact = true }).ClickAsync();
        await page.GetByLabel("Email", new() { Exact = true }).FillAsync(member.Email);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(BaseUrl + "/forum");
        return await CreateExtraContextAsync(new() { BaseURL = BaseUrl, StorageState = await login.StorageStateAsync() });
    }

    private async Task<string> PublishPollAsync(IPage owner, string marker, bool multiple)
    {
        var category = await FindWritableCategoryPathAsync(owner);
        await owner.GotoAsync(category + "/new-thread");
        await owner.GetByLabel("Subject").FillAsync(marker + " topic");
        await FillEditorAsync(owner, marker + " vote here");
        await owner.GetByLabel("Add a poll").CheckAsync();
        await owner.GetByLabel("Poll question").FillAsync(marker);
        await owner.GetByPlaceholder("Option 1").FillAsync("Red");
        await owner.GetByPlaceholder("Option 2").FillAsync("Green");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Add option" }).ClickAsync();
        await owner.GetByPlaceholder("Option").Last.FillAsync("Blue");
        if (multiple)
        {
            await owner.GetByLabel("Allow multiple choices").CheckAsync();
            await owner.GetByLabel("Max choices").FillAsync("2");
        }

        await owner.GetByRole(AriaRole.Button, new() { Name = "Create thread" }).ClickAsync();
        await Expect(owner.Locator("#poll h2")).ToHaveTextAsync(marker);
        return owner.Url;
    }

    private static async Task VoteAsync(IPage page, string[] choices)
    {
        var poll = page.Locator("#poll");
        foreach (var choice in choices)
        {
            await poll.GetByText(choice, new() { Exact = true }).ClickAsync();
        }

        if (await poll.Locator("input[type=checkbox]").CountAsync() > 0)
        {
            await poll.GetByRole(AriaRole.Button, new() { Name = "Cast your vote" }).ClickAsync();
        }
    }

    private static async Task RejectAsync(IPage page, string[] choices, int status, string code)
    {
        var response = await page.RunAndWaitForResponseAsync(
            () => VoteAsync(page, choices), r => r.Url.EndsWith("/vote", StringComparison.Ordinal));
        Assert.That(response.Status, Is.EqualTo(status));
        Assert.That((await response.JsonAsync())?.GetProperty("code").GetString(), Is.EqualTo(code));
    }
}
