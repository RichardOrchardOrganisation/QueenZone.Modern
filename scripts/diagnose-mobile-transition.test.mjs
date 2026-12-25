import { test } from 'node:test';
import assert from 'node:assert/strict';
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

test('never follows a path outside the failure hierarchy or reports an arbitrary selector', () => {
  const attempt = structuredClone(failed);
  attempt.metadata.artifacts[0].path = '../fixture.json';
  assert.equal(diagnose([attempt], () => assert.fail('unexpected read')), null);
  attempt.metadata.artifacts[0].path = 'screen-hierarchy/step-1.json';
  attempt.command.assertConditionCommand.condition.visible.idRegex = 'sensitive';
  assert.equal(diagnose([attempt], () => tree('')).expected, 'other');
});
