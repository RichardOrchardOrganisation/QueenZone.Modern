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

// The console keeps full build diagnostics. Only the first error code and
// source location may enter the scenario report, never paths or messages.
function firstBuildError(log) {
  let text;
  try {
    text = readFileSync(log, 'utf8');
  } catch (error) {
    if (error.code === 'ENOENT') return null;
    throw error;
  }
  const first = text.split(/\r?\n/).find(line => /\berror(?:\s|:)/.test(line));
  const diagnostic = /^(.*?)\berror ([A-Z]{1,12}\d{3,6})\s*:/.exec(first ?? '');
  if (!diagnostic) return null;
  const result = { code: diagnostic[2] };
  const location = /(?:^|[/\\ ])([\w.-]+\.(?:cshtml|razor|cs))\((\d+),(\d+)\)\s*:\s*$/.exec(diagnostic[1]);
  if (!location) return result;
  return { ...result, file: location[1], line: Number(location[2]), column: Number(location[3]) };
}

function buildHost(invoke, privateDir) {
  const log = join(privateDir, 'host-errors.log');
  const env = { ...process.env, DOTNET_CLI_UI_LANGUAGE: 'en', ASPNETCORE_ENVIRONMENT: 'Testing' };
  delete env.ConnectionStrings__QueenZoneLegacy;
  delete env.ConnectionStrings__BlobStorage;
  delete env.ConnectionStrings__SqlServerTest;
  const child = invoke('dotnet', ['build', 'tests/QueenZone.TestHost/QueenZone.TestHost.csproj',
    '--configuration', 'Release', '-flp:ErrorsOnly;LogFile=' + log], { env, cwd: root, stdio: 'inherit' });
  if (child.status === 0) return null;
  const firstError = firstBuildError(log);
  if (firstError?.code === 'RZ1021') {
    console.error('If many unchanged pages fail, check dotnet --info for runtime 10.0.13 or later. See #2741.');
  }
  if (child.error) console.error('Could not start dotnet build:', child.error.code);
  return { status: child.status ?? 1, failurePhase: 'host-build', firstError };
}

function executeCase(invoke, args, directory, first) {
  const privateDir = mkdtempSync(join(tmpdir(), 'qz-scenario-'));
  try {
    if (first) {
      const failure = buildHost(invoke, privateDir);
      if (failure) return failure;
    }
    const env = { ...process.env, SMOKE_RESULTS_DIR: directory, SMOKE_HOST_LOG: join(directory, 'contract-host.log'),
      QUEENZONE_MOBILE_CONTRACT_FIXTURE: join(privateDir, 'fixture.json') };
    const child = invoke('bash', args, { env, cwd: root, stdio: 'inherit' });
    return { status: child.status ?? 1 };
  } finally {
    rmSync(privateDir, { force: true, recursive: true });
  }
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
    args.push('--no-build');
    const start = Date.now();
    const outcome = executeCase(invoke, args, directory, results.length === 0);
    const { status } = outcome;
    let report;
    try {
      report = JSON.parse(readFileSync(join(directory, 'attempt.json'), 'utf8'));
    } catch {
      // An early setup failure has no invocation. It cannot count as a pass.
    }
    const passed = status === 0 && passedAttempt(report, platform, suite);
    results.push({ ...item, ...outcome, passed, durationMs: Date.now() - start, invocation: report?.invocation ?? null });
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
