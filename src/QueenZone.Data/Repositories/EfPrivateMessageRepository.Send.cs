using Microsoft.EntityFrameworkCore;
using QueenZone.Data.Entities;

namespace QueenZone.Data;

public sealed partial class EfPrivateMessageRepository
{
    private const int MaxUniqueConflictRetries = 3;

    public async Task<PrivateMessageSendResult> SendNewOrExistingAsync(
        Guid senderMemberId,
        Guid recipientMemberId,
        string body,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken = default)
    {
        body = NormalizeBody(body);

        var recipientExists = await dbContext.MemberAccounts
            .AsNoTracking()
            .AnyAsync(m => m.Id == recipientMemberId, cancellationToken);
        if (!recipientExists)
        {
            return PrivateMessageSendResult.Failure(PrivateMessageSendOutcome.RecipientNotFound, PrivateMessageSendText.RecipientNotFound);
        }

        var preview = TruncatePreview(body);
        for (var attempt = 1; attempt <= MaxUniqueConflictRetries; attempt++)
        {
            try
            {
                var conversationId = await SendOnceAsync(
                    senderMemberId,
                    recipientMemberId,
                    body,
                    preview,
                    sentAt,
                    cancellationToken);
                return PrivateMessageSendResult.Sent(conversationId);
            }
            catch (DbUpdateException ex) when (ex.IsUniqueConstraintViolation() && attempt < MaxUniqueConflictRetries)
            {
                dbContext.ChangeTracker.Clear();
            }
        }

        return PrivateMessageSendResult.Failure(PrivateMessageSendOutcome.Failed, "Unable to start the conversation. Please try again.");
    }

    public async Task<PrivateMessageSendResult> ReplyAsync(
        Guid conversationId,
        Guid senderMemberId,
        string body,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken = default)
    {
        body = NormalizeBody(body);

        var isParticipant = await IsParticipantAsync(conversationId, senderMemberId, cancellationToken);
        if (!isParticipant)
        {
            return PrivateMessageSendResult.Failure(
                PrivateMessageSendOutcome.NotAParticipant,
                PrivateMessageSendText.NotAParticipant);
        }

        var preview = TruncatePreview(body);
        // Explicit transactions must run through the configured execution strategy so Azure SQL
        // can retry the entire unit of work rather than rejecting a user-started transaction.
        // Join an ambient idempotency transaction when present so the receipt commits with the message.
        return await QueenZoneDbTransactions.ExecuteAsync(
            dbContext,
            async innerCt =>
            {
                var conversation = await LockConversationForWriteAsync(conversationId, innerCt);
                if (conversation is null)
                {
                    return PrivateMessageSendResult.Failure(PrivateMessageSendOutcome.ConversationNotFound, PrivateMessageSendText.ConversationNotFound);
                }

                var message = new PrivateMessageEntity
                {
                    Id = Guid.NewGuid(),
                    ConversationId = conversationId,
                    SenderMemberId = senderMemberId,
                    Body = body,
                    CreatedAt = sentAt,
                };
                await PrepareMessageSortKeyAsync(message, innerCt);
                dbContext.PrivateMessages.Add(message);

                await ReactivateParticipantAsync(conversationId, conversation.MemberLowId, innerCt);
                await ReactivateParticipantAsync(conversationId, conversation.MemberHighId, innerCt);
                await dbContext.SaveChangesAsync(innerCt);

                await UpdateConversationSummaryForInsertedMessageAsync(
                    message,
                    preview,
                    innerCt);

                return PrivateMessageSendResult.Sent(conversationId);
            },
            cancellationToken);
    }

    private async Task<Guid> SendOnceAsync(
        Guid senderMemberId,
        Guid recipientMemberId,
        string body,
        string preview,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken)
    {
        var (low, high) = OrderPair(senderMemberId, recipientMemberId);
        // See ReplyAsync: retry the complete transaction when SQL Server reports a transient fault.
        // Join an ambient idempotency transaction when present so the receipt commits with the message.
        return await QueenZoneDbTransactions.ExecuteAsync(
            dbContext,
            async innerCt =>
            {
                var conversation = await LockConversationForWriteAsync(low, high, innerCt);

                if (conversation is null)
                {
                    return await SendFirstMessageAsync(senderMemberId, recipientMemberId, body, preview, sentAt, innerCt);
                }

                return await SendExistingMessageAsync(conversation.Id, senderMemberId, recipientMemberId, body, preview, sentAt, innerCt);
            },
            cancellationToken);
    }

