// The hosted scheduler can cancel a job before any runner creates a log.
export function deviceRun(run) {
  return ['schedule', 'workflow_dispatch'].includes(run.event) && run.head_branch === 'main'
    && run.path?.split('@')[0] === '.github/workflows/mobile-device-smoke.yml';
}

function eligibleJob(run, job) {
  if (run.event === 'merge_group') return ['Compile iOS Simulator app', 'Mobile iOS build'].includes(job.name);
  return deviceRun(run) && ['Mobile iOS device smoke', 'Mobile iOS extended device suite'].includes(job.name);
}

function unassignedIOS(job) {
  return job.conclusion === 'cancelled'
    && job.runner_id === 0 && !job.runner_name
    && Array.isArray(job.steps) && job.steps.length === 0
    && Array.isArray(job.labels) && job.labels.length === 1 && job.labels[0] === 'macos-26';
}

function matchesRun(run, job) {
  return job.run_id === run.id && job.run_attempt === run.run_attempt && job.head_sha === run.head_sha
    && Number.isSafeInteger(job.id) && job.id > 0 && Number.isSafeInteger(job.run_attempt)
    && /^[a-f0-9]{40}$/i.test(job.head_sha)
    && /^https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/actions\/runs\/\d+$/.test(run.html_url)
    && job.html_url === `${run.html_url}/job/${job.id}`;
}

async function capacityConfirmed(github, jobId) {
  try {
    const notes = await github.listCheckAnnotations(jobId);
    return notes.some(({ message }) => message?.includes('not acquired by Runner of type hosted'))
      && notes.some(({ message }) => message?.includes('capacity constraints, jobs targeting macOS arm64 runners'));
  } catch {
    // A missing check or denied read cannot establish why the runner was absent.
    return false;
  }
}

export async function reportUnassignedIOS(ctx, run, jobs) {
  const cancelledDevice = run.conclusion === 'cancelled' && deviceRun(run);
  if (run.conclusion !== 'failure' && !cancelledDevice) return;
  for (const job of jobs) {
    if (!eligibleJob(run, job) || !unassignedIOS(job) || !matchesRun(run, job)) continue;
    const confirmed = await capacityConfirmed(ctx.github, job.id);
    if (cancelledDevice && !confirmed) continue;
    const cause = confirmed ? 'hosted macOS capacity' : 'cause unconfirmed';
    const ms = Date.parse(job.completed_at) - Date.parse(job.created_at);
    const wait = Number.isFinite(ms) && ms >= 0 ? `${Math.round(ms / 1000)}s` : 'unknown';
    ctx.warnings?.push(`${job.name} · ${cause} · macos-26 unassigned · zero steps · wait ${wait} · `
      + `${job.head_sha.slice(0, 8)} attempt ${job.run_attempt} · ${job.html_url} · see #2764`);
  }
}
