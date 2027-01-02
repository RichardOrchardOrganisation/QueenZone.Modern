import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

function phase(seconds, command) {
  const result = spawnSync('python3', ['scripts/mobile_device_phase.py', 'boot', seconds, 'bash', '-c', command], {
    encoding: 'utf8', timeout: 5000,
  });
  const line = result.stdout.split('\n').find(item => item.startsWith('device_phase='));
  assert.ok(line, result.stderr);
  const timing = JSON.parse(line.slice('device_phase='.length));
  assert.equal(timing.phase, 'boot');
  assert.equal(timing.exitCode, result.status);
  assert.ok(timing.durationMs >= 0);
  assert.doesNotMatch(line, /sensitive/);
  return result;
}

test('device phase reports time and propagates setup failure', () => {
  assert.equal(phase('2', 'exit 0').status, 0);
  assert.equal(phase('2', 'exit 11').status, 11);
});

test('hung setup and its process group are stopped before the step deadline', () => {
  const result = phase('0.15', 'sleep 30 & wait # sensitive');
  assert.equal(result.status, 124);
  assert.match(result.stderr, /boot exceeded/);
});

test('the workflow owns CI recovery even on the second device', () => {
  const workflow = readFileSync('.github/workflows/mobile-device-smoke.yml', 'utf8');
  assert.match(workflow, /^  QZ_DEVICE_RECOVERY: workflow$/m);
  const script = readFileSync('scripts/run-mobile-device-smoke.sh', 'utf8');
  const runtime = script.slice(script.indexOf('run_maestro_once\n'));
  const blocks = [...runtime.matchAll(/^if \[\[ "\$platform" = "(android|ios)"[\s\S]*?^fi$/gm)]
    .filter(m => m[0].includes('run_maestro_once'));
  assert.deepEqual(blocks.map(m => m[1]), ['android', 'ios']);
  for (const [block] of blocks) {
    assert.match(block.split('; then')[0], /"\$\{QZ_DEVICE_RECOVERY:-local\}" != workflow/);
    const output = spawnSync('bash', ['-c', `
      set -eu
      platform=$1
      maestro_status=1
      QZ_DEVICE_RECOVERY=workflow
      android_app_crashed() { return 1; }
      android_transport_died() { return 0; }
      ios_driver_failed_before_flow() { return 0; }
      run_maestro_once() { exit 99; }
      ${block}
    `, 'bash', block.includes('= "ios"') ? 'ios' : 'android'], { encoding: 'utf8' });
    assert.equal(output.status, 0, output.stderr);
    assert.equal(output.stdout, '');
  }
});

test('device probe uses the emulator host alias, requires an HTTP 200 and never echoes the body', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-device-check-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  // Model a host that abandons its response if nc closes the request
  // stream immediately after writing the HTTP headers.
  writeFileSync(join(dir, 'adb'), `#!/usr/bin/env python3
import os, select, sys
if sys.argv[1:] == "shell ip route get 10.0.2.2".split():
    print("10.0.2.2 dev wlan0 table 1016 src 10.0.2.16 uid 2000")
    sys.exit(0)
if sys.argv[1:] != "shell -T toybox nc -w 5 -W 5 10.0.2.2 5098".split():
    sys.exit(4)
request = b""
while not request.endswith(b"\\r\\n\\r\\n"):
    chunk = os.read(0, 1)
    if not chunk or len(request) > 256:
        sys.exit(5)
    request += chunk
if not request.startswith(b"GET /health HTTP/1.1\\r\\nHost: 10.0.2.2:5098\\r\\n"):
    sys.exit(6)
if select.select([0], [], [], 0.05)[0]:
    sys.exit(7)
print("HTTP/1.1 " + os.environ["RESPONSE"] + " Response\\r\\n\\r\\nsensitive")
`, { mode: 0o755 });
  const check = (response, port = '5098') => spawnSync('bash', ['scripts/check-device-health.sh', 'android', port], {
    encoding: 'utf8', timeout: 5000, env: { ...process.env, RESPONSE: response, PATH: dir + ':' + process.env.PATH },
  });
  const healthy = check('200');
  assert.equal(healthy.status, 0, healthy.stderr);
  assert.equal(healthy.stdout, '');
  for (const status of ['500', '302', '']) {
    const failure = check(status);
    assert.equal(failure.status, 1);
    assert.equal(failure.stdout, '');
    assert.equal(failure.stderr, '');
  }
  assert.equal(check('200', 'bad-port').status, 2);
});

test('only an explicit ADB disconnect before any HTTP response marks the health probe as transport', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-probe-transport-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  writeFileSync(join(dir, 'adb'), `#!/bin/bash
    if [ "$*" = "shell ip route get 10.0.2.2" ]; then echo "10.0.2.2 dev wlan0"; exit 0; fi
    read -r request
    if [ -n "$RESPONSE" ]; then printf '%s\\r\\n' "$RESPONSE"; fi
    echo "$DIAGNOSTIC" >&2
    exit 1
  `, { mode: 0o755 });
  const script = readFileSync('scripts/run-mobile-device-smoke.sh', 'utf8');
  const probe = script.match(/^probe_device_host\(\) \{[\s\S]*?^\}/m)?.[0];
  assert.ok(probe);
  for (const [diagnostic, response, expected] of [
    ['error: closed', '', 'transport'],
    ['adb: device offline', '', 'transport'],
    ['error: closed', 'HTTP/1.1 503 Unavailable', 'fixture'],
    ['error: closed', 'HTTP/1.1 200 OK', 'fixture'],
    ['error: closed fixture-sensitive', '', 'fixture'],
    ['nc: connection refused', '', 'fixture'],
    ['', '', 'fixture'],
  ]) {
    const result = spawnSync('bash', ['-c', `set -eu
      platform=android
      port=5098
      probe=''
      write_contract_host_start_failure() { echo fixture; }
      write_android_transport_marker() { echo transport; }
      ${probe}
      probe_device_host
    `], {
      encoding: 'utf8', timeout: 5000,
      env: { ...process.env, PATH: dir + ':' + process.env.PATH, DIAGNOSTIC: diagnostic, RESPONSE: response },
    });
    assert.equal(result.status, 1, result.stderr);
    assert.equal(result.stdout.trim().split('\n').at(-1), expected, diagnostic);
    assert.doesNotMatch(result.stdout + result.stderr, /fixture-sensitive/);
  }
});

