using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Data.Configurations;
using QueenZone.Data.Entities;

namespace QueenZone.SqlServerTests;

/// <summary>
/// Runs the <c>expired-token-purge</c> deletes on SQL Server: set-based deletes over
/// <c>IdempotencyReceipts</c> (<c>datetimeoffset</c>) and the mobile auth grant tables
/// (<c>datetime2</c>) that SQLite tests cannot translate the same way.
/// </summary>
public sealed class ExpiredTokenPurgeSqlServerTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly string databaseName = $"QueenZoneExpiredTokenPurgeTests_{Guid.NewGuid():N}";
    private QueenZoneDbContext dbContext = null!;

    private string ConnectionString
    {
        get
        {
            var source = Environment.GetEnvironmentVariable("ConnectionStrings__SqlServerTest")
                ?? "Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";
            return new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(source)
            {
                InitialCatalog = databaseName,
            }.ConnectionString;
        }
    }

    public async Task InitializeAsync()
    {
        await using (var schema = NewSchemaContext())
        {
            await schema.Database.EnsureCreatedAsync();
        }

        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer(ConnectionString).Options);
    }

    public async Task DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await using var schema = NewSchemaContext();
        await schema.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task Purges_only_rows_past_their_cutoff()
    {
        var member = new MemberAccount
        {
            Id = Guid.NewGuid(),
            Email = "purge@example.com",
            DisplayName = "Purge",
            CreatedAt = Now.AddYears(-1),
        };
        dbContext.MemberAccounts.Add(member);
        dbContext.MobileAuthAuthorizationCodes.AddRange(Code(member.Id, "old-code", Now.AddDays(-2)), Code(member.Id, "new-code", Now.AddDays(1)));
        dbContext.MobileAuthRefreshTokens.AddRange(Token(member.Id, "old-token", Now.AddDays(-2)), Token(member.Id, "new-token", Now.AddDays(1)));
        dbContext.IdempotencyReceipts.AddRange(Receipt(member.Id, Now.AddMinutes(-1)), Receipt(member.Id, Now.AddMinutes(1)));
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        Assert.Equal(2, await new EfMobileAuthGrantRepository(dbContext).PurgeExpiredAsync(Now.AddDays(-1)));
        Assert.Equal(1, await new EfIdempotencyStore(dbContext, new FixedClock(Now)).CleanupExpiredAsync());

        Assert.Equal(["new-code"], await dbContext.MobileAuthAuthorizationCodes.Select(code => code.CodeHash).ToListAsync());
        Assert.Equal(["new-token"], await dbContext.MobileAuthRefreshTokens.Select(token => token.TokenHash).ToListAsync());
        Assert.True(await dbContext.IdempotencyReceipts.SingleAsync() is { } kept && kept.ExpiresAt > Now);
    }

    private static MobileAuthAuthorizationCodeEntity Code(Guid memberId, string hash, DateTime expiresAt) => new()
    {
        Id = Guid.NewGuid(),
        CodeHash = hash,
        MemberAccountId = memberId,
        ClientId = "client",
        RedirectUri = "queenzone://auth",
        CodeChallenge = "challenge",
        CreatedAt = expiresAt.AddMinutes(-5),
        ExpiresAt = expiresAt,
    };

    private static MobileAuthRefreshTokenEntity Token(Guid memberId, string hash, DateTime expiresAt) => new()
    {
        Id = Guid.NewGuid(),
        TokenHash = hash,
        MemberAccountId = memberId,
        ClientId = "client",
        CreatedAt = expiresAt.AddDays(-30),
        ExpiresAt = expiresAt,
    };

    private static IdempotencyReceiptEntity Receipt(Guid memberId, DateTime expiresAt) => new()
    {
        Id = Guid.NewGuid(),
        MemberId = memberId,
        OperationKind = IdempotencyOperationKinds.ForumCreateReply,
        OperationId = Guid.NewGuid(),
        PayloadHash = new string('a', IdempotencyLimits.PayloadHashLength),
        StatusCode = 201,
        ResponseBodyJson = "{}",
        CreatedAt = new DateTimeOffset(expiresAt) - IdempotencyLimits.ReceiptLifetime,
        ExpiresAt = new DateTimeOffset(expiresAt),
    };

    private SchemaContext NewSchemaContext() => new(new DbContextOptionsBuilder<SchemaContext>()
        .UseSqlServer(ConnectionString).Options);

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }

    private sealed class SchemaContext(DbContextOptions<SchemaContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new MemberAccountConfiguration());
            modelBuilder.ApplyConfiguration(new MobileAuthAuthorizationCodeEntityConfiguration());
            modelBuilder.ApplyConfiguration(new MobileAuthRefreshTokenEntityConfiguration());
            modelBuilder.ApplyConfiguration(new IdempotencyReceiptEntityConfiguration());
        }
    }
}