    // Both send operations run inside SendOnceAsync's transaction, including both saves.
    private async Task<Guid> SendFirstMessageAsync(
        Guid senderMemberId,
        Guid recipientMemberId,
        string body,
        string preview,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken)
    {
        var (low, high) = OrderPair(senderMemberId, recipientMemberId);
        var conversation = new PrivateConversationEntity
        {
            Id = Guid.NewGuid(),
            MemberLowId = low,
            MemberHighId = high,
            CreatedAt = sentAt,
            LastMessageAt = sentAt,
            LastMessageSortKey = 0,
            LastMessagePreview = preview,
            LastMessageSenderId = senderMemberId,
        };
        dbContext.PrivateConversations.Add(conversation);
        dbContext.PrivateConversationParticipants.Add(new PrivateConversationParticipantEntity
        {
            ConversationId = conversation.Id,
            MemberId = senderMemberId,
            LastReadAt = sentAt,
            LastReadSortKey = null,
            IsArchived = false,
            IsRemoved = false,
        });
        dbContext.PrivateConversationParticipants.Add(new PrivateConversationParticipantEntity
        {
            ConversationId = conversation.Id,
            MemberId = recipientMemberId,
            LastReadAt = null,
            LastReadSortKey = null,
            IsArchived = false,
            IsRemoved = false,
        });

        var firstMessage = new PrivateMessageEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderMemberId = senderMemberId,
            Body = body,
            CreatedAt = sentAt,
        };
        await PrepareMessageSortKeyAsync(firstMessage, cancellationToken);
        dbContext.PrivateMessages.Add(firstMessage);
        await dbContext.SaveChangesAsync(cancellationToken);

        // Sender has seen their own first message; align SortKey cursor with LastReadAt.
        // Tip SortKey is only known after IDENTITY (SQL Server) or in-process assignment (SQLite).
        conversation.LastMessageSortKey = firstMessage.SortKey;
        var senderParticipant = await dbContext.PrivateConversationParticipants
            .SingleAsync(
                p => p.ConversationId == conversation.Id && p.MemberId == senderMemberId,
                cancellationToken);
        senderParticipant.LastReadSortKey = firstMessage.SortKey;
        senderParticipant.LastReadAt = sentAt;
        await dbContext.SaveChangesAsync(cancellationToken);

