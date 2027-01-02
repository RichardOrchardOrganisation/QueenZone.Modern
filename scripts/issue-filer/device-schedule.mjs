import { pathToFileURL } from 'node:url';
import { createGitHubClient, parseRepository } from './github-client.mjs';
import { runFiler, writeStepSummary } from './run.mjs';

const HOUR = 3_600_000;
const GRACE = 8 * HOUR;
const titles = new Map([
  ['Mobile device smoke', 'smoke'],
  ['Mobile device journeys', 'journeys'],
  ['Android navigation stress', 'stress'],
]);

// Inspect the last 24 hours of deadlines, including Friday journeys on Saturday.
function dueSlots(now) {
  const slots = [];
  for (let offset = 0; offset <= 2; offset++) {
    const day = new Date(now - offset * 24 * HOUR);
    const weekday = day.getUTCDay();
    if (!weekday) continue;
    const schedule = weekday === 6
      ? [{ hour: 8, suite: 'stress' }]
      : [{ hour: 4, suite: 'smoke' }, { hour: 16, suite: 'journeys' }];
    for (const { hour, suite } of schedule) {
      const start = day.setUTCHours(hour, 0, 0, 0);
      const age = now - start - GRACE;
      if (age >= 0 && age < 24 * HOUR) slots.push({ suite, start });
    }
  }
  return slots;
}

function observation(run) {
  const suite = titles.get(run.display_title);
  const created = Date.parse(run.created_at);
  if (run.event !== 'schedule' || run.head_branch !== 'main' || !suite || !Number.isFinite(created)
      || run.path?.split('@')[0] !== '.github/workflows/mobile-device-smoke.yml') {
    throw new Error('Unexpected scheduled device metadata');
  }
  return { suite, created };
}

export async function overdueDevices(github, now, repository) {
  const slots = dueSlots(now);
  if (!slots.length) return [];
  const since = new Date(Math.min(...slots.map(slot => slot.start))).toISOString();
  const runs = (await github.listScheduledDevices(since)).map(observation);
  const missing = slots.filter(slot => !runs.some(run => run.suite === slot.suite
    && run.created >= slot.start && run.created < slot.start + 24 * HOUR && run.created <= now));
  if (!missing.length) return [];
  return [{
    source: 'ci', keys: ['device-schedule:main:overdue'], area: 'infra', level: 'L2',
    title: '[ci] Scheduled mobile device run overdue on main',
    count: missing.length, firstSeen: new Date(Math.min(...missing.map(slot => slot.start))).toISOString(),
    lastSeen: now.toISOString(),
    proposedCheck: 'Check scheduled and active manual runs before dispatching a replacement. A delay does not establish a test failure. See #2766.',
    evidence: missing.map(slot => ({
      url: 'https://github.com/' + repository + '/actions/workflows/mobile-device-smoke.yml?query=event%3Aschedule',
      text: slot.suite + ' expected ' + new Date(slot.start).toISOString() + ' absent after 8h grace. Cause unknown.',
    })),
  }];
}

async function main() {
  const repository = process.env.GITHUB_REPOSITORY;
  const github = createGitHubClient({ token: process.env.GITHUB_TOKEN, ...parseRepository(repository) });
  const now = new Date();
  const candidates = await overdueDevices(github, now, repository);
  if (!candidates.length) {
    writeStepSummary('No overdue mobile device schedules in the last 24 hours of deadlines.\n');
    return;
  }
  for (const item of candidates[0].evidence) {
    console.log('::warning title=Mobile device schedule::' + item.text);
    writeStepSummary('[' + item.text + '](' + item.url + ')\n');
  }
  await runFiler({ github, now, loop: 'telemetry', maxIssues: 1, collectors: [async () => candidates],
    dryRun: process.env.TELEMETRY_TRIAGE_FILE_ISSUES !== 'true', writeSummary: writeStepSummary });
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    await main();
  } catch {
    console.error('Device schedule inspection incomplete. Check Actions metadata and issue permissions.');
    process.exitCode = 1;
  }
}
