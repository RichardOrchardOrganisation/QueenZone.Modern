using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumModerationLogRepositoryTests : IAsyncDisposable
{
    private readonly SqliteConnection connection = new($"Data Source=modlog-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
    private readonly QueenZoneDbContext dbContext;
    private readonly EfForumModerationLogRepository repository;

    public ForumModerationLogRepositoryTests()
    {
        connection.Open();
        dbContext = new QueenZoneDbContext(new DbContextOptionsBuilder<QueenZoneDbContext>()
            .UseSqlite(connection).Options);
        dbContext.Database.EnsureCreated();
        repository = new EfForumModerationLogRepository(dbContext);
    }

    [Fact]
    public async Task Append_PersistsWhoWhatWhenAndWhichItem()
    {
        var authorId = Guid.NewGuid();
        var occurred = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await repository.AppendAsync(new NewForumModerationLog(
            42, 7, ForumModerationActions.Approve, nameof(ForumHoldDecisionStatus.Success),
            "admin@test.local", occurred, authorId, "note"));

        var entry = Assert.Single(await repository.ListForPostAsync(42));
        Assert.Equal(42, entry.PostId);
        Assert.Equal(7, entry.TopicId);
        Assert.Equal(ForumModerationActions.Approve, entry.Action);
        Assert.Equal(nameof(ForumHoldDecisionStatus.Success), entry.Result);
        Assert.Equal("admin@test.local", entry.ActorEmail);
        Assert.Equal(occurred, entry.OccurredAt);
        Assert.Equal(authorId, entry.AuthorMemberId);
        Assert.Equal("note", entry.Details);
        Assert.Empty(await repository.ListForPostAsync(43));
    }

    [Fact]
    public async Task ListForPost_OrdersNewestFirst()
    {
        var earlier = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var later = earlier.AddHours(1);
        await repository.AppendAsync(new NewForumModerationLog(
            1, 1, ForumModerationActions.Approve, nameof(ForumHoldDecisionStatus.Success),
            "first@test.local", earlier));
        await repository.AppendAsync(new NewForumModerationLog(
            1, 1, ForumModerationActions.Reject, nameof(ForumHoldDecisionStatus.NotHeld),
            "second@test.local", later));

        var logs = await repository.ListForPostAsync(1);
        Assert.Equal(["second@test.local", "first@test.local"], logs.Select(log => log.ActorEmail));
    }

    [Fact]
    public async Task InMemory_AppendsAndListsByPost()
    {
        var logs = new InMemoryForumModerationLogRepository();
        await logs.AppendAsync(new NewForumModerationLog(
            9, 3, ForumModerationActions.Reject, nameof(ForumHoldDecisionStatus.Success),
            "admin@test.local", DateTimeOffset.UtcNow));
        Assert.Equal(9, Assert.Single(await logs.ListForPostAsync(9)).PostId);
        Assert.Empty(await logs.ListForPostAsync(8));
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }
}
