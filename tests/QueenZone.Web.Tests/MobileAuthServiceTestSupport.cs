using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Data.Entities;


using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;

namespace QueenZone.Web.Tests;

internal static class MobileAuthServiceTestSupport
{
    internal static MemberAuthenticationService CreateMemberAuthenticationService(InMemoryMemberAccountRepository members) =>
        new(
            members,
            new LegacyAccountLinkService(
                members,
                new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>()),
                new MemberProfileService(members)),
            TimeProvider.System,
            Options.Create(new PasswordSignInLockoutOptions()));

    internal static async Task<MemberAccount> SeedPasswordAccountAsync(
        InMemoryMemberAccountRepository members,
        string email,
        string password)
    {
        var accounts = CreateMemberAuthenticationService(members);
        var registered = await accounts.RegisterAsync(email, password, "Reviewer");
        Assert.True(registered.Succeeded, registered.Error);
        Assert.NotNull(registered.Account);
        return registered.Account;
    }

    internal static MobileAuthTokenIssuer CreateTokenIssuer(
        MobileAuthOptions options, TimeProvider clock, string environmentName) =>
        new(Options.Create(options), Options.Create(new SiteOptions()), new FakeHostEnvironment(environmentName), clock);

    internal static MobileAuthGrantAccountAccess CreateAccountAccess(
        MemberAuthenticationService members,
        TimeProvider clock,
        AuthRateLimitingOptions limits,
        ILogger<MobileAuthAccountRateLimiter> logger) =>
        new(members, new MobileAuthAccountRateLimiter(
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            clock, Options.Create(limits), logger));

    internal sealed class RefreshTokenFixture
    {
        internal string EnvironmentName { get; init; } = "Testing";
        internal MobileAuthOptions Options { get; init; } = new();
        internal TimeProvider Clock { get; init; } = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        internal InMemoryMemberAccountRepository Accounts { get; init; } = new();
        internal AuthRateLimitingOptions Limits { get; init; } = new();
        internal IMobileAuthGrantRepository Grants { get; init; } = new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore());
        internal ILogger<MobileAuthService> ServiceLogger { get; init; } = NullLogger<MobileAuthService>.Instance;

        internal MobileAuthService Build()
        {
            var members = CreateMemberAuthenticationService(Accounts);
            var options = Microsoft.Extensions.Options.Options.Create(Options);
            var processing = new MobileAuthGrantProcessingService(
                Grants,
                CreateTokenIssuer(Options, Clock, EnvironmentName),
                CreateAccountAccess(members, Clock, Limits, NullLogger<MobileAuthAccountRateLimiter>.Instance),
                new MobileAuthReplayRecoveryLimiter(
                    new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
                    Clock, options),
                options, Clock, ServiceLogger);
            return new MobileAuthService(new MobileAuthAuthorizationSessionStore(Clock), members, options, processing);
        }

        internal async Task<(MobileAuthService Service, string RefreshToken)> IssueTokensAsync()
        {
            var pair = MobileAuthPkceTestData.CreatePair();
            var service = Build();
            var started = service.StartAuthorization(
                "code",
                MobileAuthOptions.DefaultClientId,
                MobileAuthPkceTestData.RedirectUri,
                pair.Challenge,
                MobileAuthPkce.MethodS256,
                "csrf-state",
                MemberAuthenticationSchemes.Google);
            var completed = await service.CompleteExternalLoginAsync(
                started.Session!.RequestId,
                MemberAuthenticationSchemes.Google,
                "refresh-subject-1",
                "refresh@example.com",
                "Refresh Fan",
                true,
                CancellationToken.None);
            var tokens = await service.ExchangeAuthorizationCodeAsync(
                "authorization_code",
                MobileAuthOptions.DefaultClientId,
                MobileAuthPkceTestData.RedirectUri,
                completed.Code,
                pair.Verifier,
                CancellationToken.None);
            Assert.True(tokens.Success);
            return (service, tokens.RefreshToken!);
        }

    }
}
