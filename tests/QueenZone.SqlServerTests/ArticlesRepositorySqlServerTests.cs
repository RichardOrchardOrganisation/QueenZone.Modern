using Microsoft.EntityFrameworkCore;
using QueenZone.Data;
using QueenZone.Data.Configurations;

namespace QueenZone.SqlServerTests;

/// <summary>
/// Runs the production legacy article SQL against the Q_ARTICLE_T types in docs/db-schema.txt.
/// The read-only mirror companion is EfArticlesRepositoryLegacyProbeTests in Web.Tests.
/// </summary>
public sealed class ArticlesRepositorySqlServerTests : IAsyncLifetime
{
    private readonly string databaseName = $"QueenZoneLegacyArticles_{Guid.NewGuid():N}";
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
        await using var schema = SchemaContext();
        await schema.Database.EnsureCreatedAsync();
        await schema.Database.ExecuteSqlRawAsync("""
            -- SaveDraftAsync checks published community slugs before creating a legacy overlay.
            CREATE TABLE dbo.ArticleSubmissions (
                Id uniqueidentifier NOT NULL PRIMARY KEY, Status nvarchar(30) NOT NULL, Slug nvarchar(300) NOT NULL);
            CREATE TABLE dbo.Q_ARTICLE_CATEGORY_T (
                Q_ARTICLE_CAT_ID smallint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ARTICLE_CATEGORY varchar(50) NULL);
            CREATE TABLE dbo.Q_ARTICLE_T (
                Q_ARTICLE_ID smallint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ARTICLE_NAME varchar(150) NOT NULL, SOURCE varchar(150) NOT NULL,
                ARTICLE_TEXT ntext NOT NULL, Q_ARTICLE_CATEGORY_ID tinyint NOT NULL,
                DISPLAY tinyint NOT NULL, USER_ID int NOT NULL,
                DATE_CREATED smalldatetime NOT NULL, THEDATE varchar(60) NULL);
            INSERT INTO dbo.Q_ARTICLE_CATEGORY_T (ARTICLE_CATEGORY) VALUES ('Interviews'), ('Reviews');
            """);
        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlServer(ConnectionString).Options);
        await InsertAsync("Older", "  Magazine  ", "Older body", 1, true, new DateTime(2020, 1, 1));
        await InsertAsync("Tied first", "Magazine", "First body", 1, true, new DateTime(2021, 1, 1));
        await InsertAsync("Tied second", "", "<p>Beginning &amp; end</p> " + new string('x', 2100), 2, true, new DateTime(2021, 1, 1));
        await InsertAsync("Draft", "Magazine", "Hidden body", 1, false, new DateTime(2022, 1, 1));
    }

    public async Task DisposeAsync()
    {
        if (dbContext is not null)
        {
            await dbContext.DisposeAsync();
        }
        await using var schema = SchemaContext();
        await schema.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task Production_queries_materialize_legacy_types_and_page_visible_articles()
    {
        var repository = new EfArticlesRepository(dbContext, new EfEditorialArticleRepository(dbContext, TimeProvider.System));

        Assert.Equal(3, await repository.GetPublishedCountAsync());
        Assert.Equal([3, 2], (await repository.GetLatestAsync(2)).Select(item => item.Id));
        var first = await repository.GetArchivePageAsync(1, 2);
        var second = await repository.GetArchivePageAsync(2, 2);
        Assert.Equal([3, 2], first.Select(item => item.Id));
        Assert.Equal([1], second.Select(item => item.Id));
        Assert.Equal("Reviews", first[0].CategoryName);
        Assert.Null(first[0].Source);
        Assert.Equal("Magazine", second[0].Source);
        Assert.Equal(string.Empty, first[0].Body);
        Assert.StartsWith("Beginning & end", first[0].Excerpt, StringComparison.Ordinal);

        var detail = await repository.GetByIdAsync(3);
        Assert.NotNull(detail);
        Assert.True(detail.Body.Length > 2000);
        Assert.Null(await repository.GetByIdAsync(4));
        Assert.Null(await repository.GetByIdAsync(999));
        Assert.Equal([3, 2, 1],
            (await repository.GetPublishedSitemapEntriesAsync()).Select(entry => entry.Id));
        Assert.Equal([3, 2, 1],
            (await repository.GetPublishedFeedKeysAsync()).Select(key => key.ArchiveId));
        // Hydration is an IN-list, but SQL must still apply the archive list order
        // (DATE_CREATED DESC, Q_ARTICLE_ID DESC). Requesting [1, 3] must not return PK order.
        Assert.Equal([3, 1],
            (await repository.GetPublishedByIdsAsync([1, 3])).Select(item => item.Id));
    }

    [Fact]
    public async Task Live_overlays_move_and_hide_rows_before_sql_server_paging()
    {
        var editorial = new EfEditorialArticleRepository(dbContext, TimeProvider.System);
        var repository = new EfArticlesRepository(dbContext, editorial);
        foreach (var id in new[] { 1, 3 })
        {
            var overlay = await editorial.SaveDraftAsync(new EditorialArticleDraft(
                null, id, null, $"Article {id}", null, "Excerpt", "Edited body", "Editor", "Reviews",
                null, null, null, new DateTimeOffset(2025, 1, 1, 8, 0, 0, TimeSpan.FromHours(8))), "editor");
            await editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Published, "editor");
            if (id == 3)
                await editorial.SetStatusAsync(overlay.Id, EditorialArticleStatus.Unpublished, "editor");
        }

        Assert.Equal(2, await repository.GetPublishedCountAsync());
        Assert.Equal([1, 2], (await repository.GetArchivePageAsync(1, 2)).Select(item => item.Id));
        var keys = await repository.GetPublishedFeedKeysAsync();
        Assert.Equal([1, 2], keys.Select(key => key.ArchiveId));
        Assert.Equal(new DateTime(2025, 1, 1), keys[0].PublishedAtUtc);
        var details = await repository.GetPublishedDetailsByIdsAsync([1, 2, 3, 4]);
        Assert.Equal([1, 2], details.Select(x => x.Id).Order());
        Assert.Equal("Edited body", details.Single(x => x.Id == 1).Body);
    }

    private async Task InsertAsync(string title, string source, string body, byte categoryId, bool visible, DateTime createdAt) =>
        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.Q_ARTICLE_T
                (ARTICLE_NAME, SOURCE, ARTICLE_TEXT, Q_ARTICLE_CATEGORY_ID, DISPLAY, USER_ID, DATE_CREATED)
            VALUES ({title}, {source}, {body}, {categoryId}, {(visible ? (byte)1 : (byte)0)}, {1}, {createdAt})
            """);

    private ArticleSchemaContext SchemaContext() => new(new DbContextOptionsBuilder<ArticleSchemaContext>()
        .UseSqlServer(ConnectionString).Options);

    private sealed class ArticleSchemaContext(DbContextOptions<ArticleSchemaContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfiguration(new EditorialArticleEntityConfiguration());
    }
}
