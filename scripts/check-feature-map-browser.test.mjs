import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createFixture, writeFixtureFile } from './test-support/feature-map-fixture.mjs';
import { loadFeatureMap } from './check-feature-map.mjs';
import { checkBrowserRoutes, mappedCase, routeTemplates } from './lib/feature-map/browser-routes.mjs';

const home = { page: 'Pages/Index.cshtml', route: '/', kind: 'workflow', suite: 'RealData', test: 'HomeTests.Vote' };
const pending = { page: 'Pages/Admin/Polls/Action.cshtml', route: '/poll/{id:int?}/{handler}',
  kind: 'exception', reason: 'Missing poll fixture', followUp: '#2833' };

function check(root, rows, map = loadFeatureMap(root)) {
  const errors = [];
  checkBrowserRoutes(root, map, rows, errors);
  return errors.join('\n');
}

test('conventional Index aliases, custom routes and relative parameters', () => {
  assert.deepEqual(routeTemplates('Pages/Index.cshtml', ''), ['/Index', '/']);
  assert.deepEqual(routeTemplates('Pages/Old/Index.cshtml', '{*path}'), ['/Old/Index/{*path}', '/Old/{*path}']);
  assert.deepEqual(routeTemplates('Pages/News/Page.cshtml', '~/news/page/{n:int}'), ['/news/page/{n:int}']);
});

test('a pending admin wildcard cannot hide a new handler, partials need no row', t => {
  const root = createFixture(t);
  const map = loadFeatureMap(root);
  map.pendingAdminAreas = ['Pages/Admin/Polls/**'];
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Admin/Polls/_Form.cshtml', '<form></form>');
  assert.equal(check(root, [home], map), '');
  writeFixtureFile(root, 'src/QueenZone.Web/' + pending.page, '\uFEFF  @page "' + pending.route + '"');
  assert.match(check(root, [home], map), /Action.cshtml.*add a case/);
  assert.equal(check(root, [home, pending], map), '');
  for (const change of [{ reason: '' }, { followUp: '' }, { test: 'Fake.Test' }]) {
    assert.match(check(root, [home, { ...pending, ...change }], map), /reason and #issue/);
  }
});

test('a reviewed exception stays visible until the correct page and fixture are mapped', t => {
  const root = createFixture(t);
  const page = home.page;
  const row = { ...pending, page, route: '/', whenMapped: { kind: 'workflow', suite: 'RealData', test: home.test } };
  const entry = { _surface: 'web', page: 'Pages/Other.cshtml', realDataCases: [home.test] };
  const map = { entries: [entry] };
  assert.equal(mappedCase(row, map), false);
  entry.realDataPages = [page];
  assert.equal(mappedCase(row, map), true);
  entry.realDataCases = ['HomeTests.Other'];
  assert.equal(mappedCase(row, map), false);
  row.whenMapped.suite = 'Deterministic';
  entry.specs = ['tests/QueenZone.Web.E2E/HomeTests.cs'];
  assert.equal(mappedCase(row, map), false);
  entry.page = page;
  assert.equal(mappedCase(row, map), true);
  assert.equal(check(root, [row]), '');
  row.whenMapped.test = 'HomeTests.cs/invalid';
  assert.match(check(root, [row]), /exact Fixture/);
});

test('stale, duplicate, file-only and renamed routes fail with the page path', t => {
  const root = createFixture(t);
  assert.match(check(root, [home, pending]), /Action.cshtml.*stale/);
  assert.match(check(root, [home, home]), /Index.cshtml.*duplicate/);
  assert.match(check(root, [{ ...home, test: 'tests/HomeTests.cs' }]), /Fixture.TestCase/);
  writeFixtureFile(root, 'src/QueenZone.Web/Pages/Index.cshtml', '@page "/new"');
  const report = check(root, [home]);
  assert.match(report, /web.home url to match \/new/);
  assert.match(report, /Index.cshtml \/new.*add a case/);
  assert.match(report, /Index.cshtml \/.*stale/);
});
