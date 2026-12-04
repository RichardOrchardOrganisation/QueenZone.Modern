using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueenZone.Data.Migrations;

/// <summary>
/// Adds moderation hold and rejection timestamps to the migration-excluded forum tables.
/// Column additions and the filtered queue index use separate batches so SQL Server can
/// bind the new columns before compiling the index statement.
/// </summary>
public partial class AddForumHoldColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumPost', N'HeldAt') IS NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumPost ADD HeldAt datetime2(0) NULL;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumPost', N'RejectedAt') IS NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumPost ADD RejectedAt datetime2(0) NULL;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumThread', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumThread', N'HeldAt') IS NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumThread ADD HeldAt datetime2(0) NULL;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumThread', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumThread', N'RejectedAt') IS NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumThread ADD RejectedAt datetime2(0) NULL;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
                AND NOT EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE object_id = OBJECT_ID(N'dbo.ModernForumPost')
                      AND name = N'IX_ModernForumPost_Held')
            BEGIN
                CREATE INDEX IX_ModernForumPost_Held ON dbo.ModernForumPost (HeldAt)
                    WHERE HeldAt IS NOT NULL AND RejectedAt IS NULL;
            END
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
                AND EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE object_id = OBJECT_ID(N'dbo.ModernForumPost')
                      AND name = N'IX_ModernForumPost_Held')
            BEGIN
                DROP INDEX IX_ModernForumPost_Held ON dbo.ModernForumPost;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumPost', N'HeldAt') IS NOT NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumPost DROP COLUMN HeldAt;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumPost', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumPost', N'RejectedAt') IS NOT NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumPost DROP COLUMN RejectedAt;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumThread', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumThread', N'HeldAt') IS NOT NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumThread DROP COLUMN HeldAt;
                END;
            END
            """);

        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.ModernForumThread', N'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH(N'dbo.ModernForumThread', N'RejectedAt') IS NOT NULL
                BEGIN
                    ALTER TABLE dbo.ModernForumThread DROP COLUMN RejectedAt;
                END;
            END
            """);
    }
}
