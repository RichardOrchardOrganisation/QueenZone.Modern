// Guards the iOS false pass from run 41408627952: a fatal `set -u` error
// before Maestro started was reported as step success.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chmodSync, existsSync, mkdirSync, readFileSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import os from 'node:os';
import path from 'node:path';

const script = readFileSync(new URL('./run-mobile-device-smoke.sh', import.meta.url), 'utf8');

function bash(src) {
  return spawnSync('bash', ['-c', src], { encoding: 'utf8' });
}

function extractFunction(name) {
  const start = script.indexOf(`${name}() {`);
  assert.ok(start >= 0, `${name} not found`);
  const end = script.indexOf('\n}\n', start);
  return script.slice(start, end + 3);
}

test('no bare "${proof_flows[*]}" expansion (unbound on macOS bash 3.2 when empty)', () => {
  assert.doesNotMatch(script, /[^+]\$\{proof_flows\[\*\]\}[^}]/);
  const line = script.split('\n').find((l) => l.startsWith('echo "Running Maestro'));
  const r = bash(`set -euo pipefail; flow=f; proof_flows=(); ${line}`);
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stdout, /Running Maestro \(f\)\./);
});

test('EXIT trap re-raises the original failing status', () => {
  const cleanup = extractFunction('cleanup');
  const stubs = 'stop_android_side_processes(){ :; }; collect_diagnostics(){ :; }; host_pid="";';
  const r = bash(`set -euo pipefail; ${stubs}\n${cleanup}\ntrap cleanup EXIT; false`);
  assert.equal(r.status, 1);
  const ok = bash(`set -euo pipefail; ${stubs}\n${cleanup}\ntrap cleanup EXIT; true`);
  assert.equal(ok.status, 0);
});

test('Maestro exit zero needs a valid, non-empty passing report from this attempt', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-junit-'));
  const report = path.join(dir, 'junit.xml');
  const record = () => spawnSync('python3', ['-B', 'scripts/record_maestro_attempt.py', dir, '1', '0', '0', 'ios', 'smoke']);
  assert.equal(record().status, 3);
  for (const xml of ['<testsuite/>', '<testsuite><testcase name="a">',
    ...['failure', 'error', 'skipped'].map(tag =>
      `<testsuite><testcase name="a"/><testcase name="b"><${tag}/></testcase></testsuite>`)]) {
    writeFileSync(report, xml);
    assert.equal(record().status, 3, xml);
  }
  writeFileSync(report, '<testsuite><testcase name="a"></testcase><testcase name="b"/></testsuite>');
  assert.equal(record().status, 0);
  assert.equal(JSON.parse(readFileSync(path.join(dir, 'attempt.json'))).passingCases, 2);
});

function fakeBin(files) {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-bin-'));
  for (const [name, body] of Object.entries(files)) {
    const file = path.join(dir, name);
    writeFileSync(file, `#!/usr/bin/env bash\n${body}\n`);
    chmodSync(file, 0o755);
  }
  return dir;
}

test('cleanup stops only its host group when process listing is unavailable', t => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-tree-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const source = `
set -eu
${extractFunction('start_host_process')}
${extractFunction('stop_host_group')}
pgrep() { return 3; }
host_log="$1/host.log"
sleep 30 >/dev/null 2>&1 &
sibling=$!
trap 'kill "$sibling" 2>/dev/null || true; kill -KILL -- "-$host_pid" 2>/dev/null || true' EXIT
start_host_process bash -c 'trap "wait; exit" TERM; sleep 30 & echo $! > "$1"; wait' _ "$1/child.pid"
for _ in {1..50}; do [ -s "$1/child.pid" ] && break; sleep 0.1; done
child=$(cat "$1/child.pid")
kill -0 "$child"
stop_host_group "$host_pid"
if kill -0 "$child" 2>/dev/null || kill -0 "$host_pid" 2>/dev/null; then echo host-alive; exit 1; fi
kill -0 "$sibling"
echo stopped`;
  const result = spawnSync('bash', ['-c', source, 'test', dir], { encoding: 'utf8', timeout: 12000 });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  assert.match(result.stdout, /stopped/);
  assert.match(extractFunction('start_host'), /start_host_process dotnet run/);
  assert.match(extractFunction('cleanup'), /stop_host_group "\$host_pid"/);
});

