using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class MemberRegistrationAndSignInTests
{
    [Fact]
    public async Task RegisterAsync_CreatesAccount_WithoutSilentLegacyLink()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["fan@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var repository = new InMemoryMemberAccountRepository();
        var links = new LegacyAccountLinkService(repository, legacyLookup, new MemberProfileService(repository));
        var service = CreateAuthenticationService(memberAccountRepository: repository, legacyMemberLookupRepository: legacyLookup);

        var result = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "New Fan");

        Assert.True(result.Succeeded);
        Assert.Null(result.Account!.LinkedLegacyUserId);
        Assert.Equal("fan@queenzone.org", result.Account.Email);

        var state = await links.GetLegacyLinkStateAsync(result.Account);
        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
        Assert.Equal(123, state.Match!.UserId);
        Assert.Equal("OldFan", state.Match.Username);
    }

    [Fact]
    public async Task RegisterAsync_LeavesLinkNull_WhenNoLegacyMatch()
    {
        var repository = new InMemoryMemberAccountRepository();
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>());
        var links = new LegacyAccountLinkService(repository, legacyLookup, new MemberProfileService(repository));
        var service = CreateAuthenticationService(memberAccountRepository: repository, legacyMemberLookupRepository: legacyLookup);

        var result = await service.RegisterAsync("nobody@example.com", "S3curePass!", "Nobody");

        Assert.True(result.Succeeded);
        Assert.Null(result.Account!.LinkedLegacyUserId);

        var state = await links.GetLegacyLinkStateAsync(result.Account);
        Assert.Equal(LegacyAccountLinkKind.None, state.Kind);
    }

    [Fact]
    public async Task RegisterAsync_Fails_WhenEmailAlreadyRegistered()
    {
        var service = CreateAuthenticationService();
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var result = await service.RegisterAsync("fan@queenzone.org", "DifferentPass!", "Fan Again");

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task SignInAsync_Succeeds_WithCorrectPassword()
    {
        var service = CreateAuthenticationService();
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var result = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task SignInAsync_Fails_WithWrongPassword()
    {
        var service = CreateAuthenticationService();
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var result = await service.SignInAsync("fan@queenzone.org", "WrongPassword!");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SignInAsync_Fails_WhenAccountDoesNotExist()
    {
        var service = CreateAuthenticationService();

        var result = await service.SignInAsync("ghost@example.com", "whatever");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SignInAsync_Fails_WhenAccountIsSuspended()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        await repository.SuspendAsync(registered.Account!.Id, "Spamming the board", "admin@queenzone.org", DateTime.UtcNow);

        var result = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.False(result.Succeeded);
        Assert.Equal(MemberAuthenticationService.InvalidPasswordSignInError, result.Error);
    }

    [Fact]
    public async Task SignInAsync_UsesTheSameError_ForMissingWrongAndSuspendedAccounts()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        await repository.SuspendAsync(registered.Account!.Id, "Spamming the board", "admin@queenzone.org", DateTime.UtcNow);

        var missing = await service.SignInAsync("ghost@example.com", "whatever");
        var wrong = await service.SignInAsync("fan@queenzone.org", "WrongPassword!");
        var suspended = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.Equal(MemberAuthenticationService.InvalidPasswordSignInError, missing.Error);
        Assert.Equal(missing.Error, wrong.Error);
        Assert.Equal(missing.Error, suspended.Error);
        Assert.DoesNotContain("suspended", suspended.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("attempt", suspended.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SignInAsync_LocksTheAccount_AndSuccessfulSignInClearsTheCounter()
    {
        var repository = new InMemoryMemberAccountRepository();
        var clock = new LockoutClock(new DateTimeOffset(2026, 9, 22, 12, 0, 0, TimeSpan.Zero));
        var service = CreateAuthenticationService(
            memberAccountRepository: repository,
            timeProvider: clock,
            passwordLockout: new PasswordSignInLockoutOptions { MaxFailures = 2, WindowMinutes = 15 });
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        Assert.False((await service.SignInAsync("fan@queenzone.org", "nope-1")).Succeeded);
        Assert.False((await service.SignInAsync("fan@queenzone.org", "nope-2")).Succeeded);
        var locked = await service.SignInAsync("fan@queenzone.org", "S3curePass!");
        Assert.False(locked.Succeeded);
        Assert.Equal(MemberAuthenticationService.InvalidPasswordSignInError, locked.Error);

        var stored = await repository.FindByEmailAsync("fan@queenzone.org");
        Assert.Equal(2, stored!.PasswordFailureCount);

        var cleared = await service.SignInAsync("fan@queenzone.org", "S3curePass!");
        Assert.False(cleared.Succeeded);

        clock.Advance(TimeSpan.FromMinutes(15));
        var afterWindow = await service.SignInAsync("fan@queenzone.org", "nope-3");
        Assert.False(afterWindow.Succeeded);
        var success = await service.SignInAsync("fan@queenzone.org", "S3curePass!");
        Assert.True(success.Succeeded);
        stored = await repository.FindByEmailAsync("fan@queenzone.org");
        Assert.Equal(0, stored!.PasswordFailureCount);
        Assert.Null(stored.PasswordFailureWindowStartedAt);
    }

    [Fact]
    public async Task SignInAsync_RewritesHash_WhenVerificationNeedsRehash()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateAuthenticationService(memberAccountRepository: repository);
        var registered = await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");
        var legacyHasher = new PasswordHasher<MemberAccount>(Options.Create(new PasswordHasherOptions
        {
            IterationCount = 1_000,
        }));
        var legacyHash = legacyHasher.HashPassword(registered.Account!, "S3curePass!");
        registered.Account!.PasswordHash = legacyHash;

        var result = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.True(result.Succeeded);
        var stored = await repository.FindByEmailAsync("fan@queenzone.org");
        Assert.NotEqual(legacyHash, stored!.PasswordHash);
        var current = new PasswordHasher<MemberAccount>();
        Assert.Equal(
            PasswordVerificationResult.Success,
            current.VerifyHashedPassword(stored, stored.PasswordHash!, "S3curePass!"));
    }

    [Fact]
    public async Task SignInAsync_BackfillsLegacyLink_ForExistingUnlinkedAccount()
    {
        var legacyLookup = new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>
        {
            ["fan@queenzone.org"] = new LegacyMemberMatch(123, "OldFan"),
        });
        var service = CreateAuthenticationService(legacyMemberLookupRepository: legacyLookup);
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var signedIn = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.True(signedIn.Succeeded);
        Assert.Equal(123, signedIn.Account!.LinkedLegacyUserId);
    }

    [Fact]
    public async Task SignInAsync_DoesNotBackfill_WhenMultipleFreeLegacyMatches()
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
        var repository = new InMemoryMemberAccountRepository();
        var links = new LegacyAccountLinkService(repository, legacyLookup, new MemberProfileService(repository));
        var service = CreateAuthenticationService(memberAccountRepository: repository, legacyMemberLookupRepository: legacyLookup);
        await service.RegisterAsync("fan@queenzone.org", "S3curePass!", "Fan");

        var signedIn = await service.SignInAsync("fan@queenzone.org", "S3curePass!");

        Assert.True(signedIn.Succeeded);
        Assert.Null(signedIn.Account!.LinkedLegacyUserId);

        var state = await links.GetLegacyLinkStateAsync(signedIn.Account);
        Assert.Equal(LegacyAccountLinkKind.Claimable, state.Kind);
        Assert.True(state.HasMultipleClaimable);
    }
}
