import { deviceRun, reportUnassignedIOS } from './ci-capacity.mjs';

function failedStep(job) {
  return job.steps?.find((step) => step.conclusion === 'failure');
}

function failureTime({ run, job }) {
  const completed = failedStep(job)?.completed_at || job.completed_at;
  const stamp = completed || run.created_at || run.createdAt;
  if (typeof stamp !== 'string' || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z$/.test(stamp)) {
    return null;
  }
  return { stamp, label: completed ? 'failed' : 'run created' };
}

function ciEvidence({ run, job }) {
  const time = failureTime({ run, job });
  const parts = [run.name || 'CI'];
  if (time) parts.push(`${time.label} ${time.stamp.slice(0, 19).replace('T', ' ')} UTC`);
  const attempt = job.run_attempt ?? run.run_attempt;
  if (Number.isSafeInteger(attempt) && attempt > 0) parts.push(`attempt ${attempt}`);
  // Only abbreviate a GitHub revision from the structured field. Free text
  // and other long hexadecimal strings still pass through normal redaction.
  const sha = run.head_sha || run.headSha;
  if (typeof sha === 'string' && /^[a-f0-9]{40}$/i.test(sha)) parts.push(sha.slice(0, 8));
  return { url: job.html_url || job.htmlUrl || run.html_url || run.htmlUrl || '', text: parts.join(' · ') };
}

function groupKey(run, job) {
  const workflow = run.name || run.path || 'workflow';
  const jobName = job.name || 'job';
  return `${workflow} / ${jobName} / ${failedStep(job)?.name || 'unknown-step'}`;
}

export function groupFailedRuns(runs, jobsByRunId) {
  const byKey = new Map();
  for (const run of runs || []) {
    const jobs = (jobsByRunId[run.id] || []).filter((job) => job.conclusion === 'failure');
    if (jobs.length === 0) {
      continue;
    }
    for (const job of jobs) {
      const key = groupKey(run, job);
      const bucket = byKey.get(key) || [];
      bucket.push({ run, job });
      byKey.set(key, bucket);
    }
  }

  const candidates = [];
  for (const [key, group] of byKey) {
    const shas = new Set(group.map((item) => item.run.head_sha || item.run.headSha).filter(Boolean));
    if (group.length < 3 || shas.size < 2) {
      continue;
    }
    const seen = group.map((item) => failureTime(item)?.stamp).filter(Boolean).sort();
    candidates.push({
      source: 'ci',
      keys: [`ci:${key.replaceAll(' ', '_')}`],
      title: `[ci] ${key} (${group.length} runs)`,
      area: 'infra',
      evidence: group.slice(0, 20).map(ciEvidence),
      count: group.length,
      firstSeen: seen[0] || '',
      lastSeen: seen[seen.length - 1] || '',
      level: 'L2',
      proposedCheck: 'Add a regression check for each confirmed cause and verify it fails before the fix.',
    });
  }
  return candidates.sort((left, right) => left.title.localeCompare(right.title));
}

function withinLookback(run, since) {
  if (!since) {
    return true;
  }
  return new Date(run.created_at || run.createdAt || 0) >= since;
}

export async function collect(ctx) {
  if (ctx.failedRuns) {
    return groupFailedRuns(ctx.failedRuns, ctx.jobsByRunId || {});
  }
  if (!ctx.github) {
    ctx.warnings?.push('ci: no GitHub client');
    return [];
  }
  try {
    const [mainFails, mergeFails, cancellations] = await Promise.all([
      ctx.github.listWorkflowRuns({ status: 'failure', branch: 'main' }),
      ctx.github.listWorkflowRuns({ status: 'failure', event: 'merge_group' }),
      ctx.github.listWorkflowRuns({ status: 'cancelled', branch: 'main' }),
    ]);
    const seen = new Set();
    const runs = [];
    for (const run of [...mainFails, ...mergeFails, ...cancellations.filter(deviceRun)]) {
      if (seen.has(run.id) || !withinLookback(run, ctx.since)) {
        continue;
      }
      seen.add(run.id);
      runs.push(run);
    }
    const jobsByRunId = {};
    for (const run of runs) {
      jobsByRunId[run.id] = await ctx.github.listJobsForRun(run.id);
      await reportUnassignedIOS(ctx, run, jobsByRunId[run.id]);
    }
    return groupFailedRuns(runs.filter(run => run.conclusion !== 'cancelled'), jobsByRunId);
  } catch (error) {
    ctx.warnings?.push(`ci: ${error.message}`);
    return [];
  }
}
