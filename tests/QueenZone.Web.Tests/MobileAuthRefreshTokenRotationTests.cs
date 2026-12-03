using Microsoft.Extensions.Logging;
using QueenZone.Data;

using static QueenZone.Web.Tests.MobileAuthServiceTestDoubles;

using Fixture = QueenZone.Web.Tests.MobileAuthServiceTestSupport.RefreshTokenFixture;

namespace QueenZone.Web.Tests;

public sealed class MobileAuthRefreshTokenRotationTests
{
    [Fact]
    public async Task ExchangeRefreshToken_RotatesAndRejectsReuseOnceTheChainHasMovedOn()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var issued = await new Fixture { Clock = time }.IssueTokensAsync();

        var refreshed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.True(refreshed.Success);
        Assert.False(string.IsNullOrWhiteSpace(refreshed.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshed.RefreshToken));
        Assert.NotEqual(issued.RefreshToken, refreshed.RefreshToken);
        Assert.DoesNotContain(issued.RefreshToken!, refreshed.ErrorDescription ?? string.Empty);

        // Past the reuse grace window, and after someone used the successor, a
        // replay of the rotated-away token is theft, not a lost rotation response.
        await RotateAsync(issued.Service, refreshed.RefreshToken);
        time.Advance(TimeSpan.FromSeconds(301));
        var reused = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(reused.Success);
        Assert.Equal("invalid_grant", reused.Error);
        Assert.Null(reused.RefreshToken);
        Assert.DoesNotContain(issued.RefreshToken!, reused.ErrorDescription ?? string.Empty);
        Assert.DoesNotContain(issued.RefreshToken!, reused.Error ?? string.Empty);
    }

    [Fact]
    public async Task ExchangeRefreshToken_LogsReuseBeforeRevokingEveryGrant()
    {
        // Reuse revokes every grant the member holds, signing them out on every
        // device. Past the grace window, a client that lost a rotation response
        // looks identical to a stolen token from here, so the decision has to be
        // traceable.
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var log = new RecordingServiceLogger();
        var issued = await new Fixture { ServiceLogger = log, Clock = time }.IssueTokensAsync();
        var successor = await RotateAsync(issued.Service, issued.RefreshToken);
        await RotateAsync(issued.Service, successor);

        time.Advance(TimeSpan.FromSeconds(301));
        var reused = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(reused.Success);
        var warning = Assert.Single(
            log.Entries,
            entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("reuse detected", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("revoking all grants", warning.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(issued.RefreshToken!, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExchangeRefreshToken_WithinGraceWindow_RecoversALostRotationResponseInsteadOfRevokingEverything()
    {
        // The client rotated once but never saw the response (killed mid launch,
        // dropped connection, ...) and retries with the same, now-rotated-away
        // refresh token a moment later. That must not sign the member out.
        var log = new RecordingServiceLogger();
        var issued = await new Fixture { ServiceLogger = log }.IssueTokensAsync();
        var firstRotation = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        Assert.True(firstRotation.Success);

        var retried = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.True(retried.Success);
        Assert.False(string.IsNullOrWhiteSpace(retried.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(retried.RefreshToken));
        Assert.NotEqual(firstRotation.RefreshToken, retried.RefreshToken);
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains("reuse detected", StringComparison.OrdinalIgnoreCase));

        // The recovered pair is fully usable going forward.
        var next = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            retried.RefreshToken,
            CancellationToken.None);
        Assert.True(next.Success);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AtGraceBoundary_StillRecoversInsteadOfRevoking()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var issued = await new Fixture { Clock = time }.IssueTokensAsync();
        var firstRotation = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        Assert.True(firstRotation.Success);

        time.Advance(TimeSpan.FromSeconds(300));
        var retried = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.True(retried.Success);
        Assert.False(string.IsNullOrWhiteSpace(retried.RefreshToken));
        Assert.NotEqual(firstRotation.RefreshToken, retried.RefreshToken);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AfterGraceWindow_TwoHopReplayRevokesEveryGrantTheMemberHolds()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var accounts = new InMemoryMemberAccountRepository();
        var grants = new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore());
        var first = await new Fixture { Accounts = accounts, Grants = grants, Clock = time }.IssueTokensAsync();
        var second = await new Fixture { Accounts = accounts, Grants = grants, Clock = time }.IssueTokensAsync();
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);

        var successor = await RotateAsync(first.Service, first.RefreshToken);
        var current = await RotateAsync(first.Service, successor);

        time.Advance(TimeSpan.FromSeconds(301));
        var reused = await first.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            first.RefreshToken,
            CancellationToken.None);

        Assert.False(reused.Success);
        Assert.Equal("invalid_grant", reused.Error);

        var sibling = await second.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            second.RefreshToken,
            CancellationToken.None);
        Assert.False(sibling.Success);
        Assert.Equal("invalid_grant", sibling.Error);

        var chainTip = await first.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            current,
            CancellationToken.None);
        Assert.False(chainTip.Success);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AfterGraceWindow_RotatesAnUnusedSuccessorInsteadOfRevoking()
    {
        // The client refreshed, then iOS suspended it (or the connection dropped)
        // before the response landed. Days later it retries the old token. Nobody
        // has used the successor, so this is a lost response, not theft.
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var log = new RecordingServiceLogger();
        var issued = await new Fixture { ServiceLogger = log, Clock = time }.IssueTokensAsync();
        var lostSuccessor = await RotateAsync(issued.Service, issued.RefreshToken);

        time.Advance(TimeSpan.FromDays(8));
        var retried = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.True(retried.Success);
        Assert.False(string.IsNullOrWhiteSpace(retried.AccessToken));
        Assert.NotEqual(lostSuccessor, retried.RefreshToken);
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains("reuse detected", StringComparison.OrdinalIgnoreCase));
        var recovery = Assert.Single(
            log.Entries,
            entry =>
                entry.Level == LogLevel.Information
                && entry.Message.Contains("successor was never used", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(((long)TimeSpan.FromDays(8).TotalSeconds).ToString(), recovery.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(issued.RefreshToken!, recovery.Message, StringComparison.Ordinal);

        // The recovered pair works going forward.
        await RotateAsync(issued.Service, retried.RefreshToken);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AfterGraceWindow_RevokesWhenTheUnusedSuccessorExpired()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var issued = await new Fixture { Clock = time }.IssueTokensAsync();
        await RotateAsync(issued.Service, issued.RefreshToken);

        time.Advance(TimeSpan.FromDays(31));
        var replayed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(replayed.Success);
        Assert.Equal("invalid_grant", replayed.Error);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AfterGraceWindow_RevokesWhenTheSuccessorBelongsToAnotherClient()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var store = new SharedMobileAuthGrantStore();
        var issued = await new Fixture { Grants = new InMemoryMobileAuthGrantRepository(store), Clock = time }.IssueTokensAsync();
        var successor = await RotateAsync(issued.Service, issued.RefreshToken);
        lock (store.Gate)
        {
            store.RefreshTokens
                .Single(token => token.TokenHash == MobileAuthPkce.Sha256Hex(successor))
                .ClientId = "another-client";
        }

        time.Advance(TimeSpan.FromSeconds(301));
        var replayed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(replayed.Success);
        Assert.Equal("invalid_grant", replayed.Error);
    }

    [Fact]
    public async Task ExchangeRefreshToken_AfterGraceWindow_RevokesWhenUnusedSuccessorRecoveryIsOff()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var issued = await new Fixture { Clock = time, Options = new MobileAuthOptions { RefreshTokenUnusedSuccessorRecovery = false } }.IssueTokensAsync();
        var successor = await RotateAsync(issued.Service, issued.RefreshToken);

        time.Advance(TimeSpan.FromSeconds(301));
        var replayed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(replayed.Success);
        Assert.Equal("invalid_grant", replayed.Error);
        var afterRevokeAll = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            successor,
            CancellationToken.None);
        Assert.False(afterRevokeAll.Success);
    }

    [Fact]
    public async Task ExchangeRefreshToken_SwapBackPastTheDailyRecoveryLimit_RevokesEveryGrant()
    {
        // A thief replays T and gets S; the real client replays S' later, and so
        // on. Each step alone looks like a lost response, so the run is capped.
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));
        var log = new RecordingServiceLogger();
        var issued = await new Fixture { ServiceLogger = log, Clock = time, Options = new MobileAuthOptions { RefreshTokenUnusedSuccessorRecoveryDailyLimit = 2 } }.IssueTokensAsync();
        var held = issued.RefreshToken;
        var successor = await RotateAsync(issued.Service, held);

        for (var recovery = 0; recovery < 2; recovery++)
        {
            time.Advance(TimeSpan.FromSeconds(301));
            var swapped = await RotateAsync(issued.Service, held);
            held = successor;
            successor = swapped;
        }

        time.Advance(TimeSpan.FromSeconds(301));
        var overLimit = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            held,
            CancellationToken.None);

        Assert.False(overLimit.Success);
        Assert.Equal("invalid_grant", overLimit.Error);
        Assert.Contains(
            log.Entries,
            entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("recovery limit", StringComparison.OrdinalIgnoreCase));
        var afterRevokeAll = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            successor,
            CancellationToken.None);
        Assert.False(afterRevokeAll.Success);
    }

    [Fact]
    public async Task ExchangeRefreshToken_RaceLoser_RecoversOntoTheWinnersGrant()
    {
        var log = new RecordingServiceLogger();
        var grants = new RotationRaceLoserGrantRepository(
            new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore()));
        var issued = await new Fixture { ServiceLogger = log, Grants = grants }.IssueTokensAsync();

        grants.WinnerRefreshToken = "concurrent-winner-refresh-token";
        var loser = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.True(loser.Success);
        Assert.NotEqual("concurrent-winner-refresh-token", loser.RefreshToken);
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains("reuse detected", StringComparison.OrdinalIgnoreCase));
        await RotateAsync(issued.Service, loser.RefreshToken);
    }

    [Fact]
    public async Task ExchangeRefreshToken_WithinGraceWindow_StillRevokesEverythingWhenTheChainDeadEnds()
    {
        // The rotated-away token is replayed, but whatever replaced it was itself
        // revoked outside any grace window (e.g. the member signed out in the
        // meantime) — there is no live grant to recover, so this still reads as
        // theft.
        var log = new RecordingServiceLogger();
        var issued = await new Fixture { ServiceLogger = log }.IssueTokensAsync();
        var firstRotation = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        Assert.True(firstRotation.Success);

        await issued.Service.RevokeRefreshTokenAsync(firstRotation.RefreshToken, CancellationToken.None);

        var replayed = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        Assert.False(replayed.Success);
        Assert.Equal("invalid_grant", replayed.Error);
        Assert.Contains(
            log.Entries,
            entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("reuse detected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExchangeRefreshToken_TellsTheLoserOfARotationRaceToRetry()
    {
        var log = new RecordingServiceLogger();
        var grants = new RotationRaceLoserGrantRepository(
            new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore()));
        var issued = await new Fixture { ServiceLogger = log, Grants = grants }.IssueTokensAsync();

        grants.LoseNextRotation = true;
        var lost = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);

        // Not invalid_grant: the client reads that as a dead grant and signs out.
        Assert.False(lost.Success);
        Assert.Equal("temporarily_unavailable", lost.Error);
        Assert.Null(lost.RefreshToken);
        var warning = Assert.Single(
            log.Entries,
            entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("rotation race", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(issued.RefreshToken!, warning.Message, StringComparison.Ordinal);

        // The race loser must not take the whole account down with it: the grant
        // is still there for the winner, so a later refresh still works.
        var recovered = await issued.Service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            issued.RefreshToken,
            CancellationToken.None);
        Assert.True(recovered.Success);
    }

    /// <summary>Refreshes and asserts success, returning the new refresh token.</summary>
    private static async Task<string> RotateAsync(MobileAuthService service, string? refreshToken)
    {
        var rotated = await service.ExchangeRefreshTokenAsync(
            MobileAuthOptions.DefaultClientId,
            refreshToken,
            CancellationToken.None);
        Assert.True(rotated.Success, rotated.Error);
        return rotated.RefreshToken!;
    }
}
