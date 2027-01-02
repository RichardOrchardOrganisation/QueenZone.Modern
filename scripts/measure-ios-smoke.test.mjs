import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { measure } from './measure-ios-smoke.mjs';

const sha = '1'.repeat(40);
const job = { name: 'Mobile iOS device smoke', run_id: 42, run_attempt: 1, head_sha: sha, id: 83,
  created_at: '2026-12-25T08:00:00Z', started_at: '2026-12-25T08:00:12Z', completed_at: '2026-12-25T08:03:00Z',
  status: 'completed', conclusion: 'success' };
const pass = { deviceAttempt: 1, invocation: 1, category: 'passed', junit: 'passed', passingCases: 1, exitCode: 0 };
const report = { schemaVersion: 1, job: 'mobile-ios-smoke', sha, runId: '42', runAttempt: '1', platform: 'ios',
  event: 'workflow_dispatch', suite: 'smoke', runner: 'github-hosted', forcedFailure: false, trial: false,
  jobStatus: 'success', category: 'passed', firstPass: true, attempts: [pass] };
const log = `2026-12-25T08:00:30.4000000Z device_phase={"phase":"ios-host","exitCode":0,"durationMs":32,"raw":"sensitive"}
2026-12-25T08:00:32.0000000Z maestro_invocation=1 phase=start
2026-12-25T08:00:35.4000000Z Running on iPhone 11 sensitive`;

test('measure only positive first-pass evidence and export no raw lines', () => {
  const row = measure(sha, job, report, log);
  assert.equal(row.queueMs, 12000);
  assert.equal(row.jobMs, 168000);
  assert.equal(row.firstOutputMs, 3400);
  assert.equal(row.outcome, 'first-pass');
  assert.equal(row.phases[0].durationMs, 32);
  assert.doesNotMatch(JSON.stringify(row), /sensitive/);
});

test('phases after first output are validated independently of console timing', () => {
  const stamp = '2026-12-25T08:01:00Z device_phase=';
  const lines = ['{', 'null', '{"phase":"ios-host","exitCode":0,"durationMs":-1}',
    '{"phase":"ios-boot","exitCode":7,"durationMs":15,"extra":"private"}'];
  const row = measure(sha, job, report, [log, ...lines.map(line => stamp + line)].join('\n'));
  assert.deepEqual(row.phases.at(-1), { phase: 'ios-boot', durationMs: 15, exitCode: 7 });
  assert.equal(row.phases.length, 2);
  assert.equal(row.firstOutputMs, 3400);
});

test('a failed app installation before Maestro is preserved without a driver timing', () => {
  const attempt = { deviceAttempt: 1, invocation: null, category: 'install', failedPhase: 'ios-app-container' };
  const row = measure(sha, { ...job, conclusion: 'failure' }, {
    ...report, jobStatus: 'failure', firstPass: false, category: 'install', attempts: [attempt],
  }, '');
  assert.equal(row.firstOutcome, 'install');
  assert.equal(row.outcome, 'failed');
  assert.equal(row.firstPass, false);
  assert.equal(row.firstOutputMs, null);
});

