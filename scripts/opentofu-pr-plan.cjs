// Invoked by actions/github-script from the protected main checkout only.
const fs = require('node:fs');
const path = require('node:path');

const validator = '.github/workflows/opentofu-plan.yml';
const shaPattern = /^[0-9a-f]{40}$/;

function ensure(condition, message) {
  if (!condition) throw new Error(message);
}

async function validation(github, context) {
  const { repo, payload } = context;
  const event = payload.workflow_run;
  const id = Number(event?.id ?? payload.inputs?.validation_run);
  ensure(Number.isSafeInteger(id) && id > 0, 'Missing validation run ID');
  const { data: run } = await github.rest.actions.getWorkflowRun({ ...repo, run_id: id });
  ensure(run.id === id && run.event === 'pull_request' && run.path === validator &&
    run.head_repository?.id === payload.repository.id && run.repository?.id === payload.repository.id &&
    run.status === 'completed' && run.conclusion === 'success' && shaPattern.test(run.head_sha),
  'Expected successful same-repository OpenTofu PR validation');
  if (event) {
    ensure(event.run_attempt === run.run_attempt && event.head_sha === run.head_sha, 'Superseded validation');
  }
  const jobs = await github.paginate(github.rest.actions.listJobsForWorkflowRunAttempt, {
    ...repo, run_id: id, attempt_number: run.run_attempt, per_page: 100,
  });
  const checks = jobs.filter(job => job.name === 'Format, safety, and local validate');
  ensure(checks.length === 1 && checks[0].conclusion === 'success', 'Missing successful validation job');
  return run;
}

async function currentPull(github, context, run) {
  const { repo, payload, sha } = context;
  ensure(run.pull_requests?.length === 1, 'Expected one linked pull request');
  const number = run.pull_requests[0].number;
  const { data: pull } = await github.rest.pulls.get({ ...repo, pull_number: number });
  ensure(pull.state === 'open' && pull.number === number && pull.base.ref === 'main' &&
    pull.base.repo.id === payload.repository.id && pull.head.repo?.id === payload.repository.id &&
    pull.head.sha === run.head_sha && pull.head.ref === run.head_branch,
  'Closed, foreign or superseded pull request');
  const { data: main } = await github.rest.git.getRef({ ...repo, ref: 'heads/main' });
  ensure(main.object.sha === sha && pull.base.sha === sha, 'The protected base moved. Validate the current revision.');
  return pull;
}

async function tree(github, repo, sha, recursive = false) {
  const { data } = await github.rest.git.getTree({
    ...repo, tree_sha: sha, ...(recursive ? { recursive: '1' } : {}),
  });
  ensure(data.truncated === false, 'Incomplete Git tree');
  return data.tree;
}

async function infra(github, repo, sha) {
  const entries = await tree(github, repo, sha);
  const root = entries.find(entry => entry.path === 'infra' && entry.type === 'tree');
  ensure(root && shaPattern.test(root.sha), 'Missing infrastructure tree');
  return root.sha;
}

async function authorize(github, context) {
  const { payload, repo, sha, ref, eventName } = context;
  ensure(ref === 'refs/heads/main' && payload.repository.default_branch === 'main' &&
    shaPattern.test(sha) && ['workflow_run', 'workflow_dispatch'].includes(eventName), 'Expected protected main');
  const run = await validation(github, context);
  const pull = await currentPull(github, context, run);
  const base = await infra(github, repo, sha);
  const head = await infra(github, repo, run.head_sha);
  if (eventName === 'workflow_dispatch') {
    ensure(payload.inputs.reviewed_head === run.head_sha, 'Review must match the exact PR revision');
  }
  if (base !== head) {
    ensure(eventName === 'workflow_dispatch', 'Infrastructure changed. Review the exact head and dispatch the read-only plan from main.');
    const { data } = await github.rest.repos.getCollaboratorPermissionLevel({ ...repo, username: context.actor });
    ensure(['admin', 'maintain'].includes(data.role_name), 'Only a maintainer can authorize reviewed infrastructure');
    const { data: comparison } = await github.rest.repos.compareCommitsWithBasehead({
      ...repo, basehead: sha + '...' + run.head_sha, per_page: 1,
    });
    ensure(await infra(github, repo, comparison.merge_base_commit.sha) === base,
      'Infrastructure changed on main. Update and revalidate the PR.');
  }
  return { number: pull.number, sha: run.head_sha, base, head, run: run.id, attempt: run.run_attempt };
}

// Only explicitly reviewed inputs can differ. Never import PR scripts, backend
// configuration, symlinks, Actions or workflow artifacts.
async function reviewedFiles(github, repo, sha) {
  const entries = await tree(github, repo, sha, true);
  const files = new Map();
  for (const item of entries) {
    if (item.type === 'tree') continue;
    ensure(item.type === 'blob' && item.mode === '100644' && shaPattern.test(item.sha), 'Unexpected infra entry');
    files.set(item.path, item.sha);
  }
  return files;
}

async function stage(github, repo, candidate, directory = 'infra') {
  if (candidate.base === candidate.head) return;
  const base = await reviewedFiles(github, repo, candidate.base);
  const head = await reviewedFiles(github, repo, candidate.head);
  const changed = [...new Set([...base.keys(), ...head.keys()])].filter(name => base.get(name) !== head.get(name));
  for (const name of changed) {
    const hcl = /^(?:modules\/[\w-]+|environments\/(?:production|dev))\/[\w-]+\.tf$/.test(name);
    const providerLock = /^environments\/(?:production|dev)\/\.terraform\.lock\.hcl$/.test(name) && head.has(name);
    const documentation = /^(?:[\w-]+\/)*[\w-]+\.md$/.test(name);
    ensure(hcl || providerLock || documentation, 'Unsupported infrastructure change. See the OpenTofu runbook.');
  }
  for (const name of changed) {
    const dest = path.join(directory, name);
    if (!head.has(name)) {
      fs.unlinkSync(dest);
      continue;
    }
    const { data } = await github.rest.git.getBlob({ ...repo, file_sha: head.get(name) });
    ensure(data.encoding === 'base64' && data.sha === head.get(name), 'Unexpected infrastructure blob');
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, Buffer.from(data.content, 'base64'));
  }
}

async function confirm(github, context, expected) {
  const actual = await authorize(github, context);
  ensure(JSON.stringify(actual) === JSON.stringify(expected), 'Plan identity changed');
  return actual;
}

async function publish(github, context, expected, root, summary, result) {
  ensure(['production', 'dev'].includes(root), 'Invalid root');
  const marker = '<!-- opentofu-plan-summary-' + root + ' -->';
  const target = { ...context.repo, issue_number: expected.number };
  const comments = await github.paginate(github.rest.issues.listComments, { ...target, per_page: 100 });
  const existing = comments.find(c => c.user?.login === 'github-actions[bot]' && c.body?.startsWith(marker));
  const link = context.payload.repository.html_url + '/actions/runs/' + context.runId;
  const body = [marker, '## ' + root, '[' + result + '](' + link + ') for ' + expected.sha, summary].join('\n');
  await confirm(github, context, expected);
  if (existing) {
    await github.rest.issues.updateComment({ ...context.repo, comment_id: existing.id, body });
  } else {
    await github.rest.issues.createComment({ ...target, body });
  }
}

module.exports = { authorize, confirm, stage, publish };
