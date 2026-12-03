import { readFileSync, rmSync } from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { checkFeatureMap, loadFeatureMap, resolveFeature, resolveDriveFlow, PENDING_ADMIN_CEILING } from './check-feature-map.mjs';
import { createFixture, writeFixtureFile, writeFixtureJson, changeEntry, addAdmin, stacksFile, flowFile } from './test-support/feature-map-fixture.mjs';

function check(root) {
  return checkFeatureMap({ root, write: true });
}

test('missing references, registrations, files, pages and locators retain diagnostic order', (t) => {
  const root = createFixture(t);
  changeEntry(root, 'mobile', {
    screen: 'HomeStack/Other', sources: ['missing-source'], flows: ['missing-flow'],
    specs: ['missing-spec'], recipe: 'missing-recipe', drive: { smoke: 'missing-drive' }, testIds: ['stale'],
  });
  changeEntry(root, 'web', { selectors: ['#stale', '.unsupported', '[data-testid="absent"]'] });
  writeFixtureFile(root, 'src/QueenZone.Mobile/src/screens/OrphanScreen.tsx', 'export const OrphanScreen = () => null;');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/About.cshtml', '@page "/about"');
  const result = check(root);
  assert.equal(result.ok, false);
  assert.deepEqual(result.errors, [
    'mobile.home: source missing missing-source.',
    'mobile.home: flow missing missing-flow.',
    'mobile.home: spec missing missing-spec.',
    'mobile.home: recipe missing missing-recipe.',
    'mobile.home: drive.smoke missing missing-drive.',
    'Unmapped screen registration HomeStack/Home (HomeScreen).',
    'Screen file is not registered or mapped: src/QueenZone.Mobile/src/screens/OrphanScreen.tsx.',
    "mobile.home: testIds key 'stale' is missing from testIds.ts.",
    'Unmapped Razor page Pages/About.cshtml.',
    "web.home: selector '#stale' was not found in sources or Pages/Shared.",
    `web.home: selector '.unsupported' must be #id or [data-testid="value"].`,
    `web.home: selector '[data-testid="absent"]' was not found in sources or Pages/Shared.`,
  ]);
  assert.deepEqual(result.warnings, []);
});

test('coverage retains shared sources, non-leaf navigators, views and partial distinctions', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, stacksFile, '<Home.Screen name="Tabs" component={MainTabs} />');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/_Partial.cshtml', '@page');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/View.cshtml', '<h1>View</h1>');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Shared/_Shared.cshtml', "<div data-testid = 'shared'></div>");
  changeEntry(root, 'web', { selectors: ['#hero', '[data-testid="banner"]', "[data-testid='shared']"], testIds: undefined });
  assert.deepEqual(check(root).errors, []);
  changeEntry(root, 'web', { selectors: ['#banner', '#shared', '[data-testid="hero"]'] });
  assert.deepEqual(check(root).errors, [
    "web.home: selector '#banner' was not found in sources or Pages/Shared.",
    "web.home: selector '#shared' was not found in sources or Pages/Shared.",
    `web.home: selector '[data-testid="hero"]' was not found in sources or Pages/Shared.`,
  ]);
});

test('web metadata errors retain order and explicit handler classification', (t) => {
  const root = createFixture(t);
  changeEntry(root, 'web', { selectors: null, selectorsReason: ' ', page: 'Pages/Account/Logout.cshtml', url: null, testIds: [], flows: [] });
  assert.deepEqual(check(root).errors, [
    'web.home: testIds is mobile-only; web entries use selectors and specs.',
    'web.home: flows is mobile-only; web entries use selectors and specs.',
    'web.home: web selectors must be an array.',
    'web.home: empty web selectors require selectorsReason.',
    'web.home: web entries need url.',
    'web.home: Logout and */Action pages must set kind: handler.',
    'Unmapped Razor page Pages/Index.cshtml.',
  ]);
});

