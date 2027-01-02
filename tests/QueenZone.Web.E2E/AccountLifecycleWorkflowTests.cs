using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.E2E;

// As in DeployedMemberAuthTests, never record the password form, cookies or receipt in traces.
[TestFixture]
[Category(E2ECategories.RealData)]
[NonParallelizable]
public sealed class AccountLifecycleWorkflowTests : PageTest
{
    private MemberAccount? owned;
    private string password = "";

    public override BrowserNewContextOptions ContextOptions()
    {
        RealDataWriteGuard.EnsureNotWriteCapableInReadOnlyMode(true, nameof(AccountLifecycleWorkflowTests));
        E2EConnectionGuard.EnsureSafe(Environment.GetEnvironmentVariable("ConnectionStrings__QueenZoneLegacy"));
        var url = new Uri(Environment.GetEnvironmentVariable("E2E_BASE_URL") ?? "http://127.0.0.1:5099");
        if (!url.IsLoopback)
        {
            throw new InvalidOperationException("Account lifecycle tests require a loopback E2E host.");
        }

        return new() { BaseURL = url.GetLeftPart(UriPartial.Authority) };
    }

    private async Task<MemberAccount> SeedAsync(bool pending = false)
    {
        // Purging removes the email marker. Reserve a recognisable ID prefix for the residue scan.
        var id = Guid.Parse("e2e02818-0001" + Guid.NewGuid().ToString("D")[13..]);
        var name = RealDataMarkers.Format(RealDataMarkers.ResolveRunId(), "delete", 1) + "-" + id.ToString("N")[^8..];
        var member = new MemberAccount
        {
            Id = id,
            Email = name + "@example.test",
            NormalizedEmail = (name + "@example.test").ToUpperInvariant(),
            DisplayName = pending ? MemberAccountDeletionPolicy.DeletedDisplayName : name,
            CreatedAt = DateTime.UtcNow.AddDays(-3),
            DeletionRequestedAt = pending ? DateTime.UtcNow.AddDays(-1) : null,
            DeletionRecoveryDisplayName = pending ? name : null,
        };
        password = Guid.NewGuid().ToString("N");
        member.PasswordHash = new PasswordHasher<MemberAccount>().HashPassword(member, password);
        await using var db = RealDataDb.CreateContext();
        db.MemberAccounts.Add(member);
        await db.SaveChangesAsync();
        owned = member;
        return member;
    }

    [TearDown]
    public async Task RemoveFixtureAsync()
    {
        if (owned is null)
        {
            return;
        }

        var id = owned.Id;
        owned = null;
        password = "";
        await using var db = RealDataDb.CreateContext();
        await db.MemberAccountDeletionAuditLogs.Where(a => a.MemberAccountId == id).ExecuteDeleteAsync();
        await db.MemberAccounts.Where(a => a.Id == id).ExecuteDeleteAsync();
        Assert.That(await db.MemberAccounts.AnyAsync(a => a.Id == id), Is.False);
        Assert.That(await db.MemberAccountDeletionAuditLogs.AnyAsync(a => a.MemberAccountId == id), Is.False);
    }

