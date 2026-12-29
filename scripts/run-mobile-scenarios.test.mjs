import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { plan, runCases, reverseSmoke } from './run-mobile-scenarios.mjs';

test('manual reverse smoke keeps every required command and rejects unknown suite syntax', () => {
  const source = readFileSync('src/QueenZone.Mobile/maestro/smoke.yaml', 'utf8');
  const entries = s => s.split(/\r?\n/).filter(line => line.startsWith('- '));
  const reversed = reverseSmoke(source);
  assert.equal(entries(reversed).length, 9);
  assert.deepEqual(entries(reversed), entries(source).reverse());
  assert.equal(reverseSmoke(reversed), source);
  assert.throws(() => reverseSmoke(source + '\n- assertVisible: ready\n'));
  assert.throws(() => reverseSmoke(source.replace('09-authenticated.yaml', '02-tabs.yaml')));
});

function output(t) {
  const dir = mkdtempSync(join(tmpdir(), 'scenario-test-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  return dir;
}

function success(env, suite, overrides = {}) {
  writeFileSync(join(env.SMOKE_RESULTS_DIR, 'attempt.json'), JSON.stringify({
    schemaVersion: 1, passed: true, platform: 'ios', suite, passingCases: 1,
    junit: 'passed', invocation: 1, exitCode: 0, ...overrides,
  }));
  return { status: 0 };
}

for (const suite of ['smoke', 'journeys']) {
  test(suite + ' runs every case independently in reverse with private disposable fixtures', t => {
    const dir = output(t);
    const fixtures = new Set();
    const ids = [];
    let builds = 0;
    const expected = plan(suite, 'all').reverse();
    const code = runCases('ios', suite, 'reverse', false, dir, (command, args, { env }) => {
      if (command === 'dotnet') {
        builds++;
        assert.equal(ids.length, 0);
        assert.equal(args[0], 'build');
        return { status: 0 };
      }
      assert.equal(command, 'bash');
      assert.equal(builds, 1);
      const { file, id } = expected[ids.length];
      const entry = readFileSync(join(env.SMOKE_RESULTS_DIR, 'scenario.yaml'), 'utf8');
      assert.ok(entry.trimEnd().endsWith(file + '"'));
      assert.equal(entry.match(/^- runFlow:/gm)?.length, 1, 'no implicit launch, scroll or auth');
      assert.equal(args.includes('--skip-build'), ids.length > 0);
      assert.equal(args.includes('--no-build'), true);
      assert.ok(args.includes('--isolated-scenario'));
      assert.deepEqual(plan(suite, id), [{ file, id }]);
      const fixture = env.QUEENZONE_MOBILE_CONTRACT_FIXTURE;
      assert.ok(!fixture.startsWith(dir));
      assert.equal(existsSync(fixture), false);
      writeFileSync(fixture, 'private');
      fixtures.add(fixture);
      ids.push(id);
      return success(env, suite);
    });
    assert.equal(code, 0);
    assert.equal(fixtures.size, suite === 'smoke' ? 9 : 6);
    for (const file of fixtures) assert.equal(existsSync(file), false);
    const summary = JSON.parse(readFileSync(join(dir, readdirSync(dir)[0], 'scenarios.json')));
    assert.deepEqual(summary.results.map(r => r.id), ids);
    assert.ok(summary.results.every(r => r.passed && r.durationMs >= 0));
  });
}

test('a failed assertion, missing evidence, cancellation or mismatched report stops the run', t => {
  const dir = output(t);
  for (const mode of ['failed', 'missing', 'cancelled', 'mismatch']) {
    let count = 0;
    const status = runCases('ios', 'smoke', 'all', true, dir, (command, args, { env }) => {
      if (command === 'dotnet') return { status: 0 };
      count++;
      assert.ok(args.includes('--skip-build'));
      if (mode !== 'missing') success(env, mode === 'mismatch' ? 'journeys' : 'smoke');
      return { status: mode === 'failed' ? 7 : mode === 'cancelled' ? null : 0 };
    });
    assert.equal(count, 1);
    assert.equal(status, mode === 'failed' ? 7 : 1);
  }
  assert.equal(readdirSync(dir).length, 4);
});

test('invoking through an alias still rejects an unknown case before device setup', t => {
  const alias = join(output(t), 'linked scripts');
  symlinkSync(import.meta.dirname, alias, 'junction');
  const result = spawnSync(process.execPath, [join(alias, 'run-mobile-scenarios.mjs'), 'ios', 'smoke', '10'],
    { encoding: 'utf8' });
  assert.equal(result.status, 1, result.stderr);
  assert.match(result.stderr, /Select all, reverse or a two-digit scenario in smoke/);
});

test('invalid attempt fields cannot supply passing evidence for an isolated case', t => {
  const dir = output(t);
  for (const change of [{ exitCode: false }, { exitCode: 1 }, { passingCases: true },
    { passingCases: '1' }, { invocation: 0 }, { invocation: null }, { schemaVersion: 2 }]) {
    const code = runCases('ios', 'smoke', '01', true, dir, (command, args, { env }) =>
      command === 'dotnet' ? { status: 0 } : success(env, 'smoke', change));
    assert.equal(code, 1, JSON.stringify(change));
  }
});

test('unknown cases and proof overrides fail before touching any device', t => {
  assert.throws(() => plan('smoke', '10'));
  assert.throws(() => plan('journeys', '../01'));
  assert.throws(() => plan('proof', 'all'));
  const dir = output(t);
  writeFileSync(join(dir, 'scenario.yaml'), 'test');
  const result = spawnSync('bash', ['scripts/run-mobile-device-smoke.sh', '--isolated-scenario',
    '--suite', 'proof', '--platform', 'android', '--feature', 'mobile.messages.conversation'],
  { env: { ...process.env, SMOKE_RESULTS_DIR: dir }, encoding: 'utf8' });
  assert.equal(result.status, 2);
  assert.match(result.stderr, /Isolated scenarios/);
});

test('host errors stop before a device, retain the first diagnostic and discard private output', t => {
  const dir = output(t);
  let log;
  const status = runCases('ios', 'journeys', 'reverse', true, dir, (command, args) => {
    assert.equal(command, 'dotnet');
    assert.equal(args[0], 'build');
    log = args.find(arg => arg.includes('LogFile=')).split('LogFile=')[1].split(';')[0];
    writeFileSync(log, [
      '/private/tmp/User/Pages/Account/Crosswords.cshtml(7,89): error RZ1021: private message',
      'Another.cs(4,2): error CS0102: secondary failure',
    ].join('\n'));
    return { status: 7 };
  });
  assert.equal(status, 7);
  assert.equal(existsSync(log), false);
  const raw = readFileSync(join(dir, readdirSync(dir)[0], 'scenarios.json'), 'utf8');
  assert.doesNotMatch(raw, /private|secondary|CS0102/);
  const { results } = JSON.parse(raw);
  assert.equal(results.length, 1);
  const [first] = results;
  assert.equal(first.id, '33');
  assert.equal(first.passed, false);
  assert.equal(first.invocation, null);
  assert.equal(first.status, 7);
  assert.equal(first.failurePhase, 'host-build');
  assert.deepEqual(first.firstError, { code: 'RZ1021', file: 'Crosswords.cshtml', line: 7, column: 89 });
});

test('a missing compiler or a failed restore still fails closed without a Maestro invocation', t => {
  for (const status of [1, null]) {
    const dir = output(t);
    const result = runCases('android', 'smoke', 'all', false, dir, (command, args) => {
      assert.equal(command, 'dotnet');
      if (status) {
        const log = args.find(arg => arg.includes('LogFile=')).split('LogFile=')[1].split(';')[0];
        writeFileSync(log, 'Project.csproj : error NU1301: private feed');
      }
      return { status };
    });
    assert.equal(result, 1);
    const { results } = JSON.parse(readFileSync(join(dir, readdirSync(dir)[0], 'scenarios.json')));
    assert.equal(results.length, 1);
    assert.equal(results[0].failurePhase, 'host-build');
    assert.deepEqual(results[0].firstError, status ? { code: 'NU1301' } : null);
    assert.equal(results[0].invocation, null);
  }
});

test('a cascading error cannot replace an uncoded first error or reveal its contents', t => {
  const dir = output(t);
  runCases('ios', 'smoke', '01', true, dir, (_, args) => {
    const log = args.find(arg => arg.includes('LogFile=')).split('LogFile=')[1];
    writeFileSync(log, 'Project : error : private details\r\nSample.cs(1,3): error CS0102: secondary');
    return { status: 1 };
  });
  const { results } = JSON.parse(readFileSync(join(dir, readdirSync(dir)[0], 'scenarios.json')));
  assert.equal(results[0].firstError, null);
  assert.equal(results[0].failurePhase, 'host-build');
});
