namespace QueenZone.Data;

/// <summary>
/// Production SQL Server query text for EF public-read repositories.
/// Dynamic ints use EF <c>{0}</c> placeholders (passed to <c>SqlQueryRaw</c>), not string interpolation.
/// </summary>
internal static class EfProductionSql
{
    /// <summary>
    /// Characters of <c>ARTICLE_TEXT</c> pulled for list/archive excerpt derivation only.
    /// Full body remains detail-only so archive pages do not stream entire LOBs.
    /// </summary>
    internal const int ArticlesListBodyPreviewChars = 2000;

    public static (
        string Latest,
        string Count,
        string ArchivePage,
        string ById,
        string Sitemap,
        string FeedKeys,
        string ByIds)
        CreateArticlesQueries()
    {
        // List/archive: truncated ARTICLE_TEXT only (enough for GetExcerpt). Detail: full body.
        var listSelect = $"""
            SELECT
                CAST(a.Q_ARTICLE_ID AS int) AS Id,
                a.ARTICLE_NAME AS Title,
                LEFT(ISNULL(CAST(a.ARTICLE_TEXT AS nvarchar(max)), N''), {ArticlesListBodyPreviewChars}) AS Body,
                a.DATE_CREATED AS PublishedAt,
                NULLIF(LTRIM(RTRIM(a.SOURCE)), '') AS Source,
                NULLIF(LTRIM(RTRIM(c.ARTICLE_CATEGORY)), '') AS CategoryName,
                CAST(CASE WHEN a.DISPLAY = 1 THEN 1 ELSE 0 END AS bit) AS IsPublished
            FROM Q_ARTICLE_T a
            LEFT JOIN Q_ARTICLE_CATEGORY_T c
                ON c.Q_ARTICLE_CAT_ID = a.Q_ARTICLE_CATEGORY_ID
            """;

        // Only live snapshots can hide or move an archive row. Draft-only edits have no public effect.
        const string visible = $"""
            LEFT JOIN EditorialArticles e ON e.LegacyArticleId = a.Q_ARTICLE_ID AND e.LiveTitle IS NOT NULL
            WHERE a.DISPLAY = 1 AND (e.LegacyArticleId IS NULL OR e.Status <> N'{EditorialArticleStatus.Unpublished}')
            """;
        const string date = "COALESCE(CONVERT(datetime2, SWITCHOFFSET(e.LivePublishedAt, '+00:00')), a.DATE_CREATED)";
        var ordered = $"{listSelect} {visible} ORDER BY {date} DESC, a.Q_ARTICLE_ID DESC";
        listSelect += " WHERE a.DISPLAY = 1";

        const string detailSelect = """
            SELECT
                CAST(a.Q_ARTICLE_ID AS int) AS Id,
                a.ARTICLE_NAME AS Title,
                ISNULL(CAST(a.ARTICLE_TEXT AS nvarchar(max)), N'') AS Body,
                a.DATE_CREATED AS PublishedAt,
                NULLIF(LTRIM(RTRIM(a.SOURCE)), '') AS Source,
                NULLIF(LTRIM(RTRIM(c.ARTICLE_CATEGORY)), '') AS CategoryName,
                CAST(CASE WHEN a.DISPLAY = 1 THEN 1 ELSE 0 END AS bit) AS IsPublished
            FROM Q_ARTICLE_T a
            LEFT JOIN Q_ARTICLE_CATEGORY_T c
                ON c.Q_ARTICLE_CAT_ID = a.Q_ARTICLE_CATEGORY_ID
            WHERE a.DISPLAY = 1
            """;

        return (
            ordered + " OFFSET 0 ROWS FETCH NEXT {0} ROWS ONLY",
            $"SELECT COUNT(*) AS Value FROM Q_ARTICLE_T a {visible}",
            ordered + " OFFSET {0} ROWS FETCH NEXT {1} ROWS ONLY",
            detailSelect + """

                  AND a.Q_ARTICLE_ID = {0}
                """,
            """
            SELECT
                CAST(a.Q_ARTICLE_ID AS int) AS Id,
                a.ARTICLE_NAME AS Title,
                a.DATE_CREATED AS PublishedAt,
                CAST(NULL AS nvarchar(200)) AS Slug
            FROM Q_ARTICLE_T a
            WHERE a.DISPLAY = 1
            ORDER BY a.DATE_CREATED DESC, a.Q_ARTICLE_ID DESC
            """,
            $"SELECT CAST(a.Q_ARTICLE_ID AS int) AS Id, {date} AS PublishedAt FROM Q_ARTICLE_T a {visible} ORDER BY PublishedAt DESC, a.Q_ARTICLE_ID DESC",
            listSelect + """

                  AND a.Q_ARTICLE_ID = {0}
                ORDER BY a.DATE_CREATED DESC, a.Q_ARTICLE_ID DESC
                """);
    }

