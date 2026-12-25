// Opt-in device trial. Each case gets its own host process and artifact tree.
// Reuse the Release embed and device, never a previous test's mutable data.
import { spawnSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { MAESTRO_DIR, suiteFlows } from './check-maestro-flows.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const maestro = join(root, MAESTRO_DIR);
const entries = {
  smoke: ['01', '02', '03', '04', '05', '06', '07', '08', '09'],
  journeys: ['10', '11', '12', '31', '32', '33'],
};

export function plan(suite, selection) {
  if (!Object.hasOwn(entries, suite)) throw new Error('Select smoke or journeys.');
  const files = suiteFlows(readFileSync(join(maestro, suite + '.yaml'), 'utf8'));
  const cases = files.map(file => {
    const id = /^flows\/(\d\d)-[a-z-]+\.yaml$/.exec(file)?.[1];
    if (!id) throw new Error('Unexpected flow path ' + file);
    return { file, id };
  });
  if (cases.map(item => item.id).sort().join() !== entries[suite].join()) {
    throw new Error('Update the scenario start states when changing the suite.');
  }
  if (selection === 'all') return cases;
  if (selection === 'reverse') return cases.reverse();
  const chosen = cases.find(item => item.id === selection);
  if (!chosen) throw new Error('Select all, reverse or a two-digit scenario in ' + suite);
  return [chosen];
}

export function writeEntry(directory, { file, id }) {
  const prefix = relative(directory, maestro).split(sep).join('/');
  const calls = [];
  // 10 owns its launch and must retain the app-private attachment that the
  // journeys harness copied after clearing the container. 31/32 launch too.
  if (!['01', '10', '31', '32'].includes(id)) calls.push('flows/01-launch.yaml');
  if (['09', '11', '33'].includes(id)) calls.push('flows/common/home-top.yaml');
  if (id === '11') calls.push('flows/open-smoke-auth.yaml');
  calls.push(file);
  const body = calls.map(flow => '- runFlow: ' + JSON.stringify(prefix + '/' + flow));
  const text = ['appId: org.queenzone.mobile', 'name: Isolated scenario ' + id, '---', ...body, ''].join('\n');
  writeFileSync(join(directory, 'scenario.yaml'), text, { flag: 'wx' });
  return text;
}

function passedAttempt(report, platform, suite) {
  return report?.schemaVersion === 1 && report.platform === platform && report.suite === suite
    && report.passed === true && report.exitCode === 0 && report.junit === 'passed'
    && Number.isSafeInteger(report.passingCases) && report.passingCases > 0
    && Number.isSafeInteger(report.invocation) && report.invocation > 0;
}

export function runCases(platform, suite, selection, skipBuild, destination, invoke = spawnSync) {
  if (!['ios', 'android'].includes(platform)) throw new Error('Select android or ios.');
  const cases = plan(suite, selection);
  mkdirSync(destination, { recursive: true });
  const output = mkdtempSync(join(destination, platform + '-' + suite + '-'));
  const results = [];
  console.log('Scenario results', output);
  for (const item of cases) {
    const directory = join(output, item.id);
    mkdirSync(directory);
    writeEntry(directory, item);
    const args = ['scripts/run-mobile-device-smoke.sh', '--platform', platform, '--suite', suite, '--isolated-scenario'];
    if (skipBuild || results.length) args.push('--skip-build');
    if (results.length) args.push('--no-build');
    const privateDir = mkdtempSync(join(tmpdir(), 'qz-scenario-'));
    const start = Date.now();
    let status;
    try {
      const env = { ...process.env, SMOKE_RESULTS_DIR: directory, SMOKE_HOST_LOG: join(directory, 'contract-host.log'),
        QUEENZONE_MOBILE_CONTRACT_FIXTURE: join(privateDir, 'fixture.json') };
      const child = invoke('bash', args, { env, cwd: root, stdio: 'inherit' });
      status = child.status ?? 1;
    } finally {
      rmSync(privateDir, { force: true, recursive: true });
    }
    let report;
    try {
      report = JSON.parse(readFileSync(join(directory, 'attempt.json'), 'utf8'));
    } catch {
      // An early setup failure has no invocation. It cannot count as a pass.
    }
    const passed = status === 0 && passedAttempt(report, platform, suite);
    results.push({ ...item, status, passed, durationMs: Date.now() - start, invocation: report?.invocation ?? null });
    writeFileSync(join(output, 'scenarios.json'), JSON.stringify({ platform, suite, selection, results }, null, 2));
    if (!passed) return status || 1;
  }
  return 0;
}

if (import.meta.main === undefined) throw new Error('The scenario runner requires Node 24 LTS with import.meta.main.');
if (import.meta.main) {
  const [platform, suite, selection, option, ...rest] = process.argv.slice(2);
  if (rest.length || (option && option !== '--skip-build')) throw new Error('Only --skip-build is supported.');
  process.exitCode = runCases(platform, suite, selection, option === '--skip-build',
    join(root, 'src/QueenZone.Mobile/maestro-results/isolated'));
}
