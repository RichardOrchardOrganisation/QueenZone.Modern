/**
 * Smoke session injection (#872, tightened by #831 Option A, #1322).
 *
 * Enabled when `appEnv === 'development'` and either `__DEV__` is true
 * (local Debug) or `smokeEmbed` was baked at prebuild (CI Release embed).
 * Staging/production fail closed even if a Debug client is pointed at
 * those origins. Store Release compiles `__DEV__` to false and does not
 * bake `smokeEmbed`. `applySmokeSession` no-ops when this returns false.
 */

export const smokeAuthScheme = 'queenzone';
export const smokeAuthHost = 'smoke-auth';
export const smokeAuthRefreshPlaceholder = 'smoke-debug-no-refresh';
export const smokeAuthExpiresInSeconds = 3600;

export type SmokeAuthGate = {
  /** Metro/Release compile flag. Missing or false fails closed unless smokeEmbed. */
  dev?: boolean;
  /** Runtime app environment. Anything other than development fails closed. */
  appEnv?: string;
  /** Baked QUEENZONE_MOBILE_SMOKE_EMBED so Release Testing binaries can inject. */
  smokeEmbed?: boolean;
};

export function isSmokeAuthEnabled(env: SmokeAuthGate = {}): boolean {
  const dev = env.dev ?? (typeof __DEV__ !== 'undefined' ? __DEV__ : false);
  const embed = env.smokeEmbed === true;
  return (dev === true || embed) && env.appEnv === 'development';
}

export function parseSmokeAuthAccessToken(url: string): string | null {
  const parsed = tryParseUrl(url);
  if (!parsed) {
    return null;
  }

  const hostOrPath = parsed.hostname || parsed.host;
  const path = parsed.pathname.replace(/^\/+/, '');
  const isSmoke =
    hostOrPath === smokeAuthHost || path === smokeAuthHost || parsed.pathname === `/${smokeAuthHost}`;
  if (parsed.protocol !== `${smokeAuthScheme}:` || !isSmoke) {
    return null;
  }

  const token = parsed.searchParams.get('accessToken')?.trim() ?? '';
  return token.length > 0 ? token : null;
}

export function buildSmokeAuthUrl(accessToken: string): string {
  const token = accessToken.trim();
  if (!token) {
    throw new Error('Smoke auth URL requires a non-empty access token.');
  }

  return `${smokeAuthScheme}://${smokeAuthHost}?accessToken=${encodeURIComponent(token)}`;
}

function tryParseUrl(url: string): URL | null {
  try {
    return new URL(url);
  } catch {
    return null;
  }
}

// Only the dedicated local contract host understands this POST. The launcher
// and URL carry a delivery mode, never a bearer credential.
export const smokeFixtureUrl = 'queenzone://smoke-auth?fixture=member';
export const smokeMemberId = '11111111-1111-1111-1111-111111111111';

export async function consumeSmokeGrant(
  config: SmokeAuthGate & { apiBaseUrl: string },
  delivery: 'launch' | 'link',
  request: typeof fetch = fetch,
): Promise<string | null> {
  if (config.appEnv !== 'development' || config.smokeEmbed !== true ||
      !/^http:\/\/(?:127\.0\.0\.1|10\.0\.2\.2):[1-9]\d{0,4}$/.test(config.apiBaseUrl)) {
    return null;
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 5000);
  try {
    const response = await request(config.apiBaseUrl + '/__smoke/session/consume', {
      method: 'POST',
      headers: { 'X-QZ-Smoke': '1', 'X-QZ-Delivery': delivery },
      redirect: 'error',
      signal: controller.signal,
    });
    if (response.status !== 200 || response.redirected) return null;
    const body = await response.json();
    return body?.environment === 'Testing' && typeof body.accessToken === 'string'
      ? body.accessToken.trim() || null : null;
  } catch {
    return null;
  } finally {
    clearTimeout(timer);
  }
}