test('an unresponsive host is killed after the bounded grace period', t => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-host-grace-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const source = `
set -eu
${extractFunction('start_host_process')}
${extractFunction('stop_host_group')}
host_log="$1/host.log"
start_host_process bash -c 'trap "" TERM; echo ready > "$1"; exec sleep 30' _ "$1/ready"
trap 'kill -KILL -- "-$host_pid" 2>/dev/null || true' EXIT
for _ in {1..50}; do [ -s "$1/ready" ] && break; sleep 0.1; done
[ -s "$1/ready" ]
# Advance just the grace loop without waiting five real seconds.
ticks=0
sleep() { ticks=$((ticks + $1)); }
stop_host_group "$host_pid"
if kill -0 "$host_pid" 2>/dev/null; then exit 1; fi
echo "grace=$ticks"`;
  const result = spawnSync('bash', ['-c', source, 'test', dir], { encoding: 'utf8', timeout: 10000 });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  assert.match(result.stdout, /grace=5/);
});

test('host start refuses a port that is already listening and names the owner', () => {
  const fn = extractFunction('assert_port_free');
  const busy = fakeBin({ lsof: 'echo "COMMAND PID USER"; echo "dotnet 4242 runner TCP 127.0.0.1:5098 (LISTEN)"' });
  const free = fakeBin({ lsof: 'exit 1' });
  const run = (bin) => bash(`set -euo pipefail; PATH="${bin}:$PATH"; ${fn}\nassert_port_free 5098`);
  const b = run(busy);
  assert.equal(b.status, 1);
  assert.match(b.stderr, /Port 5098 is already in use/);
  assert.match(b.stderr, /dotnet 4242/);
  assert.equal(run(free).status, 0);
  assert.match(extractFunction('start_host'), /assert_port_free "\$port"/);
});

test('local iOS runs refuse to guess between several booted Simulators', () => {
  const fn = extractFunction('assert_single_ios_target');
  const two = fakeBin({ xcrun: 'echo "-- iOS 26.1 --"; echo "    iPhone 16 (AAAA) (Booted)"; echo "    QueenZone-CI-iOS-1-job (BBBB) (Booted)"' });
  const one = fakeBin({ xcrun: 'echo "-- iOS 26.1 --"; echo "    iPhone 16 (AAAA) (Booted)"' });
  const run = (bin, udid = '') => bash(`set -euo pipefail; PATH="${bin}:$PATH"; IOS_SIM_UDID="${udid}"; ${fn}\nassert_single_ios_target`);
  const ambiguous = run(two);
  assert.equal(ambiguous.status, 1);
  assert.match(ambiguous.stderr, /More than one iOS Simulator is booted/);
  assert.equal(run(one).status, 0);
  assert.equal(run(two, 'AAAA').status, 0);
  assert.match(script, /assert_single_ios_target\n\s+echo "Installing \$app"/);
});

