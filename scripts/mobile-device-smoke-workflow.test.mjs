import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const smoke = readFileSync(new URL('../.github/workflows/mobile-device-smoke.yml', import.meta.url), 'utf8');
const chooser = readFileSync(new URL('../.github/workflows/choose-ios-runner.yml', import.meta.url), 'utf8');
const ci = readFileSync(new URL('../.github/workflows/ci.yml', import.meta.url), 'utf8');

function job(source, name) {
  const start = source.indexOf(`  ${name}:`);
  assert.ok(start !== -1, `missing job ${name}`);
  const next = source.slice(start + 3).search(/\n  [a-z0-9-]+:/);
  return next === -1 ? source.slice(start) : source.slice(start, start + 3 + next);
}

function step(block, name, { after } = {}) {
  const marker = `- name: ${name}`;
  const origin = after == null ? 0 : block.indexOf(after);
  assert.ok(origin !== -1, `search origin missing for step ${name}`);
  const from = after == null ? 0 : origin + after.length;
  const start = block.indexOf(marker, from);
  assert.ok(start !== -1, `missing step ${name}`);
  const headerEnd = start + marker.length;
  const next = block.slice(headerEnd).search(/\n      - name: /);
  return next === -1 ? block.slice(start) : block.slice(start, headerEnd + next);
}

function assertSplitNodeSetup(block, name) {
  const nodeSteps = [...block.matchAll(/- name: Setup Node\.js/g)];
  assert.equal(nodeSteps.length, 2, `${name} must split Setup Node.js into hosted and self-hosted steps`);
  const hostedNode = step(block, 'Setup Node.js');
  const selfHostedNode = step(block, 'Setup Node.js', { after: hostedNode });
  assert.match(hostedNode, /timeout-minutes: 5/, `${name} hosted Setup Node.js must have a step timeout`);
  assert.match(hostedNode, /if: runner\.environment != 'self-hosted'/, `${name} hosted Setup Node.js must use its own if:`);
  assert.match(hostedNode, /cache: npm/, `${name} hosted Setup Node.js must keep npm cache`);
  assert.doesNotMatch(hostedNode, /package-manager-cache:/, `${name} hosted Setup Node.js must not set package-manager-cache`);
  assert.match(selfHostedNode, /timeout-minutes: 5/, `${name} self-hosted Setup Node.js must have a step timeout`);
  assert.match(selfHostedNode, /if: runner\.environment == 'self-hosted'/, `${name} self-hosted Setup Node.js must use its own if:`);
  assert.match(selfHostedNode, /package-manager-cache: false/, `${name} self-hosted Setup Node.js must disable npm cache`);
  assert.doesNotMatch(selfHostedNode, /cache: npm/, `${name} self-hosted Setup Node.js must not enable npm cache`);
}

const iosSmoke = job(smoke, 'mobile-ios-smoke');
const iosJourneys = job(smoke, 'mobile-ios-journeys');
const androidSmoke = job(smoke, 'mobile-android-smoke');
const androidRelease = job(smoke, 'mobile-android-release');
const androidJourneys = job(smoke, 'mobile-android-journeys');
const choose = job(smoke, 'choose-ios-runner');

test('Android CI reads the journeys Gradle cache for the same lockfile before compiling once', () => {
  const compile = job(ci, 'mobile-android');
  const writer = step(androidJourneys, 'Cache Gradle');
  const reader = step(compile, 'Restore Android journeys Gradle cache');
  const inputs = block => block.split(/\r?\n/).map(line => line.trim())
    .filter(line => line.startsWith('~/.gradle/') || line.startsWith('key:'));
  assert.deepEqual(inputs(writer), [
    '~/.gradle/caches',
    '~/.gradle/wrapper',
    "key: gradle-smoke-${{ runner.os }}-${{ hashFiles('src/QueenZone.Mobile/package-lock.json') }}",
  ]);
  assert.deepEqual(inputs(reader), inputs(writer));
  assert.match(reader, /uses: actions\/cache\/restore@[a-f0-9]{40}/);
  assert.doesNotMatch(reader, /restore-keys:|fail-on-cache-miss: true/);
  assert.match(step(compile, 'Setup Gradle diagnostics'), /cache-disabled: true/);
  assert.match(step(compile, 'Setup Java'), /java-version: "17"/);
  const assemble = step(compile, 'Assemble debug APK');
  assert.ok(compile.indexOf(reader) < compile.indexOf(assemble));
  assert.match(assemble, /run: \.\/gradlew assembleDebug\s*$/);
  assert.equal(compile.match(/\.\/gradlew/g)?.length, 1);
});

