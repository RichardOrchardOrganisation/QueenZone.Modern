using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfAdminFreddieTributeReadRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public EfAdminFreddieTributeReadRepositoryTests()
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
    public async Task AdminFreddieTributes_filters_and_counts_duplicates()
    {
        var repository = CreateSeededRepository();

        var duplicates = await repository.GetPageAsync(
            new AdminFreddieTributeListFilter(true, "Repeated", DuplicatesOnly: true),
            1,
            10);

        Assert.Equal(2, duplicates.TotalCount);
        Assert.Equal(21, duplicates.Items[0].Id);
        Assert.True(duplicates.Items[0].IsVisible);
        Assert.Equal(2, duplicates.Items[0].DuplicateCount);
    }

    [Fact]
    public async Task AdminFreddieTributes_maps_hidden_detail()
    {
        var repository = CreateSeededRepository();

        var hidden = await repository.GetByIdAsync(22);
        Assert.NotNull(hidden);
        Assert.False(hidden.IsVisible);
        Assert.Null(hidden.TimeText);
    }

    private EfAdminFreddieTributeRepository CreateSeededRepository()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            INSERT INTO FreddieTributes (Id, Name, Thought, Email, DateText, TimeText, Country, Display)
            VALUES
                (20, 'Visible', 'Repeated', 'visible@example.test', '24 November 2001', '08:00', 'UK', 1),
                (21, 'Visible', 'Repeated', 'visible2@example.test', '24 November 2001', '08:01', 'UK', 1),
                (22, 'Hidden', 'Filtered', 'hidden@example.test', '24 November 2001', NULL, 'US', 0);
            """);

        const string pageSql = """
            WITH Filtered AS
            (
                SELECT
                    Id,
                    COALESCE(TRIM(Name), 'Anonymous') AS Name,
                    TRIM(Thought) AS Thought,
                    NULLIF(TRIM(COALESCE(Country, '')), '') AS Country,
                    TRIM(DateText) AS DateText,
                    NULLIF(TRIM(COALESCE(TimeText, '')), '') AS TimeText,
                    Display = 1 AS IsVisible,
                    COUNT(*) OVER (
                        PARTITION BY UPPER(TRIM(COALESCE(Name, ''))), UPPER(TRIM(COALESCE(Thought, '')))
                    ) AS DuplicateCount
                FROM FreddieTributes
                WHERE ({2} IS NULL OR Display = {2})
                  AND ({3} IS NULL OR Name LIKE '%' || {3} || '%' OR Thought LIKE '%' || {3} || '%' OR Country LIKE '%' || {3} || '%')
            )
            SELECT Id, Name, Thought, Country, DateText, TimeText, IsVisible, DuplicateCount
            FROM Filtered
            WHERE ({4} = 0 OR DuplicateCount > 1)
            ORDER BY Id DESC
            LIMIT {1} OFFSET {0}
            """;
        const string countSql = """
            WITH Filtered AS
            (
                SELECT
                    Id,
                    COUNT(*) OVER (
                        PARTITION BY UPPER(TRIM(COALESCE(Name, ''))), UPPER(TRIM(COALESCE(Thought, '')))
                    ) AS DuplicateCount
                FROM FreddieTributes
                WHERE ({0} IS NULL OR Display = {0})
                  AND ({1} IS NULL OR Name LIKE '%' || {1} || '%' OR Thought LIKE '%' || {1} || '%' OR Country LIKE '%' || {1} || '%')
            )
            SELECT COUNT(*) AS Value
            FROM Filtered
            WHERE ({2} = 0 OR DuplicateCount > 1)
            """;
        const string byIdSql = """
            SELECT
                Id,
                COALESCE(TRIM(Name), 'Anonymous') AS Name,
                TRIM(Thought) AS Thought,
                NULLIF(TRIM(COALESCE(Country, '')), '') AS Country,
                TRIM(DateText) AS DateText,
                NULLIF(TRIM(COALESCE(TimeText, '')), '') AS TimeText,
                Display = 1 AS IsVisible,
                COUNT(*) OVER (
                    PARTITION BY UPPER(TRIM(COALESCE(Name, ''))), UPPER(TRIM(COALESCE(Thought, '')))
                ) AS DuplicateCount
            FROM FreddieTributes
            WHERE Id = {0}
            """;

        return new EfAdminFreddieTributeRepository(DbContext, pageSql, countSql, byIdSql);
    }
}
