using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class EfNewsDiscoveryRepositoryTests : IAsyncDisposable
{
    private readonly SqliteConnection connection;
    private readonly QueenZoneDbContext dbContext;
    private readonly EfNewsDiscoveryRepository repository;

    public EfNewsDiscoveryRepositoryTests()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection)
            .Options;
        dbContext = new QueenZoneDbContext(options);
        dbContext.Database.EnsureCreated();
        repository = new EfNewsDiscoveryRepository(dbContext);
    }

    [Fact]
    public async Task Source_lifecycle_supports_lookup_update_and_fetch_timestamp()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            "https://www.queenonline.com/feed",
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            "queen,tour"));

        var fetchedAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
        await repository.MarkSourceFetchedAsync(sourceId, fetchedAt);

        var source = await repository.GetSourceByKeyAsync("queen-online");
        Assert.NotNull(source);
        Assert.Equal(fetchedAt, source.LastFetchedAt);

        await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Official",
            "https://www.queenonline.com/",
            "https://www.queenonline.com/feed",
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            90,
            false,
            "queen"));

        var sources = await repository.GetSourcesAsync(enabledOnly: true);
        Assert.Empty(sources);

        var allSources = await repository.GetSourcesAsync();
        Assert.Single(allSources);
        Assert.Equal("Queen Official", allSources[0].DisplayName);
        Assert.False(allSources[0].Enabled);
    }

    [Fact]
    public async Task CreateCandidate_persists_provenance_and_blocks_duplicate_urls()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "brian-may",
            "Brian May",
            "https://brianmay.com/",
            null,
            NewsDiscoverySourceType.AllowlistedPage,
            NewsDiscoveryTrustTier.Primary,
            120,
            true,
            null));

        var discoveredAt = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        var candidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://brianmay.com/blog/story?utm_source=newsletter",
            "Studio update",
            discoveredAt,
            "Brief update.",
            discoveredAt));

        var candidate = await repository.GetCandidateByIdAsync(candidateId);
        Assert.NotNull(candidate);
        Assert.Equal("https://brianmay.com/blog/story", candidate.CanonicalUrl);

        var duplicateLookup = await repository.GetCandidateByCanonicalUrlHashAsync(candidate!.CanonicalUrlHash);
        Assert.NotNull(duplicateLookup);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
                sourceId,
                "https://brianmay.com/blog/story?fbclid=abc",
                "Duplicate",
                discoveredAt,
                "Duplicate.",
                discoveredAt)));
    }

    [Fact]
    public async Task Candidate_queries_filter_by_status_and_source()
    {
        var primarySourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var secondarySourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "nme",
            "NME",
            "https://www.nme.com/music",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Secondary,
            60,
            true,
            null));

        var discoveredAt = DateTime.UtcNow;
        var primaryCandidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            primarySourceId,
            "https://www.queenonline.com/news/tour",
            "Tour announced",
            discoveredAt,
            "Tour dates.",
            discoveredAt));
        await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            secondarySourceId,
            "https://www.nme.com/music/queen-tour",
            "Queen tour coverage",
            discoveredAt,
            "Press coverage.",
            discoveredAt));

        await repository.TryUpdateCandidateStatusAsync(
            primaryCandidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.NeedsReview));

        var needsReview = await repository.GetCandidatesAsync(NewsCandidateStatus.NeedsReview);
        Assert.Single(needsReview);

        var primaryCandidates = await repository.GetCandidatesAsync(sourceId: primarySourceId);
        Assert.Single(primaryCandidates);

        var all = await repository.GetCandidatesAsync();
        var limited = await repository.GetCandidatesAsync(take: 1);
        Assert.Equal(2, all.Count);
        Assert.Single(limited);
        Assert.Equal(all[0].Id, limited[0].Id);

        Assert.Empty(await repository.GetCandidatesAsync(NewsCandidateStatus.Rejected, take: 5));
    }

    [Fact]
    public async Task TryUpdateCandidateStatus_returns_false_for_missing_or_invalid_transition()
    {
        Assert.False(await repository.TryUpdateCandidateStatusAsync(
            999,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.Rejected)));

        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var candidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/box-set",
            "Box set",
            discoveredAt,
            "Collector edition.",
            discoveredAt));

        Assert.False(await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.PromotedToArticle)));
    }

    [Fact]
    public async Task Evidence_ai_run_and_draft_metadata_round_trip()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var candidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/documentary",
            "New documentary",
            discoveredAt,
            "Official announcement.",
            discoveredAt));

        var evidenceId = await repository.AddCandidateEvidenceAsync(candidateId, new NewsCandidateEvidenceDraft(
            "https://www.queenonline.com/news/documentary",
            "Queen Online",
            NewsDiscoveryTrustTier.Primary,
            "New documentary",
            discoveredAt,
            "Updated excerpt.",
            "\"etag-1\"",
            discoveredAt.AddMinutes(5)));
        var evidence = await repository.GetCandidateEvidenceAsync(candidateId);
        Assert.Equal(2, evidence.Count);
        Assert.Contains(evidence, item => item.Id == evidenceId && item.Excerpt == "Updated excerpt.");

        var startedAt = DateTime.UtcNow;
        var aiRunId = await repository.CreateAiRunAsync(new NewsAiRunCreateRequest(
            candidateId,
            NewsAiRunKind.Triage,
            "openrouter",
            "openai/gpt-4.1-nano",
            "triage-v1",
            startedAt));
        await repository.CompleteAiRunAsync(aiRunId, new NewsAiRunCompletion(
            NewsAiRunStatus.Failed,
            10,
            0,
            null,
            null,
            "Provider timeout",
            startedAt.AddSeconds(30)));

        var draftId = await repository.UpsertDraftAsync(candidateId, new NewsAgentDraftUpsert(
            "Draft title",
            "draft-title",
            "Draft excerpt",
            "Draft body",
            "Source: Queen Online",
            "Official source.",
            "Needs editor review.",
            discoveredAt.AddDays(1),
            aiRunId));
        var updatedDraftId = await repository.UpsertDraftAsync(candidateId, new NewsAgentDraftUpsert(
            "Updated draft title",
            "updated-draft-title",
            "Updated excerpt",
            "Updated body",
            "Source: Queen Online",
            "Official source.",
            "Still needs review.",
            discoveredAt.AddDays(2),
            aiRunId));

        var draft = await repository.GetDraftByCandidateIdAsync(candidateId);
        var runs = await repository.GetAiRunsForCandidateAsync(candidateId);
        Assert.Equal(draftId, updatedDraftId);
        Assert.NotNull(draft);
        Assert.Equal("Updated draft title", draft.ProposedTitle);
        Assert.Single(runs);
        Assert.Equal(NewsAiRunStatus.Failed, runs[0].Status);
        Assert.Equal("Provider timeout", runs[0].ErrorMessage);
    }

    [Fact]
    public async Task MarkSourceFetched_throws_when_source_is_missing() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.MarkSourceFetchedAsync(999, DateTime.UtcNow));

    [Fact]
    public async Task CompleteAiRun_throws_when_run_is_missing() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.CompleteAiRunAsync(
                999,
                new NewsAiRunCompletion(
                    NewsAiRunStatus.Failed,
                    null,
                    null,
                    null,
                    null,
                    "Missing",
                    DateTime.UtcNow)));

    [Fact]
    public async Task FindEarlierDuplicateCandidateAsync_returns_earlier_title_match()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            "https://www.queenonline.com/feed/",
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var firstId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/tour-2026",
            "Queen announce 2026 tour",
            DateTime.UtcNow,
            "Official dates announced.",
            DateTime.UtcNow));
        var secondId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/tour-2026-copy",
            "Queen announce 2026 tour",
            DateTime.UtcNow,
            "Different excerpt.",
            DateTime.UtcNow));

        var duplicate = await repository.FindEarlierDuplicateCandidateAsync(
            secondId,
            "Queen announce 2026 tour",
            null);

        Assert.NotNull(duplicate);
        Assert.Equal(firstId, duplicate.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Duplicate_lookup_uses_strict_discovery_order_and_only_active_matches(bool inMemory)
    {
        INewsDiscoveryRepository repo = inMemory ? new InMemoryNewsDiscoveryRepository(new()) : repository;
        var sourceId = await repo.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "tour", "Tour feed", "https://example.test/", null,
            NewsDiscoverySourceType.Rss, NewsDiscoveryTrustTier.Primary, 60, true, null));
        var now = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        const string title = "Quéen Tour";
        Task<int> Add(string path, int days, string excerpt, string headline = title) =>
            repo.CreateCandidateAsync(new NewsCandidateCreateRequest(sourceId, $"https://example.test/{path}",
                headline, null, excerpt, now.AddDays(days)));
        Task<NewsCandidate?> Find(int id, string? hash = null, string headline = title) =>
            repo.FindEarlierDuplicateCandidateAsync(id, headline, hash);

        var later = await Add("later", 1, "later");
        var first = await Add("first", 0, "first", "  QUÉEN\t  Tour  ");
        var tied = await Add("tie", 0, "different");
        var laterHash = NewsCandidateDedupe.ComputeContentHash(title, "later");
        var firstHash = NewsCandidateDedupe.ComputeContentHash(title, "first");
        Assert.Null(await Find(first));
        Assert.Null(await Find(first, laterHash));
        Assert.Null(await Find(first, firstHash));
        Assert.Null(await Find(later, null, "unrelated"));
        Assert.Null(await Find(int.MaxValue));
        Assert.Equal(first, (await Find(tied))?.Id);
        Assert.Equal(first, (await Find(later, laterHash))?.Id);
        Assert.Equal(first, (await Find(tied, firstHash, "different title"))?.Id);

        await repo.TryUpdateCandidateStatusAsync(first, new(NewsCandidateStatus.Rejected));
        Assert.Null(await Find(tied, firstHash));
        Assert.Equal(tied, (await Find(later, firstHash))?.Id);
        await repo.TryUpdateCandidateStatusAsync(tied, new(NewsCandidateStatus.IgnoredDuplicate));
        Assert.Null(await Find(later));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nonunique_content_hash_prefers_earliest_eligible_content_before_title(bool inMemory)
    {
        INewsDiscoveryRepository repo = inMemory ? new InMemoryNewsDiscoveryRepository(new()) : repository;
        var sourceId = await repo.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "feed", "Test feed", "https://example.test/", null,
            NewsDiscoverySourceType.Rss, NewsDiscoveryTrustTier.Primary, 60, true, null));
        var now = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        Task<int> Add(int offset, string excerpt) => repo.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId, $"https://example.test/{offset}", "Tour", null, excerpt, now.AddMinutes(offset)));
        await Add(0, "other");
        var current = await Add(2, "same");
        var earlier = await Add(1, "same");
        var hash = NewsCandidateDedupe.ComputeContentHash("Tour", "same");
        Assert.Equal(earlier, (await repo.FindEarlierDuplicateCandidateAsync(current, "Tour", hash))?.Id);
        Assert.Equal(earlier, (await repo.GetCandidateByContentHashAsync(hash))?.Id);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(512)]
    public async Task Indexed_title_lookup_has_bounded_reads_and_matches_unkeyed_history(int history)
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "feed", "Test feed", "https://example.test/", null,
            NewsDiscoverySourceType.Rss, NewsDiscoveryTrustTier.Primary, 60, true, null));
        var now = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        Task<int> Add(int id, string title) => repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId, $"https://example.test/{id}", title, null, $"excerpt {id}", now));
        for (var i = 0; i < history; i++)
            await Add(i, $"Other title {i}");
        var first = await Add(history, "  QUÉEN\u00a0 Tour  ");
        const string title = "Quéen tour";
        await Add(history + 1, title);
        var current = await Add(history + 2, title);
        dbContext.ChangeTracker.Clear();
        await dbContext.NewsCandidates.Where(x => x.Id <= first)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.TitleHash, (string?)null));
        Assert.Equal(first, (await repository.FindEarlierDuplicateCandidateAsync(current, title, null))?.Id);
        Assert.Equal(history + 1, await NewsCandidateTitleBackfill.RunAsync(dbContext));
        Assert.Equal(0, await NewsCandidateTitleBackfill.RunAsync(dbContext));

        using var queries = new LookupQueries();
        await using var measured = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection).AddInterceptors(queries).Options);
        var lookup = new EfNewsDiscoveryRepository(measured);
        var result = await lookup.FindEarlierDuplicateCandidateAsync(current, title,
            NewsCandidateDedupe.ComputeContentHash(title, $"excerpt {history + 2}"));
        Assert.Equal(first, result?.Id);
        Assert.Equal("Test feed", result?.SourceDisplayName);
        Assert.Equal(4, queries.Commands.Count);
        Assert.Equal(2, queries.Commands.Sum(command => CountRows(connection, command)));
        var plan = Explain(connection, queries.Commands[^1]);
        Assert.Contains("IX_NewsCandidates_TitleHash_DiscoveredAt_Id", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("SCAN ", plan, StringComparison.Ordinal);
        Assert.Empty(measured.ChangeTracker.Entries());
    }

    // Replay only the captured SELECTs on the same immutable SQLite fixture to measure actual result sets.
    private sealed class LookupQueries : DbCommandInterceptor, IDisposable
    {
        public List<SqliteCommand> Commands { get; } = [];

        public void Dispose()
        {
            foreach (var command in Commands) command.Dispose();
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            var copy = new SqliteCommand(command.CommandText);
            foreach (DbParameter parameter in command.Parameters)
                copy.Parameters.AddWithValue(parameter.ParameterName, parameter.Value);
            Commands.Add(copy);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private static int CountRows(SqliteConnection connection, SqliteCommand command)
    {
        command.Connection = connection;
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read()) count++;
        return count;
    }

    private static string Explain(SqliteConnection connection, SqliteCommand command)
    {
        command.Connection = connection;
        command.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
        using var reader = command.ExecuteReader();
        var lines = new List<string>();
        while (reader.Read()) lines.Add(reader.GetString(3));
        return string.Join(Environment.NewLine, lines);
    }

    [Fact]
    public async Task ListCandidatesForReview_filters_by_status_draft_and_entity()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var candidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/ef-filter-test",
            "Queen EF filter test",
            discoveredAt,
            "Excerpt",
            discoveredAt));
        await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(
                NewsCandidateStatus.NeedsReview,
                ConfidenceScore: 0.91m));
        await repository.UpsertDraftAsync(candidateId, new NewsAgentDraftUpsert(
            "EF filtered draft",
            null,
            "Excerpt",
            "Body",
            null,
            null,
            null,
            null,
            null));
        var aiRunId = await repository.CreateAiRunAsync(new NewsAiRunCreateRequest(
            candidateId,
            NewsAiRunKind.Triage,
            "openrouter",
            "openai/gpt-4.1-nano",
            "triage-v1",
            discoveredAt));
        await repository.CompleteAiRunAsync(aiRunId, new NewsAiRunCompletion(
            NewsAiRunStatus.Succeeded,
            10,
            10,
            0.0001m,
            """{"rationale":"Roger Taylor mentioned.","entities":["Roger Taylor"]}""",
            null,
            discoveredAt));

        var matches = await repository.ListCandidatesForReviewAsync(new NewsCandidateListQuery(
            Status: NewsCandidateStatus.NeedsReview,
            TrustTier: NewsDiscoveryTrustTier.Primary,
            HasDraft: true,
            Entity: "Roger Taylor",
            MinConfidence: 0.9m));

        Assert.Single(matches.Items);
        Assert.Equal(candidateId, matches.Items[0].Id);
        Assert.Equal("EF filtered draft", matches.Items[0].DraftTitle);
    }

    [Fact]
    public async Task ListCandidatesForReviewAsync_pages_results_and_returns_total_count()
    {
        var baseTime = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);

        await SeedNeedsReviewCandidateAsync("https://example.com/ef-page-one", "EF page one", baseTime.AddMinutes(3));
        await SeedNeedsReviewCandidateAsync("https://example.com/ef-page-two", "EF page two", baseTime.AddMinutes(2));
        var thirdId = await SeedNeedsReviewCandidateAsync("https://example.com/ef-page-three", "EF page three", baseTime.AddMinutes(1));

        var firstPage = await repository.ListCandidatesForReviewAsync(new NewsCandidateListQuery(
            Status: NewsCandidateStatus.NeedsReview,
            Page: 1,
            PageSize: 2));
        var secondPage = await repository.ListCandidatesForReviewAsync(new NewsCandidateListQuery(
            Status: NewsCandidateStatus.NeedsReview,
            Page: 2,
            PageSize: 2));

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.Equal(thirdId, secondPage.Items.Single().Id);
    }

    [Fact]
    public async Task ListCandidatesForReviewAsync_clamps_page_size_to_maximum()
    {
        await SeedNeedsReviewCandidateAsync(
            "https://example.com/ef-clamp",
            "EF clamp candidate",
            new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc));

        var page = await repository.ListCandidatesForReviewAsync(new NewsCandidateListQuery(
            Status: NewsCandidateStatus.NeedsReview,
            Page: 1,
            PageSize: 500));

        Assert.Equal(NewsCandidateListQueryDefaults.MaxPageSize, page.PageSize);
        Assert.Single(page.Items);
    }

    private async Task<int> SeedNeedsReviewCandidateAsync(string url, string title, DateTime discoveredAt)
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            $"source-{Guid.NewGuid():N}",
            "Test source",
            "https://example.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var candidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            url,
            title,
            discoveredAt,
            "Excerpt",
            discoveredAt));
        await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(
                NewsCandidateStatus.NeedsReview,
                RelevanceScore: 0.9m,
                ConfidenceScore: 0.9m));
        return candidateId;
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }

    [Fact]
    public async Task GetCandidateByPromotedNewsId_returns_latest_linked_candidate()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var firstCandidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/first",
            "First story",
            discoveredAt,
            "First excerpt.",
            discoveredAt));
        var secondCandidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/second",
            "Second story",
            discoveredAt,
            "Second excerpt.",
            discoveredAt));

        await PromoteCandidateAsync(firstCandidateId, 501);
        await PromoteCandidateAsync(secondCandidateId, 501);

        var linked = await repository.GetCandidateByPromotedNewsIdAsync(501);
        Assert.NotNull(linked);
        Assert.Equal(secondCandidateId, linked.Id);
    }

    [Fact]
    public async Task ClearPromotedNewsLinks_clears_all_matching_candidates()
    {
        var sourceId = await repository.UpsertSourceAsync(new NewsDiscoverySourceDraft(
            "queen-online",
            "Queen Online",
            "https://www.queenonline.com/",
            null,
            NewsDiscoverySourceType.Rss,
            NewsDiscoveryTrustTier.Primary,
            60,
            true,
            null));
        var discoveredAt = DateTime.UtcNow;
        var firstCandidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/clear-first",
            "First story",
            discoveredAt,
            "First excerpt.",
            discoveredAt));
        var secondCandidateId = await repository.CreateCandidateAsync(new NewsCandidateCreateRequest(
            sourceId,
            "https://www.queenonline.com/news/clear-second",
            "Second story",
            discoveredAt,
            "Second excerpt.",
            discoveredAt));

        await PromoteCandidateAsync(firstCandidateId, 502);
        await PromoteCandidateAsync(secondCandidateId, 502);

        await repository.ClearPromotedNewsLinksAsync(502);

        dbContext.ChangeTracker.Clear();
        var first = await dbContext.NewsCandidates.AsNoTracking().SingleAsync(candidate => candidate.Id == firstCandidateId);
        var second = await dbContext.NewsCandidates.AsNoTracking().SingleAsync(candidate => candidate.Id == secondCandidateId);
        Assert.Null(first.PromotedNewsId);
        Assert.Null(second.PromotedNewsId);
    }

    private async Task PromoteCandidateAsync(int candidateId, int promotedNewsId)
    {
        await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.NeedsReview));
        await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.Drafted, ConfidenceScore: 0.9m));
        await repository.TryUpdateCandidateStatusAsync(
            candidateId,
            new NewsCandidateStatusUpdate(NewsCandidateStatus.PromotedToArticle, PromotedNewsId: promotedNewsId));
    }
}