test('the combined Android dispatch runs smoke and journeys in separate jobs', () => {
  for (const block of [androidSmoke, androidJourneys]) {
    assert.match(block.split('runs-on:')[0], /github\.event\.inputs\.suite == 'both'/);
  }
  assert.match(androidJourneys, /DEVICE_SUITE_ARGS=--suite journeys/);
  assert.equal(androidSmoke.match(/\.\/scripts\/run-mobile-android-smoke-self-hosted\.sh/g)?.length, 2);
});

test('a fresh device failure is classified without stale workflow retry markers', () => {
  const cwd = mkdtempSync(join(tmpdir(), 'qz-device-markers-'));
  const current = join(cwd, 'src/QueenZone.Mobile/maestro-results');
  mkdirSync(current, { recursive: true });
  for (const [suffix, marker] of [['ios-driver-first', 'ios-driver-failure'], ['transport-first', 'android-transport-death']]) {
    mkdirSync(current + '-' + suffix);
    writeFileSync(join(current + '-' + suffix, marker), 'stale');
  }
  const fail = (block, name) => {
    const command = step(block, 'Fail ' + name + ' after unrecovered failure').split('run: |')[1];
    const result = spawnSync('bash', ['-euc', command], {
      cwd, encoding: 'utf8', env: { PATH: process.env.PATH, MOBILE_RELIABILITY_TRIAL: '' },
    });
    assert.equal(result.status, 1, result.stderr);
    assert.equal(result.stderr, '');
    return result.stdout;
  };
  assert.match(fail(iosSmoke, 'iOS smoke'), /without a JUnit report/);
  writeFileSync(join(current, 'junit.xml'), '<testsuite><testcase><failure/></testcase></testsuite>');
  writeFileSync(join(current, 'android-emulator-booted'), 'ready');
  for (const [block, name] of [[iosSmoke, 'iOS smoke'], [androidSmoke, 'Android smoke'], [androidJourneys, 'Android journeys']]) {
    assert.match(fail(block, name), /selector or assertion miss/);
  }
});

test('only an explicit hosted iOS smoke comparison can boot before the Release build', () => {
  const input = smoke.split('      hosted_ios_boot:')[1]?.split('  schedule:')[0];
  assert.ok(input?.includes('default: standard'));
  assert.ok(input.includes('- after-build') && input.includes('- before-build'));
  const setup = step(iosSmoke, 'Install Maestro for boot comparison');
  for (const guard of ["github.event_name == 'workflow_dispatch'", "runner.environment == 'github-hosted'",
    "inputs.platform == 'ios'", "inputs.suite == 'smoke'", 'inputs.force_hosted_ios',
    '!inputs.prove_failure', '!inputs.reverse_smoke', "(inputs.hosted_ios_boot == 'after-build' || inputs.hosted_ios_boot == 'before-build')"]) {
    assert.ok(setup.includes(guard), guard);
  }
  const early = step(iosSmoke, 'Boot comparison simulator before build');
  const build = step(iosSmoke, 'Build iOS Simulator Release smoke app');
  const normal = step(iosSmoke, 'Create job iPhone Simulator');
  const install = step(iosSmoke, 'Install Maestro', { after: build });
  const ordered = [setup, early, build, install, normal, step(iosSmoke, 'Run iOS device smoke')];
  const positions = ordered.map(block => iosSmoke.indexOf(block));
  assert.deepEqual(positions, [...positions].sort((a, b) => a - b));
  assert.ok(early.includes("if: steps.comparison-maestro.outcome == 'success' && inputs.hosted_ios_boot == 'before-build'"));
  assert.ok(install.includes("if: steps.comparison-maestro.outcome == 'skipped'"));
  assert.ok(normal.includes("if: steps.early-boot.outcome == 'skipped'"));
  for (const block of [setup, install]) assert.ok(block.includes('run: bash scripts/install-device-maestro.sh'));
  for (const block of [early, normal]) assert.ok(block.includes('run: bash ./scripts/ios-ci-simulator.sh create'));
  const cleanup = step(iosSmoke, 'Delete job iPhone Simulator');
  assert.ok(cleanup.includes('if: always()') && cleanup.includes('ios-ci-simulator.sh cleanup'));
  assert.ok(iosSmoke.includes("steps.early-boot.outcome == 'failure' && 'boot-simulator'"));
  assert.ok(iosSmoke.includes("steps.comparison-maestro.outcome == 'failure' && 'install-maestro'"));
  assert.doesNotMatch(iosJourneys, /hosted_ios_boot|early-boot/);
});