test('failure signature lands in the job summary', () => {
  const fn = extractFunction('write_failure_summary');
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-summary-'));
  const summary = path.join(dir, 'summary.md');
  const sig = 'Maestro failing flow: QueenZone PR-bound device smoke\nMaestro failing selector: Element not found: Id matching regex: home-search';
  const r = bash(`set -euo pipefail; GITHUB_STEP_SUMMARY="${summary}"; ${fn}\nwrite_failure_summary ios smoke selector_miss "${sig}"`);
  assert.equal(r.status, 0, r.stderr);
  const md = readFileSync(summary, 'utf8');
  assert.match(md, /### Maestro failure: ios smoke/);
  assert.match(md, /- Class: `selector_miss`/);
  assert.match(md, /- Flow: `QueenZone PR-bound device smoke`/);
  assert.match(md, /- Selector: `Element not found: Id matching regex: home-search`/);
  const none = bash(`set -euo pipefail; GITHUB_STEP_SUMMARY="${summary}"; ${fn}\nwrite_failure_summary android journeys transport_death ""`);
  assert.equal(none.status, 0, none.stderr);
  assert.match(readFileSync(summary, 'utf8'), /No JUnit failure recorded/);
  const unset = bash(`set -euo pipefail; unset GITHUB_STEP_SUMMARY; ${fn}\nwrite_failure_summary ios smoke x y`);
  assert.equal(unset.status, 0, unset.stderr);
});

test('Maestro invocation records preserve the original failure and recovery separately', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-maestro-attempts-'));
  const result = spawnSync('bash', ['-c', `
set -uo pipefail
results_dir="$1"
GITHUB_STEP_SUMMARY="$results_dir/summary.md"
maestro_console_log="$results_dir/maestro-console.log"
maestro_args=(test trial.yaml)
maestro_invocation=0
platform=ios
suite=smoke
maestro() {
  if [[ "$maestro_exit" = 0 ]]; then echo '<testsuite><testcase name="ok"/></testsuite>' > "$results_dir/junit.xml"; fi
  return "$maestro_exit"
}
${extractFunction('run_maestro_once')}
maestro_exit=17
run_maestro_once
test "$?" = 17 || exit 1
maestro_exit=0
run_maestro_once
`, 'bash', dir], { encoding: 'utf8' });

  assert.equal(result.status, 0, result.stderr);
  const summary = readFileSync(path.join(dir, 'summary.md'), 'utf8');
  assert.match(summary, /ios smoke.*invocation 1.*exit 17/);
  assert.match(summary, /testing-policy.md#failure-triage/);
  assert.doesNotMatch(summary, /invocation 2/);
  const lines = readFileSync(path.join(dir, 'harness.log'), 'utf8').trim().split('\n');
  const attempts = lines.filter(line => line.startsWith('maestro_attempt=')).map(line => JSON.parse(line.split('=')[1]));
  assert.deepEqual(attempts.map(a => [a.invocation, a.exitCode, a.junit, a.passed]),
    [[1, 17, 'missing', false], [2, 0, 'passed', true]]);
  assert.deepEqual(JSON.parse(readFileSync(path.join(dir, 'attempt-1/attempt.json'))), attempts[0]);
  assert.deepEqual(lines.filter(line => line.startsWith('maestro_invocation=')), [
    'maestro_invocation=1 phase=start',
    'maestro_invocation=1 phase=end exit=17',
    'maestro_invocation=2 phase=start',
    'maestro_invocation=2 phase=end exit=0',
  ]);
});

function driverChecks(platform) {
  return extractFunction('no_flow_artifacts') + extractFunction(platform + '_driver_failed_before_flow');
}

const maestroDriverTimeoutLine =
  'iOS driver not ready in time, consider increasing timeout by configuring MAESTRO_DRIVER_STARTUP_TIMEOUT env variable';

test('a previous XCTest timeout cannot authorize a retry for a different failure without JUnit', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-ios-stale-'));
  const result = bash(`
set -uo pipefail
results_dir="${dir}"
maestro_console_log="$results_dir/maestro-console.log"
maestro_args=(test trial.yaml)
maestro_invocation=0
platform=ios
suite=smoke
ios_driver_timeout_re="iOS driver not ready in time"
${extractFunction('run_maestro_once')}
${driverChecks('ios')}
maestro() { echo "${maestroDriverTimeoutLine}"; return 1; }
run_maestro_once
ios_driver_failed_before_flow || exit 2
maestro() { echo "invalid flow"; return 1; }
run_maestro_once
if ios_driver_failed_before_flow; then exit 3; fi
`);
  assert.equal(result.status, 0, result.stderr);
  assert.equal(readFileSync(path.join(dir, 'maestro-console.log'), 'utf8').trim(), 'invalid flow');
  assert.match(readFileSync(path.join(dir, 'attempt-1', 'maestro-console.log'), 'utf8'), /driver not ready/);
});

test('Android uses the device clock for both streaming and crash log cutoffs', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-android-clock-'));
  const result = bash(`
set -euo pipefail
results_dir="${dir}"
ANDROID_ADB_PROBE_TIMEOUT_SECONDS=5
android_logcat_pid=""
android_adb_state(){ echo device; }
run_with_timeout(){ shift; "$@"; }
collect_android_tombstone(){ :; }
adb(){
  if [[ "$*" = 'shell date +%s' ]]; then echo 1789000000; else echo "$*"; fi
}
${extractFunction('start_android_logcat')}
${extractFunction('collect_android_crash_artifacts')}
start_android_logcat
wait "$android_logcat_pid"
collect_android_crash_artifacts
`);
  assert.equal(result.status, 0, result.stderr);
  for (const file of ['logcat.txt', 'logcat-crash.txt']) {
    assert.match(readFileSync(path.join(dir, file), 'utf8'), /-T 1789000000\.000/);
  }
});

