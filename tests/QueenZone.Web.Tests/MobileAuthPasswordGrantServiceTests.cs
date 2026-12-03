using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QueenZone.Data;

using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;
using static QueenZone.Web.Tests.MobileAuthServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MobileAuthPasswordGrantServiceTests
{
    [Fact]
    public async Task ExchangePasswordGrant_IssuesTokens_ForValidCredentials()
    {
        var members = new InMemoryMemberAccountRepository();
        await SeedPasswordAccountAsync(members, "reviewer@example.com", "S3curePass!");
        var service = new Fixture { Accounts = members }.Build();

        var tokens = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "reviewer@example.com",
            "S3curePass!",
            CancellationToken.None);

        Assert.True(tokens.Success);
        Assert.False(string.IsNullOrWhiteSpace(tokens.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RefreshToken));
        Assert.Equal(15 * 60, tokens.ExpiresIn);
        Assert.Equal(StatusCodes.Status200OK, tokens.StatusCode);
    }

    [Fact]
    public async Task ExchangePasswordGrant_RejectsWrongPassword_WithoutAccountEnumeration()
    {
        var members = new InMemoryMemberAccountRepository();
        await SeedPasswordAccountAsync(members, "reviewer@example.com", "S3curePass!");
        var service = new Fixture { Accounts = members }.Build();

        var wrong = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "reviewer@example.com",
            "not-the-password",
            CancellationToken.None);
        var unknown = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "nobody@example.com",
            "S3curePass!",
            CancellationToken.None);

        Assert.False(wrong.Success);
        Assert.False(unknown.Success);
        Assert.Equal("invalid_grant", wrong.Error);
        Assert.Equal("invalid_grant", unknown.Error);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, wrong.ErrorDescription);
        Assert.Equal(unknown.ErrorDescription, wrong.ErrorDescription);
        Assert.DoesNotContain("reviewer@example.com", wrong.ErrorDescription ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("nobody@example.com", unknown.ErrorDescription ?? string.Empty, StringComparison.Ordinal);
        Assert.Null(wrong.AccessToken);
        Assert.Null(unknown.RefreshToken);
    }

    [Fact]
    public async Task ExchangePasswordGrant_RejectsUnknownClientAndMissingFields()
    {
        var members = new InMemoryMemberAccountRepository();
        await SeedPasswordAccountAsync(members, "reviewer@example.com", "S3curePass!");
        var service = new Fixture { Accounts = members }.Build();

        var unknownClient = await service.ExchangePasswordGrantAsync(
            "not-the-mobile-client",
            "reviewer@example.com",
            "S3curePass!",
            CancellationToken.None);
        var missingPassword = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "reviewer@example.com",
            "   ",
            CancellationToken.None);

        Assert.False(unknownClient.Success);
        Assert.False(missingPassword.Success);
        Assert.Equal("invalid_grant", unknownClient.Error);
        Assert.Equal("invalid_grant", missingPassword.Error);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, unknownClient.ErrorDescription);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, missingPassword.ErrorDescription);
    }

    [Fact]
    public async Task ExchangePasswordGrant_RejectsSuspendedAccount()
    {
        var members = new InMemoryMemberAccountRepository();
        var registered = await SeedPasswordAccountAsync(members, "suspended@example.com", "S3curePass!");
        registered.IsSuspended = true;
        var service = new Fixture { Accounts = members }.Build();

        var tokens = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "suspended@example.com",
            "S3curePass!",
            CancellationToken.None);

        Assert.False(tokens.Success);
        Assert.Equal("invalid_grant", tokens.Error);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, tokens.ErrorDescription);
        Assert.DoesNotContain("suspended", tokens.ErrorDescription, StringComparison.OrdinalIgnoreCase);
        Assert.Null(tokens.AccessToken);
    }

    [Fact]
    public async Task ExchangePasswordGrant_SharesTheAccountFailureCounterWithPasswordSignIn()
    {
        var repository = new InMemoryMemberAccountRepository();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 9, 22, 12, 0, 0, TimeSpan.Zero));
        var accounts = new MemberAuthenticationService(
            repository,
            new LegacyAccountLinkService(
                repository,
                new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>()),
                new MemberProfileService(repository)),
            clock,
            Options.Create(new PasswordSignInLockoutOptions { MaxFailures = 2, WindowMinutes = 15 }));
        var registered = await accounts.RegisterAsync("shared-lock@example.com", "S3curePass!", "Shared");
        Assert.True(registered.Succeeded, registered.Error);

        var fromWebsite = await accounts.SignInAsync("shared-lock@example.com", "wrong-password");
        Assert.Equal(MemberAuthenticationService.InvalidPasswordSignInError, fromWebsite.Error);

        var service = new Fixture { Accounts = repository, Clock = clock, Members = accounts }.Build();
        var fromMobile = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "shared-lock@example.com",
            "still-wrong",
            CancellationToken.None);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, fromMobile.ErrorDescription);

        var locked = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "shared-lock@example.com",
            "S3curePass!",
            CancellationToken.None);
        Assert.False(locked.Success);
        Assert.Equal(MobileAuthService.PasswordGrantInvalidDescription, locked.ErrorDescription);

        clock.Advance(TimeSpan.FromMinutes(15));
        var unlocked = await accounts.SignInAsync("shared-lock@example.com", "S3curePass!");
        Assert.True(unlocked.Succeeded);
        Assert.Equal(0, (await repository.FindByEmailAsync("shared-lock@example.com"))!.PasswordFailureCount);
    }

    [Fact]
    public async Task ExchangePasswordGrant_FailsClosed_WhenProductionSigningKeyMissing()
    {
        var result = await new Fixture { EnvironmentName = "Production" }.Build().ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "reviewer@example.com",
            "S3curePass!",
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("temporarily_unavailable", result.Error);
        Assert.Null(result.AccessToken);
    }

    [Fact]
    public async Task ExchangePasswordGrant_RateLimitsRepeatedSignInForSameAccount()
    {
        var members = new InMemoryMemberAccountRepository();
        await SeedPasswordAccountAsync(members, "rate@example.com", "S3curePass!");
        var service = new Fixture { Accounts = members, Limits = new AuthRateLimitingOptions { AccountPermitLimit = 1, AccountWindowMinutes = 60 } }.Build();

        var first = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "rate@example.com",
            "S3curePass!",
            CancellationToken.None);
        var second = await service.ExchangePasswordGrantAsync(
            MobileAuthOptions.DefaultClientId,
            "rate@example.com",
            "S3curePass!",
            CancellationToken.None);

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal("temporarily_unavailable", second.Error);
        Assert.Equal(StatusCodes.Status429TooManyRequests, second.StatusCode);
        Assert.Equal(MobileAuthAccountRateLimiter.ClientMessage, second.ErrorDescription);
        Assert.DoesNotContain("rate@example.com", second.ErrorDescription ?? string.Empty, StringComparison.Ordinal);
    }

    private sealed class Fixture
    {
        internal string EnvironmentName { get; init; } = "Testing";
        internal MobileAuthOptions Options { get; init; } = new();
        internal TimeProvider Clock { get; init; } = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        internal InMemoryMemberAccountRepository Accounts { get; init; } = new();
        internal AuthRateLimitingOptions Limits { get; init; } = new();
        internal MemberAuthenticationService? Members { get; init; }

        internal MobileAuthService Build()
        {
            var members = Members ?? CreateMemberAuthenticationService(Accounts);
            var options = Microsoft.Extensions.Options.Options.Create(Options);
            var processing = new MobileAuthGrantProcessingService(
                new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore()),
                CreateTokenIssuer(Options, Clock, EnvironmentName),
                CreateAccountAccess(members, Clock, Limits, NullLogger<MobileAuthAccountRateLimiter>.Instance),
                null!, // Replay recovery is not used by this flow.
                options, Clock, NullLogger<MobileAuthService>.Instance);
            return new MobileAuthService(null!, members, options, processing);
        }
    }
}
