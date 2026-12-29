import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, rmSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { tmpdir } from 'node:os';

const identity = {
  schemaVersion: 1, runId: '100', runAttempt: '2', job: 'mobile-ios-smoke', sha: 'abcd',
  platform: 'ios', suite: 'smoke', invocation: 1,
};
const success = { ...identity, passed: true, junit: 'passed', passingCases: 1, exitCode: 0 };

function fixture(t) {
  const cwd = mkdtempSync(join(tmpdir(), 'qz-reports-'));
  t.after(() => rmSync(cwd, { recursive: true, force: true }));
  const root = join(cwd, 'src/QueenZone.Mobile/maestro-results');
  mkdirSync(root, { recursive: true });
  const python = execFileSync('python3', ['-c', 'import sys; print(sys.executable)'], { encoding: 'utf8' }).trim();
  const report = (env = {}) => {
    execFileSync(python, ['-B', resolve('scripts/mobile_job_report.py')], {
      cwd, env: { PATH: cwd, RUNNER_TEMP: cwd, GITHUB_JOB: identity.job,
        GITHUB_RUN_ID: identity.runId, GITHUB_RUN_ATTEMPT: identity.runAttempt, GITHUB_SHA: identity.sha,
        QZ_STATUS: 'failure', QZ_FAILED_STEP: 'ios-smoke', ...env },
    });
    const raw = readFileSync(join(cwd, 'mobile-device-report.json'), 'utf8');
    assert.doesNotMatch(raw, /fixture-sensitive/);
    return JSON.parse(raw);
  };
  return { root, report, cwd };
}

test('iOS driver timing uses only this invocation’s connection and successful status check', t => {
  const { root, report } = fixture(t);
  mkdirSync(join(root, 'debug'));
  const log = join(root, 'debug/maestro.log');
  const open = '05:30:16.319 [TRACE] ios.xctest.XCTestIOSDevice.open: Opening a connection';
  const done = '05:32:31.602 [ INFO] xcuitest.installer.LocalXCTestInstaller.xcTestDriverStatusCheck: [Done] Perform XCUITest driver status check on fixture-sensitive';
  const failed = done.replace('[Done]', '[Failed]');
  const writeRecord = extra => writeFileSync(join(root, 'attempt.json'),
    JSON.stringify({ ...identity, exitCode: 1, junit: 'not-passing', durationSeconds: 426, ...extra }));
  const timing = (...lines) => {
    writeFileSync(log, lines.join('\n'));
    return report().attempts[0].driverOpenToStatusMs;
  };
  assert.equal(timing(open, done), undefined);
  writeRecord({});
  rmSync(log);
  assert.equal(report().attempts[0].driverOpenToStatusMs, undefined);
  assert.equal(timing(open, failed, done), 135283);
  assert.equal(timing(open, 'x'.repeat(1024 * 1024), done), undefined);
  assert.equal(report().firstPass, false);
  for (const lines of [[done], [open, failed], [open, open, done], [open, 'prefix ' + done],
    [open, done.replace('05:32', '05:29')], [open, done.replace('05:32', '25:62')]]) {
    assert.equal(timing(...lines), undefined);
  }
  writeRecord({ durationSeconds: 6 });
  assert.equal(timing(open, done), undefined);
  writeRecord({ runId: '99' });
  assert.equal(timing(open, done), undefined);
});

