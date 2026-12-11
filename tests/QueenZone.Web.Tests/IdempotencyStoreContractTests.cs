using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

/// <summary>
/// One contract for both <see cref="IIdempotencyStore"/> implementations, so the in-memory
/// store used by sample-data hosts cannot drift from the EF store production uses.
/// Set-based <c>CleanupExpiredAsync</c> is not here: SQLite cannot translate it, so the EF side
/// runs in <c>ExpiredTokenPurgeSqlServerTests</c>.
/// </summary>
public abstract class IdempotencyStoreContractTests
{
    protected FakeClock Clock { get; } = new(DateTimeOffset.Parse("2026-08-30T00:00:00Z"));

    /// <summary>The store under test, built on <see cref="Clock"/>.</summary>
    protected abstract IIdempotencyStore Store { get; }

    [Fact]
    public async Task Execute_replays_the_same_payload_without_a_second_write()
    {
        var (memberId, operationId) = (Guid.NewGuid(), Guid.NewGuid());
        var writes = 0;

        var first = await ExecuteAsync(memberId, operationId, "hash-a", "body-1", () => writes++);
        var second = await ExecuteAsync(memberId, operationId, "hash-a", "body-2", () => writes++);

        Assert.Equal(IdempotencyExecuteKind.Ran, first.Kind);
        Assert.Equal("body-1", first.Result);
        Assert.Equal(IdempotencyExecuteKind.Replay, second.Kind);
        Assert.Equal("body-1", second.Receipt!.ResponseBodyJson);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task Execute_same_key_with_another_payload_conflicts_without_writing()
    {
        var (memberId, operationId) = (Guid.NewGuid(), Guid.NewGuid());
        var writes = 0;

        await ExecuteAsync(memberId, operationId, "hash-a", "ok", () => writes++);
        var conflict = await ExecuteAsync(memberId, operationId, "hash-b", "other", () => writes++);

        Assert.Equal(IdempotencyExecuteKind.Conflict, conflict.Kind);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task Execute_without_a_receipt_keeps_nothing_so_a_retry_runs()
    {
        var (memberId, operationId) = (Guid.NewGuid(), Guid.NewGuid());

        var failed = await Store.ExecuteAsync<string>(
            memberId,
            IdempotencyOperationKinds.ForumCreateTopic,
            operationId,
            "hash-a",
            _ => Task.FromResult<(string, IdempotencyReceipt?)>(("nope", null)));
        var retry = await ExecuteAsync(memberId, operationId, "hash-a", "ok", () => { }, IdempotencyOperationKinds.ForumCreateTopic);

        Assert.Equal(IdempotencyExecuteKind.Ran, failed.Kind);
        Assert.Equal("nope", failed.Result);
        Assert.Equal(IdempotencyExecuteKind.Ran, retry.Kind);
        Assert.Equal("ok", retry.Result);
    }

    [Fact]
    public async Task Execute_runs_again_once_the_receipt_has_expired()
    {
        var (memberId, operationId) = (Guid.NewGuid(), Guid.NewGuid());
        var writes = 0;
        await ExecuteAsync(memberId, operationId, "hash-a", "first", () => writes++);

        Clock.Advance(IdempotencyLimits.ReceiptLifetime + TimeSpan.FromMinutes(1));
        var again = await ExecuteAsync(memberId, operationId, "hash-a", "second", () => writes++);

        Assert.Equal(IdempotencyExecuteKind.Ran, again.Kind);
        Assert.Equal("second", again.Result);
        Assert.Equal(2, writes);
    }

    private Task<IdempotencyExecuteResult<string>> ExecuteAsync(
        Guid memberId,
        Guid operationId,
        string payloadHash,
        string body,
        Action onWrite,
        string operationKind = IdempotencyOperationKinds.ForumCreateReply) =>
        Store.ExecuteAsync(
            memberId,
            operationKind,
            operationId,
            payloadHash,
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                onWrite();
                return Task.FromResult<(string, IdempotencyReceipt?)>(
                    (body, new IdempotencyReceipt(201, "/created", body, payloadHash)));
            });

    protected sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan delta) => now += delta;
    }
}

public sealed class InMemoryIdempotencyStoreContractTests : IdempotencyStoreContractTests
{
    public InMemoryIdempotencyStoreContractTests()
    {
        Store = new InMemoryIdempotencyStore(Clock);
    }

    protected override IIdempotencyStore Store { get; }
}

public sealed class EfIdempotencyStoreContractTests : IdempotencyStoreContractTests, IAsyncDisposable
{
    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly QueenZoneDbContext dbContext;

    public EfIdempotencyStoreContractTests()
    {
        connection.Open();
        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection)
            .Options);
        dbContext.Database.EnsureCreated();
        Store = new EfIdempotencyStore(dbContext, Clock);
    }

    protected override IIdempotencyStore Store { get; }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }
}
