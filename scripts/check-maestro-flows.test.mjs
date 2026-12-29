import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import {
  checkFlowText,
  collectViolations,
  MAESTRO_DIR,
  firstCommand,
  parseKeyLine,
  ownsStartState,
  suiteFlows,
} from './check-maestro-flows.mjs';

const flow = body => `appId: org.queenzone.mobile\n---\n${body}`;
const rules = findings => findings.map(f => f.rule);

test('suite flow must own its start state', () => {
  assert.equal(ownsStartState(flow('- launchApp:\n    clearState: true\n')), true);
  assert.equal(ownsStartState(flow('- launchApp\n')), true);
  assert.equal(ownsStartState(flow('- openLink: ${URL}\n')), true);
  assert.equal(ownsStartState(flow('- runFlow: common/home-top.yaml\n')), false);
  assert.equal(ownsStartState(flow('- runFlow: common/launch-home.yaml\n')), true);
  assert.equal(ownsStartState(flow('- runFlow: open-fake.yaml\n')), false);
  assert.equal(ownsStartState(flow('- runFlow: open-smoke-auth.yaml\n')), true);
  // Comments before the first command do not count as the first command.
  assert.equal(ownsStartState(flow('# relies on nothing\n- launchApp\n')), true);
  assert.equal(ownsStartState(flow('- tapOn:\n    id: tab-home\n')), false);
  assert.equal(ownsStartState(flow('- runFlow: flows/other.yaml\n')), false);
  assert.deepEqual(firstCommand(flow('- tapOn:\n    id: x\n')), { name: 'tapOn', value: '' });
});

test('start-state and no-optional apply only to suite flows', () => {
  const body = flow('- tapOn:\n    id: tab-home\n- extendedWaitUntil:\n    visible:\n      id: x\n    timeout: 5000\n    optional: true\n');
  assert.deepEqual(rules(checkFlowText(body)), []);
  assert.deepEqual(rules(checkFlowText(body, { suiteFlow: true })).sort(), ['no-optional', 'start-state']);
});

test('every extendedWaitUntil needs a timeout of at most 60s', () => {
  const missing = flow('- extendedWaitUntil:\n    visible:\n      id: x\n');
  const nestedOnly = flow('- extendedWaitUntil:\n    visible:\n      id: x\n      timeout: 5000\n');
  const tooLong = flow('- extendedWaitUntil:\n    visible:\n      id: x\n    timeout: 120000\n');
  const ok = flow('- runFlow:\n    commands:\n      - extendedWaitUntil:\n          visible:\n            id: x\n          timeout: 60000\n');
  assert.deepEqual(rules(checkFlowText(missing)), ['bounded-wait']);
  assert.deepEqual(rules(checkFlowText(nestedOnly)), ['bounded-wait']);
  assert.deepEqual(rules(checkFlowText(tooLong)), ['bounded-wait']);
  assert.deepEqual(rules(checkFlowText(ok)), []);
});

test('retry needs maxRetries <= 1 and a justifying comment', () => {
  const justified = flow('# Loopback starvation: retry the read-only Try again only.\n- retry:\n    maxRetries: 1\n    commands:\n      - tapOn: x\n');
  const silent = flow('- tapOn: y\n- retry:\n    maxRetries: 1\n    commands:\n      - tapOn: x\n');
  const greedy = flow('# reason\n- retry:\n    maxRetries: 3\n    commands:\n      - tapOn: x\n');
  const defaulted = flow('# reason\n- retry:\n    commands:\n      - tapOn: x\n');
  assert.deepEqual(rules(checkFlowText(justified)), []);
  assert.deepEqual(rules(checkFlowText(silent)), ['retry-justified']);
  assert.deepEqual(rules(checkFlowText(greedy)), ['retry-justified']);
  assert.deepEqual(rules(checkFlowText(defaulted)), ['retry-justified']);
});