for (const [drive, name, expected] of [
  [{ launch: 'alternate.yaml' }, 'launch', 'alternate.yaml'],
  [{ launch: '' }, 'launch', flowFile],
  [{ launch: flowFile }, 'unknown', flowFile],
  ['launch', 'launch', flowFile],
  ['launch', 'unknown', flowFile],
  [null, 'home', flowFile],
]) {
  test(`drive resolution: ${JSON.stringify(drive)}, ${name}`, (t) => {
    const root = createFixture(t);
    writeFixtureFile(root, 'alternate.yaml', 'appId: fixture');
    changeEntry(root, 'mobile', { drive });
    const map = loadFeatureMap(root);
    const entry = resolveFeature(map, 'mobile.home');
    assert.equal(resolveFeature(map, 'home'), entry);
    assert.equal(resolveFeature(map, 'missing'), null);
    assert.equal(resolveDriveFlow(entry, name), expected);
    assert.equal(resolveDriveFlow(null, name), null);
    assert.equal(resolveDriveFlow({ ...entry, drive: null, flows: [] }, name), null);
    assert.deepEqual(check(root).errors, []);
  });
}

for (const [changes, expected] of [
  [{ signIn: 'member', specs: [] }, ['web.admin: Admin pages require signIn admin.', 'web.admin: Admin pages require at least one spec.']],
  [{ admin: null }, ['web.admin: Admin pages require an admin object.']],
  [{ admin: [] }, ['web.admin: Admin pages require an admin object.']],
  [{ admin: 'none' }, ['web.admin: Admin pages require an admin object.']],
  [{ admin: { actions: [1], externalEffects: 'email', verification: 'invalid', getWrites: 0, notes: null } }, [
    'web.admin: admin.actions must be a string array.',
    'web.admin: admin.externalEffects must be a string array.',
    'web.admin: admin.verification must be none|confirm-only|fixture-record.',
    'web.admin: admin.getWrites must be a boolean.',
    'web.admin: admin.notes must be a string.',
  ]],
]) {
  test(`admin schema: ${JSON.stringify(changes)}`, (t) => {
    const root = createFixture(t);
    addAdmin(root, undefined, changes);
    const result = check(root);
    assert.equal(result.ok, false);
    assert.deepEqual(result.errors, expected);
    assert.deepEqual(result.warnings, []);
  });
}

test('POST action normalization and confirm-only policy failures retain order', (t) => {
  const root = createFixture(t);
  const page = 'Pages/Admin/NewsDiscovery/Index.cshtml';
  addAdmin(root, page);
  writeFixtureFile(root, `src/QueenZone.Web/${page}.cs`, `class FixtureModel {
    void OnPostSaveAsync() { if (true) { } }
    void OnPostAsync() {} void OnPostDeleteAsync() {} void OnPost() {}
  } class Other { void OnPostWrong() {} }`);
  assert.deepEqual(check(root).errors, [
    'web.admin: verification none is not allowed with OnPost handlers.',
    'web.admin: admin.actions is missing handler Post (OnPost).',
    'web.admin: admin.actions is missing handler Post (OnPostAsync).',
    'web.admin: admin.actions is missing handler Delete (OnPostDeleteAsync).',
    'web.admin: admin.actions is missing handler Save (OnPostSaveAsync).',
    'web.admin: Pages/Admin/NewsDiscovery/Index.cshtml requires confirm-only verification: AI and editorial side effects.',
  ]);
  addAdmin(root, page, { admin: { actions: ['Post', 'Delete', 'Save'], externalEffects: [], verification: 'confirm-only', getWrites: false } });
  const result = check(root);
  assert.equal(result.ok, true);
  assert.deepEqual(result.warnings, []);
});

for (const [verification, action, warnings] of [
  ['none', 'Delete', []],
  ['confirm-only', 'Delete', []],
  ['fixture-record', 'Save', []],
  ['fixture-record', 'UnPublish', ['web.admin: confirm the spec only completes on records it created.']],
]) {
  test(`GET audit policy and fixture warning: ${verification}/${action}`, (t) => {
    const root = createFixture(t);
    const page = 'Pages/Admin/PrivateMessages/Detail.cshtml';
    const admin = { actions: [action], externalEffects: [], verification, getWrites: false };
    addAdmin(root, page, { admin });
    const invalid = check(root);
    assert.deepEqual(invalid.errors, ['web.admin: Pages/Admin/PrivateMessages/Detail.cshtml requires getWrites true (GET writes an audit row).']);
    assert.deepEqual(invalid.warnings, warnings);
    addAdmin(root, page, { admin: { ...admin, getWrites: true } });
    assert.equal(check(root).ok, true);
  });
}