test('an APK rejection never reaches Maestro or enters the system image retry path', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-apk-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  writeFileSync(join(dir, 'adb'), '#!/bin/sh\necho INSTALL_FAILED_VERSION_DOWNGRADE >&2\nexit 1\n', { mode: 0o755 });
  const script = readFileSync('scripts/run-mobile-device-smoke.sh', 'utf8');
  const install = script.match(/^install_android_apk\(\) \{[\s\S]*?^\}/m)?.[0];
  assert.ok(install);
  const r = spawnSync('bash', ['-c', `set -eu
    results_dir="$1"
    apk='app-release.apk'
    ${install}
    install_android_apk
    echo 'entered Maestro'
  `, 'bash', dir], { env: { ...process.env, PATH: dir + ':' + process.env.PATH }, encoding: 'utf8', timeout: 5000 });
  assert.equal(r.status, 1);
  assert.doesNotMatch(r.stdout, /entered Maestro/);
  assert.match(r.stderr, /INSTALL_FAILED_VERSION_DOWNGRADE/);
  assert.equal(readFileSync(join(dir, 'android-apk-install-failure'), 'utf8'), 'class=apk_install_failure\n');
  const workflow = readFileSync('.github/workflows/mobile-device-smoke.yml', 'utf8');
  assert.equal([...workflow.matchAll(/android-apk-install-failure" \]; then\n +echo "Android APK installation failed/g)].length, 2);
  assert.equal([...workflow.matchAll(/::error::Android .*APK installation failed/g)].length, 2);
});

