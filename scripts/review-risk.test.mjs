import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { classifyReviewRisk, markdown } from './review-risk.mjs';

test('consequential paths flag concrete review reasons, including deleted files supplied by git', () => {
  const cases = [
    ['src/QueenZone.Web/Services/PrivateMessageService.cs', 'security'],
    ['src/QueenZone.Web/Infrastructure/MemberAuthentication.cs', 'security'],
    ['src/QueenZone.Data/Entities/Member.cs', 'data'],
    ['src/QueenZone.Data/Migrations/DropColumn.cs', 'data'],
    ['scripts/backfill.sql', 'data'],
    ['src/QueenZone.Web/Api/Content/ContentApiEndpoints.cs', 'api'],
    ['config/supported-mobile-clients.json', 'api'],
    ['src/QueenZone.Mobile/package-lock.json', 'native'],
    ['src/QueenZone.Mobile/app.config.ts', 'native'],
    ['src/QueenZone.Mobile/modules/wallpaper/android/Module.kt', 'native'],
    ['.github/workflows/deploy.yml', 'delivery'],
    ['src/QueenZone.Mobile/eslint.config.js', 'delivery'],
    ['scripts/review-risk.mjs', 'delivery'],
  ];
  for (const [file, id] of cases) assert.ok(classifyReviewRisk([file]).some(risk => risk.id === id), file);
});
test('agent entry points and the PR template keep the failure triage instructions discoverable', () => {
  const read = file => readFileSync(new URL('../' + file, import.meta.url), 'utf8');
  assert.match(read('docs/architecture/testing-policy.md'), /^## Failure triage\r?$/m);
  assert.match(read('AGENTS.md'), /^## When a check fails\r?$/m);
  for (const file of ['AGENTS.md', 'docs/agent-handoff-cheatsheet.md', '.github/pull_request_template.md']) {
    assert.ok(read(file).includes('testing-policy.md#failure-triage'), file);
  }
  for (const file of ['CLAUDE.md', '.cursor/rules/pr-coverage-gate.mdc', '.github/copilot-instructions.md']) {
    assert.ok(read(file).includes('AGENTS.md#when-a-check-fails'), file);
  }
});

test('CI points test and smoke changes to first-failure triage', () => {
  for (const file of ['tests/QueenZone.Web.Tests/Example.cs', 'src/QueenZone.Mobile/src/App.test.tsx',
    'src/QueenZone.Mobile/maestro/flows/04-news-story.yaml', '.github/workflows/expo-weekly-update.yml',
    'scripts/run-mobile-device-smoke.sh']) {
    assert.match(markdown(classifyReviewRisk([file])), /testing-policy\.md#failure-triage/, file);
  }
});

test('multiple risks are retained and duplicate filenames are not repeated', () => {
  const file = 'src/QueenZone.Web/Api/Me/MessageEndpoints.cs';
  assert.deepEqual(classifyReviewRisk([file, file]).map(r => [r.id, r.files]), [['security', [file]], ['api', [file]]]);
});
test('empty input requires attention and ordinary UI is never labelled safe to merge', () => {
  assert.equal(classifyReviewRisk([])[0].id, 'unknown');
  const risks = classifyReviewRisk(['src/QueenZone.Mobile/src/screens/archive/AlbumScreen.tsx']);
  assert.deepEqual(risks, []);
  assert.match(markdown(risks), /not approval or an auto-merge decision/);
});
