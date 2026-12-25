import { cpSync, mkdirSync, readFileSync, symlinkSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as checker from './check-feature-map.mjs';
import { createFixture, changeEntry, writeFixtureFile, addAdmin, flowFile } from './test-support/feature-map-fixture.mjs';

const repo = checker.repoRootFrom();

function copyCli(root) {
  mkdirSync(path.join(root, 'scripts'), { recursive: true });
  cpSync(path.join(repo, 'scripts/check-feature-map.mjs'), path.join(root, 'scripts/check-feature-map.mjs'));
  cpSync(path.join(repo, 'scripts/lib/feature-map'), path.join(root, 'scripts/lib/feature-map'), { recursive: true });
}

function runCli(root, args = []) {
  const result = spawnSync(process.execPath, ['scripts/check-feature-map.mjs', ...args], { cwd: root, encoding: 'utf8' });
  assert.equal(result.error, undefined);
  assert.equal(result.signal, null);
  return result;
}

test('all existing named exports remain available through the CLI module', () => {
  assert.deepEqual(Object.keys(checker).sort(), [
    'repoRootFrom', 'toPosix', 'compareText', 'normalizeNewlines', 'parseTestIdKeys',
    'parseScreenRegistrations', 'listScreenFiles', 'exportedNames', 'listPageFiles',
    'pageDirective', 'minimatchPrefix', 'loadFeatureMap', 'entryScreens', 'generateIndexMarkdown',
    'resolveFeature', 'resolveDriveFlow', 'listUiSourcePaths', 'pageModelPostHandlers',
    'checkFeatureMap', 'main', 'PENDING_ADMIN_CEILING', 'CONFIRM_ONLY_ADMIN_PAGES', 'GET_WRITES_ADMIN_PAGES',
  ].sort());
  assert.equal(checker.repoRootFrom(pathToFileURL('/fixture/scripts/check-feature-map.mjs')), path.resolve('/fixture'));
});

test('real-repository CLI exits zero with unchanged success text', () => {
  const result = runCli(repo);
  assert.equal(result.status, 0, result.stderr);
  assert.equal(result.stdout, 'Feature map ok.\n');
  const expected = checker.checkFeatureMap({ root: repo });
  assert.equal(result.stderr, expected.warnings.map((warning) => `Warning: ${warning}\n`).join(''));
});

test('copied CLI resolves the fixture root from its own module, including when cwd differs', (t) => {
  const root = createFixture(t);
  copyCli(root);
  const write = runCli(root, ['--write']);
  assert.equal(write.status, 0, write.stderr);
  assert.equal(write.stdout, 'Feature map index written.\n');
  assert.equal(write.stderr, '');
  const read = spawnSync(process.execPath, [path.join(root, 'scripts/check-feature-map.mjs')], { cwd: tmpdir(), encoding: 'utf8' });
  assert.equal(read.status, 0, read.stderr);
  assert.equal(read.stdout, 'Feature map ok.\n');
  assert.equal(read.stderr, '');
});

test('a directory alias cannot turn a failed CLI check into a silent pass', (t) => {
  const root = createFixture(t);
  copyCli(root);
  const alias = path.join(root, 'linked scripts');
  symlinkSync(path.join(root, 'scripts'), alias, 'junction');
  const check = () => spawnSync(process.execPath, [path.join(alias, 'check-feature-map.mjs')], {
    cwd: tmpdir(), encoding: 'utf8',
  });

  changeEntry(root, 'mobile', { testIds: ['absent'] });
  checker.checkFeatureMap({ root, write: true });
  const broken = check();
  assert.equal(broken.status, 1, broken.stderr);
  assert.match(broken.stderr, /testIds key 'absent' is missing/);

  changeEntry(root, 'mobile', { testIds: ['home'] });
  checker.checkFeatureMap({ root, write: true });
  const repaired = check();
  assert.equal(repaired.status, 0, repaired.stderr);
  assert.equal(repaired.stdout, 'Feature map ok.\n');
});

test('CLI --resolve and --flows support ids, aliases and drive names without validating coverage', (t) => {
  const root = createFixture(t);
  copyCli(root);
  const entry = checker.loadFeatureMap(root).entries[0];
  for (const name of ['mobile.home', 'home', 'launch']) {
    const resolve = runCli(root, ['--resolve', name]);
    assert.equal(resolve.status, 0, resolve.stderr);
    assert.equal(resolve.stdout, `${JSON.stringify(entry, null, 2)}\n`);
    assert.equal(resolve.stderr, '');
    const flows = runCli(root, ['--flows', name]);
    assert.equal(flows.status, 0, flows.stderr);
    assert.equal(flows.stdout, `${flowFile}\n`);
    assert.equal(flows.stderr, '');
  }
  const empty = runCli(root, ['--flows', 'web.home']);
  assert.equal(empty.status, 0);
  assert.equal(empty.stdout, '');
  assert.equal(empty.stderr, '');
});

for (const args of [['--resolve', 'absent'], ['--flows', 'absent'], ['--resolve'], ['--flows']]) {
  test(`CLI rejects unknown or absent feature: ${args.join(' ')}`, (t) => {
    const root = createFixture(t);
    copyCli(root);
    const result = runCli(root, args);
    assert.equal(result.status, 1);
    assert.equal(result.stdout, '');
    assert.equal(result.stderr, `Unknown feature '${args[1] ?? ''}'.\n`);
  });
}

for (const arg of ['--bogus', '--help', '--list']) {
  test(`CLI rejects unsupported argument ${arg}`, (t) => {
    const root = createFixture(t);
    copyCli(root);
    const result = runCli(root, [arg]);
    assert.equal(result.status, 1);
    assert.equal(result.stdout, '');
    assert.match(result.stderr, new RegExp(`Error: Unknown argument: ${arg}\\n    at parseArgs `));
  });
}

test('failing fixture CLI emits warnings before errors and leaves the index untouched', (t) => {
  const root = createFixture(t);
  copyCli(root);
  addAdmin(root, undefined, { admin: { actions: ['Delete'], externalEffects: [], verification: 'fixture-record', getWrites: false } });
  changeEntry(root, 'mobile', { drive: { launch: 'absent.yaml' }, testIds: ['stale'] });
  checker.checkFeatureMap({ root, write: true });
  const indexPath = path.join(root, 'docs/feature-map/README.md');
  const before = readFileSync(indexPath);
  const result = runCli(root);
  assert.equal(result.status, 1);
  assert.equal(result.stdout, '');
  assert.equal(result.stderr, [
    'Warning: web.admin: confirm the spec only completes on records it created.',
    'mobile.home: drive.launch missing absent.yaml.',
    "mobile.home: testIds key 'stale' is missing from testIds.ts.",
    '',
  ].join('\n'));
  assert.deepEqual(readFileSync(indexPath), before);
});

test('malformed map JSON fails the CLI with a nonzero exit and file diagnostic', (t) => {
  const root = createFixture(t);
  copyCli(root);
  writeFixtureFile(root, 'docs/feature-map/web/home.json', '{');
  const result = runCli(root);
  assert.equal(result.status, 1);
  assert.equal(result.stdout, '');
  assert.match(result.stderr, /docs\/feature-map\/web\/home.json is not valid JSON:/);
});