for (const [count, errors] of [[14, []], [15, ['pendingAdminAreas exceeds ceiling 14.']]]) {
  test(`pending-admin ceiling boundary: ${count}`, (t) => {
    const root = createFixture(t);
    assert.equal(PENDING_ADMIN_CEILING, 14);
    const pending = Array.from({ length: count }, (_, i) => `Pages/Admin/Area${i}/**`);
    for (let i = 0; i < count; i += 1) {
      writeFixtureFile(root, `src/QueenZone.Web/Pages/Admin/Area${i}/Index.cshtml`, '@page');
    }
    writeFixtureJson(root, 'docs/feature-map/pending-admin.json', { pendingAdminAreas: pending });
    assert.deepEqual(check(root).errors, errors);
  });
}

test('exclusion and pending policy errors precede coverage errors', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Admin/Unmapped.cshtml', '@page');
  writeFixtureJson(root, 'docs/feature-map/excluded.json', { excluded: [
    {}, { pattern: 'Pages/AdminElsewhere/**', reason: ' ' },
  ] });
  writeFixtureJson(root, 'docs/feature-map/pending-admin.json', { pendingAdminAreas: [
    'Pages/Admin/Missing/**', 'Pages/Admin/Missing/**', 'Pages/Admin/../Index.cshtml', 'Pages\\Admin\\Unmapped.cshtml',
  ] });
  assert.deepEqual(check(root).errors, [
    'Each excluded block needs pattern and reason.',
    'Each excluded block needs pattern and reason.',
    'Admin pages may not be excluded; map them or list the area in pendingAdminAreas',
    'Pending admin pattern Pages/Admin/Missing/** matches no page files.',
    'Duplicate pending admin pattern Pages/Admin/Missing/**.',
    'Pending admin pattern Pages/Admin/Missing/** matches no page files.',
    'Pending admin pattern Pages/Admin/../Index.cshtml must be under Pages/Admin/.',
    'Pending admin pattern Pages\\Admin\\Unmapped.cshtml must be under Pages/Admin/.',
    'Unmapped Razor page Pages/Admin/Unmapped.cshtml.',
  ]);
});

test('non-admin exclusions and pending admin subtrees are exact prefix boundaries', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/About.cshtml', '@page');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Admin/Area/Index.cshtml', '@page');
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Admin/AreaExtra/Index.cshtml', '@page');
  writeFixtureJson(root, 'docs/feature-map/excluded.json', { excluded: [{ pattern: 'Pages/About.cshtml', reason: 'Legacy page' }] });
  writeFixtureJson(root, 'docs/feature-map/pending-admin.json', { pendingAdminAreas: ['Pages/Admin/Area/**'] });
  assert.deepEqual(check(root).errors, ['Unmapped Razor page Pages/Admin/AreaExtra/Index.cshtml.']);
});

test('mapped admin pages cannot also be pending', (t) => {
  const root = createFixture(t);
  addAdmin(root);
  writeFixtureJson(root, 'docs/feature-map/pending-admin.json', { pendingAdminAreas: ['Pages/Admin/**'] });
  assert.deepEqual(check(root).errors, ['Pending admin pattern Pages/Admin/** matches mapped page Pages/Admin/Index.cshtml.']);
});

test('index freshness is checked without mutating files and --write is idempotent', (t) => {
  const root = createFixture(t);
  assert.deepEqual(checkFeatureMap({ root }).errors, ['docs/feature-map/README.md is stale. Run node scripts/check-feature-map.mjs --write.']);
  check(root);
  const indexPath = path.join(root, 'docs/feature-map/README.md');
  const original = readFileSync(indexPath);
  assert.equal(checkFeatureMap({ root }).ok, true);
  check(root);
  assert.deepEqual(readFileSync(indexPath), original);
});

for (const [change, message] of [
  [(root) => rmSync(path.join(root, 'docs/feature-map/mobile/home.json')), /^Missing feature-map file docs\/feature-map\/mobile\/home.json\.$/],
  [(root) => writeFixtureFile(root, 'docs/feature-map/mobile/home.json', '{'), /is not valid JSON:/],
]) {
  test(`invalid map file fails closed: ${message}`, (t) => {
    const root = createFixture(t);
    change(root);
    assert.throws(() => check(root), { message });
  });
}
