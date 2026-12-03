using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed partial class EfPrivateMessageRepository
{
    public Task<PrivateInboxPage> GetInboxAsync(
        Guid memberId,
        int page = 1,
        int pageSize = PrivateMessageLimits.InboxPageSize,
        CancellationToken cancellationToken = default) =>
        GetInboxCoreAsync(memberId, page, pageSize, isArchived: false, cancellationToken);

    public Task<PrivateInboxPage> GetArchivedInboxAsync(
        Guid memberId,
        int page = 1,
        int pageSize = PrivateMessageLimits.InboxPageSize,
        CancellationToken cancellationToken = default) =>
        GetInboxCoreAsync(memberId, page, pageSize, isArchived: true, cancellationToken);

    private async Task<PrivateInboxPage> GetInboxCoreAsync(
        Guid memberId,
        int page,
        int pageSize,
        bool isArchived,
        CancellationToken cancellationToken)
    {
        // Ranking and unread counts stay in SQL; no message history is materialised.
        var participants = dbContext.PrivateConversationParticipants
            .AsNoTracking()
            .Where(p => p.MemberId == memberId && p.IsArchived == isArchived && !p.IsRemoved);
        var totalCount = await participants.CountAsync(cancellationToken);
        (page, pageSize) = PrivateMessagePaging.NormalizeInbox(page, pageSize, totalCount);
        var pageRows = await BuildInboxPageQuery(participants, memberId, page, pageSize)
            .ToListAsync(cancellationToken);

        return new PrivateInboxPage(MapInboxWithUnread(pageRows), totalCount, page, pageSize);
    }

    private IQueryable<InboxPageRowWithUnread> BuildInboxPageQuery(
        IQueryable<PrivateConversationParticipantEntity> participants,
        Guid memberId,
        int page,
        int pageSize)
    {
        // Unread count is folded into this projection (a correlated scalar subquery SQL Server
        // executes as an APPLY within the same SELECT) so the page and its unread counts come back
        // in one round trip instead of two.
        return participants
            .OrderByDescending(p => p.Conversation!.LastMessageSortKey)
            .ThenByDescending(p => p.ConversationId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new InboxPageRowWithUnread(
                p.ConversationId,
                p.Conversation!.LastMessagePreview,
                p.Conversation.LastMessageAt,
                p.Conversation.MemberLowId == memberId
                    ? (p.Conversation.MemberHigh != null ? p.Conversation.MemberHigh.DisplayName : string.Empty)
                    : (p.Conversation.MemberLow != null ? p.Conversation.MemberLow.DisplayName : string.Empty),
                p.Conversation.MemberLowId == memberId
                    ? p.Conversation.MemberHighId
                    : p.Conversation.MemberLowId,
                dbContext.PrivateMessages.Count(m =>
                    m.ConversationId == p.ConversationId
                    && m.SenderMemberId != memberId
                    && (p.LastReadSortKey == null || m.SortKey > p.LastReadSortKey))));
    }

    public Task<int> CountUnreadConversationsAsync(
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        CountUnreadConversationsSqlAsync(memberId, cancellationToken);

    public async Task<PrivateConversationDetail?> GetConversationAsync(
        Guid conversationId,
        Guid memberId,
        int? page = null,
        int pageSize = PrivateMessageLimits.ConversationPageSize,
        CancellationToken cancellationToken = default)
    {
        pageSize = Math.Clamp(pageSize, 1, PrivateMessageLimits.MaxConversationPageSize);

        // Participant and conversation (with both member navigations) in one round trip, via the
        // participant's Conversation navigation, instead of two separate SingleOrDefaultAsync calls.
        var participant = await dbContext.PrivateConversationParticipants
            .AsNoTracking()
            .Include(p => p.Conversation!.MemberLow)
            .Include(p => p.Conversation!.MemberHigh)
            .SingleOrDefaultAsync(
                p => p.ConversationId == conversationId && p.MemberId == memberId,
                cancellationToken);
        if (participant?.Conversation is null)
        {
            return null;
        }

        var conversation = participant.Conversation;

        var (otherId, otherName) = GetOtherParticipant(conversation, memberId);

        var totalCount = await dbContext.PrivateMessages
            .AsNoTracking()
            .CountAsync(m => m.ConversationId == conversationId, cancellationToken);
        var (effectivePage, useLatestWindow) = PrivateMessagePaging.NormalizeConversation(page, pageSize, totalCount);
        var messageRows = await LoadConversationWindowAsync(
            conversationId, effectivePage, pageSize, useLatestWindow, cancellationToken);

        var reportedIds = await LoadReportedMessageIdsAsync(
            conversationId,
            memberId,
            messageRows.Select(m => m.Id),
            cancellationToken);
        var items = MapConversationMessages(messageRows, memberId, reportedIds);

        return new PrivateConversationDetail(
            conversationId,
            otherId,
            otherName,
            items,
            totalCount,
            effectivePage,
            pageSize);
    }

    private static (Guid Id, string DisplayName) GetOtherParticipant(
        PrivateConversationEntity conversation,
        Guid memberId)
    {
        var isLowMember = conversation.MemberLowId == memberId;
        var otherId = isLowMember ? conversation.MemberHighId : conversation.MemberLowId;
        var otherName = isLowMember ? conversation.MemberHigh?.DisplayName : conversation.MemberLow?.DisplayName;
        return (otherId, string.IsNullOrWhiteSpace(otherName) ? "Unknown member" : otherName);
    }

    private static IReadOnlyList<PrivateMessageItem> MapConversationMessages(
        IReadOnlyList<ConversationMessageRow> messageRows,
        Guid memberId,
        HashSet<Guid> reportedIds) =>
        messageRows
            .Select(m => new PrivateMessageItem(
                m.Id,
                m.SenderMemberId,
                string.IsNullOrWhiteSpace(m.SenderName) ? "Unknown member" : m.SenderName,
                m.Body,
                m.CreatedAt,
                m.SenderMemberId == memberId,
                m.SortKey,
                reportedIds.Contains(m.Id)))
            .ToList();

    private async Task<List<ConversationMessageRow>> LoadConversationWindowAsync(
        Guid conversationId,
        int effectivePage,
        int pageSize,
        bool useLatestWindow,
        CancellationToken cancellationToken)
    {
        List<ConversationMessageRow> messageRows;
        if (useLatestWindow)
        {
            var latestRows = await dbContext.PrivateMessages
                .AsNoTracking()
                .Where(m => m.ConversationId == conversationId)
                .OrderByDescending(m => m.SortKey)
                .Take(pageSize)
                .Select(m => new ConversationMessageRow(
                    m.Id,
                    m.SenderMemberId,
                    m.Sender != null ? m.Sender.DisplayName : string.Empty,
                    m.Body,
                    m.CreatedAt,
                    m.SortKey))
                .ToListAsync(cancellationToken);
            messageRows = latestRows
                .OrderBy(m => m.SortKey)
                .ToList();
        }
        else
        {
            messageRows = await dbContext.PrivateMessages
                .AsNoTracking()
                .Where(m => m.ConversationId == conversationId)
                .OrderBy(m => m.SortKey)
                .Skip((effectivePage - 1) * pageSize)
                .Take(pageSize)
                .Select(m => new ConversationMessageRow(
                    m.Id,
                    m.SenderMemberId,
                    m.Sender != null ? m.Sender.DisplayName : string.Empty,
                    m.Body,
                    m.CreatedAt,
                    m.SortKey))
                .ToListAsync(cancellationToken);
        }

        return messageRows;
    }

    private async Task<int> CountUnreadConversationsSqlAsync(
        Guid memberId,
        CancellationToken cancellationToken)
    {
        // Join + Distinct/Count instead of a per-row correlated Any() subquery. Same shape on
        // SQLite and SQL Server because the predicates use SortKey (bigint), not DateTimeOffset.
        return await (
            from m in dbContext.PrivateMessages.AsNoTracking()
            join p in dbContext.PrivateConversationParticipants.AsNoTracking()
                on m.ConversationId equals p.ConversationId
            where p.MemberId == memberId
                && !p.IsArchived
                && !p.IsRemoved
                && m.SenderMemberId != memberId
                && (p.LastReadSortKey == null || m.SortKey > p.LastReadSortKey)
            select m.ConversationId)
            .Distinct()
            .CountAsync(cancellationToken);
    }

    private static IReadOnlyList<PrivateConversationListItem> MapInboxWithUnread(
        IReadOnlyList<InboxPageRowWithUnread> pageRows) =>
        pageRows
            .Select(r => new PrivateConversationListItem(
                r.ConversationId,
                r.OtherId,
                string.IsNullOrWhiteSpace(r.OtherDisplayName) ? "Unknown member" : r.OtherDisplayName,
                r.Preview,
                r.LastMessageAt,
                r.UnreadCount > 0,
                r.UnreadCount))
            .ToList();

    private async Task<HashSet<Guid>> LoadReportedMessageIdsAsync(
        Guid conversationId,
        Guid reporterMemberId,
        IEnumerable<Guid> messageIds,
        CancellationToken cancellationToken)
    {
        var ids = messageIds.ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var reported = await dbContext.PrivateMessageReports
            .AsNoTracking()
            .Where(r =>
                r.ConversationId == conversationId
                && r.ReporterMemberId == reporterMemberId
                && ids.Contains(r.MessageId))
            .Select(r => r.MessageId)
            .ToListAsync(cancellationToken);
        return reported.ToHashSet();
    }

    private sealed record InboxPageRowWithUnread(
        Guid ConversationId,
        string Preview,
        DateTimeOffset LastMessageAt,
        string OtherDisplayName,
        Guid OtherId,
        int UnreadCount);

    private sealed record ConversationMessageRow(
        Guid Id,
        Guid SenderMemberId,
        string SenderName,
        string Body,
        DateTimeOffset CreatedAt,
        long SortKey);
}
