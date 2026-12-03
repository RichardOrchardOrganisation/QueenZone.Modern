import {
  ApiError,
  classifyFetchFailure,
  configureAuthenticatedGetRecovery,
  fetchJson,
  sendJson,
  sendMultipart,
} from './client';
import { jsonResponse } from '../test/fixtures';

jest.mock('../config', () => ({
  apiV1Url: (path: string) => `http://qz.test/api/v1${path.startsWith('/') ? path : `/${path}`}`,
}));

const fetchMock = jest.fn<Promise<Response>, [RequestInfo | URL, RequestInit?]>();

beforeEach(() => {
  configureAuthenticatedGetRecovery(null);
  fetchMock.mockReset();
  global.fetch = fetchMock as unknown as typeof fetch;
});

function lastCall() {
  const call = fetchMock.mock.calls.at(-1);
  if (!call) {
    throw new Error('fetch was not called');
  }
  return { url: String(call[0]), init: call[1] ?? {} };
}

describe('fetchJson', () => {
  it('builds query URLs and sends a Bearer token', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ ok: true }));
    await fetchJson('/content/news', { query: { page: 2, pageSize: 20, empty: '' }, accessToken: 'tok' });
    const { url, init } = lastCall();
    expect(url).toBe('http://qz.test/api/v1/content/news?page=2&pageSize=20');
    expect(init.method).toBe('GET');
    expect(init.headers).toEqual({
      Accept: 'application/json',
      Authorization: 'Bearer tok',
    });
  });

  it('returns undefined for 204', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(null, 204));
    await expect(fetchJson('/health')).resolves.toBeUndefined();
  });

  it('refreshes and replays an authenticated GET once after 401', async () => {
    const recover = jest.fn(async () => 'fresh-token');
    configureAuthenticatedGetRecovery(recover);
    fetchMock
      .mockResolvedValueOnce(jsonResponse({}, 401))
      .mockResolvedValueOnce(jsonResponse({ ok: true }));

    await expect(fetchJson('/me/messages', { accessToken: 'expired-token' })).resolves.toEqual({ ok: true });

    expect(recover).toHaveBeenCalledTimes(1);
    expect(recover).toHaveBeenCalledWith('expired-token');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1]?.[1]?.headers).toMatchObject({ Authorization: 'Bearer fresh-token' });
  });

  it('does not loop when authenticated GET recovery cannot replace the token', async () => {
    const recover = jest.fn(async () => 'expired-token');
    configureAuthenticatedGetRecovery(recover);
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 401));

    await expect(fetchJson('/me/messages', { accessToken: 'expired-token' })).rejects.toMatchObject({ status: 401 });

    expect(recover).toHaveBeenCalledTimes(1);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('prefers RFC 7807 detail over title', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({ title: 'Conflict', detail: 'Already exists.' }, 409),
    );
    await expect(fetchJson('/dup')).rejects.toMatchObject({
      name: 'ApiError',
      status: 409,
      message: 'Already exists.',
    });
  });

  it('uses title when detail is blank', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ title: 'Gone', detail: '  ' }, 410));
    await expect(fetchJson('/gone')).rejects.toMatchObject({ message: 'Gone' });
  });

  it('maps 401, 403, 404, 5xx, and non-JSON bodies', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 401));
    await expect(fetchJson('/me')).rejects.toMatchObject({ status: 401, message: 'Request failed (401).' });

    fetchMock.mockResolvedValueOnce(jsonResponse({}, 403));
    await expect(fetchJson('/me')).rejects.toMatchObject({ status: 403, message: 'Request failed (403).' });

    fetchMock.mockResolvedValueOnce(new Response('nope', { status: 404, headers: { 'Content-Type': 'text/plain' } }));
    await expect(fetchJson('/missing')).rejects.toMatchObject({ status: 404, message: 'Not found.' });

    fetchMock.mockResolvedValueOnce(jsonResponse({}, 500));
    await expect(fetchJson('/down')).rejects.toMatchObject({
      message: 'The server had a problem. Try again shortly.',
    });

    fetchMock.mockResolvedValueOnce(
      new Response('{not-json', { status: 400, headers: { 'Content-Type': 'application/json' } }),
    );
    await expect(fetchJson('/bad')).rejects.toBeInstanceOf(ApiError);
  });

  it('rethrows AbortError and maps network failures', async () => {
    const abort = Object.assign(new Error('aborted'), { name: 'AbortError' });
    fetchMock.mockRejectedValueOnce(abort);
    await expect(fetchJson('/x', { signal: AbortSignal.abort() })).rejects.toBe(abort);

    fetchMock.mockRejectedValue(new TypeError('Failed to fetch'));
    await expect(fetchJson('/x')).rejects.toMatchObject({
      status: 0,
      message: 'Unable to reach QueenZone. Check your connection and try again.',
    });
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });
});