    [Test]
    public async Task SignInReturnsToSettingsAndLogoutRemovesAccess()
    {
        var member = await SeedAsync();
        await AssertSignedOutAsync();
        await LoginAsync(member, invalid: true);
        await Page.GetByText("Other ways to sign in", new() { Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Incorrect email or password.", new() { Exact = true })).ToBeVisibleAsync();
        await LoginAsync(member);
        await AssertSettingsAsync(member.DisplayName);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).First.ClickAsync();
        await Expect(Page.GetByText("You have been signed out of QueenZone.")).ToBeVisibleAsync();
        await AssertSignedOutAsync();
    }

    [Test]
    public async Task PendingMemberCanCancelAndRecoverProfile()
    {
        var member = await SeedAsync(pending: true);
        await Page.GotoAsync("/account/deletion-requested");
        await Page.GetByRole(AriaRole.Link, new() { Name = "sign back in and cancel deletion" }).ClickAsync();
        await LoginAsync(member);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cancel account deletion" }).ClickAsync();
        await AssertSettingsAsync(member.DeletionRecoveryDisplayName!);
        await using var db = RealDataDb.CreateContext();
        var saved = await db.MemberAccounts.SingleAsync(a => a.Id == member.Id);
        Assert.That(saved.DeletionRequestedAt, Is.Null);
        Assert.That(saved.DeletionRecoveryDisplayName, Is.Null);
        Assert.That(saved.PersonalDataPurgedAt, Is.Null);
        Assert.That((await Page.GotoAsync($"/members/{member.Id}"))?.Status, Is.EqualTo(200));
    }

    [Test]
    public async Task ImmediateDeletionRevokesSessionAndProtectsReceipt()
    {
        var member = await SeedAsync();
        await Page.GotoAsync("/account/delete");
        await LoginAsync(member);
        var button = Page.GetByRole(AriaRole.Button, new() { Name = "Delete my account now" });
        await Page.Locator("#Confirmation").FillAsync("keep");
        await button.ClickAsync();
        await Expect(Page.GetByText("Type DELETE to confirm account deletion.")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Cancel", Exact = true }).ClickAsync();
        await AssertSettingsAsync(member.DisplayName);
        Assert.That((await Page.GotoAsync($"/members/{member.Id}"))?.Status, Is.EqualTo(200));

        await Page.GotoAsync("/account/delete");
        await Page.Locator("#Confirmation").FillAsync("DELETE");
        await using var db = RealDataDb.CreateContext();
        // Immediate deletion also drains other due work. Fail closed before requesting it.
        var cutoff = DateTime.UtcNow.AddMinutes(5).AddDays(-MemberAccountDeletionPolicy.RetentionDays);
        Assert.That(await db.MemberAccounts.AnyAsync(a => a.DeletionRequestedAt <= cutoff && a.PersonalDataPurgedAt == null),
            Is.False, "Another account is due for purge on the mirror.");
        Assert.That(await db.MemberDeletionBlobs.AnyAsync(), Is.False, "Unrelated blob cleanup is pending.");
        // The purge scans retained contributions on the LAN mirror before returning a receipt.
        await button.ClickAsync(new() { Timeout = 90_000 });
        var complete = Page.GetByRole(AriaRole.Heading, new() { Name = "Account deletion complete" });
        await Expect(complete).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(complete).ToBeVisibleAsync();
        var deleted = await db.MemberAccounts.SingleAsync(a => a.Id == member.Id);
        Assert.That(deleted.PersonalDataPurgedAt, Is.Not.Null);
        Assert.That(deleted.PasswordHash, Is.Null);
        Assert.That(deleted.IsSuspended, Is.True);
        Assert.That((await Page.GotoAsync("/account/deletion-status?receipt=invalid"))?.Status, Is.EqualTo(404));
        Assert.That((await Page.GotoAsync($"/members/{member.Id}"))?.Status, Is.EqualTo(404));
        await AssertSignedOutAsync();
    }

    private async Task LoginAsync(MemberAccount member, bool invalid = false)
    {
        if (!await Page.GetByLabel("Email", new() { Exact = true }).IsVisibleAsync())
        {
            await Page.GetByText("Other ways to sign in", new() { Exact = true }).ClickAsync();
        }
        await Page.GetByLabel("Email", new() { Exact = true }).FillAsync(member.Email);
        await Page.GetByLabel("Password", new() { Exact = true }).FillAsync(invalid ? "incorrect" : password);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
    }

    private async Task AssertSettingsAsync(string name)
    {
        await Page.ReloadAsync();
        Assert.That(new Uri(Page.Url).AbsolutePath, Is.EqualTo("/account/settings"));
        await Expect(Page.GetByRole(AriaRole.Textbox, new() { Name = "Display name" })).ToHaveValueAsync(name);
    }

    private async Task AssertSignedOutAsync()
    {
        await Page.GotoAsync("/account/settings");
        Assert.That(new Uri(Page.Url).AbsolutePath, Is.EqualTo("/account/login"));
        await Expect(Page.Locator("input[name=returnUrl]")).ToHaveValueAsync("/account/settings");
    }
}