test('Android recovery preserves the transport evidence without attributing it to a later assertion', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-android-stale-'));
  const result = bash(`
set -uo pipefail
results_dir="${dir}"
maestro_console_log="$results_dir/maestro-console.log"
maestro_args=(test trial.yaml)
maestro_invocation=0
platform=android
suite=journeys
android_transport_re=DeviceServerDied
android_emulator_gone() { return 1; }
${extractFunction('run_maestro_once')}
${extractFunction('android_transport_died')}
maestro() {
  mkdir "$results_dir/debug"
  echo DeviceServerDied > "$results_dir/debug/device.log"
  echo '<testsuite><testcase><failure>DeviceServerDied</failure></testcase></testsuite>' > "$results_dir/junit.xml"
  echo DeviceServerDied
  return 1
}
run_maestro_once
android_transport_died || exit 2
maestro() { echo "Assertion is false"; return 1; }
run_maestro_once
if android_transport_died; then exit 3; fi
`);
  assert.equal(result.status, 0, result.stderr);
  for (const file of ['junit.xml', 'debug/device.log', 'maestro-console.log']) {
    assert.match(readFileSync(path.join(dir, 'attempt-1', file), 'utf8'), /DeviceServerDied/);
  }
  assert.equal(existsSync(path.join(dir, 'junit.xml')), false);
});

test('iOS driver timeout matcher uses the real Maestro console text', () => {
  const fn = driverChecks('ios');
  assert.match(script, /ios_driver_timeout_re="iOS driver not ready in time"/);
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-ios-driver-'));
  writeFileSync(path.join(dir, 'maestro-console.log'), `${maestroDriverTimeoutLine}\n`);
  const hit = bash(`set -euo pipefail; results_dir="${dir}"; maestro_console_log="${dir}/maestro-console.log"; ios_driver_timeout_re="iOS driver not ready in time"; ${fn}\nios_driver_failed_before_flow`);
  assert.equal(hit.status, 0, hit.stderr);
  writeFileSync(path.join(dir, 'junit.xml'), '<testsuite><testcase name="a"></testcase></testsuite>');
  const miss = bash(`set -euo pipefail; results_dir="${dir}"; maestro_console_log="${dir}/maestro-console.log"; ios_driver_timeout_re="iOS driver not ready in time"; ${fn}\nios_driver_failed_before_flow`);
  assert.equal(miss.status, 1);
});

test('ios leftover driver matcher requires the job UDID', () => {
  const fn = extractFunction('ios_driver_process_is_leftover');
  const run = (args, udid = 'AAAA') => bash(`set -euo pipefail; ${fn}\nios_driver_process_is_leftover ${JSON.stringify(args)} "${udid}"`);
  assert.equal(run('xcodebuild test-without-building -destination id=AAAA maestro-ios-driver').status, 0);
  assert.equal(run('xcuitest.installer.LocalXCTestInstaller -destination id=AAAA').status, 0);
  assert.equal(run('xcuitest.installer.LocalXCTestInstaller').status, 1);
  assert.equal(run('xcodebuild -workspace QueenZone.xcworkspace -scheme QueenZone').status, 1);
  assert.equal(run('xcodebuild -destination id=AAAA build', 'AAAA').status, 0);
  assert.equal(run('xcodebuild test-without-building -destination id=BBBB maestro-ios-driver', 'AAAA').status, 1);
  assert.equal(run('maestro --device BBBB test flow.yaml', 'AAAA').status, 1);
});

test('write_contract_host_start_failure is infra and not a selector miss', () => {
  const fn = extractFunction('write_contract_host_start_failure');
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-host-marker-'));
  const summary = path.join(dir, 'summary.md');
  const r = bash(`set -euo pipefail; results_dir="${dir}"; GITHUB_STEP_SUMMARY="${summary}"; ${fn}\nwrite_contract_host_start_failure "missing-testhost-output"`);
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stderr, /infra: contract-host start failure: missing-testhost-output/);
  assert.doesNotMatch(r.stderr, /selector or assertion miss/);
  const marker = readFileSync(path.join(dir, 'contract-host-start-failure'), 'utf8');
  assert.match(marker, /^class=contract_host_start_failure$/m);
  assert.match(marker, /^reason=missing-testhost-output$/m);
  assert.match(readFileSync(summary, 'utf8'), /### infra: contract-host start failure/);
});

