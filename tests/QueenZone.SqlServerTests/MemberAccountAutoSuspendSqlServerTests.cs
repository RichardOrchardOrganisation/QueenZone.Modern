using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Data.Configurations;
using QueenZone.Data.Entities;

namespace QueenZone.SqlServerTests;

public sealed class MemberAccountAutoSuspendSqlServerTests : IAsyncLifetime
{
    private const string AutoModeratorEmail = "automod@queenzone.internal";
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private readonly string databaseName = $"QueenZoneMemberAutoSuspendTests_{Guid.NewGuid():N}";
    private QueenZoneDbContext dbContext = null!;

    private string ConnectionString
    {
        get
        {
            var source = Environment.GetEnvironmentVariable("ConnectionStrings__SqlServerTest")
                ?? "Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(source)
            {
                InitialCatalog = databaseName,
            };
            return builder.ConnectionString;
        }
    }

    public async Task InitializeAsync()
    {
        var schemaOptions = new DbContextOptionsBuilder<MemberAccountSchemaContext>()
            .UseSqlServer(ConnectionString).Options;
        await using (var schema = new MemberAccountSchemaContext(schemaOptions))
        {
            await schema.Database.EnsureCreatedAsync();
        }

        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer(ConnectionString).Options);
    }

    public async Task DisposeAsync()
    {
        var schemaOptions = new DbContextOptionsBuilder<MemberAccountSchemaContext>()
            .UseSqlServer(ConnectionString).Options;
        await using var schema = new MemberAccountSchemaContext(schemaOptions);
        await schema.Database.EnsureDeletedAsync();
        await dbContext.DisposeAsync();
    }

    [Fact]
    public async Task ListAutoSuspendedSinceAsync_OrdersNewestFirst_AndExcludesHumanStaleAndReinstated()
    {
        var repository = new EfMemberAccountRepository(dbContext);
        var older = await SeedAsync(repository, "Older automod");
        var recent = await SeedAsync(repository, "Recent automod");
        var human = await SeedAsync(repository, "Human suspend");
        var reinstated = await SeedAsync(repository, "Reinstated automod");
        var stale = await SeedAsync(repository, "Stale automod");

        await repository.SuspendAsync(older.Id, "older", AutoModeratorEmail, Now.AddHours(-2));
        await repository.SuspendAsync(recent.Id, "recent", AutoModeratorEmail, Now.AddMinutes(-10));
        await repository.SuspendAsync(human.Id, "human", "admin@example.test", Now);
        await repository.SuspendAsync(reinstated.Id, "temp", AutoModeratorEmail, Now);
        await repository.ReinstateAsync(reinstated.Id);
        await repository.SuspendAsync(stale.Id, "stale", AutoModeratorEmail, Now.AddDays(-8));

        var listed = await repository.ListAutoSuspendedSinceAsync(Now.AddDays(-7), AutoModeratorEmail);
        Assert.Equal([recent.Id, older.Id], listed.Select(account => account.Id));
        Assert.All(listed, account =>
        {
            Assert.True(account.IsSuspended);
            Assert.Equal(AutoModeratorEmail, account.SuspendedByAdminEmail);
        });
    }

    private static Task<MemberAccount> SeedAsync(EfMemberAccountRepository repository, string displayName) =>
        repository.CreateAsync(new MemberAccount
        {
            Id = Guid.NewGuid(),
            Email = $"{Guid.NewGuid():N}@example.test",
            DisplayName = displayName,
            CreatedAt = Now.AddDays(-1),
        });

    private sealed class MemberAccountSchemaContext(DbContextOptions<MemberAccountSchemaContext> options)
        : DbContext(options)
    {
        public DbSet<MemberAccount> MemberAccounts => Set<MemberAccount>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfiguration(new MemberAccountConfiguration());
    }
}
