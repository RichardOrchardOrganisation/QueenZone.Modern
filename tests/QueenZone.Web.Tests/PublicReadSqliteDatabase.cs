using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

/// <summary>Owns one isolated SQLite database and its materialization context per test instance.</summary>
internal sealed class PublicReadSqliteDatabase : IAsyncDisposable
{
    public PublicReadSqliteDatabase()
    {
        Connection = new SqliteConnection("Data Source=:memory:");
        Connection.Open();
        Context = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(Connection)
            .Options);
    }

    public SqliteConnection Connection { get; }

    public QueenZoneDbContext Context { get; }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await Connection.DisposeAsync();
    }
}
