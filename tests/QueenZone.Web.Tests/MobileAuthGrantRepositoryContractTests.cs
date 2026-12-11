using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

/// <summary>
/// One contract for both <see cref="IMobileAuthGrantRepository"/> implementations, so the
/// in-memory store used by sample-data hosts cannot drift from the EF store production uses.
/// </summary>
public abstract class MobileAuthGrantRepositoryContractTests
{
    protected static readonly DateTime Now = new(2026, 8, 19, 12, 0, 0, DateTimeKind.Utc);

    protected abstract IMobileAuthGrantRepository Repository { get; }

    protected abstract Task<Guid> SeedMemberAsync();

    [Fact]
    public async Task RedeemAuthorizationCode_IsSingleUse()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreAuthorizationCodeAsync(CreateCode("hash-1", memberId, Now.AddMinutes(5)));

        var first = await Repository.RedeemAuthorizationCodeAsync("hash-1", Now);
        var second = await Repository.RedeemAuthorizationCodeAsync("hash-1", Now);

        Assert.NotNull(first);
        Assert.Equal(memberId, first.MemberAccountId);
        Assert.Equal(Now, first.RedeemedAt);
        Assert.Null(second);
    }

    [Fact]
    public async Task RedeemAuthorizationCode_RejectsExpiredAndUnknown()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreAuthorizationCodeAsync(CreateCode("hash-expired", memberId, Now.AddMinutes(5)));

        Assert.Null(await Repository.RedeemAuthorizationCodeAsync("hash-expired", Now.AddMinutes(6)));
        Assert.Null(await Repository.RedeemAuthorizationCodeAsync("missing", Now));
    }

    [Fact]
    public async Task StoreRefreshToken_ThenFind_ReturnsUnrevokedGrant()
    {
        var memberId = await SeedMemberAsync();

        await Repository.StoreRefreshTokenAsync(CreateRefresh("refresh-hash", memberId, Now));

        var stored = await Repository.FindRefreshTokenByHashAsync("refresh-hash");
        Assert.Equal(memberId, stored!.MemberAccountId);
        Assert.Null(stored.RevokedAt);
        Assert.Null(await Repository.FindRefreshTokenByHashAsync("missing"));
    }

    [Fact]
    public async Task TryRevokeRefreshToken_IsSingleUse()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreRefreshTokenAsync(CreateRefresh("to-revoke", memberId, Now));

        Assert.True(await Repository.TryRevokeRefreshTokenAsync("to-revoke", Now));
        Assert.False(await Repository.TryRevokeRefreshTokenAsync("to-revoke", Now));
        Assert.Equal(Now, (await Repository.FindRefreshTokenByHashAsync("to-revoke"))!.RevokedAt);
    }

    [Fact]
    public async Task RevokeAllRefreshTokensForMember_LeavesOtherMembersAlone()
    {
        var alice = await SeedMemberAsync();
        var bob = await SeedMemberAsync();
        await Repository.StoreRefreshTokenAsync(CreateRefresh("alice-1", alice, Now));
        await Repository.StoreRefreshTokenAsync(CreateRefresh("bob-1", bob, Now));

        Assert.Equal(1, await Repository.RevokeAllRefreshTokensForMemberAsync(alice, Now));
        Assert.NotNull((await Repository.FindRefreshTokenByHashAsync("alice-1"))!.RevokedAt);
        Assert.Null((await Repository.FindRefreshTokenByHashAsync("bob-1"))!.RevokedAt);
    }

    [Fact]
    public async Task TryRotateRefreshToken_RevokesStoresAndLinksOnce()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreRefreshTokenAsync(CreateRefresh("old-hash", memberId, Now));
        var replacement = CreateRefresh("new-hash", memberId, Now);

        Assert.True(await Repository.TryRotateRefreshTokenAsync("old-hash", replacement, Now));
        var old = await Repository.FindRefreshTokenByHashAsync("old-hash");
        Assert.Equal(Now, old!.RevokedAt);
        Assert.Equal("new-hash", old.ReplacedByTokenHash);
        Assert.Null((await Repository.FindRefreshTokenByHashAsync("new-hash"))!.RevokedAt);

        // A replay with the same replacement, a second rotation and an unknown hash all fail
        // without storing or relinking anything.
        Assert.False(await Repository.TryRotateRefreshTokenAsync("old-hash", replacement, Now));
        Assert.False(await Repository.TryRotateRefreshTokenAsync("old-hash", CreateRefresh("another-hash", memberId, Now), Now));
        Assert.False(await Repository.TryRotateRefreshTokenAsync("missing-hash", CreateRefresh("orphan-hash", memberId, Now), Now));
        Assert.Equal("new-hash", (await Repository.FindRefreshTokenByHashAsync("old-hash"))!.ReplacedByTokenHash);
        Assert.Null(await Repository.FindRefreshTokenByHashAsync("another-hash"));
        Assert.Null(await Repository.FindRefreshTokenByHashAsync("orphan-hash"));
    }

    [Fact]
    public async Task TryRotateRefreshToken_RejectsAnExpiredGrant()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreRefreshTokenAsync(CreateRefresh("expired-hash", memberId, Now.AddDays(-31)));

        Assert.False(await Repository.TryRotateRefreshTokenAsync("expired-hash", CreateRefresh("new-hash", memberId, Now), Now));
        Assert.Null(await Repository.FindRefreshTokenByHashAsync("new-hash"));
    }

    [Fact]
    public async Task PurgeExpired_RemovesOnlyGrantsExpiredBeforeTheCutoff()
    {
        var memberId = await SeedMemberAsync();
        await Repository.StoreAuthorizationCodeAsync(CreateCode("old-code", memberId, Now.AddDays(-2)));
        await Repository.StoreAuthorizationCodeAsync(CreateCode("new-code", memberId, Now.AddMinutes(5)));
        await Repository.StoreRefreshTokenAsync(CreateRefresh("old-token", memberId, Now.AddDays(-32)));
        await Repository.StoreRefreshTokenAsync(CreateRefresh("revoked-live-token", memberId, Now));
        await Repository.TryRevokeRefreshTokenAsync("revoked-live-token", Now);

        Assert.Equal(2, await Repository.PurgeExpiredAsync(Now.AddDays(-1)));

        Assert.Null(await Repository.FindRefreshTokenByHashAsync("old-token"));
        Assert.NotNull(await Repository.FindRefreshTokenByHashAsync("revoked-live-token"));
        Assert.NotNull(await Repository.RedeemAuthorizationCodeAsync("new-code", Now));
    }

    protected static MobileAuthRefreshTokenEntity CreateRefresh(string hash, Guid memberId, DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TokenHash = hash,
            MemberAccountId = memberId,
            ClientId = MobileAuthOptions.DefaultClientId,
            CreatedAt = createdAt,
            ExpiresAt = createdAt.AddDays(30),
        };

    private static MobileAuthAuthorizationCodeEntity CreateCode(string hash, Guid memberId, DateTime expiresAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            CodeHash = hash,
            MemberAccountId = memberId,
            ClientId = MobileAuthOptions.DefaultClientId,
            RedirectUri = MobileAuthPkceTestData.RedirectUri,
            CodeChallenge = "challenge",
            CreatedAt = expiresAt.AddMinutes(-5),
            ExpiresAt = expiresAt,
        };
}

