import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';

function fixture(t, { localCopy = false } = {}) {
  const root = mkdtempSync(join(tmpdir(), 'mobile-cli-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  const alias = join(root, 'linked scripts');
  const target = localCopy ? join(root, 'scripts') : import.meta.dirname;
  if (localCopy) mkdirSync(target);
  symlinkSync(target, alias, 'junction');
  const run = (name, ...args) => spawnSync(process.execPath, [join(alias, name + '.mjs'), ...args],
    { cwd: root, encoding: 'utf8' });
  return { root, run };
}

test('aliased Maestro lint rejects a retried assertion and reports a clean repair', t => {
  const { root, run } = fixture(t, { localCopy: true });
  const name = 'check-maestro-flows';
  copyFileSync(join(import.meta.dirname, name + '.mjs'), join(root, 'scripts', name + '.mjs'));
  const dir = join(root, 'src/QueenZone.Mobile/maestro');
  mkdirSync(dir, { recursive: true });
  const file = join(dir, 'trial.yaml');
  const prefix = 'appId: org.queenzone.mobile\n---\n# Transport recovery\n- retry:\n    maxRetries: 1\n    commands:\n';
  writeFileSync(file, prefix + '      - assertVisible: Ready\n');
  const broken = run(name);
  assert.equal(broken.status, 1, broken.stderr);
  assert.match(broken.stderr, /no-retried-assertion/);
  writeFileSync(file, prefix + '      - tapOn: Retry\n- assertVisible: Ready\n');
  const repaired = run(name);
  assert.equal(repaired.status, 0, repaired.stderr);
  assert.match(repaired.stdout, /Maestro flow rules passed/);
});

test('aliased Android crash classifier leaves evidence for the retry guard', t => {
  const { root, run } = fixture(t);
  const log = join(import.meta.dirname, 'fixtures/android-app-crash/fatal-signal-queenzone.logcat');
  const result = run('classify-android-app-crash', '--logcat', log, '--write-dir', root);
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /class=APP_CRASH/);
  assert.match(readFileSync(join(root, 'android-app-crash'), 'utf8'), /^source=logcat$/m);
});

for (const [name, args, status, message] of [
  ['collect-mobile-reliability', [], 1, /Usage: node scripts\/collect-mobile-reliability/],
  ['expo-weekly-update', ['invalid'], 2, /Usage: node scripts\/expo-weekly-update/],
  ['supported-mobile-clients', [], 1, /Usage: node scripts\/supported-mobile-clients/],
  ['Get-MobileCrapReport', ['--enforce'], 1, /require --baseline/],
  ['Test-TypeScriptCoverageGate', ['--floors', 'absent.json'], 1, /Missing mobile coverage floors file/],
]) {
  test(name + ' rejects invalid arguments through a directory alias', t => {
    const result = fixture(t).run(name, ...args);
    assert.equal(result.status, status, result.stderr);
    assert.match(result.stderr, message);
  });
}
