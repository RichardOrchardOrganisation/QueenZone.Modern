import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { resolveGitExecutable } from './lib/git-executable.mjs';
import { mkdirSync, mkdtempSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { changedBudgets, increases } from './check-maestro-budgets.mjs';
import { MAESTRO_DIR, checkFlowText } from './check-maestro-flows.mjs';

const wait = (ms, id = 'news-screen') =>
  '- extendedWaitUntil:\n    visible:\n      id: ' + id + '\n    timeout: ' + ms + '\n';

test('detects deliberate increases that still fit the absolute flow rules', () => {
  const base = readFileSync(join(MAESTRO_DIR, 'flows/04-news-story.yaml'), 'utf8');
  const slower = base.replace('timeout: 20000', 'timeout: 40000');
  const retry = '# Loopback recovery\n- retry:\n    maxRetries: 1\n    commands:\n      - tapOn: Try again\n';
  assert.deepEqual(checkFlowText(slower), []);
  assert.deepEqual(checkFlowText(base + retry), []);
  assert.match(increases(base, slower)[0], /longer wait/);
  assert.deepEqual(increases(base, base + retry), ['additional recovery attempts']);
  assert.deepEqual(increases('', retry), ['additional recovery attempts']);
});

test('matches repeated outcomes independent of command order, comments and line endings', () => {
  const before = wait(15000) + wait(10000);
  assert.deepEqual(increases(before, '# ready\n' + wait(9000) + wait(15000).replaceAll('\n', '\r\n') + wait(20000, 'story')), []);
  const padded = wait(20000).replace('news-screen', 'news-screen' + ' '.repeat(100000) + '# ready');
  assert.equal(increases(before, padded).length, 1);
  assert.equal(increases(before, wait(15000) + wait(12000)).length, 1);
  assert.throws(() => increases(before, '- extendedWaitUntil: { timeout: 35000 }'), /block/);
  assert.throws(() => increases(before, wait(5000) + '    timeout: 20000'), /single/);
  assert.throws(() => increases('', '    maxRetries: many'), /bounded/);
});

test('uses the supplied immutable base even after a rename or an unrelated checkout edit', t => {
  const cwd = mkdtempSync(join(tmpdir(), 'qz-budget-'));
  t.after(() => rmSync(cwd, { recursive: true, force: true }));
  const git = (...args) => execFileSync(resolveGitExecutable(), ['-c', 'user.name=Test', '-c', 'user.email=test@example.invalid',
    '-c', 'commit.gpgSign=false', ...args], { cwd, encoding: 'utf8', stdio: 'pipe' }).trim();
  const commit = () => {
    git('add', '.');
    git('commit', '-qm', 'fixture');
    return git('rev-parse', 'HEAD');
  };
  git('init', '-q');
  const dir = join(cwd, MAESTRO_DIR);
  mkdirSync(dir, { recursive: true });
  const original = join(dir, 'original.yaml');
  const moved = join(dir, 'moved.yaml');
  writeFileSync(original, wait(15000) + wait(10000, 'other'));
  const base = commit();
  renameSync(original, moved);
  writeFileSync(moved, wait(30000) + wait(10000, 'other'));
  const head = commit();
  writeFileSync(moved, wait(5000));
  assert.match(changedBudgets(base, head, cwd)[0], /moved.yaml.*longer wait/);
  assert.throws(() => changedBudgets('', head, cwd), /SHAs/);
  assert.throws(() => changedBudgets('a'.repeat(40), head, cwd));
});
