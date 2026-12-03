using QueenZone.Data;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberLegacyAccountLinkTests
{
    [Fact]
    public async Task ClaimLegacyAccountAsync_LinksAndOptionallyAdoptsDisplayName()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["fan@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");

        var claimed = await fixture.Links.ClaimLegacyAccountAsync(
            registered.Account!.Id,
            legacyUserId: 123,
            adoptLegacyDisplayName: true);

        Assert.True(claimed.Succeeded);
        Assert.Equal(123, claimed.Account!.LinkedLegacyUserId);
        Assert.Equal("OldFan", claimed.Account.DisplayName);

        var state = await fixture.Links.GetLegacyLinkStateAsync(claimed.Account);
        Assert.Equal(LegacyAccountLinkKind.Linked, state.Kind);
        Assert.Equal("OldFan", state.Match!.Username);
    }

    [Fact]
    public async Task ClaimLegacyAccountAsync_Fails_WhenLegacyIdAlreadyTaken()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["first@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
            ["second@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var first = await fixture.Authentication.RegisterAsync("first@queenzone.org", "S3curePass!", "First");
        Assert.True((await fixture.Links.ClaimLegacyAccountAsync(
            first.Account!.Id,
            legacyUserId: 123,
            adoptLegacyDisplayName: false)).Succeeded);

        var second = await fixture.Authentication.RegisterAsync("second@queenzone.org", "S3curePass!", "Second");
        var conflict = await fixture.Links.ClaimLegacyAccountAsync(
            second.Account!.Id,
            legacyUserId: 123,
            adoptLegacyDisplayName: false);

        Assert.False(conflict.Succeeded);
        Assert.Contains("already linked", conflict.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnlinkLegacyAccountAsync_ClearsLink_AndAllowsReclaim()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(
            new Dictionary<string, IReadOnlyList<LegacyMemberMatch>>(StringComparer.OrdinalIgnoreCase)
            {
                ["fan@queenzone.org"] =
                [
                    new LegacyMemberMatch(100, "WrongFan"),
                    new LegacyMemberMatch(200, "RightFan"),
                ],
            });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");
        Assert.True((await fixture.Links.ClaimLegacyAccountAsync(
            registered.Account!.Id,
            legacyUserId: 100,
            adoptLegacyDisplayName: false)).Succeeded);

        var unlinked = await fixture.Links.UnlinkLegacyAccountAsync(registered.Account.Id);

        Assert.True(unlinked.Succeeded);
        Assert.Null(unlinked.Account!.LinkedLegacyUserId);

        var state = await fixture.Links.GetLegacyLinkStateAsync(unlinked.Account);
        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
        Assert.True(state.HasMultipleClaimable);

        var reclaimed = await fixture.Links.ClaimLegacyAccountAsync(
            registered.Account.Id,
            legacyUserId: 200,
            adoptLegacyDisplayName: true);

        Assert.True(reclaimed.Succeeded);
        Assert.Equal(200, reclaimed.Account!.LinkedLegacyUserId);
        Assert.Equal("RightFan", reclaimed.Account.DisplayName);
    }

    [Fact]
    public async Task UnlinkLegacyAccountAsync_IsNoOp_WhenAlreadyUnlinked()
    {
        var fixture = new LegacyLinkFixture();
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var result = await fixture.Links.UnlinkLegacyAccountAsync(registered.Account!.Id);

        Assert.True(result.Succeeded);
        Assert.Null(result.Account!.LinkedLegacyUserId);
    }

    [Fact]
    public async Task UnlinkLegacyAccountAsync_Fails_WhenAccountDoesNotExist()
    {
        var fixture = new LegacyLinkFixture();

        var result = await fixture.Links.UnlinkLegacyAccountAsync(Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal("Account not found.", result.Error);
    }

    [Fact]
    public async Task GetLegacyLinkStateAsync_ReturnsMultipleClaimable_WhenEmailMatchesSeveralFreeAccounts()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(
            new Dictionary<string, IReadOnlyList<LegacyMemberMatch>>(StringComparer.OrdinalIgnoreCase)
            {
                ["fan@queenzone.org"] =
                [
                    new LegacyMemberMatch(200, "BetaFan"),
                    new LegacyMemberMatch(100, "AlphaFan"),
                ],
            });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");

        var state = await fixture.Links.GetLegacyLinkStateAsync(registered.Account!);

        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
        Assert.True(state.HasMultipleClaimable);
        Assert.Null(state.Match);
        Assert.Equal([100, 200], state.ClaimableMatches.Select(m => m.UserId).ToArray());
        Assert.Equal(["AlphaFan", "BetaFan"], state.ClaimableMatches.Select(m => m.Username).ToArray());
    }

    [Fact]
    public async Task ClaimLegacyAccountAsync_ClaimsChosenMatch_WhenMultipleShareEmail()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(
            new Dictionary<string, IReadOnlyList<LegacyMemberMatch>>(StringComparer.OrdinalIgnoreCase)
            {
                ["fan@queenzone.org"] =
                [
                    new LegacyMemberMatch(100, "AlphaFan"),
                    new LegacyMemberMatch(200, "BetaFan"),
                ],
            });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");

        var claimed = await fixture.Links.ClaimLegacyAccountAsync(
            registered.Account!.Id,
            legacyUserId: 200,
            adoptLegacyDisplayName: true);

        Assert.True(claimed.Succeeded);
        Assert.Equal(200, claimed.Account!.LinkedLegacyUserId);
        Assert.Equal("BetaFan", claimed.Account.DisplayName);
    }

    [Fact]
    public async Task ClaimLegacyAccountAsync_Fails_WhenChosenIdDoesNotMatchEmail()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(
            new Dictionary<string, IReadOnlyList<LegacyMemberMatch>>(StringComparer.OrdinalIgnoreCase)
            {
                ["fan@queenzone.org"] = [new LegacyMemberMatch(100, "AlphaFan")],
                ["other@queenzone.org"] = [new LegacyMemberMatch(999, "OtherFan")],
            });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var registered = await fixture.Authentication.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");

        var result = await fixture.Links.ClaimLegacyAccountAsync(
            registered.Account!.Id,
            legacyUserId: 999,
            adoptLegacyDisplayName: false);

        Assert.False(result.Succeeded);
        Assert.Contains("does not match", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Null((await fixture.Authentication.FindByIdAsync(registered.Account.Id))!.LinkedLegacyUserId);
    }

    [Fact]
    public async Task GetLegacyLinkStateAsync_SplitsFreeAndTakenMatches()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(
            new Dictionary<string, IReadOnlyList<LegacyMemberMatch>>(StringComparer.OrdinalIgnoreCase)
            {
                ["shared@queenzone.org"] =
                [
                    new LegacyMemberMatch(100, "FreeFan"),
                    new LegacyMemberMatch(200, "TakenFan"),
                ],
                ["other@queenzone.org"] = [new LegacyMemberMatch(200, "TakenFan")],
            });
        var fixture = new LegacyLinkFixture(legacyLookup);
        var other = await fixture.Authentication.RegisterAsync("other@queenzone.org", "S3curePass!", "Other");
        Assert.True((await fixture.Links.ClaimLegacyAccountAsync(
            other.Account!.Id,
            legacyUserId: 200,
            adoptLegacyDisplayName: false)).Succeeded);

        var shared = await fixture.Authentication.RegisterAsync("shared@queenzone.org", "S3curePass!", "Shared");
        var state = await fixture.Links.GetLegacyLinkStateAsync(shared.Account!);

        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
        Assert.False(state.HasMultipleClaimable);
        Assert.Single(state.ClaimableMatches);
        Assert.Equal(100, state.ClaimableMatches[0].UserId);
        Assert.Single(state.UnavailableMatches);
        Assert.Equal(200, state.UnavailableMatches[0].UserId);
    }

    private sealed class LegacyLinkFixture
    {
        public LegacyLinkFixture(ILegacyMemberLookupRepository? legacyLookup = null)
        {
            var repository = new InMemoryMemberAccountRepository();
            var lookup = legacyLookup ?? new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>());
            Links = new LegacyAccountLinkService(repository, lookup, new MemberProfileService(repository));
            Authentication = CreateAuthenticationService(repository, lookup);
        }

        public LegacyAccountLinkService Links { get; }

        public MemberAuthenticationService Authentication { get; }
    }
}