        return conversation.Id;
    }

    private async Task<Guid> SendExistingMessageAsync(
        Guid conversationId,
        Guid senderMemberId,
        Guid recipientMemberId,
        string body,
        string preview,
        DateTimeOffset sentAt,
        CancellationToken cancellationToken)
    {
        await EnsureParticipantAsync(conversationId, senderMemberId, cancellationToken);
        await EnsureParticipantAsync(conversationId, recipientMemberId, cancellationToken);
        await ReactivateParticipantAsync(conversationId, senderMemberId, cancellationToken);
        await ReactivateParticipantAsync(conversationId, recipientMemberId, cancellationToken);

        var message = new PrivateMessageEntity
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            SenderMemberId = senderMemberId,
            Body = body,
            CreatedAt = sentAt,
        };
        await PrepareMessageSortKeyAsync(message, cancellationToken);
        dbContext.PrivateMessages.Add(message);
        await dbContext.SaveChangesAsync(cancellationToken);

        await UpdateConversationSummaryForInsertedMessageAsync(
            message,
            preview,
            cancellationToken);

        return conversationId;
    }

    private async Task<PrivateConversationEntity?> LockConversationForWriteAsync(
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        // The no-op update acquires a write lock held until commit. Every message for an existing
        // conversation therefore receives its identity SortKey only after the previous writer has
        // committed, making SortKey a safe visible-order/read cursor within that conversation.
        var affected = await dbContext.PrivateConversations
            .Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(c => c.LastMessageAt, c => c.LastMessageAt),
                cancellationToken);
        if (affected == 0)
        {
            return null;
        }

        return await dbContext.PrivateConversations
            .AsNoTracking()
            .SingleAsync(c => c.Id == conversationId, cancellationToken);
    }

    private async Task<PrivateConversationEntity?> LockConversationForWriteAsync(
        Guid memberLowId,
        Guid memberHighId,
        CancellationToken cancellationToken)
    {
        // Serialize the existing-conversation path before allocating the next message SortKey.
        // A concurrent first-send can still see no row; the unique-pair retry handles that race.
        var affected = await dbContext.PrivateConversations
            .Where(c => c.MemberLowId == memberLowId && c.MemberHighId == memberHighId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(c => c.LastMessageAt, c => c.LastMessageAt),
                cancellationToken);
        if (affected == 0)
        {
            return null;
        }

        return await dbContext.PrivateConversations
            .AsNoTracking()
            .SingleAsync(
                c => c.MemberLowId == memberLowId && c.MemberHighId == memberHighId,
                cancellationToken);
    }

    private async Task PrepareMessageSortKeyAsync(
        PrivateMessageEntity message,
        CancellationToken cancellationToken)
    {
        // SQL Server is bigint IDENTITY(1,1) via ValueGeneratedOnAdd (queenzone_legacy_sync
        // dump 2026-09-30). SQLite EnsureCreated does not auto-generate non-PK integers, so
        // assign a monotonic SortKey in-process for the default test suite.
        if (!IsSqliteDatabase())
        {
            return;
        }

        var max = await dbContext.PrivateMessages
            .AsNoTracking()
            .Select(m => (long?)m.SortKey)
            .MaxAsync(cancellationToken) ?? 0L;
        message.SortKey = max + 1;
    }

    private async Task UpdateConversationSummaryForInsertedMessageAsync(
        PrivateMessageEntity message,
        string preview,
        CancellationToken cancellationToken)
    {
        // Callers hold the conversation write lock, so this insert is the tip by SortKey.
        // Always refresh preview/sender/SortKey tip. Keep LastMessageAt monotonic (max of existing
        // and sentAt) for display; inbox ranking uses LastMessageSortKey instead.
        var conversation = await dbContext.PrivateConversations
            .SingleOrDefaultAsync(c => c.Id == message.ConversationId, cancellationToken);
        if (conversation is null)
        {
            return;
        }

        if (message.CreatedAt > conversation.LastMessageAt)
        {
            conversation.LastMessageAt = message.CreatedAt;
        }

        conversation.LastMessageSortKey = message.SortKey;
        conversation.LastMessagePreview = preview;
        conversation.LastMessageSenderId = message.SenderMemberId;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureParticipantAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken)
    {
        var exists = await dbContext.PrivateConversationParticipants
            .AnyAsync(p => p.ConversationId == conversationId && p.MemberId == memberId, cancellationToken);
        if (exists)
        {
            return;
        }

        dbContext.PrivateConversationParticipants.Add(new PrivateConversationParticipantEntity
        {
            ConversationId = conversationId,
            MemberId = memberId,
            LastReadAt = null,
            LastReadSortKey = null,
            IsArchived = false,
            IsRemoved = false,
        });
    }

    private async Task ReactivateParticipantAsync(
        Guid conversationId,
        Guid memberId,
        CancellationToken cancellationToken)
    {
        // New activity restores visibility rather than silently dropping the message on an
        // archived or removed conversation.
        var participant = await dbContext.PrivateConversationParticipants
            .SingleOrDefaultAsync(
                p => p.ConversationId == conversationId && p.MemberId == memberId,
                cancellationToken);
        if (participant is not null)
        {
            participant.IsArchived = false;
            participant.IsRemoved = false;
        }
    }

    private static string NormalizeBody(string body) =>
        string.IsNullOrWhiteSpace(body) ? string.Empty : body.Trim();

    private static string TruncatePreview(string body) =>
        body.Length <= PrivateMessageLimits.PreviewLength
            ? body
            : body[..PrivateMessageLimits.PreviewLength];
}
