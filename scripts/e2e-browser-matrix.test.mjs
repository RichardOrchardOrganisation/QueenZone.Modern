import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { spawnPwsh } from './test-helpers/pwsh.mjs';

test('browser matrix runs serially on main and only uploads safe results', () => {
  const workflow = readFileSync(new URL('../.github/workflows/website-browser-matrix.yml', import.meta.url), 'utf8');
  assert.match(workflow, /github.ref == 'refs\/heads\/main'/);
  assert.match(workflow, /max-parallel: 1/);
  assert.match(workflow, /browser: \[firefox, webkit\]/);
  assert.match(workflow, /-Mode Deterministic -MatrixBrowser \$env:ENGINE/);
  assert.doesNotMatch(workflow, /ConnectionStrings|\.trx|\.zip|\.png/);
  assert.match(workflow, /\/safe\/results\.json/);
});

for (const [scenario, args] of [
  ['SQL mode', ['-Mode', 'RealData']],
  ['remote URL', ['-Mode', 'Deterministic', '-BaseUrl', 'https://example.invalid']],
  ['attached app', ['-Mode', 'Deterministic', '-SkipAppStart']],
  ['narrower filter', ['-Mode', 'Deterministic', '-CategoryFilter', 'SmokeTests']],
]) {
  test('browser matrix rejects ' + scenario + ' before setup', () => {
    const result = spawnPwsh(['-File', './Run-E2E.ps1', '-MatrixBrowser', 'webkit', ...args],
      { cwd: new URL('.', import.meta.url), encoding: 'utf8' });
    assert.equal(result.error, undefined);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /MatrixBrowser requires local Deterministic/);
  });
}