test('start_host fails fast when --no-build and QueenZone.TestHost.dll is missing', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-host-missing-'));
  const fns = ['write_contract_host_start_failure', 'start_host'].map(extractFunction).join('\n');
  const r = bash(`set -euo pipefail
root="${dir}"
no_build_host=true
results_dir="${dir}/results"
fixture="${dir}/host.json"
host_log="${dir}/host.log"
port=5098
assert_port_free(){ echo "should-not-check-port"; return 0; }
${fns}
start_host
`);
  assert.equal(r.status, 1, r.stdout + r.stderr);
  assert.match(
    r.stderr,
    /QueenZone\.TestHost not built; run dotnet build tests\/QueenZone\.TestHost\/QueenZone\.TestHost\.csproj -c Release/,
  );
  assert.doesNotMatch(r.stdout + r.stderr, /should-not-check-port|Timed out waiting/);
  const marker = readFileSync(path.join(dir, 'results', 'contract-host-start-failure'), 'utf8');
  assert.match(marker, /^class=contract_host_start_failure$/m);
  assert.match(marker, /^reason=missing-testhost-output$/m);
});

test('start_host does not fail-fast when --no-build and QueenZone.TestHost.dll exists', () => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-host-present-'));
  const dllDir = path.join(dir, 'tests', 'QueenZone.TestHost', 'bin', 'Release', 'net10.0');
  mkdirSync(dllDir, { recursive: true });
  writeFileSync(path.join(dllDir, 'QueenZone.TestHost.dll'), '');
  const fns = ['write_contract_host_start_failure', 'start_host'].map(extractFunction).join('\n');
  const r = bash(`set -euo pipefail
root="${dir}"
no_build_host=true
results_dir="${dir}/results"
fixture="${dir}/host.json"
host_log="${dir}/host.log"
port=5098
assert_port_free(){ echo "port-checked"; return 1; }
${fns}
start_host
`);
  assert.equal(r.status, 1, r.stdout + r.stderr);
  assert.match(r.stdout, /port-checked/);
  assert.doesNotMatch(r.stderr, /QueenZone\.TestHost not built/);
  assert.equal(existsSync(path.join(dir, 'results', 'contract-host-start-failure')), false);
});

test('start_host labels a host that exits before the fixture as contract-host start failure', () => {
  assert.match(extractFunction('start_host'), /write_contract_host_start_failure "exited-before-fixture"/);
  assert.match(extractFunction('start_host'), /write_contract_host_start_failure "timeout-waiting-for-fixture"/);
});

test('write_ios_driver_marker is infra and not a selector miss', () => {
  const fns = ['ios_sim_state', 'write_ios_driver_marker'].map(extractFunction).join('\n');
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-ios-marker-'));
  const summary = path.join(dir, 'summary.md');
  const bin = fakeBin({
    xcrun: 'echo "    QueenZone-CI-iOS (AAAA-BBBB) (Booted)"',
  });
  const r = bash(`set -euo pipefail; PATH="${bin}:$PATH"; results_dir="${dir}"; IOS_SIM_UDID="AAAA-BBBB"; GITHUB_STEP_SUMMARY="${summary}"; ${fns}\nwrite_ios_driver_marker "driver-timeout-first"`);
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stderr, /infra: iOS smoke driver_failure: driver-timeout-first/);
  assert.doesNotMatch(r.stderr, /selector or assertion miss/);
  const marker = readFileSync(path.join(dir, 'ios-driver-failure'), 'utf8');
  assert.match(marker, /^class=ios_driver_failure$/m);
  assert.match(marker, /^reason=driver-timeout-first$/m);
  assert.match(marker, /^sim_state=Booted$/m);
  assert.match(readFileSync(summary, 'utf8'), /### infra: iOS smoke driver startup failure/);
});

