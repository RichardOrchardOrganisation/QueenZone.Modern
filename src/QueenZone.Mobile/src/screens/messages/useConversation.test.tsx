import { act, renderHook, waitFor } from '@testing-library/react-native';
import { ApiError } from '../../api/client';
import {
  archiveConversation,
  blockConversationParticipant,
  fetchConversationResult,
  replyToConversation,
  reportConversationMessage,
  unblockConversationParticipant,
} from '../../api/messages';
import { enqueueMessageReply, removeOfflineItem, type OfflineQueueItem } from '../../offlineQueue';
import { conversationDetailFixture, deferred } from '../../test/fixtures';
import { useConversation } from './useConversation';

jest.mock('../../api/messages', () => ({
  fetchConversationResult: jest.fn(),
  replyToConversation: jest.fn(),
  reportConversationMessage: jest.fn(),
  archiveConversation: jest.fn(),
  blockConversationParticipant: jest.fn(),
  unblockConversationParticipant: jest.fn(),
}));

jest.mock('../../offlineQueue', () => ({
  enqueueMessageReply: jest.fn(),
  flushOfflineQueue: jest.fn(),
  removeOfflineItem: jest.fn(),
}));

const fetchConversationResultMock = fetchConversationResult as jest.MockedFunction<
  typeof fetchConversationResult
>;
const unblockConversationParticipantMock = unblockConversationParticipant as jest.MockedFunction<
  typeof unblockConversationParticipant
>;

const conversationId = 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee';
const cachedAt = '2026-09-14T12:00:00.000Z';
const scrollToEnd = jest.fn();
const onArchived = jest.fn();

function blockedDetail() {
  return conversationDetailFixture({
    conversationId,
    canSendReply: false,
    hasBlockedOtherParticipant: true,
  });
}

function openDetail() {
  return conversationDetailFixture({
    conversationId,
    canSendReply: true,
    hasBlockedOtherParticipant: false,
  });
}

describe('useConversation unblock', () => {
  beforeEach(() => {
    fetchConversationResultMock.mockReset();
    unblockConversationParticipantMock.mockReset();
    (archiveConversation as jest.Mock).mockReset();
    (replyToConversation as jest.Mock).mockReset();
    (reportConversationMessage as jest.Mock).mockReset();
    (blockConversationParticipant as jest.Mock).mockReset();
    scrollToEnd.mockReset();
    onArchived.mockReset();
    fetchConversationResultMock.mockResolvedValue({
      data: blockedDetail(),
      source: 'network',
      cachedAt,
    });
  });

  it('posts unblock, clears busy/error, and reloads so canSendReply refreshes', async () => {
    fetchConversationResultMock
      .mockResolvedValueOnce({ data: blockedDetail(), source: 'network', cachedAt })
      .mockResolvedValueOnce({ data: openDetail(), source: 'network', cachedAt });
    unblockConversationParticipantMock.mockResolvedValue(undefined);

    const { result } = await renderHook(() =>
      useConversation(conversationId, 'tok', 'member-1', { scrollToEnd, onArchived }),
    );

    await waitFor(() => expect(result.current.detail?.hasBlockedOtherParticipant).toBe(true));

    let ok = false;
    await act(async () => {
      ok = await result.current.unblock();
    });

    expect(ok).toBe(true);
    expect(unblockConversationParticipantMock).toHaveBeenCalledWith('tok', conversationId);
    await waitFor(() => expect(result.current.detail?.canSendReply).toBe(true));
    expect(result.current.unblocking).toBe(false);
    expect(result.current.unblockError).toBeNull();
    expect(fetchConversationResultMock).toHaveBeenCalledTimes(2);
  });

  it('surfaces an unblock error without reloading', async () => {
    unblockConversationParticipantMock.mockRejectedValue(new ApiError(500, 'Could not unblock.'));

    const { result } = await renderHook(() =>
      useConversation(conversationId, 'tok', 'member-1', { scrollToEnd, onArchived }),
    );

    await waitFor(() => expect(result.current.detail?.hasBlockedOtherParticipant).toBe(true));

    let ok = true;
    await act(async () => {
      ok = await result.current.unblock();
    });

    expect(ok).toBe(false);
    expect(result.current.unblocking).toBe(false);
    expect(result.current.unblockError).toBe('Could not unblock.');
    expect(result.current.detail?.hasBlockedOtherParticipant).toBe(true);
    expect(fetchConversationResultMock).toHaveBeenCalledTimes(1);
  });
});

