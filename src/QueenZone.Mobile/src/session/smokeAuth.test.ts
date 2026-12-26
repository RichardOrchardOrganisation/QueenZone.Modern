import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import {
  buildSmokeAuthUrl,
  consumeSmokeGrant,
  isSmokeAuthEnabled,
  parseSmokeAuthAccessToken,
  smokeAuthHost,
  smokeAuthScheme,
} from './smokeAuth.ts';

describe('smokeAuth', () => {
  it('enables when __DEV__ or baked smokeEmbed is set and appEnv is development', () => {
    assert.equal(isSmokeAuthEnabled({ dev: true, appEnv: 'development' }), true);
    assert.equal(isSmokeAuthEnabled({ dev: false, smokeEmbed: true, appEnv: 'development' }), true);
    assert.equal(isSmokeAuthEnabled({ dev: true, appEnv: 'staging' }), false);
    assert.equal(isSmokeAuthEnabled({ dev: true, appEnv: 'production' }), false);
    assert.equal(isSmokeAuthEnabled({ dev: false, smokeEmbed: true, appEnv: 'staging' }), false);
    assert.equal(isSmokeAuthEnabled({ dev: false, appEnv: 'development' }), false);
    assert.equal(isSmokeAuthEnabled({ dev: false, appEnv: 'staging' }), false);
    assert.equal(isSmokeAuthEnabled({ dev: true }), false);
    assert.equal(isSmokeAuthEnabled({}), false);
  });

  it('falls back to the compiled __DEV__ flag when dev is not given', () => {
    assert.equal(isSmokeAuthEnabled({ appEnv: 'development' }), false);
  });

  it('parses a smoke-auth deep link and ignores OAuth callbacks', () => {
    const token = 'header.payload.signature';
    const url = buildSmokeAuthUrl(token);
    assert.equal(url.startsWith(`${smokeAuthScheme}://${smokeAuthHost}?`), true);
    assert.equal(parseSmokeAuthAccessToken(url), token);
    assert.equal(
      parseSmokeAuthAccessToken('queenzone://auth/callback?code=abc&state=xyz'),
      null,
    );
    assert.equal(parseSmokeAuthAccessToken('queenzone://smoke-auth'), null);
    assert.equal(parseSmokeAuthAccessToken('not-a-url'), null);
    assert.equal(parseSmokeAuthAccessToken(`${smokeAuthScheme}://${smokeAuthHost}?accessToken=`), null);
    assert.equal(
      parseSmokeAuthAccessToken(`${smokeAuthScheme}://${smokeAuthHost}?accessToken=%20`),
      null,
    );
  });

  it('rejects an empty token when building a smoke-auth URL', () => {
    assert.throws(() => buildSmokeAuthUrl('   '), /non-empty access token/);
  });
});

it('requires an explicit development embed and an exact emulator origin', async () => {
  const config = { appEnv: 'development', smokeEmbed: true, apiBaseUrl: 'http://127.0.0.1:5098' };
  let calls = 0;
  const request: typeof fetch = async (url, options) => {
    calls++;
    assert.equal(url, config.apiBaseUrl + '/__smoke/session/consume');
    assert.equal(options?.method, 'POST');
    assert.deepEqual(options?.headers, { 'X-QZ-Smoke': '1', 'X-QZ-Delivery': 'link' });
    return Response.json({ environment: 'Testing', accessToken: 'sample' });
  };
  for (const override of [
    { appEnv: 'staging' }, { appEnv: 'production' }, { smokeEmbed: false },
    { apiBaseUrl: 'https://example.org' }, { apiBaseUrl: 'http://127.0.0.1:5098@other' },
  ]) {
    assert.equal(await consumeSmokeGrant({ ...config, ...override }, 'link', request), null);
  }
  assert.equal(calls, 0);
  assert.equal(await consumeSmokeGrant(config, 'link', request), 'sample');
  for (const response of [
    new Response(null, { status: 204 }), new Response('malformed'),
    Response.json({ environment: 'Production', accessToken: 'no' }),
    Response.json({ environment: 'Testing', accessToken: ' ' }),
  ]) {
    assert.equal(await consumeSmokeGrant(config, 'launch', async () => response), null);
  }
});
