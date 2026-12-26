import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, utimesSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./ios-ci-simulator.sh', import.meta.url));
const source = readFileSync(script, 'utf8');

const runtimesJson = JSON.stringify({
  runtimes: [
    {
      identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-18-4',
      name: 'iOS 18.4',
      version: '18.4',
      isAvailable: true,
      supportedDeviceTypes: [
        { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-16', name: 'iPhone 16' },
      ],
    },
    {
      identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-26-1',
      name: 'iOS 26.1',
      version: '26.1',
      isAvailable: true,
      supportedDeviceTypes: [
        { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-16', name: 'iPhone 16' },
      ],
    },
  ],
});

const deviceTypesJson = JSON.stringify({
  devicetypes: [
    {
      identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-16',
      name: 'iPhone 16',
      productFamily: 'iPhone',
    },
  ],
});

test('simulator helper never erases or shuts down every device', () => {
  assert.doesNotMatch(source, /simctl erase all/);
  assert.doesNotMatch(source, /simctl shutdown all/);
  assert.doesNotMatch(source, /simctl delete all/);
  assert.doesNotMatch(source, /simctl list runtimes available/);
  assert.match(source, /simctl list -j/);
  assert.match(source, /simctl create/);
  assert.match(source, /simctl delete "\$\{udid\}"/);
});

function fakeXcrun(tmp, { bootstatusFails = false } = {}) {
  const bootstatus = bootstatusFails
    ? `"simctl bootstatus AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE -b")
    echo "bootstatus failed" >&2
    exit 1
    ;;
  "simctl boot AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE")
    ;;`
    : `"simctl boot AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE"|"simctl bootstatus AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE -b")
    ;;`;
  const bin = path.join(tmp, 'xcrun');
  writeFileSync(
    bin,
    `#!/usr/bin/env bash
set -euo pipefail
echo "$*" >> "$FAKE_STATE/xcrun-args"
case "$*" in
  "simctl list -j runtimes")
    cat <<'JSON'
${runtimesJson}
JSON
    ;;
  "simctl list -j devicetypes")
    cat <<'JSON'
${deviceTypesJson}
JSON
    ;;
  "--sdk iphonesimulator --show-sdk-version")
    echo "26.1"
    ;;
  simctl\\ create\\ *)
    echo "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE"
    ;;
  ${bootstatus}
  "simctl list -j devices")
    if [[ -f "$FAKE_STATE/devices.json" ]]; then cat "$FAKE_STATE/devices.json"; else echo '{"devices":{}}'; fi
    ;;
  "simctl list devices")
    state="Shutdown"
    if [[ -f "$FAKE_STATE/sim-state" ]]; then state="$(cat "$FAKE_STATE/sim-state")"; fi
    echo "    QueenZone-CI-iOS (AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE) ($state)"
    ;;
  simctl\\ shutdown\\ *)
    echo Shutdown > "$FAKE_STATE/sim-state"
    ;;
  simctl\\ delete\\ *)
    ;;
  *)
    echo "unexpected xcrun $*" >&2
    exit 3
    ;;
esac
`,
  );
  chmodSync(bin, 0o755);
  return bin;
}

test('notification suppression follows the required initial bootstatus', () => {
  assert.match(source, /"\$\{xcrun_cmd\}" simctl bootstatus "\$\{udid\}" -b\nsuppress_preferences_notifications \|\| true/);
});

for (const scenario of ['override', 'path', 'maestro', 'missing', 'permission-failure', 'second-boot-failure', 'first-boot-failure']) {
  test(`create notification suppression: ${scenario}`, () => {
    const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
    try {
      const binDir = path.join(tmp, 'bin');
      mkdirSync(binDir);
      // Isolate discovery from any AppleSimulatorUtils installed on the host.
      for (const command of ['bash', 'python3', 'cat']) {
        const resolved = spawnSync('bash', ['-c', `command -v ${command}`], { encoding: 'utf8' });
        assert.equal(resolved.status, 0, resolved.stderr);
        symlinkSync(resolved.stdout.trim(), path.join(binDir, command));
      }
      const envFile = path.join(tmp, 'github-env');
      writeFileSync(envFile, '');
      const env = {
        ...process.env,
        PATH: binDir,
        HOME: tmp,
        GITHUB_ENV: envFile,
        IOS_CI_XCRUN: fakeXcrun(tmp, { bootstatusFails: scenario === 'first-boot-failure' }),
        FAKE_STATE: tmp,
      };
      delete env.IOS_CI_APPLESIMUTILS;
      delete env.IOS_CI_BOOT_TIMEOUT_SECONDS;
      env.RUNNER_ENVIRONMENT = scenario === 'override' ? 'github-hosted' : 'self-hosted';
      if (scenario !== 'missing') {
        const appleBin = scenario === 'path' ? path.join(binDir, 'applesimutils')
          : scenario === 'maestro' ? path.join(tmp, '.maestro/deps/applesimutils')
            : path.join(tmp, 'fake-applesimutils');
        mkdirSync(path.dirname(appleBin), { recursive: true });
        writeFileSync(appleBin, `#!/usr/bin/env bash
set -euo pipefail
cat "$FAKE_STATE/xcrun-args" > "$FAKE_STATE/before-suppression"
printf '%s\\n' "$@" > "$FAKE_STATE/applesimutils-args"
${scenario === 'second-boot-failure' ? 'printf "#!/bin/sh\\nexit 1\\n" > "$IOS_CI_XCRUN"' : ''}
exit ${scenario === 'permission-failure' ? 1 : 0}
`);
        chmodSync(appleBin, 0o755);
        if (scenario !== 'path' && scenario !== 'maestro') env.IOS_CI_APPLESIMUTILS = appleBin;
      }
      const result = spawnSync('bash', [script, 'create'], { encoding: 'utf8', env });
      assert.equal(result.status, scenario === 'first-boot-failure' ? 1 : 0, result.stderr + result.stdout);
      assert.match(readFileSync(envFile, 'utf8'), /IOS_SIM_UDID=AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
      if (scenario === 'override' || scenario === 'path') {
        const phases = result.stdout.split('\n').filter(line => line.startsWith('device_phase='))
          .map(line => JSON.parse(line.slice('device_phase='.length)));
        const limits = Object.fromEntries(phases.map(row => [row.phase, row.timeoutSeconds]));
        // Hosted cold starts exceeded five minutes in successful jobs (#2683).
        const hosted = scenario === 'override';
        assert.deepEqual(limits, {
          'ios-boot': hosted ? 180 : 60,
          'ios-bootstatus': hosted ? 720 : 300,
          'ios-notifications': hosted ? 120 : 30,
          'ios-springboard': 60,
        });
      }
      if (scenario === 'missing' || scenario === 'first-boot-failure') {
        assert.throws(() => readFileSync(path.join(tmp, 'applesimutils-args')), { code: 'ENOENT' });
        if (scenario === 'missing') assert.match(result.stdout, /suppression skipped/);
      } else {
        assert.deepEqual(readFileSync(path.join(tmp, 'applesimutils-args'), 'utf8').trim().split('\n'), [
          '--byId', 'AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE',
          '--bundle', 'com.apple.Preferences', '--setPermissions', 'notifications=NO',
        ]);
        assert.match(readFileSync(path.join(tmp, 'before-suppression'), 'utf8'), /simctl bootstatus AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE -b\n$/);
        if (scenario !== 'second-boot-failure') {
          assert.equal(readFileSync(path.join(tmp, 'xcrun-args'), 'utf8').match(/simctl bootstatus/g)?.length, 2);
        }
      }
    } finally {
      rmSync(tmp, { recursive: true, force: true });
    }
  });
}

test('create sweeps only abandoned QueenZone-CI-iOS simulators', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const devicesDir = path.join(tmp, 'Devices');
    const device = (udid, hoursAgo) => {
      mkdirSync(path.join(devicesDir, udid), { recursive: true });
      const plist = path.join(devicesDir, udid, 'device.plist');
      writeFileSync(plist, '');
      const when = new Date(Date.now() - hoursAgo * 3600 * 1000);
      utimesSync(plist, when, when);
    };
    device('OLD-JOB', 10);
    device('RECENT-JOB', 1);
    device('OLD-PERSONAL', 48);
    writeFileSync(path.join(tmp, 'devices.json'), JSON.stringify({
      devices: {
        'com.apple.CoreSimulator.SimRuntime.iOS-26-1': [
          { name: 'QueenZone-CI-iOS-1-mobile-ios-smoke', udid: 'OLD-JOB', state: 'Booted' },
          { name: 'QueenZone-CI-iOS-2-mobile-ios-journeys', udid: 'RECENT-JOB', state: 'Booted' },
          { name: 'iPhone 16', udid: 'OLD-PERSONAL', state: 'Shutdown' },
        ],
      },
    }));
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        GITHUB_RUN_ID: '99',
        GITHUB_JOB: 'mobile-ios-smoke',
        IOS_CI_XCRUN: fakeXcrun(tmp),
        IOS_CI_SIM_DEVICES_DIR: devicesDir,
        FAKE_STATE: tmp,
      },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(result.stdout, /Deleting abandoned job simulator QueenZone-CI-iOS-1-mobile-ios-smoke \(OLD-JOB; Booted/);
    const args = readFileSync(path.join(tmp, 'xcrun-args'), 'utf8');
    assert.match(args, /simctl delete OLD-JOB/);
    assert.doesNotMatch(args, /RECENT-JOB/);
    assert.doesNotMatch(args, /OLD-PERSONAL/);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('a failed sweep never fails simulator creation', () => {
  assert.match(source, /Could not list simulators to sweep[^\n]*\n\s+return 0/);
});

test('create boots a job-owned simulator and records its UDID', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        GITHUB_RUN_ID: '99',
        GITHUB_JOB: 'mobile-ios-smoke',
        IOS_CI_XCRUN: fakeXcrun(tmp),
        FAKE_STATE: tmp,
      },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    const env = readFileSync(envFile, 'utf8');
    assert.match(env, /IOS_SIM_UDID=AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
    assert.match(env, /IOS_SIM_NAME=QueenZone-CI-iOS-99-mobile-ios-smoke/);
    assert.match(env, /IOS_SIM_DEVICE_TYPE=com.apple.CoreSimulator.SimDeviceType.iPhone-16/);
    assert.match(env, /IOS_SIM_RUNTIME=com.apple.CoreSimulator.SimRuntime.iOS-26-1/);
    const args = readFileSync(path.join(tmp, 'xcrun-args'), 'utf8');
    assert.match(args, /simctl list -j runtimes/);
    assert.match(args, /simctl create QueenZone-CI-iOS-99-mobile-ios-smoke com.apple.CoreSimulator.SimDeviceType.iPhone-16 com.apple.CoreSimulator.SimRuntime.iOS-26-1/);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('create prefers the iOS runtime that matches the selected Xcode SDK', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        GITHUB_RUN_ID: '99',
        GITHUB_JOB: 'mobile-ios-smoke',
        IOS_CI_XCRUN: fakeXcrun(tmp),
        IOS_CI_SIM_SDK: '18.4',
        FAKE_STATE: tmp,
      },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(
      readFileSync(path.join(tmp, 'xcrun-args'), 'utf8'),
      /simctl create .* com.apple.CoreSimulator.SimRuntime.iOS-18-4/,
    );
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('create writes IOS_SIM_UDID before bootstatus so always() cleanup can delete after a boot failure', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        GITHUB_RUN_ID: '99',
        GITHUB_JOB: 'mobile-ios-smoke',
        IOS_CI_XCRUN: fakeXcrun(tmp, { bootstatusFails: true }),
        FAKE_STATE: tmp,
      },
    });
    assert.notEqual(result.status, 0);
    assert.match(readFileSync(envFile, 'utf8'), /IOS_SIM_UDID=AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
    assert.match(source, /echo "IOS_SIM_UDID=\$\{udid\}" >> "\$\{GITHUB_ENV\}"[\s\S]*simctl bootstatus/);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('create fails when every iOS runtime is unavailable', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const bin = path.join(tmp, 'xcrun');
    writeFileSync(
      bin,
      `#!/usr/bin/env bash
set -euo pipefail
case "$*" in
  "simctl list -j runtimes")
    echo '{"runtimes":[{"identifier":"com.apple.CoreSimulator.SimRuntime.iOS-26-1","name":"iOS 26.1","version":"26.1","isAvailable":false}]}'
    ;;
  "simctl list -j devicetypes")
    echo '{"devicetypes":[]}'
    ;;
  "simctl list devices"|"simctl list runtimes")
    ;;
  *)
    echo "unexpected xcrun $*" >&2
    exit 3
    ;;
esac
`,
    );
    chmodSync(bin, 0o755);
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        IOS_CI_XCRUN: bin,
      },
    });
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /No available iPhone Simulator runtime|No available iOS Simulator runtime/);
    assert.doesNotMatch(result.stdout, /::error::/);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('create appends IOS_CI_SIM_NAME_SUFFIX for a fresh retry Simulator', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const envFile = path.join(tmp, 'github-env');
    writeFileSync(envFile, '');
    const result = spawnSync('bash', [script, 'create'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        GITHUB_ENV: envFile,
        GITHUB_RUN_ID: '99',
        GITHUB_JOB: 'mobile-ios-smoke',
        IOS_CI_SIM_NAME_SUFFIX: '-retry',
        IOS_CI_XCRUN: fakeXcrun(tmp),
        FAKE_STATE: tmp,
      },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(readFileSync(envFile, 'utf8'), /IOS_SIM_NAME=QueenZone-CI-iOS-99-mobile-ios-smoke-retry/);
    assert.match(
      readFileSync(path.join(tmp, 'xcrun-args'), 'utf8'),
      /simctl create QueenZone-CI-iOS-99-mobile-ios-smoke-retry /,
    );
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('cleanup only deletes the job UDID', () => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-sim-'));
  try {
    const result = spawnSync('bash', [script, 'cleanup'], {
      encoding: 'utf8',
      env: {
        ...process.env,
        IOS_SIM_UDID: 'AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE',
        IOS_CI_XCRUN: fakeXcrun(tmp),
        FAKE_STATE: tmp,
      },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    const args = readFileSync(path.join(tmp, 'xcrun-args'), 'utf8');
    assert.match(args, /simctl shutdown AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
    assert.match(args, /simctl list devices/);
    assert.match(args, /simctl delete AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE/);
    assert.doesNotMatch(args, / all/);
    assert.match(source, /Stopping leftover Maestro\/XCTest driver processes/);
    assert.match(source, /\*"\$\{udid\}"\*/);
    assert.doesNotMatch(source, /\*maestro\*\|\*Maestro\*\|\*xcuitest\*\|\*XCTest\*\|\*\$\{udid\}\*/);
    assert.match(source, /IOS_CI_SIM_SHUTDOWN_WAIT_SECONDS:-30/);
    const withoutComments = source.replace(/#[^\n]*/g, '');
    const caseCount = (withoutComments.match(/^\s*case\s+/gm) || []).length;
    const defaultCount = (withoutComments.match(/^\s*\*\)/gm) || []).length;
    assert.equal(defaultCount, caseCount, `shell:S131 expected a *) default for each case (found ${defaultCount}/${caseCount})`);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});

test('device pin overrides the selected SDK and never falls back from a missing runtime or model', t => {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-pin-'));
  t.after(() => rmSync(tmp, { recursive: true, force: true }));
  const env = { ...process.env, HOME: tmp, FAKE_STATE: tmp, GITHUB_ENV: path.join(tmp, 'env'),
    IOS_CI_XCRUN: fakeXcrun(tmp), IOS_CI_REQUIRED_RUNTIME: '18.4', IOS_CI_REQUIRED_MODEL: 'iPhone 16' };
  const create = (extra) => spawnSync('bash', [script, 'create'], { encoding: 'utf8', env: { ...env, ...extra } });
  const result = create({});
  assert.equal(result.status, 0, result.stderr);
  assert.match(readFileSync(env.GITHUB_ENV, 'utf8'), /SimRuntime.iOS-18-4/);
  assert.match(create({ IOS_CI_REQUIRED_RUNTIME: '27.0' }).stderr, /Required iOS runtime 27.0 is unavailable/);
  assert.match(create({ IOS_CI_REQUIRED_MODEL: 'iPhone 11' }).stderr, /Required iPhone 11 is unavailable/);
  assert.equal(readFileSync(path.join(tmp, 'xcrun-args'), 'utf8').match(/simctl create /g).length, 1);
});
