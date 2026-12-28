import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildIssue } from './templates.mjs';
import { loadFilerFiles, repoRootFrom } from './config.mjs';
import { collect as collectCi, groupFailedRuns } from './sources/ci.mjs';
import { collect as collectReview, DEFAULT_INGEST_FINDINGS, ingestedCandidates } from './sources/review.mjs';
import { collect as collectSonar, groupSonarIssues } from './sources/sonar.mjs';
import { collect as collectSuppressions, isGeneratedSuppressionFile, parseSuppressionDiff } from './sources/suppressions.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const { config } = loadFilerFiles(repoRootFrom());

function loadFixture(name) {
  return JSON.parse(readFileSync(path.join(here, 'fixtures', name), 'utf8'));
}

test('review source groups tags by rule and reports malformed tags', async () => {
  const fixture = loadFixture('review-comments.json');
  const malformed = [];
  const candidates = await collectReview({
    config,
    findingRules: [],
    malformed,
    pulls: fixture.pulls,
    issueComments: fixture.issueComments,
    reviewComments: fixture.reviewComments,
    reviews: fixture.reviews,
    since: new Date('2026-09-01T00:00:00Z'),
    lookbackDays: 7,
  });
  const timeout = candidates.find((item) => item.rule === 'csharp.regex-timeout');
  assert.ok(timeout);
  assert.equal(timeout.count, 2);
  assert.equal(timeout.source, 'review');
  assert.equal(timeout.level, 'L2');
  assert.ok(timeout.keys.includes('review:csharp.regex-timeout'));
  assert.ok(timeout.evidence.some((item) => String(item.text).includes('NewsSlugService.cs:42')));
  assert.ok(malformed.some((item) => item.fields.rule === 'not-a-rule'));
  const docs = candidates.find((item) => item.rule === 'docs.agents-md-drift');
  assert.equal(docs.count, 1);
});

test('lookback 60 does not ingest scripts/issue-filer findings without the flag', async () => {
  const candidates = await collectReview({
    config,
    findingRules: [],
    pulls: [],
    lookbackDays: 60,
    root: repoRootFrom(),
    since: new Date('2026-07-28T00:00:00Z'),
  });
  assert.deepEqual(candidates, []);
});

test('ingestedCandidates groups the committed 60-day findings file', () => {
  const candidates = ingestedCandidates(path.join(repoRootFrom(), DEFAULT_INGEST_FINDINGS), {
    config,
    findingRules: [],
  });
  const swallowed = candidates.find((item) => item.rule === 'mobile.swallowed-error-state');
  const inMemory = candidates.find((item) => item.rule === 'test.in-memory-not-sql');
  assert.equal(swallowed.count, 4);
  assert.equal(swallowed.level, 'L1');
  assert.equal(swallowed.ingested, true);
  assert.equal(inMemory.count, 4);
  assert.equal(inMemory.level, 'L2');
  assert.equal(inMemory.keys[0], 'review:test.in-memory-not-sql');
});

test('review source does not read the 60-day backfill on a weekly lookback', async () => {
  const candidates = await collectReview({
    config,
    findingRules: [],
    pulls: [],
    lookbackDays: 7,
    root: repoRootFrom(),
    since: new Date('2026-09-19T00:00:00Z'),
  });
  assert.deepEqual(candidates, []);
});

test('sonar fixture groups by rule', () => {
  const fixture = loadFixture('sonar-search.json');
  const candidates = groupSonarIssues(fixture.issues, { config });
  const complexity = candidates.find((item) => item.rule === 'javascript:S3776');
  assert.equal(complexity.count, 2);
  assert.equal(complexity.keys[0], 'sonar:javascript:S3776');
  assert.equal(candidates.find((item) => item.rule === 'javascript:S1135').count, 1);
});

test('sonar collect uses the injected search and swallows API errors', async () => {
  const fixture = loadFixture('sonar-search.json');
  const found = await collectSonar({
    config,
    since: new Date('2026-09-19T00:00:00Z'),
    sonarSearch: async () => fixture.issues,
  });
  assert.equal(found.length, 2);
  const warnings = [];
  const failed = await collectSonar({
    config,
    warnings,
    since: new Date('2026-09-19T00:00:00Z'),
    sonarSearch: async () => {
      throw new Error('boom');
    },
  });
  assert.deepEqual(failed, []);
  assert.match(warnings[0], /boom/);
});

test('ci source files only recurring failures on two SHAs', () => {
  const fixture = loadFixture('failed-runs.json');
  const candidates = groupFailedRuns(fixture.runs, fixture.jobsByRunId);
  assert.equal(candidates.length, 1);
  assert.match(candidates[0].title, /Run tests/);
  assert.equal(candidates[0].count, 3);
  assert.equal(candidates[0].source, 'ci');
});

test('ci issue and mixed storm link dated jobs without exposing full hashes or hiding the revision', () => {
  const { runs, jobsByRunId } = loadFixture('failed-runs.json');
  const sha = 'a76438ef' + 'f'.repeat(32);
  Object.assign(runs[0], { head_sha: sha, run_attempt: 2 });
  const job = jobsByRunId[1][0];
  job.html_url = runs[0].html_url + '/job/52';
  job.steps[0].completed_at = '2026-09-21T00:05:02Z';
  const [candidate] = groupFailedRuns(runs, jobsByRunId);
  const storm = { ...candidate, source: 'gardener', storm: true, stormCandidates: [candidate],
    title: 'Gardener storm 2026-09-28', proposedCheck: 'Triage all signals.' };
  for (const item of [candidate, storm]) {
    const { body } = buildIssue({ candidate: item, config });
    assert.ok(body.includes('2026-09-21 00:05:02 UTC'));
    assert.ok(body.includes('attempt 2'));
    assert.ok(body.includes('a76438ef'));
    assert.ok(body.includes(job.html_url));
    assert.ok(body.includes(runs[1].html_url));
    assert.ok(body.includes('https://github.com/RichardOrchardOrganisation/QueenZone.Modern/blob/main/docs/architecture/testing-policy.md#failure-triage'));
    assert.match(body, /failure triage/i);
    assert.doesNotMatch(body, /quarantine|secret|a76438eff/i);
  }
});

