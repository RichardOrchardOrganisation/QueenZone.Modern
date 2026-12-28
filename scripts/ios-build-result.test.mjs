import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';

const ci = readFileSync(new URL('../.github/workflows/ci.yml', import.meta.url), 'utf8');
const gate = ci.split('  mobile-ios-ok:\n')[1].split('\n  #')[0];

test('only one required iOS result exists and it waits for both selector and compile', () => {
  assert.equal(ci.match(/^    name: Mobile iOS build$/gm)?.length, 1);
  assert.match(ci, /  mobile-ios:\n    name: Compile iOS Simulator app\n    runs-on: .*mobile-ios-runner/);
  assert.match(gate, /^    name: Mobile iOS build$/m);
  assert.match(gate, /^    runs-on: ubuntu-latest$/m);
  assert.match(gate, /^    needs: \[changes, mobile-ios-runner, mobile-ios\]$/m);
  assert.match(gate, /^    if: always\(\)$/m);
  for (const [key, source] of Object.entries({
    CLASSIFIER: 'changes.result', NATIVE: 'changes.outputs.mobile_native',
    SELECTOR: 'mobile-ios-runner.result', COMPILE: 'mobile-ios.result',
  })) {
    assert.ok(gate.includes(key + ': ${{ needs.' + source + ' }}'), key);
  }
});

test('required result accepts only explicit non-native skips or a successful native build', () => {
  const script = gate.split('        run: |\n')[1];
  assert.ok(script);
  for (const [CLASSIFIER, NATIVE, SELECTOR, COMPILE, expected] of [
    ['success', 'false', 'skipped', 'skipped', 0],
    ['success', 'true', 'success', 'success', 0],
    ['success', 'true', 'success', 'skipped', 1],
    ['success', 'true', 'success', 'cancelled', 1],
    ['success', 'true', 'success', 'failure', 1],
    ['success', 'true', 'failure', 'skipped', 1],
    ['success', 'true', 'skipped', 'skipped', 1],
    ['success', 'true', 'cancelled', 'skipped', 1],
    ['failure', 'false', 'skipped', 'skipped', 1],
    ['cancelled', 'true', 'success', 'success', 1],
    ['success', '', 'skipped', 'skipped', 1],
    ['success', 'unknown', 'success', 'success', 1],
    ['success', 'false', 'success', 'failure', 1],
    ['success', 'false', 'success', 'success', 1],
  ]) {
    const env = { CLASSIFIER, NATIVE, SELECTOR, COMPILE };
    const actual = spawnSync('bash', ['-euc', script], { env, encoding: 'utf8' });
    assert.equal(actual.status, expected, JSON.stringify(env) + actual.stderr);
  }
});
