using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using QueenZone.Data.Migrations;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumHoldMigrationTests
{
    [Fact]
    public void AddForumHoldColumns_GeneratesGuardedColumnsAndSeparateFilteredIndexBatch()
    {
        using var dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer("Server=localhost;Database=MigrationSqlShape;Integrated Security=True;TrustServerCertificate=True")
            .Options);
        var migrator = dbContext.Database.GetService<IMigrator>();
        var sql = migrator.GenerateScript(
            "20261023000000_AddNewsSourceConsecutiveFailureCount", "AddForumHoldColumns");

        foreach (var table in new[] { "ModernForumPost", "ModernForumThread" })
        {
            Assert.Contains($"IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL", sql);
            foreach (var column in new[] { "HeldAt", "RejectedAt" })
            {
                Assert.Contains($"IF COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL", sql);
                Assert.Contains($"ALTER TABLE dbo.{table} ADD {column} datetime2(0) NULL;", sql);
            }
        }

        Assert.Contains("AND NOT EXISTS (", sql);
        Assert.Contains("SELECT 1 FROM sys.indexes", sql);
        Assert.Contains("CREATE INDEX IX_ModernForumPost_Held ON dbo.ModernForumPost (HeldAt)", sql);
        Assert.Contains("WHERE HeldAt IS NOT NULL AND RejectedAt IS NULL", sql);
        var operations = new AddForumHoldColumns().UpOperations.OfType<SqlOperation>();
        var indexBatch = Assert.Single(operations,
            operation => operation.Sql.Contains("CREATE INDEX IX_ModernForumPost_Held", StringComparison.Ordinal));
        Assert.DoesNotContain("ADD HeldAt", indexBatch.Sql);
        Assert.DoesNotContain("ADD RejectedAt", indexBatch.Sql);
    }

    [Fact]
    public void AddForumHoldColumns_DownDropsIndexBeforeColumns()
    {
        using var dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer("Server=localhost;Database=MigrationSqlShape;Integrated Security=True;TrustServerCertificate=True")
            .Options);
        var sql = dbContext.Database.GetService<IMigrator>().GenerateScript(
            "AddForumHoldColumns", "20261023000000_AddNewsSourceConsecutiveFailureCount");
        var indexDrop = sql.IndexOf("DROP INDEX IX_ModernForumPost_Held", StringComparison.Ordinal);
        Assert.True(indexDrop >= 0);
        foreach (var table in new[] { "ModernForumPost", "ModernForumThread" })
        {
            foreach (var column in new[] { "HeldAt", "RejectedAt" })
            {
                Assert.Contains($"IF COL_LENGTH(N'dbo.{table}', N'{column}') IS NOT NULL", sql);
                Assert.True(sql.IndexOf($"ALTER TABLE dbo.{table} DROP COLUMN {column};", StringComparison.Ordinal) > indexDrop);
            }
        }
    }
}
