import assert from 'node:assert/strict';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { resolvePwshExecutable } from './pwsh.mjs';

test('explicit absolute PWSH wins and fixed system locations precede user installs', () => {
  const custom = join(homedir(), 'PowerShell Preview', 'pwsh');
  assert.equal(resolvePwshExecutable(custom, () => true), custom);
  assert.equal(resolvePwshExecutable('./pwsh', () => true), '/usr/bin/pwsh');
});

test('discover Apple Silicon Homebrew and user-local PowerShell without a PATH search', () => {
  for (const expected of ['/opt/homebrew/bin/pwsh', join(homedir(), '.local', 'bin', 'pwsh')]) {
    assert.equal(resolvePwshExecutable('', file => file === expected), expected);
  }
  assert.throws(() => resolvePwshExecutable('pwsh', () => false), /Set PWSH to an absolute path/);
});
