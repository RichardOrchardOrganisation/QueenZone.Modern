using Microsoft.AspNetCore.Http;
using QueenZone.Data;

using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;

using Fixture = QueenZone.Web.Tests.MobileAuthServiceTestSupport.RefreshTokenFixture;

namespace QueenZone.Web.Tests;

public sealed class MobileAuthRefreshTokenRejectionTests
{
    [Fact]
    public async Task ExchangeRefreshToken_LogsAnUnknownGrantWithoutEchoingTheToken()
    {
        // The common cause is a grant issued by another environment: TestFlight
        // ships staging and production under one bundle id.
        var log = new RecordingServiceLogger();
        var service = new Fixture { ServiceLogger = log }.Build();

        var result = await service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            "grant-from-another-origin",
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("invalid_grant", result.Error);
        Assert.Equal("The refresh token grant is invalid.", result.ErrorDescription);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        var entry = Assert.Single(
            log.Entries,
            e => e.Message.Contains("no grant matches", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("grant-from-another-origin", entry.Message, StringComparison.Ordinal);
        Assert.Contains(MobileAuthOptions.DefaultClientId, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExchangeRefreshToken_UnknownGrant_LogsConfiguredClientIdNotRequestParameter()
    {
        var log = new RecordingServiceLogger();
        const string configuredClientId = "configured-mobile-client";
        var service = new Fixture { ServiceLogger = log, Options = new MobileAuthOptions { ClientId = configuredClientId } }.Build();

        var result = await service.ExchangeRefreshTokenAsync(
            configuredClientId,
            "grant-from-another-origin",
            CancellationToken.None);

        Assert.False(result.Success);
        var entry = Assert.Single(
            log.Entries,
            e => e.Message.Contains("no grant matches", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(configuredClientId, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("grant-from-another-origin", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExchangeRefreshToken_RevokesEveryGrantWhenTheAccountIsSuspended()
    {
        var log = new RecordingServiceLogger();
        var accounts = new InMemoryMemberAccountRepository();
        var issued = await new Fixture { ServiceLogger = log, Accounts = accounts }.IssueTokensAsync();

        var account = await accounts.FindByExternalLoginAsync(
            MemberAuthenticationSchemes.Google,
            "refresh-subject-1");
        Assert.NotNull(account);
        account!.IsSuspended = true;

        var result = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("invalid_grant", result.Error);
        Assert.Single(
            log.Entries,
            entry => entry.Message.Contains("missing, suspended, or pending deletion", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExchangeRefreshToken_RejectsRevokedToken()
    {
        var issued = await new Fixture().IssueTokensAsync();
        await issued.Service.RevokeRefreshTokenAsync(issued.RefreshToken, CancellationToken.None);

        var refreshed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(refreshed.Success);
        Assert.Equal("invalid_grant", refreshed.Error);
        Assert.DoesNotContain(issued.RefreshToken!, refreshed.ErrorDescription ?? string.Empty);
    }

    [Fact]
    public async Task ExchangeRefreshToken_RejectsExpiredToken()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var service = new Fixture { Clock = time }.Build();
        var pair = MobileAuthPkceTestData.CreatePair();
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
            "expired-refresh-subject",
            "expired-refresh@example.com",
            "Expired Refresh",
            true,
            CancellationToken.None);
        var issued = await service.ExchangeAuthorizationCodeAsync(
            "authorization_code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            completed.Code,
            pair.Verifier,
            CancellationToken.None);
        Assert.True(issued.Success);

        time.Advance(TimeSpan.FromDays(31));
        var refreshed = await service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(refreshed.Success);
        Assert.Equal("invalid_grant", refreshed.Error);
        Assert.DoesNotContain(issued.RefreshToken!, refreshed.ErrorDescription ?? string.Empty);
    }

    [Fact]
    public async Task RevokeAllRefreshTokensForMember_InvalidatesActiveRefresh()
    {
        var issued = await new Fixture().IssueTokensAsync();
        var session = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        Assert.True(session.Success);

        var memberId = Guid.Parse(
            new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
                .ReadJwtToken(session.AccessToken).Subject);
        await issued.Service.RevokeAllRefreshTokensForMemberAsync(memberId, CancellationToken.None);

        var afterRevoke = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            session.RefreshToken,
            CancellationToken.None);

        Assert.False(afterRevoke.Success);
        Assert.Equal("invalid_grant", afterRevoke.Error);
    }

    [Fact]
    public async Task ExchangeRefreshToken_FailsClosed_WhenProductionSigningKeyMissing()
    {
        var result = await new Fixture { EnvironmentName = "Production" }.Build().ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            "unused-refresh-token",
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("temporarily_unavailable", result.Error);
        Assert.Equal("Mobile auth is not configured.", result.ErrorDescription);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        Assert.Null(result.RefreshToken);
    }

    [Fact]
    public async Task ExchangeRefreshToken_RateLimitsWithoutConsumingRefreshToken()
    {
        var tight = new AuthRateLimitingOptions { AccountPermitLimit = 1, AccountWindowMinutes = 60 };
        var issued = await new Fixture { Limits = tight }.IssueTokensAsync();
        var first = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        var retry = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(first.Success);
        Assert.Equal(StatusCodes.Status429TooManyRequests, first.StatusCode);
        Assert.Equal("temporarily_unavailable", first.Error);
        Assert.DoesNotContain(issued.RefreshToken, first.ErrorDescription ?? string.Empty);
        Assert.False(retry.Success);
        Assert.Equal(StatusCodes.Status429TooManyRequests, retry.StatusCode);
        Assert.DoesNotContain(issued.RefreshToken, retry.ErrorDescription ?? string.Empty);
    }
}
