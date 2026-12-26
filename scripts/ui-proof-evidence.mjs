import { existsSync } from 'node:fs';
import { loadProofConfig } from './ui-proof-config.mjs';
import { execFileSync } from 'node:child_process';
import path from 'node:path';

export function resolveProofPython(env = process.env) {
  if (env.STANDARDS_PYTHON) {
    if (!path.isAbsolute(env.STANDARDS_PYTHON) || !existsSync(env.STANDARDS_PYTHON)) throw new Error('STANDARDS_PYTHON must be an existing absolute executable path.');
    return env.STANDARDS_PYTHON;
  }
  const executable = ['/usr/bin/python3', '/usr/local/bin/python3', '/opt/homebrew/bin/python3'].find(candidate => existsSync(candidate));
  if (!executable) throw new Error('Set STANDARDS_PYTHON to an absolute Python 3 executable path.');
  return executable;
}

export function decodeProofArchive(data, root) {
  return JSON.parse(execFileSync(resolveProofPython(), [path.join(root, 'scripts/ui_proof_archive.py'), 'validate'], {
    input: Buffer.from(data), maxBuffer: 2 * 1024 * 1024, timeout: 20_000,
  }).toString());
}

export async function discoverEvidence({ github, repo, headSha, root, decode = decodeProofArchive, policy = loadProofConfig(root) }) {
  const { producers } = policy;
  const runs = await github.paginate(github.rest.actions.listWorkflowRunsForRepo, { ...repo, head_sha: headSha, per_page: 100 });
  const evidence = [];
  for (const run of runs) {
    if (run.head_sha !== headSha || !producers[run.path] || !['pull_request', 'workflow_dispatch'].includes(run.event)) continue;
    // A run waiting for a concurrency slot can return 404 for its jobs.
    // Keep reading other producers, including completed jobs in active runs.
    if (['pending', 'queued', 'requested', 'waiting'].includes(run.status)) continue;
    const jobs = await github.paginate(github.rest.actions.listJobsForWorkflowRun, { ...repo, run_id: run.id, filter: 'all', per_page: 100 });
    const artifacts = await github.paginate(github.rest.actions.listWorkflowRunArtifacts, { ...repo, run_id: run.id, per_page: 100 });
    evidence.push(...await evidenceFromArtifacts({ github, repo, headSha, root, decode, producers, run, jobs, artifacts }));
  }
  return evidence;
}

async function evidenceFromArtifacts({ github, repo, headSha, root, decode, producers, run, jobs, artifacts }) {
  const evidence = [];
  for (const artifact of artifacts) {
    if (!artifact.name.startsWith('ui-proof-') || artifact.expired || artifact.size_in_bytes <= 0 || artifact.size_in_bytes > 50 * 1024 * 1024) continue;
    let manifest;
    try {
      const response = await github.rest.actions.downloadArtifact({ ...repo, artifact_id: artifact.id, archive_format: 'zip' });
      manifest = decode(response.data, root);
    } catch (error) {
      // Missing, expired, corrupt and invalid archives cannot count as evidence.
      if (error.status && ![404, 410].includes(error.status)) throw error;
      continue;
    }
    if (manifest.headSha !== headSha || String(manifest.runId) !== String(run.id) || Number(manifest.attempt) > run.run_attempt) continue;
    evidence.push(...manifest.entries
      .filter(entry => successfulProducer(jobs, producers[run.path][entry.platform]?.[manifest.job], manifest.attempt))
      .map(entry => ({ ...entry, headSha, url: `https://github.com/${repo.owner}/${repo.repo}/actions/runs/${run.id}/artifacts/${artifact.id}` })));
  }
  return evidence;
}

function successfulProducer(jobs, expectedJob, attempt) {
  const producer = jobs.filter(job => job.name === expectedJob).sort((a, b) => b.run_attempt - a.run_attempt || b.id - a.id)[0];
  if (!producer || producer.conclusion !== 'success') return false;
  if (String(producer.run_attempt) === String(attempt)) return true;
  // A gate-only rerun may carry the untouched producer into the new attempt.
  const original = jobs.find(job => job.name === expectedJob && String(job.run_attempt) === String(attempt));
  return Boolean(original && original.conclusion === 'success' && original.started_at && original.started_at === producer.started_at);
}
