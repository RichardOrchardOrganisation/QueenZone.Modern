using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed class EfForumModerationLogRepository(QueenZoneDbContext dbContext) : IForumModerationLogRepository
{
    public async Task AppendAsync(NewForumModerationLog entry, CancellationToken cancellationToken = default)
    {
        dbContext.ForumModerationLogs.Add(new ForumModerationLogEntity
        {
            PostId = entry.PostId,
            TopicId = entry.TopicId,
            Action = entry.Action,
            Result = entry.Result,
            ActorEmail = entry.ActorEmail,
            OccurredAt = entry.OccurredAt,
            AuthorMemberId = entry.AuthorMemberId,
            Details = entry.Details,
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ForumModerationLogEntry>> ListForPostAsync(
        int postId, CancellationToken cancellationToken = default)
    {
        var logs = await dbContext.ForumModerationLogs.AsNoTracking()
            .Where(log => log.PostId == postId)
            .ToListAsync(cancellationToken);
        return logs
            .OrderByDescending(log => log.OccurredAt)
            .ThenByDescending(log => log.Id)
            .Select(log => new ForumModerationLogEntry(
                log.Id, log.PostId, log.TopicId, log.Action, log.Result, log.ActorEmail,
                log.OccurredAt, log.AuthorMemberId, log.Details))
            .ToList();
    }
}
