using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfDiscographyRepositoryTests : IAsyncDisposable
{
    private readonly PublicReadSqliteDatabase database = new();
    private QueenZoneDbContext DbContext => database.Context;

    public EfDiscographyRepositoryTests()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE AlbumList (
                Q_ALBUM_ID INTEGER NOT NULL,
                ALBUM_NAME TEXT NOT NULL,
                release_year INTEGER,
                thumb_url TEXT
            );
            CREATE TABLE AlbumDisplay (
                Q_ALBUM_ID INTEGER NOT NULL,
                ALBUM_NAME TEXT NOT NULL,
                RELEASE_DATE TEXT,
                GENERAL_NOTES TEXT,
                ARTIST_NAME TEXT NOT NULL,
                THUMB_URL TEXT,
                PICTURE_URL TEXT,
                ACTIVE INTEGER NOT NULL
            );
            CREATE TABLE AlbumSong (
                Q_ALBUM_SONG_ID INTEGER NOT NULL,
                SONG_TITLE TEXT NOT NULL,
                IS_SINGLE INTEGER NOT NULL,
                SONG_LYRICS TEXT,
                SONG_NOTES TEXT
            );
            CREATE TABLE DiscographyStreamingLinks (
                Id INTEGER PRIMARY KEY,
                AlbumId INTEGER NOT NULL,
                AlbumSongId INTEGER,
                Provider TEXT NOT NULL,
                ExternalId TEXT NOT NULL,
                Url TEXT NOT NULL,
                Source TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                UpdatedBy TEXT
            );
            """);
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task Discography_maps_list_and_active_album_with_songs()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            INSERT INTO AlbumList (Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url)
            VALUES (1, 'A Night at the Opera', 1975, 'opera.jpg');
            INSERT INTO AlbumDisplay (Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE)
            VALUES (1, 'A Night at the Opera', '1975-11-21', 'Notes', 'Queen', 't.jpg', 'p.jpg', 1);
            INSERT INTO AlbumDisplay (Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE)
            VALUES (2, 'Hidden', '1970-01-01', NULL, 'Queen', NULL, NULL, 0);
            INSERT INTO AlbumSong (Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES)
            VALUES (10, 'Bohemian Rhapsody', 1, 'Is this the real life', 'Single');
            INSERT INTO DiscographyStreamingLinks (AlbumId, AlbumSongId, Provider, ExternalId, Url, Source, UpdatedAtUtc)
            VALUES
                (1, NULL, 'apple-music', '1', 'https://music.apple.com/gb/album/opera/1', 'manual', '2026-01-01'),
                (1, NULL, 'spotify', 'a', 'https://open.spotify.com/album/a', 'imported', '2026-01-01'),
                (1, 10, 'spotify', 't', 'https://open.spotify.com/track/t', 'manual', '2026-01-01'),
                (2, NULL, 'spotify', 'h', 'https://open.spotify.com/album/hidden', 'manual', '2026-01-01');
            """);

        var repository = new EfDiscographyRepository(
            DbContext,
            listSql: "SELECT Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url FROM AlbumList",
            displaySql: id => $"""
                SELECT Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE
                FROM AlbumDisplay WHERE Q_ALBUM_ID = {id}
                """,
            songsSql: id => $"""
                SELECT Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, 'bo-rhap.webp' AS COVER_URL
                FROM AlbumSong
                """);

        var albums = await repository.GetAlbumsAsync();
        Assert.Single(albums);
        Assert.Equal(1, albums[0].AlbumId);
        Assert.Equal("a-night-at-the-opera", albums[0].Slug);
        Assert.Equal(1975, albums[0].ReleaseYear);

        var detail = await repository.GetAlbumByIdAsync(1);
        Assert.NotNull(detail);
        Assert.Equal("Queen", detail.ArtistName);
        Assert.Single(detail.Songs);
        Assert.True(detail.Songs[0].IsSingle);
        Assert.Equal(AlbumCoverUrl.Build("bo-rhap.webp"), detail.Songs[0].CoverUrl);
        Assert.Equal(
            [
                new StreamingLink(StreamingProvider.Spotify, "https://open.spotify.com/album/a"),
                new StreamingLink(StreamingProvider.AppleMusic, "https://music.apple.com/gb/album/opera/1"),
            ],
            detail.StreamingLinks);
        Assert.Equal([new StreamingLink(StreamingProvider.Spotify, "https://open.spotify.com/track/t")], detail.Songs[0].StreamingLinks);

        Assert.Null(await repository.GetAlbumByIdAsync(2));
        Assert.Null(await repository.GetAlbumByIdAsync(99));
    }

    [Fact]
    public async Task Discography_song_catalog_dedupes_same_title_and_keeps_parenthetical()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS AlbumSongByAlbum (
                Q_ALBUM_SONG_ID INTEGER NOT NULL,
                Q_ALBUM_ID INTEGER NOT NULL,
                SONG_TITLE TEXT NOT NULL,
                IS_SINGLE INTEGER NOT NULL,
                SONG_LYRICS TEXT,
                SONG_NOTES TEXT
            );
            INSERT INTO AlbumList (Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url)
            VALUES (10, 'Queen', 1973, NULL), (11, 'Queen II', 1974, NULL), (12, 'A Night at the Opera', 1975, NULL);
            INSERT INTO AlbumDisplay (Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE)
            VALUES
                (10, 'Queen', '1973-07-13', NULL, 'Queen', NULL, NULL, 1),
                (11, 'Queen II', '1974-03-08', NULL, 'Queen', NULL, NULL, 1),
                (12, 'A Night at the Opera', '1975-11-21', NULL, 'Queen', NULL, NULL, 1),
                (13, 'Hidden', '1970-01-01', NULL, 'Queen', NULL, NULL, 0);
            INSERT INTO AlbumSongByAlbum (Q_ALBUM_SONG_ID, Q_ALBUM_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES)
            VALUES
                (101, 10, 'Seven Seas of Rhye', 0, 'Early lyrics', NULL),
                (111, 11, 'Seven Seas of Rhye', 0, 'Later lyrics', 'II notes'),
                (121, 12, 'Death on Two Legs (Dedicated to...)', 0, NULL, NULL),
                (131, 13, 'Seven Seas of Rhye', 0, 'Hidden lyrics', NULL);
            """);

        var repository = new EfDiscographyRepository(
            DbContext,
            listSql: "SELECT Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url FROM AlbumList WHERE Q_ALBUM_ID IN (10, 11, 12)",
            displaySql: id => $"""
                SELECT Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE
                FROM AlbumDisplay WHERE Q_ALBUM_ID = {id}
                """,
            songsSql: id => $"""
                SELECT Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, NULL AS COVER_URL
                FROM AlbumSongByAlbum
                WHERE Q_ALBUM_ID = {id}
                """);

        var songs = await repository.GetSongsAsync();
        Assert.Equal(2, songs.Count);

        var sevenSeas = await repository.GetSongBySlugAsync("seven-seas-of-rhye");
        Assert.NotNull(sevenSeas);
        Assert.Equal("Seven Seas of Rhye", sevenSeas.Title);
        Assert.Equal("Early lyrics", sevenSeas.Lyrics);
        Assert.Equal(2, sevenSeas.Appearances.Count);
        Assert.Equal("II notes", sevenSeas.Appearances[1].Notes);

        var dedicated = await repository.GetSongBySlugAsync("death-on-two-legs-dedicated-to");
        Assert.NotNull(dedicated);
        Assert.Null(await repository.GetSongBySlugAsync("death-on-two-legs"));
    }

    [Fact]
    public async Task Discography_set_based_catalog_matches_album_walk()
    {
        SeedCatalog();
        var fallback = CreateAlbumWalkRepository();
        var expected = await fallback.GetSongBySlugAsync("seven-seas-of-rhye");
        var expectedKeep = await fallback.GetSongBySlugAsync("keep-yourself-alive");
        var repository = CreateSetBasedRepository(DbContext);
        var tracks = await repository.GetActiveAlbumTracksAsync();
        var sevenSeas = SongCatalog.DetailFor(tracks, "seven-seas-of-rhye");
        var keepAlive = SongCatalog.DetailFor(tracks, "keep-yourself-alive");

        SongIdentityTests.AssertSongDetailEqual(expected, sevenSeas);
        SongIdentityTests.AssertSongDetailEqual(expectedKeep, keepAlive);
        Assert.Equal(AlbumCoverUrl.Build("kya.webp"), keepAlive!.CoverUrl);
    }

    [Fact]
    public async Task Discography_set_based_catalog_issues_two_reads()
    {
        SeedCatalog();
        var counter = new CatalogQueryCounter();
        await using var countedDb = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(database.Connection)
            .AddInterceptors(counter)
            .Options);
        var repository = CreateSetBasedRepository(countedDb);

        await repository.GetActiveAlbumTracksAsync();

        Assert.True(counter.Reads <= 2, $"Set-based catalogue issued {counter.Reads} commands.");
    }

    [Fact]
    public async Task Discography_catalog_excludes_hidden_and_maps_track_streaming_links()
    {
        SeedCatalog();
        var repository = CreateSetBasedRepository(DbContext);

        var tracks = await repository.GetActiveAlbumTracksAsync();

        Assert.DoesNotContain(tracks, track => track.AlbumId == 13);
        Assert.Equal(3, tracks.Count);
        Assert.Equal(
            new[]
            {
                new StreamingLink(StreamingProvider.Spotify, "https://open.spotify.com/track/early"),
                new StreamingLink(StreamingProvider.AppleMusic, "https://music.apple.com/track/early"),
            },
            tracks.Single(track => track.AlbumSongId == 101).StreamingLinks);
        Assert.Equal(
            new[] { new StreamingLink(StreamingProvider.Spotify, "https://open.spotify.com/track/later") },
            tracks.Single(track => track.AlbumSongId == 111).StreamingLinks);
        Assert.Empty(tracks.Single(track => track.AlbumSongId == 102).StreamingLinks);
    }

    [Fact]
    public async Task Discography_catalog_returns_empty_when_album_list_is_empty()
    {
        var repository = new EfDiscographyRepository(
            DbContext,
            listSql: "SELECT Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url FROM AlbumList WHERE 1 = 0",
            displaySql: id => $"""
                SELECT Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE
                FROM AlbumDisplay WHERE Q_ALBUM_ID = {id}
                """,
            songsSql: id => $"""
                SELECT Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, NULL AS COVER_URL
                FROM AlbumSong
                WHERE Q_ALBUM_ID = {id}
                """);

        Assert.Empty(await repository.GetActiveAlbumTracksAsync());
        Assert.Empty(await repository.GetSongsAsync());
        Assert.Null(await repository.GetSongBySlugAsync("bohemian-rhapsody"));
    }

    private void SeedCatalog()
    {
        DbContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS AlbumSongByAlbum (
                Q_ALBUM_SONG_ID INTEGER NOT NULL,
                Q_ALBUM_ID INTEGER NOT NULL,
                SONG_TITLE TEXT NOT NULL,
                IS_SINGLE INTEGER NOT NULL,
                SONG_LYRICS TEXT,
                SONG_NOTES TEXT,
                COVER_URL TEXT,
                TRACK_NUMBER INTEGER
            );
            INSERT INTO AlbumList (Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url)
            VALUES (10, 'Queen', 1973, NULL), (11, 'Queen II', 1974, NULL);
            INSERT INTO AlbumDisplay (Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE)
            VALUES
                (10, 'Queen', '1973-07-13', NULL, 'Queen', NULL, NULL, 1),
                (11, 'Queen II', '1974-03-08', NULL, 'Queen', NULL, NULL, 1),
                (13, 'Hidden', '1970-01-01', NULL, 'Queen', NULL, NULL, 0);
            INSERT INTO AlbumSongByAlbum
                (Q_ALBUM_SONG_ID, Q_ALBUM_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, COVER_URL, TRACK_NUMBER)
            VALUES
                (101, 10, 'Seven Seas of Rhye', 0, 'Early lyrics', NULL, NULL, 10),
                (102, 10, 'Keep Yourself Alive', 1, 'KYA lyrics', 'Debut single', 'kya.webp', 1),
                (111, 11, 'Seven Seas of Rhye', 0, 'Later lyrics', 'II notes', NULL, 11),
                (131, 13, 'Seven Seas of Rhye', 0, 'Hidden lyrics', NULL, NULL, 1);
            INSERT INTO DiscographyStreamingLinks
                (AlbumId, AlbumSongId, Provider, ExternalId, Url, Source, UpdatedAtUtc)
            VALUES
                (10, 101, 'apple-music', 'early-apple', 'https://music.apple.com/track/early', 'manual', '2026-10-07'),
                (10, 101, 'spotify', 'early-spotify', 'https://open.spotify.com/track/early', 'manual', '2026-10-07'),
                (11, 111, 'spotify', 'later-spotify', 'https://open.spotify.com/track/later', 'manual', '2026-10-07'),
                (10, NULL, 'spotify', 'album-only', 'https://open.spotify.com/album/debut', 'manual', '2026-10-07');
            """);
    }

    private EfDiscographyRepository CreateAlbumWalkRepository()
    {
        return new EfDiscographyRepository(
            DbContext,
            listSql: "SELECT Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url FROM AlbumList WHERE Q_ALBUM_ID IN (10, 11)",
            displaySql: id => $"""
                SELECT Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE
                FROM AlbumDisplay WHERE Q_ALBUM_ID = {id}
                """,
            songsSql: id => $"""
                SELECT Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, COVER_URL
                FROM AlbumSongByAlbum
                WHERE Q_ALBUM_ID = {id}
                """);
    }

    private static EfDiscographyRepository CreateSetBasedRepository(QueenZoneDbContext context)
    {
        return new EfDiscographyRepository(
            context,
            listSql: "SELECT Q_ALBUM_ID, ALBUM_NAME, release_year, thumb_url FROM AlbumList WHERE Q_ALBUM_ID IN (10, 11)",
            displaySql: id => $"""
                SELECT Q_ALBUM_ID, ALBUM_NAME, RELEASE_DATE, GENERAL_NOTES, ARTIST_NAME, THUMB_URL, PICTURE_URL, ACTIVE
                FROM AlbumDisplay WHERE Q_ALBUM_ID = {id}
                """,
            songsSql: id => $"""
                SELECT Q_ALBUM_SONG_ID, SONG_TITLE, IS_SINGLE, SONG_LYRICS, SONG_NOTES, COVER_URL
                FROM AlbumSongByAlbum
                WHERE Q_ALBUM_ID = {id}
                """,
            catalogSongsSql: _ => $"""
                SELECT
                    s.Q_ALBUM_SONG_ID,
                    s.SONG_TITLE,
                    s.IS_SINGLE,
                    s.SONG_LYRICS,
                    s.SONG_NOTES,
                    s.COVER_URL,
                    s.Q_ALBUM_ID,
                    d.ALBUM_NAME,
                    d.RELEASE_DATE,
                    s.TRACK_NUMBER,
                    links.Provider AS STREAMING_PROVIDER,
                    links.Url AS STREAMING_URL
                FROM AlbumSongByAlbum s
                INNER JOIN AlbumDisplay d ON d.Q_ALBUM_ID = s.Q_ALBUM_ID
                LEFT JOIN DiscographyStreamingLinks links
                    ON links.AlbumId = s.Q_ALBUM_ID AND links.AlbumSongId = s.Q_ALBUM_SONG_ID
                WHERE d.ACTIVE = 1
                """);
    }

    private sealed class CatalogQueryCounter : DbCommandInterceptor
    {
        public int Reads { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Reads++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