test('nested assertions fail independently of existing retry-count exceptions', () => {
  const prefix = '# Transport recovery\n- retry: # only once\n    maxRetries: 1\n    commands:\n';
  for (const assertion of ['assertVisible: x', 'assertNotVisible: y', 'assertTrue: false']) {
    const body = flow(prefix + '      - runFlow:\n          commands:\n            - ' + assertion + '\n');
    const findings = checkFlowText(body);
    assert.deepEqual(rules(findings), ['no-retried-assertion']);
    assert.equal(findings[0].line, 9);
  }
  assert.deepEqual(checkFlowText(flow(prefix + '      - tapOn: Retry\n- assertVisible: ready\n')), []);
});

test('compact commands and file references cannot hide assertions inside retries', () => {
  for (const block of [
    '- retry: { maxRetries: 1, commands: [{ assertVisible: x }] }',
    '- retry:\n    maxRetries: 1\n    commands: [{ assertTrue: false }]',
    '- retry:\n    maxRetries: 1\n    commands:\n      - runFlow: check.yaml',
    '- retry:\n    maxRetries: 1\n    commands:\n      - runFlow:\n          file: check.yaml',
  ]) {
    assert.ok(rules(checkFlowText(flow('# driver recovery\n' + block))).includes('retry-block'));
  }
});

test('suite parsing reads runFlow entries', () => {
  assert.deepEqual(
    suiteFlows('appId: a\n---\n# note\n- runFlow: flows/01-launch.yaml\n- runFlow: flows/02-tabs.yaml\n'),
    ['flows/01-launch.yaml', 'flows/02-tabs.yaml'],
  );
});

test('the live suites have no exceptions, including flows run without a predecessor', () => {
  assert.deepEqual(collectViolations(MAESTRO_DIR).map(v => v.key), []);
});

test('shared entry helpers actually relaunch and wait for the expected identity', () => {
  const read = name => readFileSync(path.join(MAESTRO_DIR, 'flows', name + '.yaml'), 'utf8');
  const home = read('common/launch-home');
  assert.equal(firstCommand(home).name, 'launchApp');
  assert.match(home, /- launchApp\s+- extendedWaitUntil:\s+visible:\s+id: home-screen/);
  assert.match(read('open-smoke-auth'), /- stopApp[\s\S]*arm-session\.js[\s\S]*- launchApp\s+- extendedWaitUntil:\s+visible:\s+id: home-messages/);
  assert.equal(firstCommand(read('11-news-discussion')).value, 'open-smoke-auth.yaml');
  assert.match(read('03-home-detail'), /scrollUntilVisible:\s+element:\s+id: home-hero[\s\S]*tapOn:\s+id: home-hero/);
});

test('collectViolations treats only gating-suite flows as suite flows', () => {
  const dir = mkdtempSync(path.join(tmpdir(), 'maestro-lint-'));
  try {
    mkdirSync(path.join(dir, 'flows'));
    writeFileSync(path.join(dir, 'smoke.yaml'), 'appId: a\n---\n- runFlow: flows/a.yaml\n');
    writeFileSync(path.join(dir, 'store-screenshots-public.yaml'), 'appId: a\n---\n- runFlow: flows/b.yaml\n');
    writeFileSync(path.join(dir, 'flows', 'a.yaml'), flow('- tapOn: x\n'));
    writeFileSync(path.join(dir, 'flows', 'b.yaml'), flow('- tapOn: x\n'));
    assert.deepEqual(collectViolations(dir).map(v => v.key), ['start-state:flows/a.yaml']);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('line parser handles items, bare commands, values and non-keys', () => {
  assert.deepEqual(parseKeyLine('- launchApp'), { item: true, key: 'launchApp', value: '' });
  assert.deepEqual(parseKeyLine('- runFlow: common/home-top.yaml'), { item: true, key: 'runFlow', value: 'common/home-top.yaml' });
  assert.deepEqual(parseKeyLine('          optional: true'), { item: false, key: 'optional', value: 'true' });
  assert.deepEqual(parseKeyLine("      text: '^Open$'"), { item: false, key: 'text', value: "'^Open$'" });
  assert.equal(parseKeyLine('# comment'), null);
  assert.equal(parseKeyLine('   '), null);
  assert.equal(parseKeyLine('- tapOn: Appearance'.replace('tapOn', 'tap On')), null);
});