test('each iOS suite uses the runner and class from its own fresh chooser', () => {
  for (const [block, id] of [[iosSmoke, 'choose-ios-runner'], [iosJourneys, 'choose-ios-journeys-runner']]) {
    const probe = job(smoke, id);
    assert.match(probe, /uses: \.\/\.github\/workflows\/choose-ios-runner\.yml/);
    assert.match(probe, /force_hosted: .*github\.event\.inputs\.force_hosted_ios == 'true'/);
    assert.ok(block.includes('needs: ' + id));
    assert.ok(block.includes("needs." + id + ".result == 'success'"));
    assert.ok(block.includes('fromJSON(needs.' + id + '.outputs.runs_on)'));
    assert.ok(block.includes('needs.' + id + '.outputs.runner_class'));
    assert.doesNotMatch(block, /^    runs-on: macos-26$|runs_on_secondary/m);
    assert.match(block, /Delete job DerivedData/);
    assert.match(block, /RUNNER_NAME: \$\{\{ runner\.name \}\}/);
    assert.doesNotMatch(block, /\$\{\{ runner\.name \}\}.*GITHUB_STEP_SUMMARY|GITHUB_STEP_SUMMARY.*\$\{\{ runner\.name \}\}/);
  }
  assert.match(smoke, /force_hosted_ios:/);
});

test('ci.yml reuses the same choose-ios-runner workflow', () => {
  const ciChooser = job(ci, 'mobile-ios-runner');
  const ciIos = job(ci, 'mobile-ios');
  assert.match(ciChooser, /uses: \.\/\.github\/workflows\/choose-ios-runner\.yml/);
  assert.match(ci, /fromJSON\(needs\.mobile-ios-runner\.outputs\.runs_on\)/);
  assert.match(chooser, /scripts\/choose-ios-runner\.sh/);
  assert.match(chooser, /BITWARDEN_IOS_RUNNER_SECRETS/);
  assert.match(chooser, /IOS_RUNNER_ADMIN_TOKEN/);
  assert.match(chooser, /runs_on_secondary/);
  assert.match(ciIos, /scripts\/select-ios-ci-xcode\.sh/);
  assert.match(ciIos, /derivedDataPath "\$DERIVED"/);
  assert.match(ciIos, /Delete job DerivedData/);
  assert.doesNotMatch(ciIos, /^\s+sudo xcode-select/m);
  assert.doesNotMatch(ciIos, /-derivedDataPath build$/m);
});

test('explicit Expo scanner inputs stay on unsigned Simulator jobs', () => {
  for (const block of [job(ci, 'mobile-ios'), iosSmoke, iosJourneys]) {
    const build = block.split('xcodebuild \\\n')[1]?.split('\n\n')[0] ?? '';
    assert.match(build, /-sdk iphonesimulator/);
    assert.match(build, /QZ_EXPO_SWIFT_INPUTS=1/);
    assert.match(build, /CODE_SIGNING_ALLOWED=NO/);
  }
  const publish = readFileSync(new URL('../.github/workflows/publish-ios-testflight.yml', import.meta.url), 'utf8');
  assert.doesNotMatch(publish, /QZ_EXPO_SWIFT_INPUTS/);
});

