import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createGitHubClient } from '../github-client.mjs';
import { collect } from './ci.mjs';

const run = {
  id: 42, head_sha: '4248b4e2' + '1'.repeat(32), conclusion: 'failure', event: 'merge_group',
  html_url: 'https://github.com/example/app/actions/runs/42', run_attempt: 1,
};
const job = {
  name: 'Mobile iOS build', id: 56, run_id: 42, run_attempt: 1, head_sha: run.head_sha,
  created_at: '2026-12-28T05:51:52Z', completed_at: '2026-12-28T06:06:52Z',
  runner_id: 0, runner_name: '', labels: ['macos-26'], steps: [], conclusion: 'cancelled',
  html_url: run.html_url + '/job/56',
};
const annotations = [
  { message: 'The job was not acquired by Runner of type hosted even after multiple attempts' },
  { message: 'Due to capacity constraints, jobs targeting macOS arm64 runners may experience longer queue times.' },
];

async function inspect({ parent = run, child = job, notes = annotations } = {}) {
  const requests = [];
  const warnings = [];
  const github = createGitHubClient({
    owner: 'example', repo: 'app',
    fetchImpl: async (url) => {
      if (url.includes('/actions/runs?')) {
        const matches = new URL(url).searchParams.get('status') === parent.conclusion;
        return Response.json({ workflow_runs: matches ? [parent] : [] });
      }
      if (url.includes('/actions/runs/42/jobs?')) return Response.json({ jobs: [child] });
      requests.push(url);
      if (notes === null) return Response.json({ message: 'private error' }, { status: 403 });
      return Response.json(notes);
    },
  });
  const candidates = await collect({ github, warnings });
  return { requests, warnings, candidates };
}

test('unassigned hosted iOS job reports the original queue interval and job without duplicating an issue', async () => {
  const { requests, warnings, candidates } = await inspect();
  assert.deepEqual(candidates, []);
  assert.deepEqual(requests, ['https://api.github.com/repos/example/app/check-runs/56/annotations?per_page=100']);
  assert.equal(warnings.length, 1);
  for (const expected of ['hosted macOS capacity', 'macos-26', '900s', 'zero steps', '4248b4e2', 'attempt 1', job.html_url]) {
    assert.ok(warnings[0].includes(expected), expected);
  }
  assert.ok(!warnings[0].includes(run.head_sha));
});

test('the Simulator compiler and historical build name retain native allocation evidence', async () => {
  const ci = readFileSync(new URL('../../../.github/workflows/ci.yml', import.meta.url), 'utf8');
  const compiler = ci.match(/^  mobile-ios:\n    name: (.+)$/m)[1];
  for (const name of [compiler, 'Mobile iOS build']) {
    const { warnings } = await inspect({ child: { ...job, name } });
    assert.equal(warnings.length, 1, name);
    assert.ok(warnings[0].startsWith(name + ' · hosted macOS capacity'));
  }
  const gate = await inspect({ child: { ...job, labels: ['ubuntu-latest'], conclusion: 'failure' } });
  assert.deepEqual(gate.requests, []);
  assert.deepEqual(gate.warnings, []);
});

test('normal cancellations, real builds and unrelated jobs never query capacity evidence', async () => {
  for (const changes of [
    { runner_name: 'mac' }, { runner_id: 7 }, { steps: [{ name: 'Checkout' }] }, { steps: undefined },
    { name: 'Web browser tests' }, { labels: ['self-hosted', 'macos-26'] }, { conclusion: 'failure' },
    { head_sha: 'stale' }, { run_attempt: 2 }, { run_id: 41 },
  ]) {
    const result = await inspect({ child: { ...job, ...changes } });
    assert.deepEqual(result.requests, []);
    assert.deepEqual(result.warnings, []);
  }
  const result = await inspect({ parent: { ...run, conclusion: 'cancelled' } });
  assert.deepEqual(result.requests, []);
  assert.deepEqual(result.warnings, []);
});

test('missing or unrelated annotations stay unconfirmed without reflecting external text', async () => {
  for (const notes of [[], null, [annotations[0]], [annotations[1]], [{ message: 'private text' }]]) {
    const { warnings } = await inspect({ notes });
    assert.equal(warnings.length, 1);
    assert.match(warnings[0], /cause unconfirmed/);
    assert.doesNotMatch(warnings[0], /capacity|private/);
  }
});

test('cancelled device runs need positive allocation evidence to distinguish operator cancellations', async () => {
  const parent = { ...run, event: 'schedule', path: '.github/workflows/mobile-device-smoke.yml',
    head_branch: 'main', conclusion: 'cancelled' };
  const child = { ...job, name: 'Mobile iOS device smoke' };
  assert.deepEqual((await inspect({ parent, child, notes: [] })).warnings, []);
  assert.match((await inspect({ parent, child })).warnings[0], /hosted macOS capacity/);
});

test('only the weekly gardener can read check annotations', () => {
  const workflow = readFileSync(new URL('../../../.github/workflows/gardener.yml', import.meta.url), 'utf8');
  const [weekly, hourly] = workflow.split('  deployment-queue:');
  assert.match(weekly, /^      checks: read$/m);
  assert.doesNotMatch(hourly, /checks:/);
  assert.doesNotMatch(workflow, /checks: write/);
});

test('failed scheduled and manual device suites report hosted capacity for the actual cancelled job', async () => {
  const device = { ...run, path: '.github/workflows/mobile-device-smoke.yml', head_branch: 'main' };
  for (const event of ['workflow_dispatch', 'schedule']) {
    for (const name of ['Mobile iOS device smoke', 'Mobile iOS extended device suite']) {
      const result = await inspect({ parent: { ...device, event }, child: { ...job, name, completed_at: '2026-12-28T06:06:53Z' } });
      assert.equal(result.warnings.length, 1);
      assert.ok(result.warnings[0].startsWith(name + ' · hosted macOS capacity'));
      assert.match(result.warnings[0], /wait 901s/);
    }
  }
  for (const override of [{ path: 'ci.yml' }, { head_branch: 'other' }, { event: 'pull_request' }]) {
    const { requests } = await inspect({ parent: { ...device, event: 'schedule', ...override },
      child: { ...job, name: 'Mobile iOS device smoke' } });
    assert.deepEqual(requests, []);
  }
});