public sealed class InMemoryMobileAuthGrantRepositoryContractTests : MobileAuthGrantRepositoryContractTests
{
    private readonly SharedMobileAuthGrantStore store = new();

    public InMemoryMobileAuthGrantRepositoryContractTests()
    {
        Repository = new InMemoryMobileAuthGrantRepository(store);
    }

    protected override IMobileAuthGrantRepository Repository { get; }

    protected override Task<Guid> SeedMemberAsync() => Task.FromResult(Guid.NewGuid());

    [Fact]
    public async Task StoreRefreshToken_KeepsACopyNotTheCallersInstance()
    {
        var token = CreateRefresh("refresh-hash", Guid.NewGuid(), Now);

        await Repository.StoreRefreshTokenAsync(token);

        lock (store.Gate)
        {
            Assert.NotSame(token, Assert.Single(store.RefreshTokens));
        }
    }
}

public sealed class EfMobileAuthGrantRepositoryContractTests : MobileAuthGrantRepositoryContractTests, IAsyncDisposable
{
    private readonly SqliteConnection connection;
    private readonly QueenZoneDbContext dbContext;

    public EfMobileAuthGrantRepositoryContractTests()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection)
            .Options);
        dbContext.Database.EnsureCreated();
        Repository = new EfMobileAuthGrantRepository(dbContext);
    }

    protected override IMobileAuthGrantRepository Repository { get; }

    protected override async Task<Guid> SeedMemberAsync()
    {
        var id = Guid.NewGuid();
        dbContext.MemberAccounts.Add(new MemberAccount
        {
            Id = id,
            Email = $"{id:N}@example.com",
            NormalizedEmail = $"{id:N}@EXAMPLE.COM",
            DisplayName = "Mobile EF",
            CreatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task TryRotateRefreshToken_RollsBackTheRevokeWhenTheStoreFails()
    {
        // A failed insert must not leave the presented grant revoked with no
        // replacement, or the client's retry lands in reuse detection.
        var memberId = await SeedMemberAsync();
        await Repository.StoreRefreshTokenAsync(CreateRefresh("keep-hash", memberId, Now));
        await Repository.StoreRefreshTokenAsync(CreateRefresh("taken-hash", memberId, Now));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            Repository.TryRotateRefreshTokenAsync("keep-hash", CreateRefresh("taken-hash", memberId, Now), Now));

        var kept = await Repository.FindRefreshTokenByHashAsync("keep-hash");
        Assert.Null(kept!.RevokedAt);
        Assert.Null(kept.ReplacedByTokenHash);
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }
}
