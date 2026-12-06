using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

internal interface IForumHoldStatsWriter
{
    Task ApplyCreateThreadStatsAsync(
        ModernForumThreadEntity thread, DateTime updatedAt, CancellationToken cancellationToken);

    Task ApplyCreatePostStatsAsync(
        long threadId, int legacyTopicId, DateTime updatedAt, CancellationToken cancellationToken);
}

internal sealed class EfForumReadStatsWriter(QueenZoneDbContext dbContext) : IForumHoldStatsWriter
{
    public async Task ApplyCreateThreadStatsAsync(
        ModernForumThreadEntity thread,
        DateTime updatedAt,
        CancellationToken cancellationToken)
    {
        var threadId = thread.Id;
        var legacyTopicId = thread.LegacyTopicId;
        var categoryId = thread.CategoryId;
        var titleCountsForSitemap = !string.IsNullOrWhiteSpace(thread.Title);
        if (!IsSqlServer())
        {
            return;
        }

        var sitemapDelta = titleCountsForSitemap ? 1 : 0;
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            IF OBJECT_ID(N'dbo.ModernForumThreadReadStats', N'U') IS NOT NULL
            BEGIN
                INSERT INTO dbo.ModernForumThreadReadStats (ThreadId, LegacyTopicId, PostCount, UpdatedAt)
                VALUES ({threadId}, {legacyTopicId}, 1, {updatedAt});
            END;

            IF OBJECT_ID(N'dbo.ModernForumCategoryReadStats', N'U') IS NOT NULL
            BEGIN
                UPDATE dbo.ModernForumCategoryReadStats
                SET TotalThreads = TotalThreads + 1,
                    ValidatedDisplayThreads = ValidatedDisplayThreads + 1,
                    UpdatedAt = {updatedAt}
                WHERE CategoryId = {categoryId};
            END;

            IF OBJECT_ID(N'dbo.ModernForumArchiveReadStats', N'U') IS NOT NULL
            BEGIN
                UPDATE dbo.ModernForumArchiveReadStats
                SET TotalThreads = TotalThreads + 1,
                    SitemapTopicCount = SitemapTopicCount + {sitemapDelta},
                    UpdatedAt = {updatedAt}
                WHERE Id = 1;
            END;
            """, cancellationToken);
    }

    public async Task ApplyCreatePostStatsAsync(
        long threadId,
        int legacyTopicId,
        DateTime updatedAt,
        CancellationToken cancellationToken)
    {
        if (!IsSqlServer())
        {
            return;
        }

        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            IF OBJECT_ID(N'dbo.ModernForumThreadReadStats', N'U') IS NOT NULL
            BEGIN
                UPDATE dbo.ModernForumThreadReadStats
                SET PostCount = PostCount + 1,
                    UpdatedAt = {updatedAt}
                WHERE ThreadId = {threadId};

                IF @@ROWCOUNT = 0
                BEGIN
                    INSERT INTO dbo.ModernForumThreadReadStats (ThreadId, LegacyTopicId, PostCount, UpdatedAt)
                    SELECT
                        {threadId},
                        {legacyTopicId},
                        CONVERT(int, COUNT_BIG(*)),
                        {updatedAt}
                    FROM dbo.ModernForumPost
                    WHERE ThreadId = {threadId}
                      AND IsHidden = 0;
                END;
            END;
            """, cancellationToken);
    }

    private bool IsSqlServer() =>
        string.Equals(dbContext.Database.ProviderName, "Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal);

}