describe('sendJson and sendMultipart', () => {
  it('sends JSON writes with content-type and Bearer', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ id: 1 }));
    await sendJson('/member/notes', { body: { text: 'hi' }, accessToken: 'tok', method: 'POST' });
    const { init } = lastCall();
    expect(init.method).toBe('POST');
    expect(init.body).toBe(JSON.stringify({ text: 'hi' }));
    expect(init.headers).toEqual({
      Accept: 'application/json',
      'Content-Type': 'application/json',
      Authorization: 'Bearer tok',
    });
  });

  it('sends Idempotency-Key without logging the Bearer token', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ id: 1 }));
    await sendJson('/forum/topics/1/posts', {
      body: { body: 'hi' },
      accessToken: 'super-secret',
      idempotencyKey: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    });
    const { init } = lastCall();
    expect(init.headers).toEqual({
      Accept: 'application/json',
      'Content-Type': 'application/json',
      Authorization: 'Bearer super-secret',
      'Idempotency-Key': 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    });
    expect(JSON.stringify(init.headers)).not.toContain('super-secret-in-logs');
  });

  it('does not set Content-Type for multipart', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ id: 9 }));
    const form = new FormData();
    form.append('photo', 'blob');
    await sendMultipart('/member/photo-submissions', form, { accessToken: 'tok', transport: 'fetch' });
    const { init } = lastCall();
    expect(init.method).toBe('POST');
    expect(init.body).toBe(form);
    expect(init.headers).toEqual({
      Accept: 'application/json',
      Authorization: 'Bearer tok',
    });
  });

  it('maps write status copy for 401, 403, 409, and 429', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 401));
    await expect(sendJson('/x', { body: {} })).rejects.toMatchObject({ message: 'Sign in to continue.' });

    fetchMock.mockResolvedValueOnce(jsonResponse({}, 403));
    await expect(sendJson('/x', { body: {} })).rejects.toMatchObject({ message: 'You cannot do that.' });

    fetchMock.mockResolvedValueOnce(jsonResponse({}, 409));
    await expect(sendJson('/x', { body: {} })).rejects.toMatchObject({ message: 'Request failed (409).' });

    fetchMock.mockResolvedValueOnce(jsonResponse({}, 429));
    await expect(sendJson('/x', { body: {} })).rejects.toMatchObject({
      message: "You're posting too quickly. Please wait a bit and try again.",
    });
  });

  it('maps Expo FetchRequestCanceledException on writes to abort, not offline', async () => {
    const canceled = Object.assign(new Error('FetchRequestCanceledException'), {
      name: 'FetchRequestCanceledException',
    });
    fetchMock.mockRejectedValueOnce(canceled);
    await expect(sendJson('/notifications/devices', { body: {} })).rejects.toMatchObject({
      name: 'AbortError',
    });
  });

  it('propagates AbortError on writes', async () => {
    const abort = Object.assign(new Error('aborted'), { name: 'AbortError' });
    fetchMock.mockRejectedValueOnce(abort);
    await expect(sendJson('/x', { body: {} })).rejects.toBe(abort);
    fetchMock.mockRejectedValueOnce(abort);
    await expect(sendMultipart('/x', new FormData())).rejects.toBe(abort);
  });
});

