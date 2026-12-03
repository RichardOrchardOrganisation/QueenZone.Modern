using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfFreddieTributeReadRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public EfFreddieTributeReadRepositoryTests()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE FreddieTributes (
                Id INTEGER NOT NULL,
                Name TEXT,
                Thought TEXT,
                Email TEXT,
                DateText TEXT NOT NULL,
                TimeText TEXT,
                Country TEXT,
                Display INTEGER
            );
            """);
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task FreddieTributes_maps_visible_nonblank_page_without_email()
    {
        var repository = CreateSeededRepository();

        var page = await repository.GetPageAsync(1, 10);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(4, page.Items[0].Id);
        Assert.Equal("Anonymous", page.Items[0].Name);
        Assert.Equal("Maya", page.Items[1].Name);
        Assert.Equal("Freddie still shines.", page.Items[1].Thought);
        Assert.Equal("India", page.Items[1].Country);
        Assert.Equal("10:00", page.Items[1].TimeText);
    }

    [Fact]
    public async Task FreddieTributes_random_selects_only_visible_nonblank_thoughts()
    {
        var repository = CreateSeededRepository();

        var random = await repository.GetRandomAsync();
        Assert.NotNull(random);
        Assert.Contains(random.Id, new[] { 3, 4 });
    }

    [Fact]
    public async Task FreddieTributes_detail_excludes_hidden_and_blank_thoughts()
    {
        var repository = CreateSeededRepository();

        var byId = await repository.GetVisibleByIdAsync(3);
        Assert.NotNull(byId);
        Assert.Equal("Maya", byId.Name);
        Assert.Null(await repository.GetVisibleByIdAsync(1));
        Assert.Null(await repository.GetVisibleByIdAsync(2));
    }

    private EfFreddieTributeRepository CreateSeededRepository()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            INSERT INTO FreddieTributes (Id, Name, Thought, Email, DateText, TimeText, Country, Display)
            VALUES
                (1, 'Hidden', 'Private note', 'hidden@example.test', '24 November 2001', '08:00', 'UK', 0),
                (2, 'Blank', '', 'blank@example.test', '24 November 2001', '09:00', 'UK', 1),
                (3, '  Maya  ', '  Freddie still shines.  ', 'maya@example.test', '24 November 2001', '10:00', 'India', 1),
                (4, NULL, 'Anonymous love for Freddie.', 'anon@example.test', '24 November 2001', NULL, NULL, 1);
            """);

        return new EfFreddieTributeRepository(
            DbContext,
            pageSql: """
                SELECT
                    Id,
                    COALESCE(TRIM(Name), 'Anonymous') AS Name,
                    TRIM(Thought) AS Thought,
                    NULLIF(TRIM(COALESCE(Country, '')), '') AS Country,
                    TRIM(DateText) AS DateText,
                    NULLIF(TRIM(COALESCE(TimeText, '')), '') AS TimeText
                FROM FreddieTributes
                WHERE Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL
                ORDER BY Id DESC
                LIMIT {1} OFFSET {0}
                """,
            countSql: """
                SELECT COUNT(*) AS Value
                FROM FreddieTributes
                WHERE Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL
                """,
            idBoundsSql: """
                SELECT MIN(Id) AS MinId, MAX(Id) AS MaxId
                FROM FreddieTributes
                WHERE Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL
                """,
            idSeekAtOrAfterSql: """
                SELECT Id AS Value
                FROM FreddieTributes
                WHERE Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL AND Id >= {0}
                ORDER BY Id
                LIMIT 1
                """,
            idSeekBeforeSql: """
                SELECT Id AS Value
                FROM FreddieTributes
                WHERE Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL AND Id < {0}
                ORDER BY Id DESC
                LIMIT 1
                """,
            byIdSql: """
                SELECT
                    Id,
                    COALESCE(TRIM(Name), 'Anonymous') AS Name,
                    TRIM(Thought) AS Thought,
                    NULLIF(TRIM(COALESCE(Country, '')), '') AS Country,
                    TRIM(DateText) AS DateText,
                    NULLIF(TRIM(COALESCE(TimeText, '')), '') AS TimeText
                FROM FreddieTributes
                WHERE Id = {0} AND Display = 1 AND NULLIF(TRIM(COALESCE(Thought, '')), '') IS NOT NULL
                """);
    }
}
