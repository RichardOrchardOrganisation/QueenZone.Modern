import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { diagnose } from './diagnose-mobile-transition.mjs';

const tap = { command: { tapOnElement: { selector: { idRegex: 'news-story-1003' } } }, metadata: { status: 'COMPLETED' } };
const failed = {
  command: { assertConditionCommand: { condition: { visible: { idRegex: 'news-story-screen' } } } },
  metadata: { status: 'FAILED', artifacts: [{ type: 'SCREEN_HIERARCHY', path: 'screen-hierarchy/step-079-assert.json' }] },
};
const tree = text => ({ children: [{ attributes: { 'resource-id': 'news-screen', text, other: 'sensitive' } }] });

test('a completed action leaving its source visible differs from loading, timeout and missing controls', () => {
  for (const [text, symptom] of [['sensitive', 'source-still-visible'], ['Loading article…', 'article-loading'],
    ['Unable to load', 'error-visible'],
    ['QueenZone is taking too long to respond. Check your connection and try again.', 'timeout-visible']]) {
    const result = diagnose([tap, failed], () => tree(text));
    assert.equal(result.symptom, symptom);
    assert.doesNotMatch(JSON.stringify(result), /sensitive/);
  }
  assert.equal(diagnose([failed], () => tree('')).symptom, 'missing-element');
  assert.equal(diagnose([tap], () => tree('')), null);
});

test('a completed news result tap identifies Search without copying the query or unrelated IDs', () => {
  const searchTap = structuredClone(tap);
  searchTap.command.tapOnElement.selector.idRegex = 'search-result-news-1003';
  const hierarchy = (...ids) => ({ children: ids.map(id => ({
    attributes: { 'resource-id': id, text: 'private search text' },
  })) });
  const search = hierarchy('search-screen', 'search-result-news-1003', 'search-result-news-9876');
  assert.deepEqual(diagnose([searchTap, failed], () => search), {
    expected: 'news-story-screen', lastTap: 'search-result-news-1003',
    visible: ['search-screen'], symptom: 'source-still-visible',
  });
  const mixed = hierarchy('news-story-screen', 'search-screen');
  assert.equal(diagnose([searchTap, failed], () => mixed).symptom, 'missing-element');
  assert.equal(diagnose([tap, failed], () => search).symptom, 'missing-element');
  searchTap.command.tapOnElement.selector.idRegex = 'search-result-news-9876';
  const other = diagnose([searchTap, failed], () => search);
  assert.equal(other.lastTap, null);
  assert.equal(other.symptom, 'missing-element');
  assert.doesNotMatch(JSON.stringify(other), /9876|private/);
});

test('never follows a path outside the failure hierarchy or reports an arbitrary selector', () => {
  const attempt = structuredClone(failed);
  attempt.metadata.artifacts[0].path = '../fixture.json';
  assert.equal(diagnose([attempt], () => assert.fail('unexpected read')), null);
  attempt.metadata.artifacts[0].path = 'screen-hierarchy/step-1.json';
  attempt.command.assertConditionCommand.condition.visible.idRegex = 'sensitive';
  assert.equal(diagnose([attempt], () => tree('')).expected, 'other');
});

const messagesMissing = structuredClone(failed);
messagesMissing.command.assertConditionCommand.condition.visible.idRegex = 'home-messages';
const forum = { children: ['forum-screen', 'home-profile', 'sensitive'].map(id => ({
  attributes: { 'resource-id': id, text: 'sensitive' },
})) };
const link = { command: { openLinkCommand: { link: 'sensitive' } }, metadata: { status: 'COMPLETED' } };

test('a link or relaunch clears stale taps and reports only observed masthead controls', () => {
  const launch = { command: { launchAppCommand: { args: 'sensitive' } }, metadata: { status: 'COMPLETED' } };
  const expected = {
    expected: 'home-messages', lastTap: null, visible: ['forum-screen'], symptom: 'missing-element',
    lastLaunch: 'open-link', masthead: ['home-profile'],
  };
  assert.deepEqual(diagnose([tap, link, messagesMissing], () => forum), expected);
  const result = diagnose([tap, link, launch, messagesMissing], () => forum);
  assert.deepEqual(result, { ...expected, lastLaunch: 'launch' });
  assert.equal(diagnose([tap, launch, failed], () => tree('')).symptom, 'missing-element');
  assert.equal(diagnose([launch, tap, failed], () => tree('')).symptom, 'source-still-visible');
  const hierarchy = { children: [...forum.children, { attributes: { 'resource-id': 'home-messages' } }] };
  const contradictory = diagnose([messagesMissing], () => hierarchy);
  assert.deepEqual(contradictory.masthead, ['home-profile', 'home-messages']);
  assert.equal(contradictory.symptom, 'target-in-hierarchy');
  assert.equal(contradictory.lastLaunch, null);
});

test('a linked checkout writes the same redacted transition artifact', t => {
  const dir = mkdtempSync(join(tmpdir(), 'qz-transition-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const alias = join(dir, 'linked scripts');
  symlinkSync(import.meta.dirname, alias, 'junction');
  const debug = join(dir, 'debug', 'Smoke');
  mkdirSync(join(debug, 'screen-hierarchy'), { recursive: true });
  writeFileSync(join(debug, 'commands.json'), JSON.stringify([link, messagesMissing]));
  writeFileSync(join(debug, failed.metadata.artifacts[0].path), JSON.stringify(forum));
  const run = spawnSync(process.execPath, [join(alias, 'diagnose-mobile-transition.mjs'), dir], { encoding: 'utf8' });
  assert.equal(run.status, 0, run.stderr);
  assert.match(run.stdout, /transition_evidence=/);
  const report = readFileSync(join(dir, 'transition-evidence.json'), 'utf8');
  assert.doesNotMatch(report + run.stdout, /sensitive|screen-hierarchy/);
  assert.deepEqual(JSON.parse(report), [diagnose([link, messagesMissing], () => forum)]);
});