test('late XCTest listener starts are measured separately from ready status on both iOS suites', t => {
  const { root, report } = fixture(t);
  const debug = join(root, 'debug');
  mkdirSync(debug);
  const job = 'mobile-ios-journeys';
  const read = () => report({ GITHUB_JOB: job, QZ_SUITE: 'journeys' }).attempts[0];
  const write = extra => writeFileSync(join(root, 'attempt.json'), JSON.stringify({
    ...identity, suite: 'journeys', job, exitCode: 1, junit: 'missing', durationSeconds: 278,
    startedAtUnix: 1798455007, ...extra,
  }));
  write({});
  writeFileSync(join(root, 'ios-driver-failure'), 'fixture-sensitive');
  const opening = '10:50:16.578 [TRACE] ios.xctest.XCTestIOSDevice.open: Opening a connection';
  const start = '10:50:17.110 [ INFO] xcuitest.installer.LocalXCTestInstaller.startXCTestRunner: [Start] Running XcUITest with ' +
    '\x60xcodebuild test-without-building\x60 with 53672 and config: fixture-sensitive';
  const source = join(debug, 'maestro.log');
  writeFileSync(source, [opening, start].join('\n'));
  const log = join(debug, 'xctest_runner_1.log');
  const line = '2026-12-28 10:54:36.369835+0000 maestro-driver-iosUITests-Runner[5756:278460] [FlyingFox] starting server 127.0.0.1:53672';
  writeFileSync(log, line);
  assert.equal(read().driverOpenToServerStartMs, 259792);
  assert.equal(read().driverOpenToStatusMs, undefined);
  assert.equal(read().category, 'driver');
  for (const invalid of [line.replace('53672', '53673'), line.replace('12-28', '12-27'),
    line.replace('10:54', '10:58'), line + '\n' + line]) {
    writeFileSync(log, invalid);
    assert.equal(read().driverOpenToServerStartMs, undefined);
  }
  writeFileSync(log, line);
  writeFileSync(source, [opening, start, start].join('\n'));
  assert.equal(read().driverOpenToServerStartMs, undefined);
  writeFileSync(source, [opening, start].join('\n'));
  writeFileSync(join(debug, 'xctest_runner_2.log'), line);
  assert.equal(read().driverOpenToServerStartMs, undefined);
});

test('iOS push counters require this job and accept only a complete numeric pair', t => {
  const { root, report } = fixture(t);
  const sample = { messages: 403, certificateErrors: 5 };
  const read = changes => {
    const iosPushSample = { ...sample, raw: 'fixture-sensitive' };
    writeFileSync(join(root, 'attempt.json'), JSON.stringify({ ...success, iosPushSample, ...changes }));
    return report({ QZ_STATUS: 'success' }).attempts[0].iosPushSample;
  };
  assert.deepEqual(read({}), sample);
  assert.equal(read({ runId: '99' }), undefined);
  assert.equal(read({ iosPushSample: { messages: 1, certificateErrors: 2 } }), undefined);
});

test('a recovered job retains both devices and all shell attempts without raw logs', t => {
  const { root, report } = fixture(t);
  const first = root + '-ios-driver-first';
  mkdirSync(join(first, 'attempt-1'), { recursive: true });
  writeFileSync(join(first, 'attempt-1/attempt.json'), JSON.stringify({ ...identity, junit: 'missing', passed: false, exitCode: 1 }));
  writeFileSync(join(first, 'attempt-1/maestro-console.log'), 'fixture-sensitive iOS driver not ready in time');
  writeFileSync(join(first, 'ios-driver-failure'), 'fixture-sensitive');
  writeFileSync(join(first, 'attempt.json'), JSON.stringify({ ...identity, invocation: 2, junit: 'missing', passed: false, exitCode: 1 }));
  writeFileSync(join(root, 'attempt.json'), JSON.stringify({ ...success, extra: 'fixture-sensitive' }));
  const result = report({ QZ_STATUS: 'success' });
  assert.equal(result.firstPass, false);
  assert.equal(result.category, 'passed');
  assert.deepEqual(result.attempts.map(a => [a.deviceAttempt, a.invocation, a.category]),
    [[1, 1, 'driver'], [1, 2, 'driver'], [2, 1, 'passed']]);
});

test('a failed iOS install or container probe has a phase and no Maestro invocation', t => {
  const { root, report } = fixture(t);
  for (const phase of ['ios-install', 'ios-app-container', 'fixture-sensitive']) {
    writeFileSync(join(root, 'ios-install-failure'), JSON.stringify({ phase, exitCode: 124, url: 'fixture-sensitive' }));
    const result = report();
    assert.equal(result.category, 'install');
    assert.equal(result.firstPass, false);
    const [attempt] = result.attempts;
    assert.equal(attempt.invocation, null);
    assert.equal(attempt.category, 'install');
    assert.equal(attempt.failedPhase, phase === 'fixture-sensitive' ? undefined : phase);
    assert.equal(attempt.phaseExitCode, phase === 'fixture-sensitive' ? undefined : 124);
    assert.equal(attempt.exitCode, undefined);
  }
});

test('pre-Maestro setup, build, boot, fixture and cancellation outcomes are explicit', t => {
  const { root, report } = fixture(t);
  assert.equal(report({ QZ_FAILED_STEP: 'dependencies' }).category, 'setup');
  assert.equal(report({ QZ_FAILED_STEP: 'build-host' }).category, 'build');
  assert.equal(report({ QZ_FAILED_STEP: 'boot-simulator' }).category, 'boot');
  writeFileSync(join(root, 'contract-host-start-failure'), 'fixture-sensitive');
  assert.equal(report().category, 'fixture');
  assert.equal(report({ QZ_STATUS: 'cancelled' }).category, 'cancelled');
});

