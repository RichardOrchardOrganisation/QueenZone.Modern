import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { it } from 'node:test';

const require = createRequire(import.meta.url);
const { scanExpoModulesAsync } = require('expo-modules-autolinking/build/platforms/apple/moduleScanner') as {
  scanExpoModulesAsync: (
    scanner: { scanModules: (paths: string[], options: { timeout: number }) => Promise<unknown> },
    roots: Record<string, string>,
  ) => Promise<unknown>;
};

it('uses fresh Swift file inputs for unsigned simulator builds without dropping unannotated files or retrying', async (t) => {
  const root = mkdtempSync(path.join(tmpdir(), 'qz swift '));
  const previous = process.env.QZ_EXPO_SWIFT_INPUTS;
  t.after(() => {
    rmSync(root, { recursive: true, force: true });
    if (previous == null) delete process.env.QZ_EXPO_SWIFT_INPUTS;
    else process.env.QZ_EXPO_SWIFT_INPUTS = previous;
  });
  for (const dir of ['ios', 'Tests', 'node_modules', 'Pods', '.hidden']) {
    mkdirSync(path.join(root, dir));
    writeFileSync(path.join(root, dir, 'Example.swift'), '@ExpoModule public class Example {}');
  }
  writeFileSync(path.join(root, 'Other.m'), '');
  const plain = path.join(root, 'Plain.swift');
  writeFileSync(plain, 'struct Plain {}');
  const moduleFile = path.join(root, 'ios', 'Example.swift');
  const calls: string[][] = [];
  const report = { warnings: [], modules: [{ name: 'Example' }] };
  const scanner = {
    scanModules: async (files: string[], options: { timeout: number }) => {
      assert.equal(options.timeout, 5000);
      calls.push(files.map((file) => path.resolve(file)).sort());
      return report;
    },
  };
  const roots = { example: root };
  delete process.env.QZ_EXPO_SWIFT_INPUTS;
  assert.equal(await scanExpoModulesAsync(scanner, roots), report);
  assert.deepEqual(calls.pop(), [root]);
  process.env.QZ_EXPO_SWIFT_INPUTS = '1';
  assert.equal(await scanExpoModulesAsync(scanner, roots), report);
  assert.deepEqual(calls.pop(), [plain, moduleFile].sort());
  rmSync(plain);
  const added = path.join(root, 'Added.swift');
  writeFileSync(added, '@ExpoModule public class Added {}');
  assert.equal(await scanExpoModulesAsync(scanner, roots), report);
  assert.deepEqual(calls.pop(), [added, moduleFile].sort());
  // Never truncate the source set to fit a command line. Simulate many packages
  // sharing a fixture and require the original roots when the list is too long.
  writeFileSync(path.join(root, 'x'.repeat(140) + '.swift'), '');
  const large = Object.fromEntries(Array.from({ length: 1000 }, (_, index) => [String(index), root]));
  assert.equal(await scanExpoModulesAsync(scanner, large), report);
  assert.deepEqual(calls.pop(), Object.values(large));

  let attempts = 0;
  const warning = t.mock.method(console, 'warn', () => undefined);
  const failing = { scanModules: async () => {
    attempts++;
    throw new Error('synthetic scanner failure');
  } };
  assert.equal(await scanExpoModulesAsync(failing, roots), null);
  assert.equal(attempts, 1);
  assert.equal(warning.mock.callCount(), 1);
  assert.match(String(warning.mock.calls[0].arguments[0]), /synthetic scanner failure/);
});