function iosRecoverHarness(simState, { shutdownNoop = false } = {}) {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-ios-recover-'));
  writeFileSync(path.join(dir, 'sim-state'), simState);
  const bin = fakeBin({
    xcrun: `
echo "$*" >> "${dir}/xcrun-args"
case "$*" in
  "simctl list devices")
    echo "    QueenZone-CI-iOS (AAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE) ($(cat "${dir}/sim-state"))"
    ;;
  simctl\\ shutdown\\ *)
    if [ "${shutdownNoop ? '1' : '0'}" = "1" ]; then
      echo "shutdown ignored"
      exit 0
    fi
    echo Shutdown > "${dir}/sim-state"
    ;;
  simctl\\ boot\\ *)
    echo Booted > "${dir}/sim-state"
    ;;
  simctl\\ bootstatus\\ *)
    if grep -q Booted "${dir}/sim-state"; then
      echo "Device already booted, nothing to do."
    fi
    ;;
  *)
    echo "unexpected xcrun $*" >&2
    exit 3
    ;;
esac
`,
  });
  const fns = ['ios_sim_state', 'wait_ios_sim_shutdown', 'recover_ios_simulator_for_driver_retry'].map(extractFunction).join('\n');
  const run = () => bash(`set -euo pipefail; PATH="${bin}:$PATH"; QZ_IOS_SHUTDOWN_WAIT_SECONDS=1; kill_leftover_ios_driver_processes(){ echo killed-leftover; }; ${fns}\nrecover_ios_simulator_for_driver_retry "AAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE"`);
  return { dir, run };
}