test('classify only explicit symptoms and prefer native crashes over selector failures', t => {
  const { root, report } = fixture(t);
  for (const [text, category] of [['ECONNREFUSED','connection'], ['DeviceServerDied','transport'],
    ['Unknown Property: timeout', 'setup'], ['Authentication failed','auth'], ['No route named','navigation'], ['irrelevant','unknown'],
    ['Assertion is false: home-messages is visible','assertion']]) {
    writeFileSync(join(root, 'maestro-console.log'), 'fixture-sensitive ' + text);
    assert.equal(report().category, category);
  }
  writeFileSync(join(root, 'android-app-crash'), 'fixture-sensitive');
  const result = report({ GITHUB_JOB: 'mobile-android-journeys', QZ_FORCED: 'true' });
  assert.equal(result.category, 'app_crash');
  assert.equal(result.suite, 'journeys');
  assert.equal(result.forcedFailure, true);
});

test('all device jobs report even after failure', () => {
  const workflow = readFileSync('.github/workflows/mobile-device-smoke.yml', 'utf8');
  assert.equal(workflow.match(/if: always\(\)\s+uses: \.\/.github\/actions\/mobile-device-report/g)?.length, 5);
});

test('a green step without passing cases never counts as a first pass', t => {
  const { root, report } = fixture(t);
  for (const passingCases of [0, 2]) {
    writeFileSync(join(root, 'attempt.json'), JSON.stringify({ ...success, passingCases }));
    assert.equal(report({ QZ_STATUS: 'success' }).firstPass, passingCases > 0);
  }
});

test('a real attempt record survives reporting only for the matching workflow attempt', t => {
  const { root, report } = fixture(t);
  writeFileSync(join(root, 'junit.xml'), '<testsuite><testcase name="ok"/></testsuite>');
  execFileSync('python3', ['-B', 'scripts/record_maestro_attempt.py', root, '1', '1', '0', 'android', 'journeys'], {
    env: { ...process.env, GITHUB_RUN_ID: identity.runId, GITHUB_RUN_ATTEMPT: identity.runAttempt,
      GITHUB_JOB: 'mobile-android-journeys', GITHUB_SHA: identity.sha },
  });
  const job = { QZ_STATUS: 'success', QZ_SUITE: 'both', GITHUB_JOB: 'mobile-android-journeys' };
  assert.equal(report(job).firstPass, true);
  assert.equal(report({ ...job, GITHUB_RUN_ATTEMPT: '3' }).firstPass, false);
});

test('a stale or malformed passing record cannot be relabelled as this job’s first pass', t => {
  const { root, report } = fixture(t);
  for (const mismatch of [
    { runId: '99' }, { runAttempt: '1' }, { job: 'mobile-ios-journeys' }, { sha: 'fixture-sensitive' },
    { platform: 'android' }, { suite: 'proof' }, { invocation: 2 }, { invocation: true },
    { schemaVersion: 2 }, { runId: undefined }, { exitCode: false },
  ]) {
    writeFileSync(join(root, 'attempt.json'), JSON.stringify({ ...success, ...mismatch }));
    const result = report({ QZ_STATUS: 'success' });
    assert.equal(result.firstPass, false, JSON.stringify(mismatch));
    assert.equal(result.category, 'unknown');
    assert.notEqual(result.attempts[0].junit, 'passed');
  }
});

test('reports the installed SDK revisions and ignores protocol and diagnostic numbers', t => {
  const { cwd, report } = fixture(t);
  const fake = (name, output) => writeFileSync(join(cwd, name), `#!/bin/sh\necho '${output}'\n`, { mode: 0o755 });
  fake('adb', 'Android Debug Bridge version 1.0.41\nVersion 37.0.1-15733141\nInstalled as fixture-sensitive');
  fake('maestro', '2.14.0');
  const env = { GITHUB_JOB: 'mobile-android-smoke', QZ_ANDROID_EMULATOR: '37.1.11',
    QZ_ANDROID_IMAGE: 'system-images/android-36/google_apis/arm64-v8a@7' };
  assert.deepEqual(report(env).versions, {
    maestro: '2.14.0', adb: '37.0.1', emulator: '37.1.11', androidApi: '36', imageRevision: '7',
  });
  const minor = report({ ...env, QZ_ANDROID_IMAGE: 'system-images/android-36.1/google_apis/arm64-v8a@4' });
  assert.equal(minor.versions.androidApi, '36.1');
  assert.equal(minor.versions.imageRevision, '4');
  fake('adb', 'Android Debug Bridge version 1.0.41');
  const invalid = report({ ...env, QZ_ANDROID_EMULATOR: 'fixture-sensitive', QZ_ANDROID_IMAGE: 'fixture-sensitive' });
  assert.deepEqual(invalid.versions, { maestro: '2.14.0', adb: null });
  fake('xcodebuild', 'Xcode 27.2\nBuild version 27B52');
  assert.deepEqual(report({ IOS_SIM_RUNTIME: 'com.apple.CoreSimulator.SimRuntime.iOS-26-5' }).versions,
    { maestro: '2.14.0', xcodebuild: '27.2', iosRuntime: '26.5' });
});

