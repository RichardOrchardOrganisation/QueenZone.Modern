import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createGitHubClient } from './github-client.mjs';
import { planFilings } from './core.mjs';
import { loadFilerFiles, repoRootFrom } from './config.mjs';
import { buildMarker } from './templates.mjs';

test('hourly inspector covers each device cron and gives journeys a distinct title', () => {
  const gardener = readFileSync('.github/workflows/gardener.yml', 'utf8');
  const workflow = readFileSync('.github/workflows/mobile-device-smoke.yml', 'utf8');
  assert.ok(gardener.split('  deployment-queue:')[1].includes('node scripts/issue-filer/device-schedule.mjs'));
  for (const cron of ['0 4 * * 1-5', '0 16 * * 1-5', '0 8 * * 6']) assert.ok(workflow.includes('cron: "' + cron + '"'));
  assert.match(workflow, /^run-name: .*schedule == '0 16 \* \* 1-5' && 'Mobile device journeys'/m);
});

import { overdueDevices } from './device-schedule.mjs';

const now = new Date('2026-12-28T12:22:00Z');
const run = {
  event: 'schedule', head_branch: 'main', path: '.github/workflows/mobile-device-smoke.yml',
  created_at: '2026-12-28T11:20:00Z', display_title: 'Mobile device smoke',
};
const check = (runs, at = now) => overdueDevices({ listScheduledDevices: async () => runs }, new Date(at), 'a/b');

test('Monday absence is visible after grace, even after Saturday stress, and clears on late creation', async () => {
  assert.deepEqual(await check([], '2026-12-28T11:59:59Z'), []);
  const [gap] = await check([{ ...run, created_at: '2026-12-26T14:38:27Z', display_title: 'Android navigation stress' }]);
  assert.equal(gap.count, 1);
  assert.match(gap.evidence[0].text, /smoke expected 2026-12-28T04:00/);
  for (const status of ['queued', 'cancelled', 'failure']) {
    assert.deepEqual(await check([{ ...run, status, created_at: '2026-12-28T12:21:55Z' }]), []);
  }
});

test('Friday journeys, late after midnight, and Saturday stress are separate from weekday smoke', async () => {
  const at = '2026-12-26T16:30:00Z';
  const late = { ...run, display_title: 'Mobile device journeys', created_at: '2026-12-26T01:00:00Z' };
  const stress = { ...run, display_title: 'Android navigation stress', created_at: '2026-12-26T14:38:27Z' };
  const [gap] = await check([late], at);
  assert.equal(gap.count, 1);
  assert.match(gap.evidence[0].text, /stress expected 2026-12-26T08:00/);
  assert.deepEqual(await check([late, stress], at), []);
  assert.deepEqual(await check([], '2026-12-27T18:00:00Z'), []);
  const [missing] = await check([run], '2026-12-29T00:05:00Z');
  assert.match(missing.evidence[0].text, /journeys expected 2026-12-28T16:00/);
});

test('only complete, scheduled main results are accepted', async () => {
  for (const data of [
    { total_count: 1, workflow_runs: [] }, {}, ...[
      { event: 'workflow_dispatch' }, { head_branch: 'elsewhere' }, { path: 'ci.yml' },
      { display_title: 'unknown' }, { created_at: 'invalid' },
    ].map(change => ({ total_count: 1, workflow_runs: [{ ...run, ...change }] })),
  ]) {
    const github = createGitHubClient({ owner: 'a', repo: 'b', fetchImpl: async url => {
      const { pathname, searchParams } = new URL(url);
      assert.match(pathname, /mobile-device-smoke.yml\/runs$/);
      assert.equal(searchParams.get('event'), 'schedule');
      assert.equal(searchParams.get('branch'), 'main');
      assert.equal(searchParams.get('created'), '>=2026-12-28T04:00:00.000Z');
      return Response.json(data);
    } });
    await assert.rejects(overdueDevices(github, now, 'a/b'), /scheduled device/);
  }
});

test('repeat hourly observations of a gap respect deduplication and cooldown', async () => {
  const { config, ignore, findingRules } = loadFilerFiles(repoRootFrom());
  const candidates = await check([]);
  const options = { candidates, config, ignore, findingRules, now, loop: 'telemetry', maxIssues: 1 };
  assert.equal(planFilings({ ...options, existing: [] }).create.length, 1);
  const existing = [{ number: 1, state: 'open', labels: ['bug', 'from-telemetry'], user: 'github-actions[bot]',
    createdAt: now.toISOString(), updatedAt: now.toISOString(), lastFilerCommentAt: now.toISOString(),
    body: buildMarker(candidates[0]) }];
  const repeat = planFilings({ ...options, existing });
  assert.equal(repeat.create.length + repeat.comment.length, 0);
});
