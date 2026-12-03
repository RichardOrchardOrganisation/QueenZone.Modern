using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed partial class EfPrivateMessageRepository
{
    public Task<int> CountMessagesBySenderSinceAsync(
        Guid senderMemberId,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default) =>
        CountMessagesSinceAsync(
            dbContext.PrivateMessages.AsNoTracking().Where(message => message.SenderMemberId == senderMemberId),
            sinceUtc,
            cancellationToken);

    public Task<int> CountIdenticalMessagesBySenderSinceAsync(
        Guid senderMemberId,
        string body,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default) =>
        CountMessagesSinceAsync(
            dbContext.PrivateMessages.AsNoTracking()
                .Where(message => message.SenderMemberId == senderMemberId && message.Body == body),
            sinceUtc,
            cancellationToken);

    private async Task<int> CountMessagesSinceAsync(
        IQueryable<PrivateMessageEntity> messages,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        if (!IsSqliteDatabase())
        {
            return await messages.CountAsync(message => message.CreatedAt >= sinceUtc, cancellationToken);
        }

        // SQLite cannot translate DateTimeOffset ranges. Keep sender/body filtering in SQL
        // and materialise only timestamps, exactly as the two original test-provider paths did.
        var createdAtValues = await messages.Select(message => message.CreatedAt).ToListAsync(cancellationToken);
        return createdAtValues.Count(createdAt => createdAt >= sinceUtc);
    }

    public Task<int> CountDistinctNewRecipientsSinceAsync(
        Guid senderMemberId,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default) =>
        IsSqliteDatabase()
            ? CountDistinctNewRecipientsSinceInMemoryAsync(senderMemberId, sinceUtc, cancellationToken)
            : dbContext.PrivateMessages
                .AsNoTracking()
                .Where(message => message.SenderMemberId == senderMemberId && message.CreatedAt >= sinceUtc)
                .Join(
                    dbContext.PrivateConversations.AsNoTracking().Where(c => c.CreatedAt >= sinceUtc),
                    message => message.ConversationId,
                    conversation => conversation.Id,
                    (message, conversation) => message.ConversationId)
                .Distinct()
                .CountAsync(cancellationToken);

    // Distinct new recipients also requires conversation creation time, so it deliberately
    // retains its separate SQL join and SQLite two-stage filtering rather than counting messages.
    private async Task<int> CountDistinctNewRecipientsSinceInMemoryAsync(
        Guid senderMemberId,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        var senderRows = await dbContext.PrivateMessages
            .AsNoTracking()
            .Where(message => message.SenderMemberId == senderMemberId)
            .Select(message => new { message.ConversationId, message.CreatedAt })
            .ToListAsync(cancellationToken);

        var recentConversationIds = senderRows
            .Where(row => row.CreatedAt >= sinceUtc)
            .Select(row => row.ConversationId)
            .Distinct()
            .ToList();
        if (recentConversationIds.Count == 0)
        {
            return 0;
        }

        var conversationCreatedAtValues = await dbContext.PrivateConversations
            .AsNoTracking()
            .Where(conversation => recentConversationIds.Contains(conversation.Id))
            .Select(conversation => new { conversation.Id, conversation.CreatedAt })
            .ToListAsync(cancellationToken);

        return conversationCreatedAtValues.Count(row => row.CreatedAt >= sinceUtc);
    }
}