test('Android transport in the failed Maestro command survives a generic console without authorizing recovery', t => {
  const { root, report } = fixture(t);
  const env = { GITHUB_JOB: 'mobile-android-smoke', QZ_FAILED_STEP: 'android-smoke' };
  const attempt = { ...identity, platform: 'android', job: env.GITHUB_JOB, exitCode: 1, junit: 'not-passing' };
  const path = join(root, 'attempt.json');
  const consolePath = join(root, 'maestro-console.log');
  const debug = join(root, 'debug', 'smoke');
  mkdirSync(debug, { recursive: true });
  const trace = join(debug, 'commands.json');
  const failed = { metadata: { status: 'FAILED', error: {
    message: 'Command failed (host:transport:emulator-5576): device offline',
  } }, command: { launchAppCommand: 'fixture-sensitive' } };
  writeFileSync(path, JSON.stringify(attempt));
  writeFileSync(consolePath, 'Waiting for flows to complete...\n[Failed] smoke\n1/1 Flow Failed');
  for (const data of ['{', '{}', '[null]', JSON.stringify([{ metadata: { ...failed.metadata, status: 'COMPLETED' } }]),
    JSON.stringify([{ metadata: { status: 'FAILED', error: { message: 'fixture-sensitive' } } }, failed])]) {
    writeFileSync(trace, data);
    assert.equal(report(env).category, 'unknown');
  }
  writeFileSync(trace, JSON.stringify([failed, failed]));
  const result = report(env);
  assert.equal(result.category, 'transport');
  assert.equal(result.attempts[0].category, 'transport');
  assert.equal(result.firstPass, false);
  assert.equal(result.attempts.length, 1);
  mkdirSync(join(debug, 'other'));
  writeFileSync(join(debug, 'other', 'commands.json'), JSON.stringify([failed]));
  assert.equal(report(env).category, 'unknown');
  rmSync(join(debug, 'other', 'commands.json'));
  writeFileSync(path, JSON.stringify({ ...attempt, sha: 'old' }));
  assert.equal(report(env).category, 'unknown');
  writeFileSync(path, JSON.stringify({ ...identity, exitCode: 1 }));
  assert.equal(report().category, 'unknown');
  writeFileSync(path, JSON.stringify(attempt));
  writeFileSync(consolePath, 'Assertion is false');
  assert.equal(report(env).category, 'assertion');
  writeFileSync(join(root, 'android-app-crash'), 'fixture-sensitive');
  assert.equal(report(env).category, 'app_crash');
});

test('APK rejection is an install failure without an invocation', t => {
  const { root, report } = fixture(t);
  writeFileSync(join(root, 'android-apk-install-failure'), 'fixture-sensitive');
  const result = report({ GITHUB_JOB: 'mobile-android-smoke', QZ_FAILED_STEP: 'android-smoke' });
  assert.equal(result.category, 'install');
  assert.equal(result.attempts[0].invocation, null);
  assert.equal(result.firstPass, false);
});

