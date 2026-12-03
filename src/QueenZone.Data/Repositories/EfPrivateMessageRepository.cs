using Microsoft.EntityFrameworkCore;

namespace QueenZone.Data;

public sealed partial class EfPrivateMessageRepository(QueenZoneDbContext dbContext) : IPrivateMessageRepository
{
    public Task<bool> ArchiveConversationAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        SetArchivedAsync(conversationId, memberId, isArchived: true, cancellationToken);

    public Task<bool> UnarchiveConversationAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        SetArchivedAsync(conversationId, memberId, isArchived: false, cancellationToken);

    private async Task<bool> SetArchivedAsync(
        Guid conversationId,
        Guid memberId,
        bool isArchived,
        CancellationToken cancellationToken)
    {
        // Tracked query + mutate + save, matching ReactivateParticipantAsync: ExecuteUpdateAsync bypasses
        // the change tracker and would leave any already-tracked participant instance stale within
        // the same DbContext (e.g. a subsequent reply's own unarchive-on-send within one request).
        var participant = await dbContext.PrivateConversationParticipants
            .SingleOrDefaultAsync(
                p => p.ConversationId == conversationId && p.MemberId == memberId,
                cancellationToken);
        if (participant is null)
        {
            return false;
        }

        participant.IsArchived = isArchived;
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<bool> IsParticipantAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        dbContext.PrivateConversationParticipants
            .AsNoTracking()
            .AnyAsync(p => p.ConversationId == conversationId && p.MemberId == memberId, cancellationToken);

    public async Task MarkConversationReadAsync(
        Guid conversationId,
        Guid memberId,
        long lastReadSortKey,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default)
    {
        // Conditional update so concurrent opens cannot move the cursor backwards.
        await dbContext.PrivateConversationParticipants
            .Where(p =>
                p.ConversationId == conversationId
                && p.MemberId == memberId
                && (p.LastReadSortKey == null || p.LastReadSortKey < lastReadSortKey))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(p => p.LastReadSortKey, lastReadSortKey)
                    .SetProperty(p => p.LastReadAt, readAt),
                cancellationToken);
    }

    public async Task<bool> RemoveConversationAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken = default)
    {
        // Tracked query + mutate + save (not ExecuteUpdateAsync) so this stays consistent with
        // ReactivateParticipantAsync within the same DbContext: bypassing the change tracker would
        // leave an already-tracked participant instance stale for a later reply in the same request.
        var participant = await dbContext.PrivateConversationParticipants
            .SingleOrDefaultAsync(
                p => p.ConversationId == conversationId && p.MemberId == memberId,
                cancellationToken);
        if (participant is null)
        {
            return false;
        }

        participant.IsRemoved = true;
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Guid?> GetOtherParticipantIdAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken = default)
    {
        var conversation = await dbContext.PrivateConversations
            .AsNoTracking()
            .Where(c => c.Id == conversationId
                && (c.MemberLowId == memberId || c.MemberHighId == memberId))
            .Select(c => new { c.MemberLowId, c.MemberHighId })
            .SingleOrDefaultAsync(cancellationToken);
        if (conversation is null)
        {
            return null;
        }

        return conversation.MemberLowId == memberId
            ? conversation.MemberHighId
            : conversation.MemberLowId;
    }

    public Task<bool> HasConversationBetweenAsync(
        Guid memberA,
        Guid memberB,
        CancellationToken cancellationToken = default)
    {
        var (low, high) = OrderPair(memberA, memberB);
        return dbContext.PrivateConversations
            .AsNoTracking()
            .AnyAsync(c => c.MemberLowId == low && c.MemberHighId == high, cancellationToken);
    }

    private bool IsSqliteDatabase() =>
        string.Equals(
            dbContext.Database.ProviderName,
            "Microsoft.EntityFrameworkCore.Sqlite",
            StringComparison.Ordinal);

    private static (Guid Low, Guid High) OrderPair(Guid a, Guid b) =>
        a.CompareTo(b) < 0 ? (a, b) : (b, a);
}