test('hosted app lookup can spend only unused install time, local and late checks stay bounded', () => {
  const result = spawnSync('python3', ['-B', '-c', `
import sys
sys.path.insert(0, 'scripts')
from install_ios_smoke import install
from unittest.mock import Mock
from math import isclose

def trial(hosted, install_time, lookup_time, install_exit=0):
    calls = []
    def phase(name, limit, command):
        calls.append((name, limit, command))
        if name == "ios-install":
            return install_exit
        return 0 if lookup_time < limit else 124
    clock = Mock(side_effect=[10, 10 + install_time])
    outcome = install('chosen-udid', 'private app', hosted, phase, clock)
    assert calls[0] == ('ios-install', 120, ['xcrun','simctl','install','chosen-udid','private app'])
    if install_exit:
        assert len(calls) == 1 and outcome == ('ios-install', install_exit)
    else:
        assert len(calls) == 2
        name, limit, command = calls[1]
        assert name == 'ios-app-container'
        assert command == ['xcrun','simctl','get_app_container','chosen-udid','org.queenzone.mobile','app']
        assert isclose(limit, 140 - install_time if hosted else 20)
    return outcome

assert trial(True, 27.417, 26) == ('ios-app-container', 0)
assert trial(False, 27.417, 26) == ('ios-app-container', 124)
assert trial(True, 119, 22) == ('ios-app-container', 124)
trial(True, 3, 0, 11)
`], { encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
});

test('the iOS install helper stops at the first failed phase and reports no private command values', t => {
  const root = mkdtempSync(join(tmpdir(), 'qz-ios-install-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const python = spawnSync('python3', ['-c', 'import sys; print(sys.executable)'], { encoding: 'utf8' });
  assert.equal(python.status, 0, python.stderr);
  const stub = join(root, 'xcrun');
  writeFileSync(stub, `#!/bin/bash
[[ "$1" == simctl && "$3" == selected ]] || exit 99
echo "$2" >> "$CALLS"
if [[ "$2" == install ]]; then exit "$INSTALL"; fi
exit "$LOOKUP"
`, { mode: 0o700 });
  for (const [install, lookup] of [[9, 0], [0, 7], [0, 0]]) {
    const folder = mkdtempSync(join(root, 'attempt-'));
    const calls = join(folder, 'calls');
    const run = spawnSync(python.stdout.trim(), ['-B', 'scripts/install_ios_smoke.py', 'selected', 'private app', folder], {
      encoding: 'utf8', env: { PATH: root, CALLS: calls, INSTALL: String(install), LOOKUP: String(lookup),
        RUNNER_ENVIRONMENT: 'github-hosted' },
    });
    assert.equal(run.status, install || lookup, run.stderr);
    assert.doesNotMatch(run.stdout + run.stderr, /private app/);
    assert.equal(readFileSync(calls, 'utf8'), install ? 'install\n' : 'install\nget_app_container\n');
    const marker = join(folder, 'ios-install-failure');
    if (run.status) {
      assert.deepEqual(JSON.parse(readFileSync(marker)), {
        phase: install ? 'ios-install' : 'ios-app-container', exitCode: run.status,
      });
    } else assert.equal(existsSync(marker), false);
  }
  const harness = readFileSync('scripts/run-mobile-device-smoke.sh', 'utf8');
  const call = harness.indexOf('python3 -B scripts/install_ios_smoke.py');
  const reset = harness.indexOf('"$results_dir/ios-install-failure"');
  assert.ok(reset >= 0 && reset < call && call < harness.indexOf('maestro "${maestro_args[@]}"'));
});

test('route lookup failure writes a connection marker and never authorizes transport recovery', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-route-marker-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const script = readFileSync('scripts/run-mobile-device-smoke.sh', 'utf8');
  const probe = script.match(/^probe_device_host\(\) \{[\s\S]*?^\}/m)?.[0];
  assert.ok(probe);
  const result = spawnSync('bash', ['-c', `set -eu
    platform=android
    port=5098
    probe=''
    python3() { return 69; }
    write_contract_host_start_failure() { exit 98; }
    write_android_transport_marker() { exit 99; }
    ${probe}
    probe_device_host
  `], { env: { ...process.env, results_dir: dir }, encoding: 'utf8' });
  assert.equal(result.status, 1);
  assert.match(result.stderr, /route to 10\.0\.2\.2/);
  assert.equal(readFileSync(join(dir, 'android-route-unavailable'), 'utf8'), 'class=connection\n');
});

test('Android waits only for a missing route and sends one HTTP request after readiness (#2754)', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-route-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  writeFileSync(join(dir, 'adb'), `#!/bin/bash
if [[ "$*" == "shell ip route get 10.0.2.2" ]]; then
  echo route >> "$CALLS"
  case "$STATE" in
    offline) echo 'error: device offline' >&2; exit 1 ;;
    invalid) echo sensitive; exit 0 ;;
    denied) echo 'sensitive' >&2; exit 1 ;;
  esac
  if [[ "$STATE" == absent || ( "$STATE" == delayed && ! -f "$CALLS.ready" ) ]]; then
    touch "$CALLS.ready"
    echo 'RTNETLINK answers: Network is unreachable' >&2
    exit 2
  fi
  echo '10.0.2.2 dev wlan0 table 1016 src 10.0.2.16 uid 2000'
  exit 0
fi
read -r request
echo http >> "$CALLS"
if [[ "$STATE" == delayed && ! -f "$CALLS.ready" ]]; then
  echo 'nc: connect: Network is unreachable' >&2
  exit 1
fi
printf 'HTTP/1.1 %s Response\\r\\n\\r\\nsensitive' "$RESPONSE"
`, { mode: 0o755 });
  for (const [state, response, expected, calls] of [
    ['delayed', '200', 0, 'route route http'],
    ['ready', '200', 0, 'route http'],
    ['bad-response', '503', 1, 'route http'],
    ['offline', '', 76, 'route'],
    ['invalid', '', 69, 'route'],
    ['denied', '', 69, 'route'],
    ['absent', '', 69, null],
  ]) {
    const file = join(dir, state);
    const result = spawnSync('bash', ['scripts/check-device-health.sh', 'android', '5098'], {
      encoding: 'utf8', timeout: 15000,
      env: { ...process.env, PATH: dir + ':' + process.env.PATH, CALLS: file, STATE: state, RESPONSE: response },
    });
    assert.equal(result.status, expected, state);
    assert.equal(result.stdout + result.stderr, '', state);
    const actual = readFileSync(file, 'utf8').trim().split('\n').join(' ');
    if (calls) assert.equal(actual, calls, state);
    else assert.match(actual, /^route( route)+$/);
  }
});
