// Compare only complete, direct blocks in the repository's Maestro YAML dialect.
// Keep new outcomes subject to the independent syntax and absolute limit checks.
import { execFileSync } from 'node:child_process';
import { resolveGitExecutable } from './lib/git-executable.mjs';
import { MAESTRO_DIR, parseKeyLine } from './check-maestro-flows.mjs';

function waitAt(lines, index) {
  const indent = lines[index].search(/\S/);
  const selector = [];
  const times = [];
  for (const line of lines.slice(index + 1)) {
    if (!line.trim() || line.trimStart().startsWith('#')) continue;
    if (line.search(/\S/) <= indent) break;
    const item = parseKeyLine(line);
    if (item?.key === 'timeout') times.push(item.value);
    else selector.push(line.split(' #', 1)[0].trim().replace(/:\s+/, ': '));
  }
  if (!selector.length || times.length !== 1 || !/^\d+$/.test(times[0])) {
    throw new Error('Expected a single numeric timeout and a visible or notVisible condition.');
  }
  return [JSON.stringify(selector), Number(times[0])];
}

function budgets(source) {
  const waits = new Map();
  const lines = source.split(/\r?\n/);
  let retries = 0;
  for (const [index, line] of lines.entries()) {
    const item = parseKeyLine(line);
    if (item?.key === 'maxRetries') {
      if (!/^[01]$/.test(item.value)) throw new Error('Use a bounded retry count.');
      retries += Number(item.value);
    }
    if (item?.key !== 'extendedWaitUntil') continue;
    if (item.value && !item.value.startsWith('#')) throw new Error('Use a block extendedWaitUntil.');
    const [key, timeout] = waitAt(lines, index);
    if (!waits.has(key)) waits.set(key, []);
    waits.get(key).push(timeout);
  }
  return { waits, retries };
}

export function increases(before, after) {
  const base = budgets(before);
  const candidate = budgets(after);
  const findings = [];
  if (candidate.retries > base.retries) findings.push('additional recovery attempts');
  for (const [key, times] of candidate.waits) {
    const previous = base.waits.get(key);
    if (!previous) continue;
    // Reordering identical outcomes cannot hide a longer second wait.
    const longestFirst = (a, b) => b - a;
    previous.sort(longestFirst);
    times.sort(longestFirst);
    if (times.some((ms, i) => ms > (previous[i] ?? previous[0]))) {
      findings.push('longer wait for ' + key);
    }
  }
  return findings;
}

export function changedBudgets(base, head, cwd = process.cwd()) {
  if (![base, head].every(sha => /^[0-9a-f]{40}$/.test(sha))) throw new Error('Expected two commit SHAs.');
  const git = (...args) => execFileSync(resolveGitExecutable(), args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  const changes = git('diff', '--name-status', '--find-renames', '--diff-filter=AMR', '-z',
    base, head, '--', MAESTRO_DIR).split('\0');
  const issues = [];
  for (let i = 0; i < changes.length - 1;) {
    const status = changes[i++];
    const original = changes[i++];
    const file = status.startsWith('R') ? changes[i++] : original;
    if (!file.endsWith('.yaml')) continue;
    const before = status === 'A' ? '' : git('show', base + ':' + original);
    const after = git('show', head + ':' + file);
    for (const finding of increases(before, after)) issues.push(file + ' — ' + finding);
  }
  return issues;
}

if (import.meta.main) {
  const issues = changedBudgets(process.argv[2], process.argv[3]);
  for (const issue of issues) console.error(issue);
  if (issues.length) {
    console.error('Restore the existing limit and diagnose the first failure. See docs/architecture/testing-policy.md.');
    process.exitCode = 1;
  }
}
