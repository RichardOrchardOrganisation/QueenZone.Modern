import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync, mkdtempSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import plan from './opentofu-pr-plan.cjs';

const base = 'a'.repeat(40);
const head = 'b'.repeat(40);
const trusted = 'c'.repeat(40);
const changed = 'd'.repeat(40);
const blob = 'e'.repeat(40);
const role = { role_name: 'maintain' };

function fixture() {
  const repository = { id: 7, default_branch: 'main', html_url: 'https://github.com/org/repo' };
  const run = {
    id: 10, run_attempt: 1, event: 'pull_request', status: 'completed', conclusion: 'success',
    path: '.github/workflows/opentofu-plan.yml', head_sha: head, head_branch: 'feature',
    pull_requests: [{ number: 12 }], head_repository: { id: 7 }, repository,
  };
  const context = {
    repo: { owner: 'org', repo: 'repo' }, actor: 'reviewer', runId: 123, sha: base, ref: 'refs/heads/main',
    eventName: 'workflow_run', payload: { repository, workflow_run: { ...run } },
  };
  const pull = { number: 12, state: 'open', base: { ref: 'main', sha: base, repo: repository },
    head: { ref: 'feature', sha: head, repo: { id: 7 } } };
  const jobs = [{ name: 'Format, safety, and local validate', conclusion: 'success' }];
  const trees = new Map([[base, trusted], [head, trusted]]);
  const comments = [{ id: 4, user: { login: 'contributor' }, body: '<!-- opentofu-plan-summary-dev -->' }];
  const github = {
    paginate: async (fn, args) => fn(args),
    rest: {
      actions: {
        getWorkflowRun: async () => ({ data: run }),
        listJobsForWorkflowRunAttempt: ({ attempt_number }) => {
          assert.equal(attempt_number, run.run_attempt);
          return jobs;
        },
      },
      pulls: { get: async () => ({ data: pull }) },
      git: {
        getRef: async () => ({ data: { object: { sha: base } } }),
        getTree: async ({ tree_sha }) => ({ data: { truncated: false,
          tree: [{ type: 'tree', path: 'infra', sha: trees.get(tree_sha) }] } }),
      },
      repos: {
        getCollaboratorPermissionLevel: async () => ({ data: role }),
        compareCommitsWithBasehead: async () => ({ data: { merge_base_commit: { sha: base } } }),
      },
      issues: {
        listComments: () => comments,
        createComment: async ({ body }) => comments.push({ body, id: 5, user: { login: 'github-actions[bot]' } }),
        updateComment: async ({ comment_id, body }) => {
          assert.equal(comment_id, 5);
          comments[1].body = body;
        },
      },
    },
  };
  return { github, context, run, jobs, pull, trees, comments };
}

