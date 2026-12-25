// Keep the native verdict separate from Maestro's JUnit outcome.
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { APP_CRASH, classifyAndroidAppCrash } from './classify-android-app-crash.mjs';

export function assess({ logcat, crashBuffer, tombstone, processAlive, transport, status, consoleLog }) {
  const crash = classifyAndroidAppCrash({ logcat, crashBuffer, tombstone, processAlive });
  const trace = [crash.exception, ...crash.frames].join('\n');
  const warnings = logcat.split('\n').filter(line =>
    /\bW\s+/.test(line) && /removeViewAt|parentView|SurfaceMountingManager/.test(line)).length;
  let outcome;
  if (crash.class === APP_CRASH) {
    if (/removeViewAt|parentView|react\.fabric/i.test(trace)) outcome = 'fabric-crash';
    else if (/libhermes|hermes::/i.test(trace)) outcome = 'hermes-crash';
    else outcome = 'other-app-crash';
  } else if (transport !== 'device' || /DeviceServerDied|device offline|DEADLINE_EXCEEDED/.test(consoleLog)) {
    outcome = 'transport';
  } else if (status !== 0) {
    outcome = /Assertion is false|Assertion failed|Element not found/i.test(consoleLog) ? 'assertion' : 'unclassified';
  } else if (processAlive !== 'true' || !logcat.trim()) {
    outcome = 'missing-evidence';
  } else {
    outcome = 'passed';
  }
  return { outcome, warnings, processAlive, transport, maestroStatus: status, source: crash.source };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const [dir, code, processAlive, transport] = process.argv.slice(2);
  const read = name => existsSync(join(dir, name)) ? readFileSync(join(dir, name), 'utf8') : '';
  const report = assess({
    logcat: read('logcat.txt'), crashBuffer: read('logcat-crash.txt'), tombstone: read('tombstone'),
    consoleLog: read('maestro-console.log'), processAlive, transport, status: Number(code),
  });
  const result = { ...report, sha: process.env.GITHUB_SHA ?? null, fingerprint: read('device-fingerprint.txt').trim() };
  writeFileSync(join(dir, 'navigation-stress.json'), JSON.stringify(result, null, 2));
  console.log('Navigation stress', JSON.stringify(result));
  if (report.outcome !== 'passed') process.exitCode = 1;
}
