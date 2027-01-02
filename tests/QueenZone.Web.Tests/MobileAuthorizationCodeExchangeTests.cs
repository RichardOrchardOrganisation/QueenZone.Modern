using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QueenZone.Data;

using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;
using static QueenZone.Web.Tests.MobileAuthServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MobileAuthorizationCodeExchangeTests
{
    [Fact]
    public async Task ExchangeAuthorizationCode_IssuesTokens_AndRejectsReuse()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var service = new Fixture().Build();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.GitHub);
        var completed = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.GitHub,
            "gh-subject-1",
            "fan@example.com",
            "Fan",
            true,
            CancellationToken.None);

        Assert.True(completed.Success);
        Assert.False(string.IsNullOrWhiteSpace(completed.Code));

        var tokens = await service.ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            completed.Code,
            pair.Verifier,
            CancellationToken.None);

        Assert.True(tokens.Success);
        Assert.False(string.IsNullOrWhiteSpace(tokens.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RefreshToken));
        Assert.Equal(15 * 60, tokens.ExpiresIn);

        var reused = await service.ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            completed.Code,
            pair.Verifier,
            CancellationToken.None);

        Assert.False(reused.Success);
        Assert.Equal("invalid_grant", reused.Error);
        Assert.Equal("The authorization code grant is invalid.", reused.ErrorDescription);
        Assert.Null(reused.RefreshToken);
    }

    [Fact]
    public async Task ExchangeAuthorizationCode_RejectsWrongVerifier()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var other = MobileAuthPkceTestData.CreatePair();
        var service = new Fixture().Build();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Microsoft);
        var completed = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Microsoft,
            "ms-subject-1",
            "msfan@example.com",
            "MS Fan",
            true,
            CancellationToken.None);

        var tokens = await service.ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            completed.Code,
            other.Verifier,
            CancellationToken.None);

        Assert.False(tokens.Success);
        Assert.Equal("invalid_grant", tokens.Error);
    }

    [Fact]
    public async Task CompleteExternalLogin_RejectsSuspendedAccount()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var members = new InMemoryMemberAccountRepository();
        var service = new Fixture { Accounts = members }.Build();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Google);
        var first = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "suspended-subject",
            "suspended@example.com",
            "Suspended",
            true,
            CancellationToken.None);
        Assert.True(first.Success);

        var account = await members.FindByExternalLoginAsync(MemberAuthenticationSchemes.Google, "suspended-subject");
        Assert.NotNull(account);
        account!.IsSuspended = true;

        var secondStart = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state-2",
            MemberAuthenticationSchemes.Google);
        var completed = await service.CompleteExternalLoginAsync(
            secondStart.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "suspended-subject",
            "suspended@example.com",
            "Suspended",
            true,
            CancellationToken.None);

        Assert.False(completed.Success);
        Assert.Equal("access_denied", completed.Error);
        Assert.Equal("account_suspended", completed.ErrorDescription);
    }

    [Fact]
    public async Task CompleteExternalLogin_DoesNotIssueCode_WhenVerifiedEmailNeedsConfirmation()
    {
        var members = new InMemoryMemberAccountRepository();
        var account = await SeedPasswordAccountAsync(members, "confirm-mobile@example.com", "S3curePass!");
        var service = new Fixture { Accounts = members }.Build();
        var pair = MobileAuthPkceTestData.CreatePair();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Google);

        var pending = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "google-mobile-confirm",
            "confirm-mobile@example.com",
            "Confirm Fan",
            emailVerified: true,
            CancellationToken.None);

        Assert.True(pending.RequiresConfirmation);
        Assert.False(pending.Success);
        Assert.Null(pending.Code);
        Assert.Null(await members.FindByExternalLoginAsync(MemberAuthenticationSchemes.Google, "google-mobile-confirm"));

        var linker = CreateMemberAuthenticationService(members);
        var linked = await linker.LinkExternalLoginAsync(
            account.Id,
            MemberAuthenticationSchemes.Google,
            "google-mobile-confirm",
            "confirm-mobile@example.com");
        Assert.True(linked.Succeeded);

        var completed = await service.CompleteConfirmedLoginAsync(
            started.Session.RequestId,
            linked.Account!,
            CancellationToken.None);
        Assert.True(completed.Success);
        Assert.False(string.IsNullOrWhiteSpace(completed.Code));

        var tokens = await service.ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            completed.Code,
            pair.Verifier,
            CancellationToken.None);
        Assert.True(tokens.Success);
    }

    [Fact]
    public async Task CompleteExternalLogin_RejectsUnverifiedEmail_WithoutCreatingAnAccount()
    {
        var members = new InMemoryMemberAccountRepository();
        var service = new Fixture { Accounts = members }.Build();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            MobileAuthPkceTestData.CreatePair().Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Google);

        var completed = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "google-mobile-unverified",
            "unverified-mobile@example.com",
            "Unverified",
            emailVerified: false,
            CancellationToken.None);

        Assert.False(completed.Success);
        Assert.False(completed.RequiresConfirmation);
        Assert.Equal(ExternalLoginMessages.UnverifiedEmail, completed.ErrorDescription);
        Assert.Null(await members.FindByEmailAsync("unverified-mobile@example.com"));
        Assert.Null(await members.FindByExternalLoginAsync(MemberAuthenticationSchemes.Google, "google-mobile-unverified"));
    }

    [Fact]
    public async Task CompleteExternalLogin_RejectsMissingRequest()
    {
        var completed = await new Fixture().Build().CompleteExternalLoginAsync(
            null,
            MemberAuthenticationSchemes.Google,
            "subject",
            "fan@example.com",
            "Fan",
            true,
            CancellationToken.None);

        Assert.False(completed.Success);
        Assert.Equal("invalid_request", completed.Error);
        Assert.Null(completed.RedirectUri);
    }

    [Fact]
    public async Task ExchangeAuthorizationCode_RejectsUnsupportedGrantType()
    {
        var result = await new Fixture().Build().ExchangeAuthorizationCodeAsync(
            "password",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            "code",
            "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk",
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("unsupported_grant_type", result.Error);
    }

    [Fact]
    public async Task CompleteExternalLogin_RejectsProviderMismatch()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var service = new Fixture().Build();
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Discord);

        var completed = await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "discord-subject-1",
            "mix@example.com",
            "Mix",
            true,
            CancellationToken.None);

        Assert.False(completed.Success);
        Assert.Equal("access_denied", completed.Error);
        Assert.Null(completed.Code);
    }

    [Fact]
    public async Task ExchangeAuthorizationCode_FailsClosed_WhenProductionSigningKeyMissing()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var result = await new Fixture { EnvironmentName = "Production" }.Build().ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            "unused-code",
            pair.Verifier,
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("temporarily_unavailable", result.Error);
        Assert.Null(result.AccessToken);
    }

    [Fact]
    public async Task CompleteExternalLogin_RateLimitsRepeatedSignInForSameAccount()
    {
        var logger = new RecordingAuthLogger();
        var service = new Fixture { Limits = new AuthRateLimitingOptions { AccountPermitLimit = 1, AccountWindowMinutes = 60 }, Logger = logger }.Build();
        var first = await CompleteGoogleSignInAsync(service, "rate-subject", "rate@example.com");
        var secondStart = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            MobileAuthPkceTestData.CreatePair().Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state-2",
            MemberAuthenticationSchemes.Google);
        var second = await service.CompleteExternalLoginAsync(
            secondStart.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            "rate-subject",
            "rate@example.com",
            "Rate Fan",
            true,
            CancellationToken.None);

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal("temporarily_unavailable", second.Error);
        Assert.Equal(MobileAuthAccountRateLimiter.ClientMessage, second.ErrorDescription);
        Assert.Contains(logger.Messages, message => message.Contains("account partition", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("rate@example.com", StringComparison.Ordinal));
        Assert.All(logger.Messages, message => Assert.DoesNotContain("token", message, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<MobileAuthCallbackResult> CompleteGoogleSignInAsync(
        MobileAuthService service,
        string subject,
        string email)
    {
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            MobileAuthPkceTestData.CreatePair().Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Google);
        return await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            MemberAuthenticationSchemes.Google,
            subject,
            email,
            "Rate Fan",
            true,
            CancellationToken.None);
    }

    private sealed class Fixture
    {
        internal string EnvironmentName { get; init; } = "Testing";
        internal MobileAuthOptions Options { get; init; } = new();
        internal TimeProvider Clock { get; init; } = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        internal InMemoryMemberAccountRepository Accounts { get; init; } = new();
        internal AuthRateLimitingOptions Limits { get; init; } = new();
        internal ILogger<MobileAuthAccountRateLimiter> Logger { get; init; } = NullLogger<MobileAuthAccountRateLimiter>.Instance;

        internal MobileAuthService Build()
        {
            var members = CreateMemberAuthenticationService(Accounts);
            var options = Microsoft.Extensions.Options.Options.Create(Options);
            var processing = new MobileAuthGrantProcessingService(
                new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore()),
                CreateTokenIssuer(Options, Clock, EnvironmentName),
                CreateAccountAccess(members, Clock, Limits, Logger),
                null!, // Replay recovery is not used by this flow.
                options, Clock, NullLogger<MobileAuthService>.Instance);
            return new MobileAuthService(new MobileAuthAuthorizationSessionStore(Clock), members, options, processing);
        }
    }
}