test('iOS driver recover boots only after simctl reports Shutdown', () => {
  const s = iosRecoverHarness('Booted');
  const r = s.run();
  assert.equal(r.status, 0, r.stdout + r.stderr);
  assert.match(r.stdout, /killed-leftover/);
  assert.match(r.stdout, /reached Shutdown/);
  const args = readFileSync(path.join(s.dir, 'xcrun-args'), 'utf8');
  assert.match(args, /simctl shutdown AAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
  assert.match(args, /simctl boot AAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
  assert.match(args, /simctl bootstatus AAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE -b/);
  assert.ok(args.indexOf('simctl shutdown') < args.indexOf('simctl boot'));
});

test('iOS driver recover refuses attempt 2 on a leftover Booted Simulator', () => {
  const s = iosRecoverHarness('Booted', { shutdownNoop: true });
  const r = s.run();
  assert.equal(r.status, 1, r.stdout + r.stderr);
  assert.match(r.stderr, /Not starting Maestro attempt 2 on a leftover Booted Simulator/);
  const args = readFileSync(path.join(s.dir, 'xcrun-args'), 'utf8');
  assert.match(args, /simctl shutdown/);
  assert.doesNotMatch(args, /simctl boot /);
  assert.doesNotMatch(args, /already booted/);
});

test('iOS driver timeout is classified as infra instead of selector_miss', () => {
  assert.match(script, /android_failure_class="ios_driver_failure"/);
  assert.match(script, /The XCTest driver never started; this is not a selector or assertion miss/);
  assert.match(script, /infra: iOS smoke driver startup failure/);
  assert.match(script, /MAESTRO_DRIVER_STARTUP_TIMEOUT:-240000/);
  assert.match(script, /recover_ios_simulator_for_driver_retry/);
  assert.match(script, /write_ios_driver_marker "driver-timeout-first"/);
  assert.match(script, /write_ios_driver_marker "shutdown-still-booted"/);
  const driver = script.indexOf('android_failure_class="ios_driver_failure"');
  const selector = script.lastIndexOf('Maestro failing cause: selector or assertion miss');
  assert.ok(driver !== -1 && selector !== -1 && driver < selector);
});

test('host warm-up requests news list and published detail with bounded, logged requests', () => {
  const host = readFileSync(new URL('../tests/QueenZone.Testing/MobileApiContractHost.cs', import.meta.url), 'utf8');
  const publishedId = host.match(/const int PublishedNewsId = (\d+);/)[1];
  const fn = extractFunction('warm_up_host');
  for (const status of [0, 22, 28]) {
    const r = bash(`set -euo pipefail
port=5098
curl(){ printf '%s\n' "$*" >&2; printf '0.250'; return ${status}; }
${fn}
warm_up_host
echo continued`);
    assert.equal(r.status, 0, r.stderr);
    const calls = r.stderr.trim().split('\n');
    assert.equal(calls.length, 2);
    for (const [index, endpoint] of ['/api/v1/content/news', `/api/v1/content/news/${publishedId}`].entries()) {
      assert.ok(calls[index].endsWith(`http://127.0.0.1:5098${endpoint}`));
      assert.match(calls[index], /--max-time 60/);
      assert.match(calls[index], /--fail/);
      assert.match(calls[index], /--output \/dev\/null --write-out %\{time_total\}/);
    }
    assert.equal((r.stdout.match(/0\.250s/g) ?? []).length, 2);
    assert.equal((r.stdout.match(/failed after/g) ?? []).length, status === 0 ? 0 : 2);
    assert.match(r.stdout, /continued/);
  }
  const start = extractFunction('start_host');
  assert.ok(start.indexOf('  warm_up_host') > start.indexOf('/health'));
  assert.ok(start.indexOf('  warm_up_host') < start.indexOf('Contract host ready'));
});

test('XCTest timeout text cannot authorize recovery after a flow, assertion, or crash', () => {
  const fn = driverChecks('ios');
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-driver-evidence-'));
  const file = path.join(dir, 'maestro-console.log');
  for (const evidence of ['Waiting for flows to complete...', '[Failed] flow', 'Launch app', 'Assertion is false', 'Element not found', 'APP_CRASH', 'Flow Failed']) {
    writeFileSync(file, evidence + '\niOS driver not ready in time\n');
    const result = bash(`results_dir="${dir}"; maestro_console_log="${file}"; ios_driver_timeout_re="iOS driver not ready in time"; ${fn}\nios_driver_failed_before_flow`);
    assert.equal(result.status, 1, evidence);
  }
});

test('local Android recovery requires the selected emulator to fail before any flow', t => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'qz-recovery-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const recovery = [...script.matchAll(/^if \[\[ "\$platform" = "android"[\s\S]*?^fi$/gm)]
    .find(([block]) => block.includes('android_recover_adb'))[0];
  const disconnected = 'Device emulator-5554 was requested, but it is not connected.';
  function check(name, consoleText, recover, evidence, serial = 'emulator-5554') {
    const folder = path.join(dir, name);
    mkdirSync(folder);
    writeFileSync(path.join(folder, 'maestro-console.log'), consoleText);
    if (evidence) {
      const target = path.join(folder, evidence);
      mkdirSync(path.dirname(target), { recursive: true });
      writeFileSync(target, name === 'empty-junit' ? '' : 'evidence');
    }
    const result = bash([
      'set -eu', 'platform=android', 'maestro_status=1', 'QZ_DEVICE_RECOVERY=local',
      'results_dir="' + folder + '"', 'maestro_console_log="$results_dir/maestro-console.log"',
      'MAESTRO_TARGET_DEVICE=emulator-5554', 'ANDROID_SERIAL=' + serial,
      'QZ_SMOKE_SHARED_ADB=' + (name === 'shared' ? '1' : '0'), 'NAVIGATION_STRESS=false',
      'android_app_crashed() { return 1; }', 'android_transport_died() { return 0; }',
      'android_recover_adb() { exit 99; }',
      driverChecks('android'),
      recovery,
    ].join('\n'));
    assert.equal(result.status, recover ? 99 : 0, name + ': ' + result.stderr);
  }
  check('assertion-offline', 'Assertion is false\ndevice offline', false, 'junit.xml');
  check('ambiguous', 'DeviceServerDiedException', false);
  check('hierarchy', 'DEADLINE_EXCEEDED', false);
  check('other-device', disconnected.replace('5554', '5556'), false);
  check('started', 'Waiting for flows to complete...\n' + disconnected, false);
  check('assertion', 'Element not found\n' + disconnected, false);
  check('junit', disconnected, false, 'junit.xml');
  check('empty-junit', disconnected, false, 'junit.xml');
  check('commands', disconnected, false, 'debug/Flow/commands.json');
  check('shared', disconnected, false);
  check('serial-mismatch', disconnected, false, null, 'emulator-5556');
  check('preflight', '\n' + disconnected + '\n', true);
});
