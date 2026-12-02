import assert from 'node:assert/strict';
import { test } from 'node:test';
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
