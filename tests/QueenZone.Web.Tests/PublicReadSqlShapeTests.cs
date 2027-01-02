using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class PublicReadSqlShapeTests
{
    [Fact]
    public void Discography_catalog_sql_projects_track_number_cover_lyrics_and_active_filter()
    {
        var sql = EfProductionSql.CreateDiscographyCatalogSongsSql(18);

        Assert.Contains("TRACK_NUMBER", sql, StringComparison.Ordinal);
        Assert.Contains("COVER_URL", sql, StringComparison.Ordinal);
        Assert.Contains("SONG_LYRICS", sql, StringComparison.Ordinal);
        Assert.Contains("SONG_NOTES", sql, StringComparison.Ordinal);
        Assert.Contains("a.ACTIVE = 1", sql, StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN dbo.DiscographyStreamingLinks", sql, StringComparison.Ordinal);
        Assert.Contains("links.AlbumId = CAST(s.Q_ALBUM_ID AS int)", sql, StringComparison.Ordinal);
        Assert.Contains("links.AlbumSongId = CAST(s.Q_ALBUM_SONG_ID AS int)", sql, StringComparison.Ordinal);
        Assert.Contains("@albumId0", sql, StringComparison.Ordinal);
        Assert.Contains("@albumId17", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("LOWER(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<ArgumentOutOfRangeException>(() => EfProductionSql.CreateDiscographyCatalogSongsSql(0));
    }

    [Fact]
    public void Article_by_ids_sql_expands_equality_to_parameterized_in_list()
    {
        var queries = EfProductionSql.CreateArticlesQueries();
        var expanded = EfArticlesRepository.ExpandArticleIdEqualityToInList(queries.ByIds, 3);

        Assert.Contains("a.Q_ARTICLE_ID IN ({0}, {1}, {2})", expanded, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Q_ARTICLE_ID = {0}", expanded, StringComparison.Ordinal);
        Assert.Contains("ORDER BY a.DATE_CREATED DESC, a.Q_ARTICLE_ID DESC", expanded, StringComparison.Ordinal);

        var sqlite = EfArticlesRepository.ExpandArticleIdEqualityToInList(
            "SELECT Id FROM Articles WHERE IsPublished = 1 AND Id = {0}",
            2);
        Assert.Contains("Id IN ({0}, {1})", sqlite, StringComparison.Ordinal);
    }

    [Fact]
    public void Article_production_sql_splits_list_and_detail_body_projections()
    {
        var queries = EfProductionSql.CreateArticlesQueries();

        Assert.Contains(" AS Slug", queries.Sitemap, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ARTICLE_TEXT", queries.Sitemap, StringComparison.OrdinalIgnoreCase);

        // List/archive: truncated preview only (not full body LOB).
        Assert.Contains(
            $"LEFT(ISNULL(CAST(a.ARTICLE_TEXT AS nvarchar(max)), N''), {EfProductionSql.ArticlesListBodyPreviewChars})",
            queries.Latest,
            StringComparison.Ordinal);
        Assert.Contains(
            $"LEFT(ISNULL(CAST(a.ARTICLE_TEXT AS nvarchar(max)), N''), {EfProductionSql.ArticlesListBodyPreviewChars})",
            queries.ArchivePage,
            StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT(ISNULL(a.ARTICLE_TEXT", queries.Latest, StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT(ISNULL(a.ARTICLE_TEXT", queries.ArchivePage, StringComparison.Ordinal);
        Assert.DoesNotContain("ISNULL(a.ARTICLE_TEXT, '') AS Body", queries.Latest, StringComparison.Ordinal);
        Assert.DoesNotContain("ISNULL(a.ARTICLE_TEXT, '') AS Body", queries.ArchivePage, StringComparison.Ordinal);

        // Detail still loads full body.
        Assert.Contains("ISNULL(CAST(a.ARTICLE_TEXT AS nvarchar(max)), N'') AS Body", queries.ById, StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT(ISNULL(a.ARTICLE_TEXT", queries.ById, StringComparison.Ordinal);
    }

    [Fact]
    public void News_and_article_production_sql_use_parameter_placeholders()
    {
        var news = EfProductionSql.CreateNewsQueries("/*list*/", "/*detail*/");
        Assert.Contains("{0}", news.Latest, StringComparison.Ordinal);
        Assert.Contains("{0}", news.ArchivePage, StringComparison.Ordinal);
        Assert.Contains("{1}", news.ArchivePage, StringComparison.Ordinal);
        Assert.Contains("{0}", news.ById, StringComparison.Ordinal);
        Assert.Contains("Id = {0}", news.ById, StringComparison.Ordinal);
        Assert.Contains("/*list*/", news.Latest, StringComparison.Ordinal);
        Assert.Contains("/*detail*/", news.ById, StringComparison.Ordinal);
        Assert.DoesNotContain("/*detail*/", news.Latest, StringComparison.Ordinal);
        Assert.DoesNotContain("/*list*/", news.ById, StringComparison.Ordinal);

        var articles = EfProductionSql.CreateArticlesQueries();
        Assert.Contains("{0}", articles.Latest, StringComparison.Ordinal);
        Assert.Contains("{0}", articles.ArchivePage, StringComparison.Ordinal);
        Assert.Contains("{1}", articles.ArchivePage, StringComparison.Ordinal);
        Assert.Contains("{0}", articles.ById, StringComparison.Ordinal);
        Assert.Contains("{0}", articles.ByIds, StringComparison.Ordinal);
        Assert.Contains("ORDER BY a.DATE_CREATED DESC, a.Q_ARTICLE_ID DESC", articles.ByIds, StringComparison.Ordinal);
        foreach (var sql in new[] { articles.Latest, articles.ArchivePage, articles.Count, articles.FeedKeys })
        {
            Assert.Contains("e.LegacyArticleId = a.Q_ARTICLE_ID AND e.LiveTitle IS NOT NULL", sql, StringComparison.Ordinal);
            Assert.Contains("a.DISPLAY = 1 AND (e.LegacyArticleId IS NULL OR e.Status <> N'Unpublished')", sql, StringComparison.Ordinal);
        }
        const string date = "COALESCE(CONVERT(datetime2, SWITCHOFFSET(e.LivePublishedAt, '+00:00')), a.DATE_CREATED)";
        Assert.Contains(date + " AS PublishedAt", articles.FeedKeys, StringComparison.Ordinal);
        foreach (var sql in new[] { articles.Latest, articles.ArchivePage })
            Assert.Contains("ORDER BY " + date + " DESC, a.Q_ARTICLE_ID DESC OFFSET", sql, StringComparison.Ordinal);
        var details = EfArticlesRepository.ExpandArticleIdEqualityToInList(articles.ById, 2);
        Assert.Contains("a.Q_ARTICLE_ID IN ({0}, {1})", details, StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT(ISNULL", details, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE_TEXT", articles.FeedKeys, StringComparison.Ordinal);
    }

    [Fact]
    public void News_production_sql_omits_article_lob_from_list_and_sitemap()
    {
        var listCte = PublishedNewsQuery.BuildPublishedNewsCte(includeSlugColumn: true, includeBody: false);
        var detailCte = PublishedNewsQuery.BuildPublishedNewsCte(includeSlugColumn: true, includeBody: true);
        var news = EfProductionSql.CreateNewsQueries(listCte, detailCte);

        // List CTE never touches ARTICLE; empty Body constant for EF materialization only.
        Assert.DoesNotContain("ARTICLE", listCte, StringComparison.Ordinal);
        Assert.Contains("CAST(N'' AS nvarchar(max)) AS Body", listCte, StringComparison.Ordinal);
        Assert.Contains("ISNULL(ARTICLE, '') AS Body", detailCte, StringComparison.Ordinal);

        Assert.DoesNotContain("ARTICLE", news.Latest, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE", news.ArchivePage, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE", news.Sitemap, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE", news.Count, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE", news.ArchivePageByDecade, StringComparison.Ordinal);
        Assert.DoesNotContain("ARTICLE", news.CountByDecade, StringComparison.Ordinal);
        Assert.Contains("PublishedAt >= {0} AND PublishedAt < {1}", news.ArchivePageByDecade, StringComparison.Ordinal);
        Assert.Contains("PublishedAt >= {0} AND PublishedAt < {1}", news.CountByDecade, StringComparison.Ordinal);

        // Detail still projects the real ARTICLE body.
        Assert.Contains("ISNULL(ARTICLE, '') AS Body", news.ById, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandIdEqualityToInList_rewrites_the_single_id_predicate()
    {
        const string byIdSql = "SELECT Id FROM NewsRows WHERE IsPublished = 1 AND Id = {0}";
        Assert.Equal(
            "SELECT Id FROM NewsRows WHERE IsPublished = 1 AND Id IN ({0}, {1}, {2})",
            EfNewsRepository.ExpandIdEqualityToInList(byIdSql, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => EfNewsRepository.ExpandIdEqualityToInList(byIdSql, 0));
        Assert.Throws<InvalidOperationException>(() =>
            EfNewsRepository.ExpandIdEqualityToInList("SELECT Id FROM NewsRows", 2));
    }

}
