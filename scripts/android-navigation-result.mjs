// Keep the native verdict separate from Maestro's JUnit outcome.
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { APP_CRASH, classifyAndroidAppCrash } from './classify-android-app-crash.mjs';

// ADB may already be connected again by the end-of-run snapshot. Require the
// same emulator in the host request and response, and keep prior assertions.
function consoleFailure(text, status) {
  const transport = text.search(/DeviceServerDied|device offline|DEADLINE_EXCEEDED|Command failed \(host:transport:(emulator-\d+)\): device '\1' not found/);
  const assertion = text.search(/Assertion is false|Assertion failed|Element not found/i);
  if (status !== 0 && assertion >= 0 && (transport < 0 || assertion < transport)) return 'assertion';
  return transport >= 0 ? 'transport' : 'unclassified';
}

export function assess({ logcat, crashBuffer, tombstone, processAlive, transport, status, consoleLog }) {
  const crash = classifyAndroidAppCrash({ logcat, crashBuffer, tombstone, processAlive });
  const trace = [crash.exception, ...crash.frames].join('\n');
  const warnings = logcat.split('\n').filter(line =>
    /\bW\s+/.test(line) && /removeViewAt|parentView|SurfaceMountingManager/.test(line)).length;
  const symptom = consoleFailure(consoleLog, status);
  let outcome;
  if (crash.class === APP_CRASH) {
    if (/removeViewAt|parentView|react\.fabric/i.test(trace)) outcome = 'fabric-crash';
    else if (/libhermes|hermes::/i.test(trace)) outcome = 'hermes-crash';
    else outcome = 'other-app-crash';
  } else if (transport !== 'device' || symptom === 'transport') {
    outcome = 'transport';
  } else if (!Number.isInteger(status) || status < 0 || status > 255) {
    outcome = 'missing-evidence';
  } else if (status !== 0) {
    outcome = symptom;
  } else if (processAlive !== 'true' || !logcat.trim()) {
    outcome = 'missing-evidence';
  } else {
    outcome = 'passed';
  }
  return { outcome, warnings, processAlive, transport, maestroStatus: status, source: crash.source };
}

if (import.meta.main === undefined) throw new Error('The stress check requires Node 24 LTS with import.meta.main.');
if (import.meta.main) {
  const [dir, code, processAlive, transport] = process.argv.slice(2);
  const read = name => existsSync(join(dir, name)) ? readFileSync(join(dir, name), 'utf8') : '';
  const report = assess({
    logcat: read('logcat.txt'), crashBuffer: read('logcat-crash.txt'), tombstone: read('tombstone'),
    consoleLog: read('maestro-console.log'), processAlive, transport,
    status: /^(0|[1-9]\d{0,2})$/.test(code) ? Number(code) : null,
  });
  const result = {
    ...report, sha: process.env.GITHUB_SHA ?? null, fingerprint: read('device-fingerprint.txt').trim(),
    runId: process.env.GITHUB_RUN_ID ?? null, runAttempt: process.env.GITHUB_RUN_ATTEMPT ?? null,
    job: process.env.GITHUB_JOB ?? null,
  };
  writeFileSync(join(dir, 'navigation-stress.json'), JSON.stringify(result, null, 2));
  console.log('Navigation stress', JSON.stringify(result));
  if (report.outcome !== 'passed') process.exitCode = 1;
}