test('the first explicit failure survives later transport or driver errors in the same invocation', t => {
  const { root, report } = fixture(t);
  writeFileSync(join(root, 'attempt.json'), JSON.stringify({ ...identity, junit: 'missing', exitCode: 1 }));
  const file = join(root, 'maestro-console.log');
  for (const [consoleText, expected] of [
    ['Assertion is false\ndevice offline', 'assertion'],
    ['device offline\nAssertion is false', 'transport'],
    ['Device emulator-5554 was requested, but it is not connected.', 'transport'],
    ['Element not found then DeviceServerDiedException', 'assertion'],
    ['No route named fixture-sensitive\nECONNREFUSED', 'navigation'],
    ['Assertion is false\niOS driver not ready in time', 'assertion'],
    ['Waiting for flows to complete...\niOS driver not ready in time', 'unknown'],
    ['iOS driver not ready in time\ndevice offline', 'driver'],
    ['Authentication failed\n' + 'fixture-sensitive\n'.repeat(5000) + 'device offline', 'auth'],
  ]) {
    writeFileSync(file, consoleText);
    const row = report();
    assert.equal(row.category, expected, consoleText.slice(0, 64));
    assert.equal(row.attempts[0].category, expected);
    assert.equal(row.firstPass, false);
  }
  writeFileSync(file, 'iOS driver not ready in time');
  mkdirSync(join(root, 'debug', 'flow'), { recursive: true });
  writeFileSync(join(root, 'debug', 'flow', 'commands.json'), 'fixture-sensitive');
  assert.equal(report().category, 'unknown');
  writeFileSync(join(root, 'android-app-crash'), 'fixture-sensitive');
  assert.equal(report().category, 'app_crash');
});

test('scheduled and dispatched stress retain the real attempt and require the matching native verdict', t => {
  const { root, report } = fixture(t);
  const env = { ...process.env, GITHUB_JOB: 'mobile-android-smoke', GITHUB_SHA: identity.sha,
    GITHUB_RUN_ID: identity.runId, GITHUB_RUN_ATTEMPT: identity.runAttempt };
  const job = { GITHUB_JOB: env.GITHUB_JOB, QZ_FAILED_STEP: 'android-smoke',
    QZ_STATUS: 'success', NAVIGATION_STRESS: 'true' };
  writeFileSync(join(root, 'junit.xml'), '<testsuite><testcase name="ok"/></testsuite>');
  execFileSync('python3', ['-B', 'scripts/record_maestro_attempt.py', root, '1', '1', '0', 'android', 'stress'], { env });
  writeFileSync(join(root, 'logcat.txt'), 'harmless message');
  writeFileSync(join(root, 'device-fingerprint.txt'), 'fixture-sensitive');
  const classify = () => execFileSync(process.execPath,
    ['scripts/android-navigation-result.mjs', root, '0', 'true', 'device'], { env });
  classify();
  for (const [event, suite] of [['schedule', ''], ['workflow_dispatch', 'stress']]) {
    const result = report({ ...job, QZ_SUITE: suite, GITHUB_EVENT_NAME: event });
    assert.equal(result.suite, 'stress');
    assert.equal(result.firstPass, true);
    assert.equal(result.attempts[0].passingCases, 1);
    assert.equal(result.attempts[0].category, 'passed');
  }
  assert.equal(report({ ...job, NAVIGATION_STRESS: 'false' }).firstPass, false);
  const verdict = join(root, 'navigation-stress.json');
  const fresh = JSON.parse(readFileSync(verdict, 'utf8'));
  for (const change of [{ runId: '99' }, { runAttempt: '3' }, { job: 'mobile-ios-smoke' },
    { sha: 'abcd1234' }, { outcome: 'missing-evidence' }, { maestroStatus: false },
    { outcome: 'fixture-sensitive' }, { processAlive: 'false' }, { transport: 'offline' }]) {
    writeFileSync(verdict, JSON.stringify({ ...fresh, ...change }));
    assert.equal(report(job).firstPass, false, JSON.stringify(change));
  }
  rmSync(verdict);
  assert.equal(report(job).firstPass, false);
  writeFileSync(join(root, 'logcat-crash.txt'),
    readFileSync('scripts/fixtures/android-app-crash/fabric-parentview-java-fatal-queenzone.crash-buffer'));
  assert.throws(classify, error => error.status === 1);
  const crashed = report({ ...job, QZ_STATUS: 'failure' });
  assert.equal(crashed.firstPass, false);
  assert.equal(crashed.category, 'app_crash');
  assert.equal(crashed.attempts[0].junit, 'passed');
  assert.equal(crashed.attempts[0].nativeOutcome, 'fabric-crash');
});

test('an unavailable Android route is a connection failure before any invocation', t => {
  const { root, report } = fixture(t);
  writeFileSync(join(root, 'android-route-unavailable'), 'fixture-sensitive');
  const result = report({ GITHUB_JOB: 'mobile-android-smoke' });
  assert.equal(result.category, 'connection');
  assert.equal(result.firstPass, false);
  assert.equal(result.attempts[0].category, 'connection');
});
