import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import { refreshUiProof } from './refresh-ui-proof.mjs';

const read = name => readFileSync(new URL('../.github/workflows/' + name + '.yml', import.meta.url), 'utf8');
const workflow = read('pr-verification-check');
const script = workflow.match(/script: \|\n((?: {12}.*\n)+)/)[1];
const repo = { owner: 'org', repo: 'base' };
const head = { repo: { id: 89 }, ref: 'feature', sha: 'a'.repeat(40) };
const pull = { number: 42, head, state: 'open', labels: [], body: '' };

test('only metadata changes need the permissionless signal, CI handles the default events', () => {
  const signal = read('pr-proof-metadata');
  assert.match(signal, /pull_request:\s+branches: \[main\]\s+types: \[edited, labeled, unlabeled\]/);
  assert.match(signal, /permissions: \{\}/);
  assert.doesNotMatch(signal, /uses:|secrets\.|write/);
  assert.match(read('ci'), /pull_request:\s+merge_group:/);
  assert.match(workflow, /workflows: \[CI, Mobile device smoke, PR proof metadata\]/);
  assert.match(workflow, /workflow_run.path == '\.github\/workflows\/pr-proof-metadata.yml'/);
  assert.match(workflow, /workflow_run.event == 'pull_request'/);
  assert.match(workflow, /workflow_run.conclusion == 'success'/);
  assert.doesNotMatch(workflow, /pull_request_target|actions\/checkout|download-artifact/);
});

async function dispatch(pulls) {
  const calls = [];
  const context = { repo, payload: { repository: { default_branch: 'main' },
    workflow_run: { head_repository: head.repo, head_branch: head.ref, head_sha: head.sha, pull_requests: [] } } };
  const github = {
    rest: { pulls: { list: 'list' }, actions: { createWorkflowDispatch: async args => calls.push(structuredClone(args)) } },
    paginate: async (method, args) => {
      assert.equal(method, 'list');
      assert.equal(args.state, 'open');
      assert.equal(args.base, 'main');
      return pulls;
    },
  };
  const core = { info() {}, setFailed: message => assert.fail(message) };
  await runInNewContext('(async () => {' + script + '})()', { context, github, core });
  return calls;
}

test('fork metadata resolves the open head even without workflow_run.pull_requests', async () => {
  const [call] = await dispatch([pull]);
  assert.deepEqual(call, { ...repo, workflow_id: 'pr-verification-check.yml', ref: 'main', inputs: { pr: '42' } });
  const reruns = [];
  const rows = {
    files: [{ filename: 'src/QueenZone.Web/Pages/Index.cshtml' }], comments: [],
    runs: [{ path: '.github/workflows/ci.yml', event: 'pull_request', head_sha: head.sha, id: 7 }],
    jobs: [{ name: 'e2e-test', id: 8, status: 'completed' }],
  };
  const github = { paginate: async method => rows[method], rest: {
    pulls: { get: async args => { assert.equal(args.pull_number, 42); return { data: pull }; }, listFiles: 'files' },
    issues: { listComments: 'comments', createComment: async () => {} },
    actions: { listWorkflowRunsForRepo: 'runs', listJobsForWorkflowRun: 'jobs',
      reRunJobForWorkflowRun: async args => reruns.push(args.job_id) },
  } };
  await refreshUiProof({ github, context: { repo, payload: { inputs: call.inputs } },
    core: { info() {} }, root: '.', discover: async () => [] });
  assert.deepEqual(reruns, [8]);
});

test('stale, deleted, unrelated or ambiguous sources cannot select a PR', async () => {
  const others = [{ sha: 'b'.repeat(40) }, { repo: null }, { repo: { id: 77 } }, { ref: 'other' }];
  assert.deepEqual(await dispatch(others.map(change => ({ ...pull, head: { ...head, ...change } }))), []);
  await assert.rejects(dispatch([pull, { ...pull, number: 43 }]), /Ambiguous/);
});

async function queuedRefresh({ status = 'pending', ciStatus = 'completed', payload = { inputs: { pr: '42' } }, gate = 'completed', changed = false } = {}) {
  const step = workflow.split('id: producers')[1]?.match(/script: \|\n((?: {12}.*\n)+)/)?.[1];
  assert.ok(step);
  const calls = [];
  let reads = 0;
  const github = { rest: {
    pulls: { get: async () => ({ data: changed && ++reads > 1 ? { ...pull, head: { sha: 'b'.repeat(40) } } : pull }) },
    actions: { listWorkflowRunsForRepo: 'runs', listJobsForWorkflowRun: 'jobs',
      reRunJobForWorkflowRun: async p => calls.push(p.job_id) },
  }, paginate: async (method, params) => {
    if (method === 'runs') return [
      { id: 23, path: '.github/workflows/mobile-device-smoke.yml', event: 'workflow_dispatch', status, head_sha: head.sha },
      { id: 12, path: '.github/workflows/ci.yml', event: 'pull_request', status: ciStatus, head_sha: head.sha },
    ];
    assert.equal(ciStatus, 'completed');
    assert.equal(params.run_id, 12);
    return [{ name: 'e2e-test', id: 8, status: gate }];
  } };
  const result = await runInNewContext('(async () => {' + step + '})()', { github, context: { repo, payload }, core: { info() {} } });
  return { result, calls };
}

test('a pending proof defers only the pinned publisher and keeps policy edits effective', async () => {
  assert.match(workflow, /if: steps\.producers\.outputs\.result == 'true'/);
  assert.deepEqual(await queuedRefresh(), { result: false, calls: [8] });
  assert.deepEqual(await queuedRefresh({ changed: true }), { result: false, calls: [] });
  assert.deepEqual(await queuedRefresh({ gate: 'in_progress' }), { result: false, calls: [] });
  for (const ciStatus of ['pending', 'queued', 'waiting', 'requested']) {
    assert.deepEqual(await queuedRefresh({ ciStatus, status: 'completed' }), { result: false, calls: [] });
  }
  for (const status of ['completed', 'in_progress']) {
    assert.deepEqual(await queuedRefresh({ status }), { result: true, calls: [] });
  }
});

test('completion during a queued proof cannot loop or trigger privileged reruns by SHA alone', async () => {
  for (const path of ['.github/workflows/ci.yml', '.github/workflows/mobile-device-smoke.yml']) {
    const payload = { workflow_run: { path, head_sha: head.sha } };
    assert.deepEqual(await queuedRefresh({ payload }), { result: false, calls: [] });
  }
});
