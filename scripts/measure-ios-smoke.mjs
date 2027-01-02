// Read exported job metadata, the versioned report and the raw Actions job log.
// Emit timings and fixed categories only. Never persist the original console.
import { readFileSync } from 'node:fs';

const phases = new Set(['ios-boot', 'ios-bootstatus', 'ios-notifications', 'ios-springboard',
  'ios-install', 'ios-app-container', 'ios-probe-build', 'ios-host']);

function elapsed(start, end) {
  const delta = Date.parse(end) - Date.parse(start);
  return Number.isFinite(delta) && delta >= 0 ? delta : null;
}

function phaseEvent(message) {
  let event;
  try { event = JSON.parse(message.slice('device_phase='.length)); } catch { return null; }
  if (!phases.has(event?.phase) || !Number.isSafeInteger(event.durationMs) || event.durationMs < 0
      || !Number.isSafeInteger(event.exitCode)) return null;
  return { phase: event.phase, durationMs: event.durationMs, exitCode: event.exitCode };
}

function recordFirstOutput(timing, stamp, message) {
  if (timing.closed) return;
  if (/^maestro_invocation=\d+ phase=(?:start|end)\b/.test(message)) {
    // A fresh device restarts the counter at 1. Never use retry output for the first start.
    if (timing.started || message !== 'maestro_invocation=1 phase=start') timing.closed = true;
    else timing.started = stamp;
    return;
  }
  if (!timing.started) {
    const warm = /^Contract host warm-up \/api\/v1\/content\/news(\/1003)?: (\d{1,3}\.\d{1,6})s$/.exec(message);
    if (warm) {
      timing.hostWarmups.push({ route: warm[1] ? 'news-story' : 'news-list', durationMs: Math.round(Number(warm[2]) * 1000) });
    }
    return;
  }
  const marker = outputMarker(message);
  if (!marker) return;
  timing.firstOutputMs = elapsed(timing.started, stamp);
  if (timing.firstOutputMs !== null) timing.firstOutputMarker = marker;
  timing.closed = true;
}

function timings(log) {
  const events = [];
  const timing = { started: null, closed: false, hostWarmups: [], firstOutputMs: null, firstOutputMarker: null };
  for (const line of log.split(/\r?\n/)) {
    const [stamp, ...rest] = line.split(' ');
    if (!stamp.endsWith('Z') || !Number.isFinite(Date.parse(stamp))) continue;
    const message = rest.join(' ');
    if (message.startsWith('device_phase=')) {
      const event = phaseEvent(message);
      if (event) events.push(event);
    } else {
      recordFirstOutput(timing, stamp, message);
    }
  }
  const { hostWarmups, firstOutputMs, firstOutputMarker } = timing;
  return { phases: events, hostWarmups, firstOutputMs, firstOutputMarker };
}

function outputMarker(message) {
  if (message === 'Waiting for flows to complete...') return 'waiting-for-flows';
  if (message.startsWith('Running on ')) return 'running-on';
  return null;
}

// The pilot permits one fresh simulator after a pre-flow driver failure.
function validSuccess(report) {
  const { attempts } = report;
  const last = attempts.at(-1);
  if (report.category !== 'passed' || last?.category !== 'passed' || last.junit !== 'passed'
      || last.exitCode !== 0 || !Number.isSafeInteger(last.passingCases) || last.passingCases < 1
      || last.invocation !== 1 || last.deviceAttempt !== attempts.length) return false;
  if (attempts.length === 1) return report.firstPass === true;
  const first = attempts[0];
  return attempts.length === 2 && report.firstPass === false
    && first?.deviceAttempt === 1 && first.invocation === 1 && first.category === 'driver'
    && first.junit === 'missing' && Number.isSafeInteger(first.exitCode) && first.exitCode !== 0;
}

function toolVersions(report) {
  const versions = {};
  for (const tool of ['maestro', 'xcodebuild', 'iosRuntime']) {
    const version = report.versions?.[tool];
    if (typeof version === 'string' && /^\d+(?:\.\d+){1,3}$/.test(version)) versions[tool] = version;
  }
  return versions;
}

function recordFirstAttempt(row, report) {
  const first = report.attempts[0];
  if (first?.deviceAttempt === 1 && first.invocation === 1) {
    for (const field of ['driverOpenToServerStartMs', 'driverOpenToStatusMs']) {
      if (Number.isSafeInteger(first[field]) && first[field] >= 0) row[field] = first[field];
    }
  }
  if (['setup', 'build', 'boot', 'install', 'driver', 'transport', 'connection', 'fixture', 'auth', 'navigation',
    'app_crash', 'assertion', 'passed', 'unknown'].includes(first?.category)) row.firstOutcome = first.category;
}

function outcome(row) {
  if (row.firstPass) return 'first-pass';
  if (row.recovered) return 'recovered';
  return row.conclusion === 'failure' ? 'failed' : 'incomplete';
}

export function measure(sha, job, report, log) {
  if (!/^[\da-f]{40}$/.test(sha) || job.head_sha !== sha || job.name !== 'Mobile iOS device smoke') {
    throw new Error('Expected an iOS smoke job on the declared pilot SHA.');
  }
  const row = {
    sha, runId: job.run_id, attempt: job.run_attempt, jobId: job.id,
    conclusion: job.conclusion, queueMs: elapsed(job.created_at, job.started_at),
    jobMs: elapsed(job.started_at, job.completed_at), ...timings(log),
    runner: null, driverOpenToServerStartMs: null, driverOpenToStatusMs: null, firstOutcome: null, firstPass: null, recovered: null, outcome: 'missing-report',
  };
  if (!report) return row;
  if (report.schemaVersion !== 1 || report.job !== 'mobile-ios-smoke' || report.sha !== sha
      || report.runId !== String(job.run_id) || report.runAttempt !== String(job.run_attempt)
      || report.platform !== 'ios' || !Array.isArray(report.attempts)) {
    throw new Error('Device report identity does not match job.');
  }
  if (report.suite !== 'smoke' || report.forcedFailure !== false || report.trial !== false
      || report.event !== 'workflow_dispatch' || !['github-hosted', 'self-hosted'].includes(report.runner)) {
    return { ...row, outcome: 'excluded' };
  }
  row.runner = report.runner;
  row.version = toolVersions(report);
  if (job.status !== 'completed' || !['success', 'failure'].includes(job.conclusion)
      || job.conclusion !== report.jobStatus || !report.attempts.length) return { ...row, outcome: 'incomplete' };
  if (job.conclusion === 'success' && !validSuccess(report)) return { ...row, outcome: 'incomplete' };
  recordFirstAttempt(row, report);
  row.firstPass = job.conclusion === 'success' && report.firstPass;
  row.recovered = job.conclusion === 'success' && report.attempts.length > 1;
  row.outcome = outcome(row);
  return row;
}

if (import.meta.main === undefined) throw new Error('Use Node 24 LTS to measure iOS smoke jobs.');
if (import.meta.main) {
  const [sha, metadata, report, log] = process.argv.slice(2);
  if (!log) throw new Error('Usage: node scripts/measure-ios-smoke.mjs SHA JOB.json REPORT.json|- JOB.log|-');
  const load = file => JSON.parse(readFileSync(file, 'utf8'));
  const row = measure(sha, load(metadata), report === '-' ? null : load(report), log === '-' ? '' : readFileSync(log, 'utf8'));
  console.log(JSON.stringify(row));
}
