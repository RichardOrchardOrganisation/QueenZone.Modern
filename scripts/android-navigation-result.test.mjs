import test from 'node:test';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { assess } from './android-navigation-result.mjs';

const fixture = name => readFileSync(new URL('fixtures/android-app-crash/' + name, import.meta.url), 'utf8');
const base = { logcat: fixture('no-crash.logcat'), crashBuffer: '', tombstone: '', processAlive: 'true',
  transport: 'device', status: 0, consoleLog: '' };

test('native evidence takes precedence over a final pass or lost transport', () => {
  const fabric = fixture('fabric-parentview-java-fatal-queenzone.crash-buffer');
  const hermes = fixture('fatal-signal-queenzone.logcat');
  assert.equal(assess({ ...base, crashBuffer: fabric }).outcome, 'fabric-crash');
  assert.equal(assess({ ...base, transport: 'offline', logcat: hermes }).outcome, 'hermes-crash');
  assert.equal(assess({ ...base, logcat: hermes.replaceAll('hermes', 'unknown') }).outcome, 'other-app-crash');
  assert.equal(assess({ ...base, crashBuffer: fixture('java-fatal-other-process.crash-buffer') }).outcome, 'passed');
});

test('an aliased stress command records a native crash despite Maestro exit zero', t => {
  const dir = mkdtempSync(join(tmpdir(), 'navigation-stress-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const alias = join(dir, 'linked scripts');
  symlinkSync(import.meta.dirname, alias, 'junction');
  const run = status => spawnSync(process.execPath,
    [join(alias, 'android-navigation-result.mjs'), dir, status, 'true', 'device'], { cwd: dir, encoding: 'utf8' });
  const verdict = () => JSON.parse(readFileSync(join(dir, 'navigation-stress.json'), 'utf8')).outcome;
  writeFileSync(join(dir, 'logcat.txt'), base.logcat);
  const buffer = join(dir, 'logcat-crash.txt');
  writeFileSync(buffer, fixture('fabric-parentview-java-fatal-queenzone.crash-buffer'));
  const crashed = run('0');
  assert.equal(crashed.status, 1, crashed.stderr);
  assert.equal(verdict(), 'fabric-crash');
  writeFileSync(buffer, '');
  assert.equal(run('0').status, 0);
  assert.equal(verdict(), 'passed');
  assert.equal(run('').status, 1);
  assert.equal(verdict(), 'missing-evidence');
});

test('an assertion, transport failure and missing diagnostics are distinct failures', () => {
  assert.equal(assess({ ...base, status: 1, consoleLog: 'Element not found' }).outcome, 'assertion');
  assert.equal(assess({ ...base, status: 1, consoleLog: 'DeviceServerDiedException' }).outcome, 'transport');
  assert.equal(assess({ ...base, status: 1 }).outcome, 'unclassified');
  assert.equal(assess({ ...base, logcat: '' }).outcome, 'missing-evidence');
  assert.equal(assess({ ...base, processAlive: 'false' }).outcome, 'missing-evidence');
  const result = assess({ ...base, logcat: '10-01 11:00:00.00  100 101 W ReactNative: removeViewAt warning' });
  assert.equal(result.warnings, 1);
  assert.equal(result.outcome, 'passed');
});

test('weekly stress is single-attempt, archived on success and includes the native transitions', () => {
  const read = path => readFileSync(new URL('../' + path, import.meta.url), 'utf8');
  const workflow = read('.github/workflows/mobile-device-smoke.yml');
  const shell = read('scripts/run-mobile-device-smoke.sh');
  const flow = read('src/QueenZone.Mobile/maestro/navigation-stress.yaml');
  assert.match(workflow, /cron: "0 8 \* \* 6"/);
  assert.match(workflow, /android-smoke\.outcome == 'failure' && env.NAVIGATION_STRESS != 'true'/);
  assert.match(workflow, /always\(\) && env.NAVIGATION_STRESS == 'true'/);
  assert.match(workflow, /DEVICE_SUITE: .*NAVIGATION_STRESS == 'true' && 'smoke'/);
  const recovery = [...shell.matchAll(/^if \[\[ "\$platform" = "android"[\s\S]*?^fi$/gm)]
    .find(([block]) => block.includes('android_recover_adb'))?.[0];
  assert.ok(recovery);
  const control = spawnSync('bash', ['-c', [
    'set -eu', 'platform=android', 'suite=stress', 'maestro_status=1',
    'NAVIGATION_STRESS=true', 'QZ_DEVICE_RECOVERY=local',
    'android_app_crashed() { return 1; }', 'android_transport_died() { return 0; }',
    'android_recover_adb() { exit 99; }', recovery,
  ].join('\n')], { encoding: 'utf8' });
  assert.equal(control.status, 0, control.stderr);
  assert.match(shell, /android-navigation-result\.mjs.*\|\| maestro_status=1/);
  assert.match(flow, /times: 12[\s\S]*tab-archive[\s\S]*tab-home[\s\S]*31-crossword.yaml[\s\S]*crossword-list-meet-the-band[\s\S]*times: 5[\s\S]*openLink:[\s\S]*crossword-play-screen/);
  assert.doesNotMatch(flow, /optional:|retry:/);
});

test('stress cannot override another platform, suite or deliberate failure', () => {
  const script = fileURLToPath(new URL('./run-mobile-device-smoke.sh', import.meta.url));
  for (const args of [['ios'], ['android', '--suite', 'journeys'], ['android', '--prove-failure']]) {
    const result = spawnSync('bash', [script, '--platform', ...args], {
      encoding: 'utf8', env: { ...process.env, NAVIGATION_STRESS: 'true' },
    });
    assert.equal(result.status, 2);
    assert.match(result.stderr, /Navigation stress requires/);
  }
});

test('a transient missing emulator at launch remains transport after adb reconnects', () => {
  const missing = "Command failed (host:transport:emulator-5558): device 'emulator-5558' not found";
  const assessFailure = consoleLog => assess({ ...base, status: 1, processAlive: 'false', consoleLog }).outcome;
  assert.equal(assess({ ...base, consoleLog: 'Assertion is false\n' + missing }).outcome, 'transport');
  assert.equal(assessFailure('1/1 Flow Failed\njava.io.IOException: ' + missing), 'transport');
  assert.equal(assessFailure('Assertion is false\n' + missing), 'assertion');
  assert.equal(assessFailure(missing + '\nElement not found'), 'transport');
  assert.equal(assessFailure("device 'emulator-5558' not found"), 'unclassified');
  assert.equal(assessFailure(missing.replace('transport:emulator-5558', 'transport:emulator-5560')), 'unclassified');
});

test('a stress failure still allows the diagnostics-only workflow command', t => {
  const dir = mkdtempSync(join(tmpdir(), 'navigation-stress-dump-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  for (const tool of ['adb', 'ps', 'sudo', 'dmesg']) {
    writeFileSync(join(dir, tool), '#!/bin/sh\nexit 0\n', { mode: 0o755 });
  }
  const script = fileURLToPath(new URL('./run-mobile-device-smoke.sh', import.meta.url));
  const result = spawnSync('bash', [script, '--dump-android-host', '--results-dir', dir], {
    encoding: 'utf8', timeout: 10000,
    env: { HOME: dir, NAVIGATION_STRESS: 'true', PATH: dir + ':' + process.env.PATH },
  });
  assert.equal(result.status, 0, result.stderr);
  assert.match(readFileSync(join(dir, 'emulator-host.txt'), 'utf8'), /dump tag=cli-dump-android-host/);
});