describe('conversation scroll ownership', () => {
  const frames = new Map<number, FrameRequestCallback>();
  const queued: OfflineQueueItem = {
    schemaVersion: 1, operationId: 'op-1', memberId: 'member-1', kind: 'message.reply',
    target: { conversationId }, payload: { body: 'hello' }, createdAt: cachedAt, updatedAt: cachedAt,
    attemptCount: 0, nextRetryAt: cachedAt, state: 'queued', lastError: null,
  };
  const mount = () => renderHook(
    (id: string) => useConversation(id, 'tok', 'member-1', { scrollToEnd, onArchived }),
    { initialProps: conversationId },
  );
  function paint() {
    const callbacks = [...frames.values()];
    frames.clear();
    callbacks.forEach(callback => callback(16));
  }

  beforeEach(() => {
    frames.clear();
    let sequence = 0;
    jest.spyOn(globalThis, 'requestAnimationFrame').mockImplementation(callback => {
      frames.set(++sequence, callback);
      return sequence;
    });
    jest.spyOn(globalThis, 'cancelAnimationFrame').mockImplementation(id => { if (id != null) frames.delete(id); });
    scrollToEnd.mockReset();
    fetchConversationResultMock.mockReset().mockResolvedValue({ data: openDetail(), source: 'network', cachedAt });
    jest.mocked(enqueueMessageReply).mockReset().mockResolvedValue(queued);
    jest.mocked(replyToConversation).mockReset().mockResolvedValue(openDetail());
    jest.mocked(removeOfflineItem).mockReset();
  });

  afterEach(() => {
    jest.restoreAllMocks();
  });

  it('cancels the old frame when changing conversations and the final frame on unmount', async () => {
    const hook = await mount();
    expect(frames.size).toBe(1);
    await hook.rerender('new-thread');
    expect([...frames.keys()]).toEqual([2]);
    await hook.unmount();
    expect(frames.size).toBe(0);
    paint();
    expect(scrollToEnd).not.toHaveBeenCalled();
  });

  it('still scrolls for a live read and a queued reply', async () => {
    const hook = await mount();
    paint();
    expect(scrollToEnd).toHaveBeenCalledTimes(1);
    await act(async () => { await hook.result.current.sendReply('hello'); });
    paint();
    expect(scrollToEnd).toHaveBeenCalledTimes(2);
    expect(removeOfflineItem).toHaveBeenCalledWith('op-1');
    await hook.unmount();
  });

  it('aborts a pending refresh when unmounted and ignores its late result', async () => {
    const hook = await mount();
    paint();
    const read = deferred<Awaited<ReturnType<typeof fetchConversationResult>>>();
    fetchConversationResultMock.mockReturnValueOnce(read.promise);
    await act(async () => { hook.result.current.refresh(); });
    const signal = fetchConversationResultMock.mock.calls[1]?.[2]?.signal;
    await hook.unmount();
    await act(async () => { read.resolve({ data: openDetail(), source: 'network', cachedAt }); });
    expect(signal?.aborted).toBe(true);
    expect(frames.size).toBe(0);
  });

  it('delivers a late queued reply without scrolling the next conversation', async () => {
    const enqueue = deferred<OfflineQueueItem>();
    jest.mocked(enqueueMessageReply).mockReturnValueOnce(enqueue.promise);
    const hook = await mount();
    paint();
    const sent = hook.result.current.sendReply('hello');
    await hook.rerender('new-thread');
    paint();
    await act(async () => { enqueue.resolve(queued); await sent; });
    expect(removeOfflineItem).toHaveBeenCalledWith('op-1');
    expect(frames.size).toBe(0);
    await hook.unmount();
  });
});
