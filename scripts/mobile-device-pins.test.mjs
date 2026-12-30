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
  // Count the installer paths per job. The two iOS smoke steps are mutually
  // exclusive, as checked in mobile-device-smoke-workflow.test.mjs.
  const installers = {};
  assert.equal(workflow.match(/install-device-maestro\.sh/g)?.length, 6);
  for (const block of workflow.split('\n  mobile-').slice(1)) {
    const name = block.split(':', 1)[0];
    installers[name] = block.split('run: bash scripts/install-device-maestro.sh').length - 1;
  }
  assert.deepEqual(installers, {
    'android-smoke': 1, 'ios-smoke': 2, 'android-journeys': 1, 'android-release': 1, 'ios-journeys': 1,
  });
  assert.equal(workflow.match(/select-ios-ci-xcode\.sh --device/g)?.length, 2);
  assert.equal(workflow.match(/check-android-device-sdk\.sh/g)?.length, 5);
  assert.doesNotMatch(workflow, /get\.maestro\.mobile\.dev/);
});

test('CI provisions the pinned NDK before the only debug compile', () => {
  const ci = readFileSync('.github/workflows/ci.yml', 'utf8');
  const android = ci.split('\n  mobile-android:')[1].split('\n  mobile-ios-runner:')[0];
  assert.match(android, /working-directory: \.\s+run: \.\/scripts\/preinstall-android-ndk\.sh[\s\S]*run: \.\/gradlew assembleDebug/);
  assert.equal(android.match(/\.\/gradlew assembleDebug/g)?.length, 1);
  assert.doesNotMatch(android, /continue-on-error:/);
});

for (const [scenario, installs, expected] of [
  ['ready', 0, 0], ['bad-zip', 2, 0], ['wrong-revision', 3, 1], ['incomplete', 3, 1],
]) {
  test('Android NDK preinstall ' + scenario, t => {
    const env = job(t);
    const sdk = env.ANDROID_SDK_ROOT;
    const version = '27.1.12297006';
    const ndk = join(sdk, 'ndk', version);
    env.ANDROID_NDK_VERSION = version;
    env.SCENARIO = scenario;
    if (scenario === 'ready') {
      mkdirSync(ndk, { recursive: true });
      writeFileSync(join(ndk, 'source.properties'), 'Pkg.Revision = ' + version + '\r\n');
      writeFileSync(join(ndk, 'ndk-build'), '#!/bin/sh\n', { mode: 0o755 });
    }
    writeFileSync(join(sdk, 'sleep'), '#!/bin/sh\nexit 0\n', { mode: 0o755 });
    writeFileSync(join(sdk, 'sdkmanager'), `#!/bin/sh
set -eu
[ "$2" != --licenses ] || exit 0
[ "$3" = "ndk;$ANDROID_NDK_VERSION" ] || exit 91
home="$ANDROID_SDK_ROOT/ndk/$ANDROID_NDK_VERSION"
[ ! -d "$home" ] || exit 92
mkdir -p "$home"
echo install >> "$ANDROID_SDK_ROOT/calls"
if [ "$SCENARIO" = bad-zip ] && [ ! -f "$ANDROID_SDK_ROOT/failed" ]; then
  touch "$ANDROID_SDK_ROOT/failed"
  echo 'Archive is not a ZIP archive' >&2
  exit 1
fi
revision="$ANDROID_NDK_VERSION"
if [ "$SCENARIO" = wrong-revision ]; then revision="$revision"1; fi
echo "Pkg.Revision = $revision" > "$home/source.properties"
if [ "$SCENARIO" != incomplete ]; then
  touch "$home/ndk-build"
  chmod +x "$home/ndk-build"
fi
`, { mode: 0o755 });
    const result = run('preinstall-android-ndk.sh', env);
    assert.equal(result.status, expected, result.stdout + result.stderr);
    if (installs) assert.equal(readFileSync(join(sdk, 'calls'), 'utf8'), 'install\n'.repeat(installs));
    else assert.throws(() => readFileSync(join(sdk, 'calls')), /ENOENT/);
    if (expected === 0) assert.equal(readFileSync(env.GITHUB_ENV, 'utf8'), 'ANDROID_NDK_HOME=' + ndk + '\n');
    else assert.throws(() => readFileSync(env.GITHUB_ENV), /ENOENT/);
    if (scenario === 'bad-zip') assert.match(result.stderr, /Archive is not a ZIP archive/);
  });
}