test('PR validation remains unprivileged and the trusted workflow cannot check out a PR or consume artifacts', () => {
  const read = name => readFileSync('.github/workflows/' + name + '.yml', 'utf8');
  const validate = read('opentofu-plan');
  assert.match(validate, /pull_request:/);
  assert.doesNotMatch(validate, /pull_request_target|id-token|environment:|secrets\.|: write/);
  const privileged = read('opentofu-pr-plan');
  assert.match(privileged, /workflow_run:\s+workflows: \["OpenTofu plan"\]/);
  assert.match(privileged, /github\.ref_protected/);
  assert.match(privileged, /plan:\s+needs: verify/);
  assert.match(privileged, /^permissions: \{\}$/m);
  assert.equal(privileged.match(/persist-credentials: false/g)?.length, 2);
  assert.doesNotMatch(privileged, /^\s+ref: /m);
  assert.equal(privileged.match(/git rev-parse HEAD/g)?.length, 2);
  assert.equal(privileged.match(/git ls-remote/g)?.length, 2);
  assert.doesNotMatch(privileged, /download-artifact|upload-artifact|pull_request_target|tofu apply|continue-on-error/);
  assert.match(privileged, /await plan\.confirm[\s\S]*await plan\.stage[\s\S]*bitwarden-retry[\s\S]*-lockfile=readonly[\s\S]*-lock=false[\s\S]*Test-OpenTofuPlanSafety[\s\S]*\.publish\(/);
});

for (const [name, mutate] of [
  ['fork producer', f => { f.run.head_repository.id = 8; }],
  ['foreign head', f => { f.pull.head.repo.id = 8; }],
  ['failed validation', f => { f.run.conclusion = 'failure'; }],
  ['skipped validation', f => { f.jobs[0].conclusion = 'skipped'; }],
  ['duplicate validation job', f => { f.jobs.push(f.jobs[0]); }],
  ['wrong workflow', f => { f.run.path = '.github/workflows/other.yml'; }],
  ['unrelated event', f => { f.run.event = 'push'; }],
  ['ambiguous PR', f => { f.run.pull_requests.push({ number: 99 }); }],
  ['stale SHA', f => { f.pull.head.sha = changed; }],
  ['stale attempt', f => { f.run.run_attempt++; }],
  ['closed PR', f => { f.pull.state = 'closed'; }],
  ['different target', f => { f.pull.base.ref = 'dev'; }],
  ['changed base', f => { f.pull.base.sha = changed; }],
  ['untrusted checkout', f => { f.context.ref = 'refs/heads/feature'; }],
  ['unreviewed infra', f => { f.trees.set(head, changed); }],
]) {
  test('refuses ' + name + ' before planning', async () => {
    const f = fixture();
    mutate(f);
    await assert.rejects(plan.authorize(f.github, f.context), { name: 'Error' });
  });
}

test('only an explicit maintainer dispatch can authorize changed HCL at the reviewed head', async () => {
  const { github, context, trees } = fixture();
  trees.set(head, changed);
  context.eventName = 'workflow_dispatch';
  delete context.payload.workflow_run;
  context.payload.inputs = { validation_run: '10', reviewed_head: base };
  await assert.rejects(plan.authorize(github, context), /exact PR revision/);
  context.payload.inputs.reviewed_head = head;
  const candidate = await plan.authorize(github, context);
  assert.equal(candidate.head, changed);
  github.rest.repos.getCollaboratorPermissionLevel = async () => ({ data: { role_name: 'write' } });
  await assert.rejects(plan.authorize(github, context), /maintainer/);
});

test('stage only reviewed files, never symlinks, scripts, backend or incomplete trees', async t => {
  const directory = mkdtempSync(join(tmpdir(), 'qz-plan-'));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  const { github, context } = fixture();
  const candidate = { base: trusted, head: changed };
  const file = { type: 'blob', mode: '100644', path: 'modules/example/main.tf', sha: blob };
  const git = github.rest.git;
  git.getTree = async ({ tree_sha }) => ({ data: { truncated: false, tree: tree_sha === changed ? [file] : [] } });
  git.getBlob = async () => ({ data: { sha: blob, encoding: 'base64', content: Buffer.from('mock').toString('base64') } });
  const stage = () => plan.stage(github, context.repo, candidate, directory);
  await stage();
  assert.equal(readFileSync(join(directory, file.path), 'utf8'), 'mock');
  file.path = 'environments/dev/.terraform.lock.hcl';
  await stage();
  assert.equal(readFileSync(join(directory, file.path), 'utf8'), 'mock');
  file.mode = '120000';
  await assert.rejects(stage(), /Unexpected infra/);
  file.mode = '100644';
  for (const path of ['../outside.tf', 'backend/dev.backend.hcl', 'modules/test/run.sh', 'bootstrap/.terraform.lock.hcl']) {
    file.path = path;
    await assert.rejects(stage(), /Unsupported/);
  }
  git.getTree = async () => ({ data: { truncated: true } });
  await assert.rejects(stage(), /Incomplete/);
});

test('same-tree runs use main, update only a bot comment and recheck the head before publishing', async () => {
  const { github, context, pull, comments } = fixture();
  const expected = await plan.authorize(github, context);
  assert.equal(expected.head, trusted);
  await plan.stage(github, context.repo, expected);
  const publish = result => plan.publish(github, context, expected, 'dev', 'summary', result);
  await publish('failure');
  await publish('success');
  assert.equal(comments.length, 2);
  assert.match(comments[1].body, /success/);
  assert.ok(comments[1].body.includes(head));
  pull.head.sha = changed;
  await assert.rejects(publish('failure'), /superseded/);
  assert.match(comments[1].body, /success/);
});