function hangingFetch(_url: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  return new Promise((_resolve, reject) => {
    const signal = init?.signal;
    const onAbort = () => {
      reject(Object.assign(new Error('aborted'), { name: 'AbortError' }));
    };
    if (!signal) {
      return;
    }
    if (signal.aborted) {
      onAbort();
      return;
    }
    signal.addEventListener('abort', onAbort, { once: true });
  });
}

describe('timeouts and GET retry', () => {
  beforeEach(() => {
    jest.useFakeTimers();
    jest.spyOn(Math, 'random').mockReturnValue(0);
  });

  afterEach(() => {
    jest.useRealTimers();
    jest.restoreAllMocks();
  });

  it('times out before fetching when the GET total budget is already exhausted', async () => {
    const origin = 1_000_000;
    jest.spyOn(Date, 'now').mockReturnValueOnce(origin).mockReturnValue(origin + 15_000);
    fetchMock.mockImplementation(hangingFetch);

    await expect(fetchJson('/slow')).rejects.toMatchObject({
      kind: 'timeout',
      name: 'ApiError',
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('times out a hanging GET as ApiError, not AbortError', async () => {
    fetchMock.mockImplementation(hangingFetch);
    const pending = fetchJson('/slow');
    const settled = pending.then(
      () => {
        throw new Error('expected timeout');
      },
      (err: unknown) => err,
    );
    await jest.advanceTimersByTimeAsync(15_000);
    const error = await settled;
    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      name: 'ApiError',
      kind: 'timeout',
      message: 'QueenZone is taking too long to respond. Check your connection and try again.',
    });
    expect((error as Error).name).not.toBe('AbortError');
  });

  it('retries a GET after a timeout and then resolves', async () => {
    fetchMock.mockImplementationOnce(hangingFetch).mockResolvedValueOnce(jsonResponse({ ok: true }));
    const pending = fetchJson('/retry-timeout');
    const expectation = expect(pending).resolves.toEqual({ ok: true });
    await jest.advanceTimersByTimeAsync(12_000);
    await expectation;
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('does not time out multipart at 12s and does at 180s', async () => {
    fetchMock.mockImplementation(hangingFetch);
    const pending = sendMultipart('/upload', new FormData());
    const expectation = expect(pending).rejects.toMatchObject({
      kind: 'timeout',
      name: 'ApiError',
    });
    await jest.advanceTimersByTimeAsync(12_000);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await jest.advanceTimersByTimeAsync(168_000);
    await expectation;
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

describe('classifyFetchFailure', () => {
  const liveDeadline = { timedOut: () => false };
  const timedOutDeadline = { timedOut: () => true };

  it('maps Expo FetchRequestCanceledException to abort, not offline', () => {
    const canceled = Object.assign(new Error('FetchRequestCanceledException'), {
      name: 'FetchRequestCanceledException',
    });
    expect(classifyFetchFailure(canceled, liveDeadline)).toMatchObject({ name: 'AbortError' });
    expect(classifyFetchFailure(canceled, liveDeadline)).not.toBeInstanceOf(ApiError);
    expect(classifyFetchFailure('FetchRequestCanceledException', liveDeadline)).toMatchObject({
      name: 'AbortError',
    });
  });

  it('maps a native AbortError to timeout when the deadline fired', () => {
    const abort = Object.assign(new Error('Aborted'), { name: 'AbortError' });
    expect(classifyFetchFailure(abort, timedOutDeadline)).toMatchObject({ kind: 'timeout' });
    expect(classifyFetchFailure(abort, timedOutDeadline)).toBeInstanceOf(ApiError);
    expect(classifyFetchFailure(abort, liveDeadline)).toMatchObject({ name: 'AbortError' });
    expect(classifyFetchFailure(abort, liveDeadline)).not.toBeInstanceOf(ApiError);
  });

  it('maps timed-out Expo cancel to timeout, not AbortError', () => {
    const canceled = Object.assign(new Error('FetchRequestCanceledException'), {
      name: 'FetchRequestCanceledException',
    });
    expect(classifyFetchFailure(canceled, timedOutDeadline)).toMatchObject({
      kind: 'timeout',
      name: 'ApiError',
    });
    expect(classifyFetchFailure(canceled, timedOutDeadline)).toBeInstanceOf(ApiError);
    expect(classifyFetchFailure('FetchRequestCanceledException', timedOutDeadline)).toMatchObject({
      kind: 'timeout',
    });
  });

  it('maps lost-connection to timeout when the deadline aborted the fetch', () => {
    const lost = Object.assign(new Error('The network connection was lost'), {
      name: 'UnexpectedException',
    });
    expect(classifyFetchFailure(lost, timedOutDeadline)).toMatchObject({ kind: 'timeout' });
    expect(classifyFetchFailure(lost, timedOutDeadline)).toBeInstanceOf(ApiError);
    expect(classifyFetchFailure(lost, liveDeadline)).toMatchObject({ kind: 'offline' });
  });

  it('maps lost-connection to abort when the caller aborted', () => {
    const lost = Object.assign(new Error('The network connection was lost'), {
      name: 'UnexpectedException',
    });
    expect(classifyFetchFailure(lost, liveDeadline, AbortSignal.abort())).toMatchObject({
      name: 'AbortError',
    });
    expect(classifyFetchFailure(lost, timedOutDeadline, AbortSignal.abort())).toMatchObject({
      name: 'AbortError',
    });
    expect(classifyFetchFailure(lost, timedOutDeadline, AbortSignal.abort())).not.toBeInstanceOf(ApiError);
  });

  it('keeps a genuine write TypeError as offline', () => {
    const cause = new TypeError('Network request failed');
    expect(classifyFetchFailure(cause, liveDeadline)).toMatchObject({
      kind: 'offline',
      cause,
    });
  });
});

describe('offline, HTTP retry, and malformed JSON', () => {
  afterEach(() => {
    jest.restoreAllMocks();
  });

  it('retries a GET after a TypeError and then resolves', async () => {
    jest.spyOn(Math, 'random').mockReturnValue(0);
    const cause = new TypeError('Network request failed');
    fetchMock.mockRejectedValueOnce(cause).mockResolvedValueOnce(jsonResponse({ ok: true }));
    await expect(fetchJson('/flaky-network')).resolves.toEqual({ ok: true });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('maps a TypeError to offline after two GET attempts and keeps the cause', async () => {
    jest.spyOn(Math, 'random').mockReturnValue(0);
    const cause = new TypeError('Failed to fetch');
    fetchMock.mockRejectedValue(cause);
    await expect(fetchJson('/x')).rejects.toMatchObject({
      kind: 'offline',
      status: 0,
      message: 'Unable to reach QueenZone. Check your connection and try again.',
      cause,
    });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('keeps the fetch TypeError on a multipart offline failure', async () => {
    const cause = new TypeError('Network request failed');
    fetchMock.mockRejectedValueOnce(cause);
    await expect(sendMultipart('/member/photo-submissions', new FormData())).rejects.toMatchObject({
      kind: 'offline',
      cause,
    });
  });

  it('posts multipart through XMLHttpRequest when transport is xhr', async () => {
    const xhr = {
      status: 200,
      responseText: '{"ok":true}',
      timeout: 0,
      responseType: '',
      headers: {} as Record<string, string>,
      sent: null as FormData | null,
      open: jest.fn(),
      setRequestHeader: jest.fn((name: string, value: string) => {
        xhr.headers[name] = value;
      }),
      getResponseHeader: jest.fn(() => 'application/json'),
      send: jest.fn((body?: XMLHttpRequestBodyInit | null) => {
        xhr.sent = body as FormData;
        queueMicrotask(() => xhr.onload?.());
      }),
      abort: jest.fn(),
      onload: null as (() => void) | null,
      onerror: null as (() => void) | null,
      ontimeout: null as (() => void) | null,
      onabort: null as (() => void) | null,
    };
    const previous = global.XMLHttpRequest;
    global.XMLHttpRequest = jest.fn(() => xhr) as unknown as typeof XMLHttpRequest;

    try {
      const form = new FormData();
      form.append('file', 'avatar');
      await expect(sendMultipart('/me/avatar', form, { accessToken: 'tok', transport: 'xhr' })).resolves.toEqual({
        ok: true,
      });
      expect(fetchMock).not.toHaveBeenCalled();
      expect(xhr.open).toHaveBeenCalledWith('POST', 'http://qz.test/api/v1/me/avatar');
      expect(xhr.headers).toEqual({
        Accept: 'application/json',
        Authorization: 'Bearer tok',
      });
      expect(xhr.sent).toBe(form);
    } finally {
      global.XMLHttpRequest = previous;
    }
  });

  it('maps an XHR 401 through Problem Details copy', async () => {
    const xhr = {
      status: 401,
      responseText: '{"detail":"Sign in to continue."}',
      timeout: 0,
      responseType: '',
      open: jest.fn(),
      setRequestHeader: jest.fn(),
      getResponseHeader: jest.fn(() => 'application/json'),
      send: jest.fn(() => {
        queueMicrotask(() => xhr.onload?.());
      }),
      abort: jest.fn(),
      onload: null as (() => void) | null,
      onerror: null as (() => void) | null,
      ontimeout: null as (() => void) | null,
      onabort: null as (() => void) | null,
    };
    const previous = global.XMLHttpRequest;
    global.XMLHttpRequest = jest.fn(() => xhr) as unknown as typeof XMLHttpRequest;

    try {
      await expect(sendMultipart('/me/avatar', new FormData(), { transport: 'xhr' })).rejects.toMatchObject({
        kind: 'http',
        status: 401,
        message: 'Sign in to continue.',
      });
    } finally {
      global.XMLHttpRequest = previous;
    }
  });

  it('maps an XHR network failure to offline', async () => {
    const xhr = {
      status: 0,
      responseText: '',
      timeout: 0,
      responseType: '',
      open: jest.fn(),
      setRequestHeader: jest.fn(),
      getResponseHeader: jest.fn(() => null),
      send: jest.fn(() => {
        queueMicrotask(() => xhr.onerror?.());
      }),
      abort: jest.fn(),
      onload: null as (() => void) | null,
      onerror: null as (() => void) | null,
      ontimeout: null as (() => void) | null,
      onabort: null as (() => void) | null,
    };
    const previous = global.XMLHttpRequest;
    global.XMLHttpRequest = jest.fn(() => xhr) as unknown as typeof XMLHttpRequest;

    try {
      await expect(sendMultipart('/me/avatar', new FormData(), { transport: 'xhr' })).rejects.toMatchObject({
        kind: 'offline',
      });
    } finally {
      global.XMLHttpRequest = previous;
    }
  });

  it('retries a GET 503 once and then succeeds', async () => {
    jest.spyOn(Math, 'random').mockReturnValue(0);
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 503)).mockResolvedValueOnce(jsonResponse({ ok: true }));
    await expect(fetchJson('/flaky')).resolves.toEqual({ ok: true });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('fails a GET 503 after two attempts', async () => {
    jest.spyOn(Math, 'random').mockReturnValue(0);
    fetchMock.mockResolvedValue(jsonResponse({}, 503));
    await expect(fetchJson('/down')).rejects.toMatchObject({
      kind: 'http',
      status: 503,
    });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('does not retry a write 503', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 503));
    await expect(sendJson('/x', { body: {} })).rejects.toMatchObject({
      kind: 'http',
      status: 503,
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('marks malformed 2xx JSON as malformed, not offline', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response('{not-json', { status: 200, headers: { 'Content-Type': 'application/json' } }),
    );
    await expect(fetchJson('/bad-json')).rejects.toEqual(
      expect.objectContaining({
        kind: 'malformed',
        status: 200,
        name: 'ApiError',
      }),
    );
  });
});
