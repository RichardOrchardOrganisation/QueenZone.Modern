using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using QueenZone.Data.Entities;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class ProfileSettingsWorkflowTests : MemberMirrorPageTest
{
    [SetUp]
    public void CheckMirror() =>
        E2EConnectionGuard.EnsureSafe(Environment.GetEnvironmentVariable("ConnectionStrings__QueenZoneLegacy"));

    [Test]
    public async Task PublicProfileAndMessagePrivacyPersistAcrossSessions()
    {
        var member = await SeedMemberAsync("settings");
        var password = await SetPasswordAsync(member);
        var settings = await SignInAsync(member, password);
        var name = member.DisplayName + " updated";
        await settings.Locator("#DisplayName").FillAsync(name);
        await SaveAsync(settings, "Save display name", "Display name updated.");
        const string social = "https://x.com/qz_fixture";
        await settings.Locator("#SocialX").FillAsync("@qz_fixture");
        await SaveAsync(settings, "Save social profiles", "Social profiles updated.");
        await settings.Locator("#SocialX").FillAsync("https://example.test/invalid");
        await settings.GetByRole(AriaRole.Button, new() { Name = "Save social profiles" }).ClickAsync();
        await Expect(settings.Locator("[data-valmsg-for=SocialX]")).ToBeVisibleAsync();

        var returning = await SignInAsync(member, password);
        await Expect(returning.Locator("#SocialX")).ToHaveValueAsync(social);
        await Expect(returning.Locator("#DisplayName")).ToHaveValueAsync(name);
        var profile = $"/members/{member.Id}";
        await Page.GotoAsync(profile);
        await Expect(Page.Locator(".qz-member-profile h2")).ToHaveTextAsync(name);
        var links = Page.Locator(".qz-member-profile__socials a");
        await Expect(links).ToHaveCountAsync(1);
        await Expect(links).ToHaveAttributeAsync("href", social);
        await returning.Locator("#SocialX").FillAsync("");
        await SaveAsync(returning, "Save social profiles", "Social profiles updated.");
        await Page.ReloadAsync();
        await Expect(links).ToHaveCountAsync(0);

        var other = await OpenAsAsync(await SeedMemberAsync("sender"));
        var compose = $"/messages/compose?to={member.Id}";
        var link = other.Locator($"a[href='{compose}']");
        await other.GotoAsync(profile);
        await Expect(link).ToBeVisibleAsync();
        await ChangePrivacyAsync(returning, "Nobody");
        await other.ReloadAsync();
        await Expect(link).ToHaveCountAsync(0);
        await other.GotoAsync(compose);
        await Expect(other.Locator("body")).ToContainTextAsync("Unable to send message.");
        await Expect(other.Locator("#Input_Body")).ToHaveCountAsync(0);
        await ChangePrivacyAsync(returning, "Members");
        await other.GotoAsync(profile);
        await link.ClickAsync();
        await Expect(other.Locator("#Input_Body")).ToBeVisibleAsync();
        await Expect(other.Locator("#Input_RecipientMemberId")).ToHaveValueAsync(member.Id.ToString());
    }

    [Test]
    public async Task DeviceOverrideIsLocalAndClearingItRestoresAccountTheme()
    {
        var account = await SeedMemberAsync("theme");
        var password = await SetPasswordAsync(account);
        var first = await SignInAsync(account, password);
        await first.Locator("input[name=ThemePreference][value=Dark]").CheckAsync();
        await SaveAsync(first, "Save appearance", "Appearance updated.");
        await first.Locator("input[name=DeviceTheme][value=Light]").CheckAsync();
        await SaveAsync(first, "Save for this device", "Appearance for this device updated.");
        await first.ReloadAsync();
        await Expect(first.Locator("html")).ToHaveAttributeAsync("data-theme", "light");
        var second = await SignInAsync(account, password);
        await Expect(second.Locator("input[name=ThemePreference][value=Dark]")).ToBeCheckedAsync();
        await Expect(second.Locator("input[name=DeviceTheme][value=Account]")).ToBeCheckedAsync();
        await second.GotoAsync("/forum");
        await Expect(second.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
        await first.Locator("input[name=DeviceTheme][value=Account]").CheckAsync();
        await SaveAsync(first, "Save for this device", "Appearance for this device updated.");
        await first.GotoAsync("/forum");
        await Expect(first.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
    }

    private async Task ChangePrivacyAsync(IPage page, string value)
    {
        var choice = page.Locator($"input[name=MessagePrivacy][value={value}]");
        await choice.CheckAsync();
        await SaveAsync(page, "Save messaging privacy", "Messaging privacy updated.");
        await page.ReloadAsync();
        await Expect(choice).ToBeCheckedAsync();
    }

    private async Task SaveAsync(IPage page, string label, string message)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = label, Exact = true }).ClickAsync();
        await Expect(page.GetByText(message, new() { Exact = true })).ToBeVisibleAsync();
    }

    private static async Task<string> SetPasswordAsync(MemberAccount account)
    {
        var password = Guid.NewGuid().ToString("N") + "!Aa1";
        await using var db = RealDataDb.CreateContext();
        db.MemberAccounts.Attach(account);
        account.PasswordHash = new PasswordHasher<MemberAccount>().HashPassword(account, password);
        await db.SaveChangesAsync();
        return password;
    }

    private async Task<IPage> SignInAsync(MemberAccount account, string password)
    {
        // Keep password entry out of Playwright traces.
        await using var login = await Browser.NewContextAsync(new() { BaseURL = BaseUrl });
        var page = await login.NewPageAsync();
        await page.GotoAsync("/account/login?returnUrl=/account/settings");
        await page.GetByText("Other ways to sign in", new() { Exact = true }).ClickAsync();
        await page.GetByLabel("Email", new() { Exact = true }).FillAsync(account.Email);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(BaseUrl + "/account/settings");
        var context = await CreateExtraContextAsync(new() { BaseURL = BaseUrl, StorageState = await login.StorageStateAsync() });
        var settings = await context.NewPageAsync();
        await settings.GotoAsync("/account/settings");
        return settings;
    }

    protected override async Task CleanupCreatedRowsAsync(IReadOnlyList<string> markers)
    {
        await using var db = RealDataDb.CreateContext();
        var emails = markers.Select(m => m + "@example.test").ToArray();
        var ids = db.MemberAccounts.Where(m => emails.Contains(m.Email)).Select(m => m.Id);
        await db.MemberSocialLinks.Where(s => ids.Contains(s.MemberId)).ExecuteDeleteAsync();
        await base.CleanupCreatedRowsAsync(markers);
    }
}
