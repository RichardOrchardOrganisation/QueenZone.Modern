using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;
using static QueenZone.Web.Tests.MobileAuthServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MobileAuthorizationStartTests
{
    [Fact]
    public void StartAuthorization_RejectsUnknownRedirectWithoutRedirecting()
    {
        var result = new Fixture().Build().StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            "https://evil.example/callback",
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            MobileAuthPkce.MethodS256,
            "state-1",
            MemberAuthenticationSchemes.Google);

        Assert.False(result.Success);
        Assert.False(result.RedirectSafe);
        Assert.Equal("invalid_request", result.Error);
    }

    [Theory]
    [InlineData("token")]
    [InlineData(null)]
    public void StartAuthorization_RequiresCodeResponseType(string? responseType)
    {
        var result = new Fixture().Build().StartAuthorization(
            responseType,
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            MobileAuthPkce.MethodS256,
            "state-1",
            MemberAuthenticationSchemes.Google);

        Assert.False(result.Success);
        Assert.Equal("invalid_request", result.Error);
    }

    [Theory]
    [InlineData("Facebook")]
    [InlineData("")]
    [InlineData(null)]
    public void StartAuthorization_RejectsUnknownProvider(string? provider)
    {
        var result = new Fixture().Build().StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            MobileAuthPkce.MethodS256,
            "state-1",
            provider);

        Assert.False(result.Success);
        Assert.Equal("invalid_request", result.Error);
        Assert.True(result.RedirectSafe);
    }

    [Fact]
    public void StartAuthorization_RejectsPlainCodeChallengeMethod()
    {
        var result = new Fixture().Build().StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            "plain",
            "state-1",
            MemberAuthenticationSchemes.Google);

        Assert.False(result.Success);
        Assert.Equal("invalid_request", result.Error);
    }

    [Fact]
    public void StartAuthorization_StoresPkceSession()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var result = new Fixture().Build().StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            "google");

        Assert.True(result.Success);
        Assert.NotNull(result.Session);
        Assert.Equal(MemberAuthenticationSchemes.Google, result.Session.Provider);
        Assert.Equal(pair.Challenge, result.Session.CodeChallenge);
        Assert.Equal("csrf-state", result.Session.State);
    }

    [Fact]
    public void StartAuthorization_FailsClosed_WhenProductionSigningKeyMissing()
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var result = new Fixture { EnvironmentName = "Production" }.Build().StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            pair.Challenge,
            MobileAuthPkce.MethodS256,
            "state-1",
            MemberAuthenticationSchemes.Google);

        Assert.False(result.Success);
        Assert.Equal("temporarily_unavailable", result.Error);
        Assert.Null(result.Session);
    }

    private sealed class Fixture
    {
        internal string EnvironmentName { get; init; } = "Testing";
        internal MobileAuthOptions Options { get; init; } = new();
        internal TimeProvider Clock { get; init; } = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));

        internal MobileAuthService Build()
        {
            // StartAuthorization only uses sessions, options and CanIssueTokens.
            // Unused concrete dependencies deliberately stay absent: accidental use fails the test.
            var processing = new MobileAuthGrantProcessingService(
                null!, CreateTokenIssuer(Options, Clock, EnvironmentName), null!, null!,
                Microsoft.Extensions.Options.Options.Create(Options), Clock, NullLogger<MobileAuthService>.Instance);
            return new MobileAuthService(new MobileAuthAuthorizationSessionStore(Clock), null!,
                Microsoft.Extensions.Options.Options.Create(Options), processing);
        }
    }
}