test('ci fallback labels distinguish run creation from failure time and omit malformed identifiers', () => {
  const { runs, jobsByRunId } = loadFixture('failed-runs.json');
  runs[0].head_sha = 'private-value-never-display';
  runs[0].run_attempt = 'private-attempt';
  runs[1].created_at = 'private-timestamp';
  runs[2].head_sha = 'f'.repeat(40) + 'private-suffix';
  const [candidate] = groupFailedRuns(runs, jobsByRunId);
  const { body } = buildIssue({ candidate, config });
  assert.ok(body.includes('run created 2026-09-20 00:00:00 UTC'));
  assert.doesNotMatch(body, /private-/);
});

test('ci collect can use fixture runs through ctx', async () => {
  const fixture = loadFixture('failed-runs.json');
  const candidates = await collectCi({
    failedRuns: fixture.runs,
    jobsByRunId: fixture.jobsByRunId,
  });
  assert.equal(candidates[0].count, 3);
});

test('suppressions parse added lines from a git log patch', () => {
  const patch = readFileSync(path.join(here, 'fixtures', 'suppression.diff'), 'utf8');
  const candidates = parseSuppressionDiff(patch, config.suppressionPatterns, { config });
  const pragma = candidates.find((item) => item.keys[0] === 'suppressions:pragma-warning-disable');
  assert.equal(pragma.count, 2);
  assert.equal(pragma.area, 'web');
  const nosonar = candidates.find((item) => item.keys[0] === 'suppressions:nosonar');
  assert.equal(nosonar.count, 1);
});

test('suppressions preserve the destination path from a diff header', () => {
  const patch = 'diff --git a/src/old b/name.cs b/src/new b/name.cs\n+checked-marker\n';
  const candidates = parseSuppressionDiff(patch, [{ id: 'marker', includes: 'checked-marker' }], { config });
  assert.equal(candidates[0].evidence[0].text.includes('src/new b/name.cs'), true);
});

test('suppressions collect reads ctx.patch', async () => {
  const patch = readFileSync(path.join(here, 'fixtures', 'suppression.diff'), 'utf8');
  const candidates = await collectSuppressions({ config, patch, since: new Date('2026-09-19T00:00:00Z') });
  assert.ok(candidates.some((item) => item.keys[0] === 'suppressions:pragma-warning-disable'));
});

// Split so the suppression ratchet does not read these fixtures as real suppressions.
const PRAGMA = '#pragma warning ' + 'disable';

test('suppressions ignore EF-generated migration designer files but flag hand-written ones', () => {
  const diff = (file, text) => [`diff --git a/${file} b/${file}`, `+${text}`];
  const patch = [
    'commit 1111111',
    ...diff('src/QueenZone.Data/Migrations/20261004010848_AddCrosswords.Designer.cs', `${PRAGMA} 612, 618`),
    ...diff('src/QueenZone.Data/Migrations/QueenZoneDbContextModelSnapshot.cs', `${PRAGMA} 612, 618`),
    'commit 2222222',
    ...diff('src/QueenZone.Data/Members/HandWritten.cs', `${PRAGMA} CS0618`),
    'commit 3333333',
    // Near misses: a designer outside Migrations/ and a hand-written file inside Migrations/ are still flagged.
    ...diff('src/QueenZone.Web/Properties/Resources.Designer.cs', `${PRAGMA} CS1591`),
    'commit 4444444',
    ...diff('src/QueenZone.Data/Migrations/Foo.cs', `${PRAGMA} CS0612`),
    '',
  ].join('\n');
  const candidates = parseSuppressionDiff(patch, config.suppressionPatterns, { config });
  const pragma = candidates.find((item) => item.keys[0] === 'suppressions:pragma-warning-disable');
  assert.equal(pragma.count, 3);
  assert.deepEqual(pragma.evidence.map((row) => row.text), [
    `src/QueenZone.Data/Members/HandWritten.cs: ${PRAGMA} CS0618`,
    `src/QueenZone.Web/Properties/Resources.Designer.cs: ${PRAGMA} CS1591`,
    `src/QueenZone.Data/Migrations/Foo.cs: ${PRAGMA} CS0612`,
  ]);
});

test('isGeneratedSuppressionFile only matches EF migration designers and snapshots', () => {
  assert.equal(isGeneratedSuppressionFile('src/QueenZone.Data/Migrations/20261004010848_AddCrosswords.Designer.cs'), true);
  assert.equal(isGeneratedSuppressionFile('src/QueenZone.Data/Migrations/QueenZoneDbContextModelSnapshot.cs'), true);
  assert.equal(isGeneratedSuppressionFile('src/QueenZone.Web/Properties/Resources.Designer.cs'), false);
  assert.equal(isGeneratedSuppressionFile('src/QueenZone.Data/Migrations/Foo.cs'), false);
});
