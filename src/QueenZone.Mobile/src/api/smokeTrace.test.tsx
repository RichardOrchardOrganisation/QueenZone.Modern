import { fetchJson } from './client';
import { beginSmokeRead } from './smokeTrace';
import { jsonResponse } from '../test/fixtures';

const mockConfig = { appEnv: 'development', smokeEmbed: true };
jest.mock('../config', () => ({
  apiV1Url: (path: string) => `http://127.0.0.1:5098/api/v1${path}`,
  getAppConfig: () => mockConfig,
}));

const url = 'http://10.0.2.2:5098/api/v1/content/news/1003';
const originalFetch = global.fetch;
const fetchMock = jest.fn<Promise<Response>, [RequestInfo | URL, RequestInit?]>();

beforeEach(() => {
  mockConfig.appEnv = 'development';
  mockConfig.smokeEmbed = true;
  global.fetch = fetchMock.mockReset() as unknown as typeof fetch;
});

afterEach(() => {
  global.fetch = originalFetch;
  jest.useRealTimers();
  jest.restoreAllMocks();
});

test('correlates a local smoke request without printing headers, query, response or story ID', async () => {
  const log = jest.spyOn(console, 'info').mockImplementation(() => {});
  fetchMock.mockResolvedValueOnce(jsonResponse({ name: 'private' }));
  await fetchJson('/content/news/1003', { accessToken: 'private', query: { search: 'private' } });
  const headers = fetchMock.mock.calls[0][1]?.headers as Record<string, string>;
  const id = headers['X-QZ-Smoke'];
  expect(id).toMatch(/^qz-\d{13}-\d+$/);
  expect(log).toHaveBeenCalledWith(`smoke_client id=${id} route=news-story phase=start`);
  expect(log).toHaveBeenCalledWith(expect.stringContaining(`id=${id} route=news-story phase=completed status=200`));
  expect(JSON.stringify(log.mock.calls).replaceAll(id, '')).not.toMatch(/private|1003|search/);
});

test('reports a separate trace for a failed attempt and its successful retry', async () => {
  jest.useFakeTimers();
  const log = jest.spyOn(console, 'info').mockImplementation(() => {});
  fetchMock.mockResolvedValueOnce(jsonResponse({}, 503)).mockResolvedValueOnce(jsonResponse({ ok: true }));
  const request = fetchJson('/content/news');
  await jest.runAllTimersAsync();
  await expect(request).resolves.toEqual({ ok: true });
  const phases = log.mock.calls.map(([message]) => String(message).split('phase=')[1].split(' ')[0]);
  expect(phases).toEqual(['start', 'fault', 'start', 'completed']);
  const ids = fetchMock.mock.calls.map(([, init]) => (init?.headers as Record<string, string>)['X-QZ-Smoke']);
  expect(ids[0]).not.toBe(ids[1]);
});

test('ignores writes, non-content paths, production hosts, lookalike URLs and non-smoke builds', () => {
  const log = jest.spyOn(console, 'info').mockImplementation(() => {});
  expect(beginSmokeRead('POST', url)).toBeNull();
  for (const target of [url.replace('/content/', '/me/'), url.replace('10.0.2.2', 'queenzone.org'),
    url.replace('5098', '5098@remote'), url.replace('5098', '5000')]) {
    expect(beginSmokeRead('GET', target)).toBeNull();
  }
  for (const appEnv of ['production', 'staging']) {
    mockConfig.appEnv = appEnv;
    expect(beginSmokeRead('GET', url)).toBeNull();
  }
  mockConfig.appEnv = 'development';
  mockConfig.smokeEmbed = false;
  expect(beginSmokeRead('GET', url)).toBeNull();
  expect(log).not.toHaveBeenCalled();
});

test('keeps cancellation separate from the attempt deadline and HTTP failures', async () => {
  const log = jest.spyOn(console, 'info').mockImplementation(() => {});
  fetchMock.mockResolvedValueOnce(jsonResponse({ detail: 'private' }, 404));
  await expect(fetchJson('/content/news')).rejects.toMatchObject({ status: 404 });
  expect(log).toHaveBeenCalledWith(expect.stringContaining('route=news-list phase=fault status=404'));
  jest.useFakeTimers();
  fetchMock.mockImplementation((_, init) => new Promise((_, reject) => {
    init?.signal?.addEventListener('abort', () => reject(Object.assign(new Error('private'), { name: 'AbortError' })));
  }));
  const controller = new AbortController();
  const cancelled = fetchJson('/content/quotes/random', { signal: controller.signal });
  controller.abort();
  await expect(cancelled).rejects.toMatchObject({ name: 'AbortError' });
  expect(log).toHaveBeenCalledWith(expect.stringContaining('route=content phase=cancelled status=0'));
  const pending = expect(fetchJson('/content/news')).rejects.toMatchObject({ kind: 'timeout' });
  await jest.advanceTimersByTimeAsync(15000);
  await pending;
  expect(log).toHaveBeenCalledWith(expect.stringContaining('route=news-list phase=timeout status=0'));
  expect(JSON.stringify(log.mock.calls)).not.toMatch(/private/);
});