test('Mac jobs are staggered without losing Android-only, stress or independent failure evidence', () => {
  assert.match(androidSmoke, /needs: \[mobile-ios-smoke, mobile-ios-journeys\]/);
  assert.match(androidSmoke, /if: >-\n +!cancelled\(\) && \(/);
  assert.match(androidSmoke, /suite == 'stress'/);
  assert.doesNotMatch(androidSmoke, /needs\.mobile-ios-.*result/);
  assert.doesNotMatch(androidJourneys, /needs:/);
  assert.match(choose, /schedule == '0 4 \* \* 1-5'/);
  assert.match(choose, /suite == 'proof'/);
  assert.doesNotMatch(choose, /mac_claimed_by_sibling|needs:/);
  const journeys = job(smoke, 'choose-ios-journeys-runner');
  assert.match(journeys, /needs: mobile-ios-smoke/);
  assert.match(journeys, /if: >-\n +!cancelled\(\) && \(/);
  assert.match(iosJourneys, /!cancelled\(\) && needs\.choose-ios-journeys-runner\.result == 'success'/);
  assert.match(journeys, /schedule == '0 16 \* \* 1-5'/);
  assert.match(journeys, /mac_claimed_by_sibling: .*suite == 'release' && github\.event\.inputs\.platform == 'both'/);
  for (const probe of [choose, journeys]) {
    assert.match(probe, /suite == 'both'/);
    assert.match(probe, /platform == 'ios' \|\| github\.event\.inputs\.platform == 'both'/);
    assert.doesNotMatch(probe, /suite == 'stress'/);
  }
});

test('Android Mac isolation stays on the dedicated AVD and port', () => {
  assert.match(androidSmoke, /runs-on: \[self-hosted, macOS, ARM64, queenzone\]/);
  assert.match(androidSmoke, /ANDROID_SMOKE_AVD: QueenZone_CI_Smoke_API_36/);
  assert.match(androidSmoke, /ANDROID_SMOKE_EMULATOR_PORT: "5558"/);
  assert.match(androidRelease, /runs-on: \[self-hosted, macOS, ARM64, queenzone\]/);
  assert.match(androidJourneys, /runs-on: ubuntu-latest/);
});

test('self-hosted Android smoke and P0 jobs set ADB_LIBUSB so cold adb start cannot hang (#2637)', () => {
  assert.match(androidSmoke, /^\s+ADB_LIBUSB: ["']?1["']?$/m);
  assert.match(androidRelease, /^\s+ADB_LIBUSB: ["']?1["']?$/m);
  assert.doesNotMatch(androidJourneys, /ADB_LIBUSB/);
  assert.doesNotMatch(iosSmoke, /ADB_LIBUSB/);
  assert.doesNotMatch(iosJourneys, /ADB_LIBUSB/);
  assert.doesNotMatch(smoke.slice(0, smoke.indexOf('\njobs:')), /ADB_LIBUSB/);
});

test('self-hosted Android jobs skip GitHub dependency caches and bound leftover-daemon cleanup', () => {
  for (const [name, block] of [
    ['mobile-android-smoke', androidSmoke],
    ['mobile-android-release', androidRelease],
  ]) {
    const setupDotnet = block.slice(block.indexOf('- name: Setup .NET'), block.indexOf('- name: Setup Node.js'));
    const setupNode = block.slice(block.indexOf('- name: Setup Node.js'), block.indexOf('- name: Setup Java'));
    assert.match(setupDotnet, /cache: false/, `${name} must disable setup-dotnet cache`);
    assert.match(setupDotnet, /timeout-minutes: 5/, `${name} Setup .NET must have a step timeout`);
    assert.doesNotMatch(setupDotnet, /cache: true/, `${name} must not enable setup-dotnet cache`);
    assert.doesNotMatch(setupNode, /cache: npm/, `${name} must not enable setup-node cache`);
    assert.match(setupNode, /package-manager-cache: false/, `${name} must disable setup-node package-manager cache`);
    assert.match(setupNode, /timeout-minutes: 5/, `${name} Setup Node.js must have a step timeout`);
    const cleanupStart = block.indexOf('- name: Stop leftover build daemons');
    assert.notEqual(cleanupStart, -1, `${name} must stop leftover daemons before post-steps`);
    const cleanup = block.slice(cleanupStart);
    assert.match(cleanup, /if: always\(\)/);
    assert.match(cleanup, /timeout-minutes: 2/);
    assert.match(cleanup, /source scripts\/run-with-timeout\.sh/);
    assert.match(cleanup, /run_with_timeout 30 dotnet build-server shutdown/);
    assert.match(cleanup, /run_with_timeout 30 \.\/gradlew --stop/);
    assert.doesNotMatch(cleanup, /^\s+timeout /m);
    assert.doesNotMatch(cleanup, /adb kill-server/);
  }

  assert.match(androidJourneys, /cache: true/);
  assert.match(androidJourneys, /cache: npm/);
  assert.doesNotMatch(androidJourneys, /Stop leftover build daemons/);
  assert.doesNotMatch(androidJourneys, /package-manager-cache: false/);
});

test('self-hosted iOS smoke and journeys skip GitHub npm, NuGet and CocoaPods caches', () => {
  for (const [name, block] of [
    ['mobile-ios-smoke', iosSmoke],
    ['mobile-ios-journeys', iosJourneys],
  ]) {
    const setupDotnet = step(block, 'Setup .NET');
    const cocoapods = step(block, 'Cache CocoaPods');
    assert.match(setupDotnet, /timeout-minutes: 5/, `${name} Setup .NET must have a step timeout`);
    assert.ok(
      setupDotnet.includes("cache: ${{ runner.environment != 'self-hosted' }}"),
      `${name} must cache NuGet only on hosted runners`,
    );
    assertSplitNodeSetup(block, name);
    assert.match(cocoapods, /if: runner\.environment != 'self-hosted'/, `${name} must skip CocoaPods GitHub cache on the Mac`);
  }

  assert.doesNotMatch(androidJourneys, /if: runner\.environment != 'self-hosted'/);
});

test('ci.yml mobile-ios skips GitHub npm and CocoaPods caches on self-hosted runners', () => {
  const ciIos = job(ci, 'mobile-ios');
  assertSplitNodeSetup(ciIos, 'mobile-ios');
  const cocoapods = step(ciIos, 'Cache CocoaPods');
  assert.match(cocoapods, /if: runner\.environment != 'self-hosted'/, 'ci.yml mobile-ios must skip CocoaPods GitHub cache on the Mac');
});

test('split Node setup assertions fail when cache inputs or if: lines are swapped', () => {
  const swappedInputs = `
      - name: Setup Node.js
        if: runner.environment != 'self-hosted'
        timeout-minutes: 5
        with:
          package-manager-cache: false
      - name: Setup Node.js
        if: runner.environment == 'self-hosted'
        timeout-minutes: 5
        with:
          cache: npm
`;
  const swappedIfs = `
      - name: Setup Node.js
        if: runner.environment == 'self-hosted'
        timeout-minutes: 5
        with:
          cache: npm
      - name: Setup Node.js
        if: runner.environment != 'self-hosted'
        timeout-minutes: 5
        with:
          package-manager-cache: false
`;
  assert.throws(() => assertSplitNodeSetup(swappedInputs, 'swapped-inputs'));
  assert.throws(() => assertSplitNodeSetup(swappedIfs, 'swapped-ifs'));
});

test('both iOS jobs are self-hosted safe for Xcode, simulators, and caches', () => {
  for (const block of [iosSmoke, iosJourneys]) {
    assert.match(block, /scripts\/select-ios-ci-xcode\.sh/);
    assert.match(block, /scripts\/ios-ci-simulator\.sh create/);
    assert.match(block, /scripts\/ios-ci-simulator\.sh cleanup/);
    assert.match(block, /Configure self-hosted tool paths/);
    assert.match(block, /Verify self-hosted CocoaPods/);
    assert.match(block, /derivedDataPath/);
    assert.match(block, /CODE_SIGNING_ALLOWED=NO/);
    assert.doesNotMatch(block, /sudo xcode-select/);
    assert.doesNotMatch(block, /simctl erase all/);
    assert.doesNotMatch(block, /simctl shutdown all/);
    assert.doesNotMatch(block, /simctl delete all/);
    assert.doesNotMatch(block, /adb /);
  }
});

test('device smoke iOS jobs stay non-required soak jobs', () => {
  assert.match(smoke, /Not a required PR check/);
  assert.doesNotMatch(smoke, /required-on-main/);
});

function jobs(source) {
  const block = source.slice(source.indexOf('\njobs:'));
  return [...block.matchAll(/^  ([a-z0-9-]+):/gm)].map((match) => [match[1], job(source, match[1])]);
}

test('jobs that run contract smoke scripts with --no-build also build QueenZone.TestHost', () => {
  const files = [
    ['ci.yml', ci],
    ['mobile-device-smoke.yml', smoke],
  ];
  const hits = [];
  for (const [file, source] of files) {
    for (const [name, body] of jobs(source)) {
      const runsSmoke = /run-mobile-device-smoke\.sh/.test(body);
      const runsContracts = /run-mobile-api-contracts\.sh/.test(body);
      if ((runsSmoke || runsContracts) && /--no-build/.test(body)) {
        hits.push(`${file}:${name}`);
        assert.match(
          body,
          /tests\/QueenZone\.TestHost\/QueenZone\.TestHost\.csproj/,
          `${file} job ${name} runs a contract script with --no-build but does not build QueenZone.TestHost.csproj in the same job`,
        );
      }
    }
  }
  assert.ok(hits.includes('ci.yml:mobile-api-contracts'), hits.join(', '));
  assert.ok(hits.includes('mobile-device-smoke.yml:mobile-ios-smoke'), hits.join(', '));
  assert.ok(hits.includes('mobile-device-smoke.yml:mobile-android-journeys'), hits.join(', '));
  assert.ok(hits.includes('mobile-device-smoke.yml:mobile-ios-journeys'), hits.join(', '));
});

test('iOS smoke retries driver-startup infra failures once and does not retry selector misses', () => {
  const classify = iosSmoke.slice(
    iosSmoke.indexOf('- name: Classify iOS smoke infra retry'),
    iosSmoke.indexOf('- name: Recreate job iPhone Simulator for infra retry'),
  );
  const recreate = iosSmoke.slice(
    iosSmoke.indexOf('- name: Recreate job iPhone Simulator for infra retry'),
    iosSmoke.indexOf('- name: Retry iOS device smoke after infra failure'),
  );
  const retry = iosSmoke.slice(
    iosSmoke.indexOf('- name: Retry iOS device smoke after infra failure'),
    iosSmoke.indexOf('- name: Delete job iPhone Simulator'),
  );
  const fail = iosSmoke.slice(
    iosSmoke.indexOf('- name: Fail iOS smoke after unrecovered failure'),
  );
  assert.match(classify, /ios-driver-failure/);
  assert.match(classify, /contract-host-start-failure/);
  assert.match(classify, /infra: First iOS smoke attempt failed because the Maestro XCTest driver did not start/);
  assert.match(classify, /infra: First iOS smoke attempt failed to start the Testing contract host. Not retrying./);
  assert.ok(classify.indexOf('[ -f "$HOST" ]') < classify.indexOf('[ -f "$MARKER" ]'));
  assert.ok(classify.indexOf('ios-driver-failure') < classify.indexOf('attempt was a selector or assertion miss'));
  assert.match(iosSmoke, /Retry iOS device smoke after infra failure/);
  assert.equal((iosSmoke.match(/Retry iOS device smoke after infra failure/g) ?? []).length, 1);
  assert.match(iosSmoke, /MAESTRO_DRIVER_STARTUP_TIMEOUT: "240000"/);
  assert.match(iosJourneys, /MAESTRO_DRIVER_STARTUP_TIMEOUT: "240000"/);
  assert.match(recreate, /ios-ci-simulator\.sh cleanup/);
  assert.match(recreate, /ios-ci-simulator\.sh create/);
  assert.match(recreate, /IOS_CI_SIM_NAME_SUFFIX: "-retry"/);
  assert.doesNotMatch(retry, /ios-ci-simulator\.sh/);
  assert.doesNotMatch(retry, /IOS_CI_SIM_NAME_SUFFIX/);
  assert.ok(
    iosSmoke.indexOf('- name: Recreate job iPhone Simulator for infra retry') <
      iosSmoke.indexOf('- name: Retry iOS device smoke after infra failure'),
  );
  assert.match(iosSmoke, /continue-on-error: true/);
  assert.match(fail, /Maestro XCTest driver did not start in time/);
  assert.match(fail, /Testing contract host did not start/);
  const host = fail.indexOf('contract-host-start-failure');
  const marker = fail.indexOf('ios-driver-failure');
  const selector = fail.indexOf('::error::iOS smoke failed on a selector or assertion miss.');
  assert.ok(host !== -1 && marker !== -1 && selector !== -1);
  assert.ok(host < marker && marker < selector);
});

test('Android classifiers emit exactly one retry decision and terminal failures override transport', t => {
  const root = mkdtempSync(join(tmpdir(), 'qz-retry-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  for (const [block, name] of [[androidSmoke, 'Classify Android smoke infra retry'],
    [androidJourneys, 'Classify Android journeys transport death']]) {
    const command = step(block, name).split('run: |')[1];
    const classify = (markers, expected) => {
      const cwd = mkdtempSync(join(root, 'case-'));
      const current = join(cwd, 'src/QueenZone.Mobile/maestro-results');
      mkdirSync(current, { recursive: true });
      for (const marker of markers) writeFileSync(join(current, marker), 'fixture');
      const output = join(cwd, 'outputs');
      const result = spawnSync('bash', ['-euc', command], {
        cwd, encoding: 'utf8', env: { PATH: process.env.PATH, GITHUB_OUTPUT: output },
      });
      assert.equal(result.status, 0, result.stderr);
      assert.equal(readFileSync(output, 'utf8'), `retry=${expected}\n`, name + ' ' + markers.join(','));
    };
    const booted = 'android-emulator-booted';
    const transport = 'android-transport-death';
    classify([booted], false);
    classify([booted, transport], true);
    classify([transport], block === androidSmoke);
    for (const marker of ['android-app-crash', 'android-apk-install-failure', 'android-route-unavailable',
      'contract-host-start-failure']) classify([booted, transport, marker], false);
    for (const marker of ['android-boot-failure', 'android-install-failure']) {
      classify([marker], block === androidSmoke);
    }
  }
});

test('Android smoke retries image/AVD/boot infra failures once and does not retry selector misses', () => {
  const classify = androidSmoke.slice(
    androidSmoke.indexOf('- name: Classify Android smoke infra retry'),
    androidSmoke.indexOf('- name: Retry Android device smoke after infra failure'),
  );
  const fail = androidSmoke.slice(
    androidSmoke.indexOf('- name: Fail Android smoke after unrecovered failure'),
  );
  assert.match(classify, /android-boot-failure/);
  assert.match(classify, /android-install-failure/);
  assert.match(classify, /android-transport-death/);
  assert.match(classify, /android-route-unavailable/);
  assert.match(fail, /android-route-unavailable.*\n.*No HTTP request was sent/);
  assert.match(classify, /contract-host-start-failure/);
  assert.match(classify, /infra: First Android smoke attempt failed on emulator image install, AVD creation, or boot/);
  assert.match(classify, /infra: First Android smoke attempt failed to start the Testing contract host. Not retrying./);
  assert.ok(classify.indexOf('contract-host-start-failure') < classify.indexOf('attempt was a selector or assertion miss'));
  assert.ok(classify.indexOf('android-boot-failure') < classify.indexOf('attempt was a selector or assertion miss'));
  assert.match(androidSmoke, /Retry Android device smoke after infra failure/);
  assert.equal((androidSmoke.match(/Retry Android device smoke after infra failure/g) ?? []).length, 1);
  assert.match(fail, /emulator boot or AVD creation failure/);
  assert.match(fail, /system image install failure/);
  assert.match(fail, /Testing contract host did not start/);
  const install = fail.indexOf('android-install-failure');
  const boot = fail.indexOf('android-boot-failure');
  const host = fail.indexOf('contract-host-start-failure');
  const selector = fail.indexOf('::error::Android smoke failed on a selector or assertion miss.');
  assert.ok(install !== -1 && boot !== -1 && host !== -1 && selector !== -1);
  assert.ok(install < selector && boot < selector && host < selector);
});

test('Android journeys classify contract-host start failure before selector miss and do not retry it', () => {
  const classify = androidJourneys.slice(
    androidJourneys.indexOf('- name: Classify Android journeys transport death'),
    androidJourneys.indexOf('- name: Retry Android device journeys'),
  );
  const fail = androidJourneys.slice(
    androidJourneys.indexOf('- name: Fail Android journeys after unrecovered failure'),
  );
  assert.match(classify, /android-route-unavailable/);
  assert.match(fail, /android-route-unavailable.*\n.*No HTTP request was sent/);
  assert.match(classify, /contract-host-start-failure/);
  assert.match(classify, /infra: First Android journeys attempt failed to start the Testing contract host. Not retrying./);
  assert.ok(classify.indexOf('contract-host-start-failure') < classify.indexOf('attempt was a selector or assertion miss'));
  const host = fail.indexOf('contract-host-start-failure');
  const selector = fail.indexOf('::error::Android journeys failed on a selector or assertion miss.');
  assert.ok(host !== -1 && selector !== -1);
  assert.ok(host < selector);
});

test('manual device runs share one bounded admission group without cancelling active work', () => {
  const block = smoke.slice(smoke.indexOf('\nconcurrency:'), smoke.indexOf('\nenv:'));
  const group = block.split('\n').find((line) => line.trim().startsWith('group:'));
  assert.ok(group);
  assert.match(group, /github.event_name == 'workflow_dispatch' && 'manual' \|\| github.event.schedule/);
  assert.doesNotMatch(group, /github.ref|inputs|run_id/);
  assert.match(block, /cancel-in-progress: \$\{\{ github.event_name == 'schedule' \}\}/);
});
