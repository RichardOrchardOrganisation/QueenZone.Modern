using QueenZone.Data;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberExternalLoginTests
{
    [Fact]
    public async Task FindOrCreateFromExternalLoginAsync_CreatesNewAccount_WithoutSilentLegacyLink()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["fan@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var repository = new InMemoryMemberAccountRepository();
        var links = new LegacyAccountLinkService(repository, legacyLookup, new MemberProfileService(repository));
        var service = CreateAuthenticationService(memberAccountRepository: repository, legacyMemberLookupRepository: legacyLookup);

        var account = await SignedInExternalAsync(service, "Google", "google-subject-1", "fan@queenzone.org", "Fan");

        Assert.Null(account.LinkedLegacyUserId);
        var state = await links.GetLegacyLinkStateAsync(account);
        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
    }

    [Fact]
    public async Task FindOrCreateFromExternalLoginAsync_ReturnsSameAccount_OnSecondLoginWithSameProviderKey()
    {
        var service = CreateAuthenticationService();

        var first = await SignedInExternalAsync(service, "Google", "google-subject-1", "fan@queenzone.org", "Fan");
        var second = await SignedInExternalAsync(service, "Google", "google-subject-1", "fan@queenzone.org", "Fan", emailVerified: false);

        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task FindOrCreateFromExternalLoginAsync_DoesNotLinkVerifiedEmail_UntilTheAccountConfirms()
    {
        var repository = new InMemoryMemberAccountRepository();
        var (accounts, counter) = CountingMemberAccountRepository.Create(repository);
        var service = CreateAuthenticationService(memberAccountRepository: accounts);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        var addsBefore = counter.AddExternalLoginCalls;

        var resolution = await service.FindOrCreateFromExternalLoginAsync(
            "Google",
            "google-subject-1",
            "fan@queenzone.org",
            "Fan",
            emailVerified: true);

        Assert.Equal(ExternalLoginStatus.LinkConfirmationRequired, resolution.Status);
        Assert.Equal(registered.Account!.Id, resolution.Account!.Id);
        Assert.Equal(addsBefore, counter.AddExternalLoginCalls);
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "google-subject-1"));
        Assert.Empty(await service.ListExternalProvidersAsync(registered.Account.Id));
    }

    [Fact]
    public async Task FindOrCreateFromExternalLoginAsync_DoesNotCreateOrLink_WhenEmailIsUnverified()
    {
        var repository = new InMemoryMemberAccountRepository();
        var (accounts, counter) = CountingMemberAccountRepository.Create(repository);
        var service = CreateAuthenticationService(memberAccountRepository: accounts);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        var addsBefore = counter.AddExternalLoginCalls;

        var matched = await service.FindOrCreateFromExternalLoginAsync(
            "Google",
            "google-unverified-match",
            "fan@queenzone.org",
            "Fan",
            emailVerified: false);
        var created = await service.FindOrCreateFromExternalLoginAsync(
            "Discord",
            "discord-unverified-new",
            "new-fan@queenzone.org",
            "New Fan",
            emailVerified: false);

        Assert.Equal(ExternalLoginStatus.UnverifiedEmail, matched.Status);
        Assert.Null(matched.Account);
        Assert.Equal(ExternalLoginStatus.UnverifiedEmail, created.Status);
        Assert.Equal(addsBefore, counter.AddExternalLoginCalls);
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "google-unverified-match"));
        Assert.Null(await repository.FindByEmailAsync("new-fan@queenzone.org"));
        Assert.Empty(await service.ListExternalProvidersAsync(registered.Account!.Id));
    }

    [Fact]
    public async Task LinkExternalLoginAsync_LinksOnlyAfterTheMatchingAccountConfirms()
    {
        var repository = new InMemoryMemberAccountRepository();
        var (accounts, counter) = CountingMemberAccountRepository.Create(repository);
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["fan@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var service = CreateAuthenticationService(memberAccountRepository: accounts, legacyMemberLookupRepository: legacyLookup);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        var pending = await service.FindOrCreateFromExternalLoginAsync(
            "Google",
            "google-confirm-1",
            "fan@queenzone.org",
            "Fan",
            emailVerified: true);
        Assert.Equal(ExternalLoginStatus.LinkConfirmationRequired, pending.Status);
        Assert.Equal(0, counter.AddExternalLoginCalls);

        var wrongMember = await service.RegisterAsync("other@queenzone.org", "S3curePass!", "Other");
        var mismatch = await service.LinkExternalLoginAsync(
            wrongMember.Account!.Id,
            "Google",
            "google-confirm-1",
            "fan@queenzone.org");
        Assert.False(mismatch.Succeeded);
        Assert.Equal(ExternalLoginMessages.EmailMismatch, mismatch.Error);
        Assert.Equal(0, counter.AddExternalLoginCalls);

        var linked = await service.LinkExternalLoginAsync(
            registered.Account!.Id,
            "Google",
            "google-confirm-1",
            "fan@queenzone.org");

        Assert.True(linked.Succeeded);
        Assert.Equal(registered.Account.Id, linked.Account!.Id);
        Assert.Equal(1, counter.AddExternalLoginCalls);
        Assert.Equal(123, linked.Account.LinkedLegacyUserId);
        Assert.Equal(["Google"], await service.ListExternalProvidersAsync(registered.Account.Id));
    }

    [Fact]
    public async Task LinkExternalLoginAsync_RejectsUnknownProviderMissingAccountAndTakenSubject()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var owner = await service.RegisterAsync("owner@queenzone.org", "S3curePass!", "Owner");
        await service.LinkExternalLoginAsync(owner.Account!.Id, "Google", "taken-subject", "owner@queenzone.org");
        var other = await service.RegisterAsync("other-taken@queenzone.org", "S3curePass!", "Other");

        var unknown = await service.LinkExternalLoginAsync(other.Account!.Id, "Facebook", "fb-1", "other-taken@queenzone.org");
        var blank = await service.LinkExternalLoginAsync(other.Account.Id, "Google", " ", "other-taken@queenzone.org");
        var missing = await service.LinkExternalLoginAsync(Guid.NewGuid(), "Google", "new-subject", "other-taken@queenzone.org");
        var taken = await service.LinkExternalLoginAsync(other.Account.Id, "Google", "taken-subject", "other-taken@queenzone.org");
        await repository.SuspendAsync(other.Account.Id, "Spamming the board", "admin@queenzone.org", DateTime.UtcNow);
        var suspended = await service.LinkExternalLoginAsync(other.Account.Id, "GitHub", "gh-suspended", "other-taken@queenzone.org");

        Assert.Equal(ExternalLoginMessages.UnknownProvider, unknown.Error);
        Assert.Equal(ExternalLoginMessages.UnverifiedEmail, blank.Error);
        Assert.Equal("Account not found.", missing.Error);
        Assert.Equal(ExternalLoginMessages.AlreadyLinked, taken.Error);
        Assert.Equal(MemberAuthenticationService.SuspendedSignInError, suspended.Error);
        Assert.Equal(["Google"], await service.ListExternalProvidersAsync(owner.Account.Id));
        Assert.Empty(await service.ListExternalProvidersAsync(other.Account.Id));
    }

    [Fact]
    public async Task FindOrCreateFromExternalLoginAsync_DoesNotLinkSuspendedAccount_ByEmail()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        await repository.SuspendAsync(registered.Account!.Id, "Spamming the board", "admin@queenzone.org", DateTime.UtcNow);

        var resolution = await service.FindOrCreateFromExternalLoginAsync(
            "Google",
            "google-suspended-email",
            "fan@queenzone.org",
            "Fan",
            emailVerified: true);

        Assert.Equal(ExternalLoginStatus.Suspended, resolution.Status);
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "google-suspended-email"));
    }

    [Fact]
    public async Task ListExternalProvidersAsync_ReturnsLinkedProviders()
    {
        var service = CreateAuthenticationService();
        var account = await SignedInExternalAsync(
            service, "Google", "google-providers-1", "providers@example.com", "Provider Fan");
        var linked = await service.LinkExternalLoginAsync(
            account.Id, "GitHub", "github-providers-1", "providers@example.com");
        Assert.True(linked.Succeeded);

        var providers = await service.ListExternalProvidersAsync(account.Id);

        Assert.Equal(["GitHub", "Google"], providers);
    }

    [Fact]
    public async Task ListExternalProvidersAsync_ReturnsEmpty_WhenNoneLinked()
    {
        var service = CreateAuthenticationService();
        var registered = await service.RegisterAsync("native@example.com", "S3curePass!", "Native Fan");

        var providers = await service.ListExternalProvidersAsync(registered.Account!.Id);

        Assert.Empty(providers);
    }
}
