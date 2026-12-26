import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./select-ios-ci-xcode.sh', import.meta.url));
const source = readFileSync(script, 'utf8');

function setup() {
  const tmp = mkdtempSync(path.join(tmpdir(), 'qz-xcode-'));
  const apps = path.join(tmp, 'Applications');
  const bin = path.join(tmp, 'bin');
  mkdirSync(path.join(apps, 'Xcode.app', 'Contents', 'Developer'), { recursive: true });
  mkdirSync(path.join(apps, 'Xcode_26.4.app', 'Contents', 'Developer'), { recursive: true });
  mkdirSync(bin);
  writeFileSync(path.join(bin, 'xcode-select'), '#!/usr/bin/env bash\necho /old/Developer\n');
  writeFileSync(path.join(bin, 'xcodebuild'), '#!/usr/bin/env bash\necho Xcode 26.4\n');
  writeFileSync(
    path.join(bin, 'sudo'),
    '#!/usr/bin/env bash\necho "$*" >> "$FAKE_STATE/sudo-args"\n',
  );
  chmodSync(path.join(bin, 'xcode-select'), 0o755);
  chmodSync(path.join(bin, 'xcodebuild'), 0o755);
  chmodSync(path.join(bin, 'sudo'), 0o755);
  return { tmp, apps, bin, cleanup: () => rmSync(tmp, { recursive: true, force: true }) };
}

function runSelect({ runnerEnvironment, apps, bin, tmp, extraEnv = {} }) {
  const envFile = path.join(tmp, 'github-env');
  writeFileSync(envFile, '');
  const result = spawnSync('bash', [script], {
    encoding: 'utf8',
    env: {
      PATH: `${bin}:${process.env.PATH}`,
      GITHUB_ENV: envFile,
      IOS_CI_XCODE_APPS_DIR: apps,
      IOS_CI_XCODE_SELECT: path.join(bin, 'xcode-select'),
      IOS_CI_XCODEBUILD: path.join(bin, 'xcodebuild'),
      IOS_CI_SUDO: path.join(bin, 'sudo'),
      RUNNER_ENVIRONMENT: runnerEnvironment,
      FAKE_STATE: tmp,
      ...extraEnv,
    },
  });
  return { result, envFile };
}

test('script never issues a global sudo xcode-select without a hosted guard', () => {
  assert.match(source, /runner_environment/);
  assert.match(source, /self-hosted/);
  assert.match(source, /DEVELOPER_DIR/);
});

test('self-hosted jobs set DEVELOPER_DIR and do not sudo xcode-select', () => {
  const s = setup();
  try {
    const { result, envFile } = runSelect({
      runnerEnvironment: 'self-hosted',
      apps: s.apps,
      bin: s.bin,
      tmp: s.tmp,
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(readFileSync(envFile, 'utf8'), /DEVELOPER_DIR=.*Xcode_26\.4\.app\/Contents\/Developer/);
    assert.equal(existsSync(path.join(s.tmp, 'sudo-args')), false);
    assert.match(result.stdout, /leaving it unchanged/);
  } finally {
    s.cleanup();
  }
});

test('hosted jobs may sudo xcode-select after setting DEVELOPER_DIR', () => {
  const s = setup();
  try {
    const { result, envFile } = runSelect({
      runnerEnvironment: 'github-hosted',
      apps: s.apps,
      bin: s.bin,
      tmp: s.tmp,
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(readFileSync(envFile, 'utf8'), /DEVELOPER_DIR=.*Xcode_26\.4\.app/);
    assert.match(readFileSync(path.join(s.tmp, 'sudo-args'), 'utf8'), /xcode-select -s /);
  } finally {
    s.cleanup();
  }
});

test('IOS_CI_XCODE_MIN rejects a compiler below the floor', () => {
  const s = setup();
  try {
    writeFileSync(path.join(s.bin, 'xcodebuild'), '#!/usr/bin/env bash\necho Xcode 16.3\n');
    chmodSync(path.join(s.bin, 'xcodebuild'), 0o755);
    const { result } = runSelect({
      runnerEnvironment: 'self-hosted',
      apps: s.apps,
      bin: s.bin,
      tmp: s.tmp,
      extraEnv: { IOS_CI_XCODE_MIN: '16.4' },
    });
    assert.equal(result.status, 1, result.stderr + result.stdout);
    assert.match(result.stderr, /below 16\.4/);
    assert.doesNotMatch(result.stdout, /::error::/);
  } finally {
    s.cleanup();
  }
});

test('IOS_CI_XCODE_MIN accepts a compiler at the floor', () => {
  const s = setup();
  try {
    writeFileSync(path.join(s.bin, 'xcodebuild'), '#!/usr/bin/env bash\necho Xcode 16.4\n');
    chmodSync(path.join(s.bin, 'xcodebuild'), 0o755);
    const { result } = runSelect({
      runnerEnvironment: 'self-hosted',
      apps: s.apps,
      bin: s.bin,
      tmp: s.tmp,
      extraEnv: { IOS_CI_XCODE_MIN: '16.4' },
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(result.stdout, /meets the floor 16\.4/);
  } finally {
    s.cleanup();
  }
});

test('falls back to Xcode.app when no versioned app exists', () => {
  const s = setup();
  try {
    rmSync(path.join(s.apps, 'Xcode_26.4.app'), { recursive: true, force: true });
    const { result, envFile } = runSelect({
      runnerEnvironment: 'self-hosted',
      apps: s.apps,
      bin: s.bin,
      tmp: s.tmp,
    });
    assert.equal(result.status, 0, result.stderr + result.stdout);
    assert.match(readFileSync(envFile, 'utf8'), /Xcode\.app\/Contents\/Developer/);
  } finally {
    s.cleanup();
  }
});

test('device jobs check the exact Xcode build without switching global defaults', t => {
  const s = setup();
  t.after(s.cleanup);
  const env = { ...process.env, RUNNER_ENVIRONMENT: 'self-hosted', IOS_CI_XCODE_APPS_DIR: s.apps,
    IOS_CI_XCODEBUILD: path.join(s.bin, 'xcodebuild'), IOS_CI_SUDO: path.join(s.bin, 'sudo'),
    FAKE_STATE: s.tmp, GITHUB_ENV: path.join(s.tmp, 'env'), GITHUB_STEP_SUMMARY: path.join(s.tmp, 'summary') };
  const select = () => spawnSync('bash', [script, '--device'], { encoding: 'utf8', env });
  assert.match(select().stderr, /Expected Xcode 27.2/);
  assert.equal(existsSync(env.GITHUB_ENV), false);
  writeFileSync(env.IOS_CI_XCODEBUILD, '#!/bin/sh\necho Xcode 27.2\necho Build version 27B52\n');
  assert.equal(select().status, 0);
  assert.match(readFileSync(env.GITHUB_ENV, 'utf8'), /IOS_CI_REQUIRED_RUNTIME=26.5/);
  env.RUNNER_ENVIRONMENT = 'github-hosted';
  assert.match(select().stderr, /Xcode_26.6.0.app is absent/);
  assert.equal(existsSync(path.join(s.tmp, 'sudo-args')), false);
});