    /// <summary>
    /// Builds public news SQL. List/count/sitemap use a body-free CTE; detail uses a CTE with body.
    /// </summary>
    /// <param name="listCte">CTE without <c>Body</c>/<c>ARTICLE</c> (from <see cref="PublishedNewsQuery.BuildPublishedNewsCte"/> with <c>includeBody: false</c>).</param>
    /// <param name="detailCte">CTE with full body ( <c>includeBody: true</c> ).</param>
    public static (
        string Latest,
        string Count,
        string ArchivePage,
        string ById,
        string Sitemap,
        string ArchivePageByDecade,
        string CountByDecade,
        string YearRange)
        CreateNewsQueries(string listCte, string detailCte) =>
        (
            // $$ raw strings: {{expr}} interpolates; single {0} stays a literal EF parameter placeholder.
            listCte + $$"""

                SELECT TOP ({0})
                    Id,
                    Title,
                    Excerpt,
                    Body,
                    PublishedAt,
                    SourceUrl,
                    IsPublished,
                    Slug,
                    ImageBlobKey,
                    ImageGalleryPicId,
                    ForumTopicId
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                ORDER BY PublishedAt DESC, Id DESC
                """,
            listCte + $$"""

                SELECT COUNT(*) AS Value
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                """,
            listCte + $$"""

                SELECT
                    Id,
                    Title,
                    Excerpt,
                    Body,
                    PublishedAt,
                    SourceUrl,
                    IsPublished,
                    Slug,
                    ImageBlobKey,
                    ImageGalleryPicId,
                    ForumTopicId
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                ORDER BY PublishedAt DESC, Id DESC
                OFFSET {0} ROWS FETCH NEXT {1} ROWS ONLY
                """,
            detailCte + $$"""

                SELECT
                    Id,
                    Title,
                    Excerpt,
                    Body,
                    PublishedAt,
                    SourceUrl,
                    IsPublished,
                    Slug,
                    ImageBlobKey,
                    ImageGalleryPicId,
                    ForumTopicId
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                  AND Id = {0}
                """,
            listCte + $$"""

                SELECT
                    Id,
                    Title,
                    PublishedAt,
                    Slug
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                ORDER BY PublishedAt DESC, Id DESC
                """,
            // Decade filter: {0} = inclusive start (UTC datetime), {1} = exclusive end, {2} = OFFSET, {3} = FETCH.
            listCte + $$"""

                SELECT
                    Id,
                    Title,
                    Excerpt,
                    Body,
                    PublishedAt,
                    SourceUrl,
                    IsPublished,
                    Slug,
                    ImageBlobKey,
                    ImageGalleryPicId,
                    ForumTopicId
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                  AND PublishedAt >= {0} AND PublishedAt < {1}
                ORDER BY PublishedAt DESC, Id DESC
                OFFSET {2} ROWS FETCH NEXT {3} ROWS ONLY
                """,
            // Decade filter: {0} = inclusive start (UTC datetime), {1} = exclusive end.
            listCte + $$"""

                SELECT COUNT(*) AS Value
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                  AND PublishedAt >= {0} AND PublishedAt < {1}
                """,
            // Feeds the mobile year-rail scrubber's tick-mark range (issue #886).
            listCte + $$"""

                SELECT
                    MIN(PublishedAt) AS MinPublishedAt,
                    MAX(PublishedAt) AS MaxPublishedAt
                FROM PublishedNews
                WHERE {{PublishedNewsQuery.LatestRowFilter}}
                """);

