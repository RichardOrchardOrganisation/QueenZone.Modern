import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

function job(t) {
  const root = mkdtempSync(join(tmpdir(), 'qz-sdk-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  return { ...process.env, RUNNER_ENVIRONMENT: 'self-hosted', RUNNER_TEMP: root,
    ANDROID_SDK_ROOT: root, GITHUB_STEP_SUMMARY: join(root, 'summary'),
    GITHUB_PATH: join(root, 'path'), GITHUB_ENV: join(root, 'env'),
    PATH: [root, join(root, 'emulator'), join(root, 'platform-tools'), process.env.PATH].join(':') };
}

function run(script, env) {
  return spawnSync('bash', ['scripts/' + script], { env, encoding: 'utf8' });
}

for (const [runner, emulator, adb, image, revision] of [
  ['self-hosted', '37.1.11', '37.0.1', 'android-36.1/google_apis/arm64-v8a', 4],
  ['github-hosted', '37.3.10', '37.0.3', 'android-34/google_apis/x86_64', 14],
]) {
  test(runner + ' SDK must match emulator, platform tools and exact image revision', t => {
    const env = job(t);
    env.RUNNER_ENVIRONMENT = runner;
    const sdk = env.ANDROID_SDK_ROOT;
    const verify = () => run('check-android-device-sdk.sh', env);
    assert.match(verify().stderr, /Missing Android SDK package/);
    for (const [pkg, version] of [['emulator', emulator], ['platform-tools', adb], ['system-images/' + image, revision]]) {
      mkdirSync(join(sdk, pkg), { recursive: true });
      writeFileSync(join(sdk, pkg, 'source.properties'), 'Pkg.Revision = ' + version + '\r\n');
    }
    for (const tool of ['emulator/emulator', 'platform-tools/adb']) {
      writeFileSync(join(sdk, tool), '#!/bin/sh\n', { mode: 0o755 });
    }
    const result = verify();
    assert.equal(result.status, 0, result.stderr);
    writeFileSync(join(sdk, 'adb'), '#!/bin/sh\n', { mode: 0o755 });
    assert.match(verify().stderr, /adb on PATH/);
    writeFileSync(join(sdk, 'system-images', image, 'source.properties'), 'Pkg.Revision=999');
    assert.match(verify().stderr, /found 999/);
  });
}

test('a tampered Maestro download cannot be extracted or added to PATH', t => {
  const env = job(t);
  writeFileSync(join(env.RUNNER_TEMP, 'curl'), '#!/bin/sh\nwhile [ "$1" != --output ]; do shift; done\necho bad > "$2"\n', { mode: 0o755 });
  writeFileSync(join(env.RUNNER_TEMP, 'unzip'), '#!/bin/sh\necho unexpected >&2\nexit 99\n', { mode: 0o755 });
  const result = run('install-device-maestro.sh', env);
  assert.equal(result.status, 1);
  assert.match(result.stderr, /integrity check failed/);
  assert.doesNotMatch(result.stderr, /unexpected/);
  assert.throws(() => readFileSync(env.GITHUB_PATH), /ENOENT/);
});

test('all device jobs install the verified CLI and use the pinned native selectors', () => {
  const workflow = readFileSync('.github/workflows/mobile-device-smoke.yml', 'utf8');
  assert.equal(workflow.match(/install-device-maestro\.sh/g)?.length, 5);
  assert.equal(workflow.match(/select-ios-ci-xcode\.sh --device/g)?.length, 2);
  assert.equal(workflow.match(/check-android-device-sdk\.sh/g)?.length, 5);
  assert.doesNotMatch(workflow, /get\.maestro\.mobile\.dev/);
});
