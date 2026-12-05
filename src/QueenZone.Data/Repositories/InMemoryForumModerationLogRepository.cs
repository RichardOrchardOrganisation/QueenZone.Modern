namespace QueenZone.Data;

public sealed class InMemoryForumModerationLogRepository : IForumModerationLogRepository
{
    private readonly List<ForumModerationLogEntry> entries = [];
    private readonly Lock gate = new();
    private long nextId = 1;

    public Task AppendAsync(NewForumModerationLog entry, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            entries.Add(new ForumModerationLogEntry(
                nextId++,
                entry.PostId,
                entry.TopicId,
                entry.Action,
                entry.Result,
                entry.ActorEmail,
                entry.OccurredAt,
                entry.AuthorMemberId,
                entry.Details));
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ForumModerationLogEntry>> ListForPostAsync(
        int postId, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<ForumModerationLogEntry>>(entries
                .Where(entry => entry.PostId == postId)
                .OrderByDescending(entry => entry.OccurredAt)
                .ThenByDescending(entry => entry.Id)
                .ToList());
        }
    }
}