test('a linked CLI must produce a measurement and preserve only numeric tool versions', t => {
  const directory = mkdtempSync(join(tmpdir(), 'qz-pair-'));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  symlinkSync(import.meta.dirname, join(directory, 'linked'), 'junction');
  writeFileSync(join(directory, 'job.json'), JSON.stringify(job));
  const versions = { maestro: '2.14.0', xcodebuild: '27.2', iosRuntime: '26.5', unknown: 'sensitive' };
  writeFileSync(join(directory, 'report.json'), JSON.stringify({ ...report, versions }));
  const result = spawnSync(process.execPath, [join(directory, 'linked', 'measure-ios-smoke.mjs'),
    sha, 'job.json', 'report.json', '-'], { cwd: directory, encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
  assert.deepEqual(JSON.parse(result.stdout).version, { maestro: '2.14.0', xcodebuild: '27.2', iosRuntime: '26.5' });
});

test('a conflicting status or duplicate device cannot be counted as a pass or a recovery', () => {
  for (const extra of [{ category: 'unknown' }, { firstPass: false, attempts: [pass, pass] },
    { firstPass: false, attempts: [{ ...pass, category: 'driver' }, { ...pass, deviceAttempt: 2 }] }]) {
    const result = measure(sha, job, { ...report, ...extra }, '');
    assert.equal(result.outcome, 'incomplete');
    assert.equal(result.firstPass, null);
    assert.equal(result.recovered, null);
  }
});

test('recovery cannot supply the missing first start timing', () => {
  const second = log.replace('Running on', 'maestro_invocation=1 phase=end exit=1\n2026-12-25T08:01:00Z Running on');
  const row = measure(sha, job, { ...report, firstPass: false, attempts: [
    { deviceAttempt: 1, invocation: 1, category: 'driver', junit: 'missing', exitCode: 1 }, { ...pass, deviceAttempt: 2 }] }, second);
  assert.equal(row.firstOutputMs, null);
  assert.equal(row.firstPass, false);
  assert.equal(row.recovered, true);
});

test('wrong SHA and mismatched runs fail closed, unrelated cohorts are excluded', () => {
  assert.throws(() => measure('0'.repeat(40), job, report, ''), /SHA/);
  for (const extra of [{ runId: '17' }, { sha: 'wrong' }, { runAttempt: '2' }]) {
    assert.throws(() => measure(sha, job, { ...report, ...extra }, ''), /identity/);
  }
  for (const extra of [{ suite: 'proof' }, { forcedFailure: true }, { trial: true }]) {
    assert.equal(measure(sha, job, { ...report, ...extra }, '').outcome, 'excluded');
  }
});

test('missing and cancelled jobs never become green or zero duration', () => {
  const cancelled = { ...job, conclusion: 'cancelled', completed_at: null };
  for (const evidence of [null, report]) {
    const row = measure(sha, cancelled, evidence, '');
    assert.equal(row.jobMs, null);
    assert.equal(row.firstPass, null);
  }
  const row = measure(sha, job, { ...report, attempts: [{ ...pass, passingCases: 0 }] }, '');
  assert.equal(row.outcome, 'incomplete');
});

test('the pinned JUnit console reports the first suite-wait marker, never UI text or final results', () => {
  const start = '2026-12-26T04:28:39.5074670Z maestro_invocation=1 phase=start';
  const ready = '2026-12-26T04:28:52.5322400Z Waiting for flows to complete...';
  const end = '2026-12-26T04:30:50.0808520Z maestro_invocation=1 phase=end exit=0';
  const measureLines = (...lines) => measure(sha, job, report, lines.join('\r\n'));
  const row = measureLines(start, ready + ' private', ready, end);
  assert.equal(row.firstOutputMs, 13025);
  assert.equal(row.firstOutputMarker, 'waiting-for-flows');
  assert.equal(measure(sha, job, report, log).firstOutputMarker, 'running-on');
  assert.doesNotMatch(JSON.stringify(row), /private|Waiting for/);
  const truncated = start.replace('=1 ', '=2 ');
  for (const lines of [[ready], [start, ready + ' private'], [start, end, start, ready],
    [start, start, ready], [truncated, ready], [end, start, ready],
    [start, ready.replace('52.', '30.')], [start, ready.replace('Waiting for flows to complete...', '[Passed]')]]) {
    const missing = measureLines(...lines);
    assert.equal(missing.firstOutputMs, null, lines.join('\n'));
    assert.equal(missing.firstOutputMarker, null);
  }
});

test('keep host warm-up, first console output and XCTest status latency separate', () => {
  const warm = '2026-12-25T08:00:12Z Contract host warm-up /api/v1/content/news';
  const lines = [warm + ': 0.071971s', warm + '/1003: 0.395068s', warm + '/private: 0.45s',
    warm + '/1003?private: 0.8s', log, warm + ': 9.000000s'].join('\n');
  const row = measure(sha, job, { ...report, attempts: [{ ...pass, driverOpenToStatusMs: 1742 }] }, lines);
  assert.deepEqual(row.hostWarmups, [{ route: 'news-list', durationMs: 72 }, { route: 'news-story', durationMs: 395 }]);
  assert.equal(row.driverOpenToStatusMs, 1742);
  assert.equal(row.firstOutputMs, 3400);
  assert.doesNotMatch(JSON.stringify(row), /private/);
  for (const value of [-1, 1.5, true, 'private', undefined]) {
    const bad = { ...report, attempts: [{ ...pass, driverOpenToStatusMs: value, driverOpenToServerStartMs: value }] };
    assert.equal(measure(sha, job, bad, '').driverOpenToStatusMs, null);
    assert.equal(measure(sha, job, bad, '').driverOpenToServerStartMs, null);
  }
  const retry = { ...report, firstPass: false, attempts: [
    { deviceAttempt: 1, invocation: 1, driverOpenToServerStartMs: 259792, category: 'driver', junit: 'missing', exitCode: 1 },
    { ...pass, deviceAttempt: 2, driverOpenToStatusMs: 3000 },
  ] };
  assert.equal(measure(sha, job, retry, log).driverOpenToServerStartMs, 259792);
  assert.equal(measure(sha, job, retry, log).driverOpenToStatusMs, null);
});
