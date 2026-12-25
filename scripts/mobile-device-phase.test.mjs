import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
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
  assert.equal([...workflow.matchAll(/android-apk-install-failure" \]; then\n +echo "retry=false"/g)].length, 2);
  assert.equal([...workflow.matchAll(/::error::Android .*APK installation failed/g)].length, 2);
});
