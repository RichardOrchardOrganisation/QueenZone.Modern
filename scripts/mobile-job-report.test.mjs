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
  return { root, report };
}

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

test('APK rejection is an install failure without an invocation', t => {
  const { root, report } = fixture(t);
  writeFileSync(join(root, 'android-apk-install-failure'), 'fixture-sensitive');
  const result = report({ GITHUB_JOB: 'mobile-android-smoke', QZ_FAILED_STEP: 'android-smoke' });
  assert.equal(result.category, 'install');
  assert.equal(result.attempts[0].invocation, null);
  assert.equal(result.firstPass, false);
});
