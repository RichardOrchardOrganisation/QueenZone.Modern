import { test } from 'node:test';
import assert from 'node:assert/strict';
import { measure } from './measure-ios-smoke.mjs';

const sha = '1'.repeat(40);
const job = { name: 'Mobile iOS device smoke', run_id: 42, run_attempt: 1, head_sha: sha, id: 83,
  created_at: '2026-12-25T08:00:00Z', started_at: '2026-12-25T08:00:12Z', completed_at: '2026-12-25T08:03:00Z',
  status: 'completed', conclusion: 'success' };
const pass = { deviceAttempt: 1, invocation: 1, category: 'passed', junit: 'passed', passingCases: 1, exitCode: 0 };
const report = { schemaVersion: 1, job: 'mobile-ios-smoke', sha, runId: '42', runAttempt: '1', platform: 'ios',
  event: 'workflow_dispatch', suite: 'smoke', runner: 'github-hosted', forcedFailure: false, trial: false,
  jobStatus: 'success', firstPass: true, attempts: [pass] };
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

test('recovery cannot supply the missing first start timing', () => {
  const second = log.replace('Running on', 'maestro_invocation=1 phase=end exit=1\n2026-12-25T08:01:00Z Running on');
  const row = measure(sha, job, { ...report, firstPass: false, attempts: [{ category: 'driver' }, { ...pass, deviceAttempt: 2 }] }, second);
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
