using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfMemberLookupRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public EfMemberLookupRepositoryTests()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE UsersLookup (
                USER_ID INTEGER NOT NULL,
                USERNAME TEXT,
                EMAIL TEXT NOT NULL
            );
            """);
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task MemberLookup_finds_by_email()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            INSERT INTO UsersLookup (USER_ID, USERNAME, EMAIL)
            VALUES
                (42, '  Freddie  ', 'freddie@example.com'),
                (43, '  Mercury  ', 'freddie@example.com'),
                (99, 'Other', 'other@example.com');
            """);

        var repository = new EfMemberLookupRepository(
            DbContext,
            email => $"""
                SELECT USER_ID, USERNAME FROM UsersLookup WHERE EMAIL = {email} ORDER BY USERNAME, USER_ID
                """,
            userId => $"""
                SELECT USER_ID, USERNAME FROM UsersLookup WHERE USER_ID = {userId} LIMIT 1
                """);

        var match = await repository.FindByEmailAsync("freddie@example.com");
        Assert.NotNull(match);
        Assert.Equal(42, match.UserId);
        Assert.Equal("Freddie", match.Username);

        var all = await repository.FindAllByEmailAsync("freddie@example.com");
        Assert.Equal(2, all.Count);
        Assert.Equal([42, 43], all.Select(m => m.UserId).ToArray());
        Assert.Equal(["Freddie", "Mercury"], all.Select(m => m.Username).ToArray());

        Assert.Empty(await repository.FindAllByEmailAsync("missing@example.com"));
        Assert.Null(await repository.FindByEmailAsync("missing@example.com"));

        var byId = await repository.FindByUserIdAsync(42);
        Assert.NotNull(byId);
        Assert.Equal("Freddie", byId.Username);
        Assert.Null(await repository.FindByUserIdAsync(999));
    }

}