    public static (string ListSql, Func<int, FormattableString> DisplaySql, Func<int, FormattableString> SongsSql)
        CreateDiscographyQueries() =>
        (
            "EXEC Q_ALBUM_LIST_SP",
            static id => $"EXEC Q_ALBUM_T_DISPLAY_SP @Q_ALBUM_ID = {id}",
            // Direct read instead of Q_ALBUM_SONG_T_LIST_SP: that proc orders by identity and
            // predates TRACK_NUMBER / COVER_URL. Casts keep smallint/tinyint off the int row model.
            static id => $"""
                SELECT
                    CAST(s.Q_ALBUM_SONG_ID AS int) AS Q_ALBUM_SONG_ID,
                    s.SONG_TITLE,
                    CAST(s.IS_SINGLE AS int) AS IS_SINGLE,
                    s.SONG_LYRICS,
                    s.SONG_NOTES,
                    s.COVER_URL
                FROM dbo.Q_ALBUM_SONG_T s
                WHERE s.Q_ALBUM_ID = {id}
                ORDER BY ISNULL(s.TRACK_NUMBER, 32767), s.Q_ALBUM_SONG_ID
                """);

    /// <summary>
    /// Set-based tracklist for every active album id from <c>Q_ALBUM_LIST_SP</c>.
    /// Parameter names are <c>@albumId0</c> … <c>@albumId{n-1}</c>.
    /// </summary>
    public static string CreateDiscographyCatalogSongsSql(int albumCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(albumCount);

        var parameters = string.Join(
            ", ",
            Enumerable.Range(0, albumCount).Select(index => "@albumId" + index));
        return $"""
            SELECT
                CAST(s.Q_ALBUM_SONG_ID AS int) AS Q_ALBUM_SONG_ID,
                s.SONG_TITLE,
                CAST(s.IS_SINGLE AS int) AS IS_SINGLE,
                s.SONG_LYRICS,
                s.SONG_NOTES,
                s.COVER_URL,
                CAST(s.Q_ALBUM_ID AS int) AS Q_ALBUM_ID,
                a.ALBUM_NAME,
                a.RELEASE_DATE,
                CAST(s.TRACK_NUMBER AS int) AS TRACK_NUMBER,
                links.Provider AS STREAMING_PROVIDER,
                links.Url AS STREAMING_URL
            FROM dbo.Q_ALBUM_SONG_T s
            INNER JOIN dbo.Q_ALBUM_T a ON CAST(a.Q_ALBUM_ID AS int) = CAST(s.Q_ALBUM_ID AS int)
            LEFT JOIN dbo.DiscographyStreamingLinks links
                ON links.AlbumId = CAST(s.Q_ALBUM_ID AS int)
               AND links.AlbumSongId = CAST(s.Q_ALBUM_SONG_ID AS int)
            WHERE a.ACTIVE = 1
              AND CAST(s.Q_ALBUM_ID AS int) IN ({parameters})
            ORDER BY ISNULL(s.TRACK_NUMBER, 32767), s.Q_ALBUM_SONG_ID
            """;
    }

    public static (bool UseProcs, string PageSelect, string CountSql, Func<int, FormattableString> ByIdSql)
        CreateFanPerformanceQueries() =>
        (
            true,
            string.Empty,
            "SELECT COUNT(*) AS Value FROM dbo.Q_STAGE_T WHERE DISPLAY = 1",
            static id => $"""
                SELECT Q_STAGE_ID, TITLE, PERFORMED_BY, DESCRIPTION, URL, thesize, DATE_ADDED
                FROM dbo.Q_STAGE_T
                WHERE Q_STAGE_ID = {id} AND DISPLAY = 1
                """);

    public static PhotoSqlQueries CreatePhotoQueries() => PhotoSqlQueries.CreateProduction();

    public static Func<string, FormattableString> CreateMemberLookupSql() =>
        email => $"""
            SELECT USER_ID, USERNAME
            FROM dbo.USERS_T
            WHERE EMAIL = {email}
            ORDER BY USERNAME, USER_ID
            """;

    public static Func<int, FormattableString> CreateMemberLookupByUserIdSql() =>
        userId => $"""
            SELECT TOP 1 USER_ID, USERNAME
            FROM dbo.USERS_T
            WHERE USER_ID = {userId}
            """;

    public static Func<int, FormattableString> CreateForumArchiveAuthorSummarySql() =>
        legacyUserId => $"""
            SELECT LegacyUserId, DisplayName, MemberSince, PostCount
            FROM dbo.ModernForumArchiveAuthorSummary
            WHERE LegacyUserId = {legacyUserId}
            """;

    public static (string ListSql, Func<short, FormattableString> DetailSql) CreateBiographyQueries() =>
        (
            "EXEC Q_BIO_LIST_SP",
            static id => $"EXEC Q_BIO_DISPLAY_SP @Q_BIO_ID = {id}");
}
