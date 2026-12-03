import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const mobileSource = 'src/QueenZone.Mobile/src/screens/HomeScreen.tsx';
export const webSource = 'src/QueenZone.Web/Pages/Index.cshtml';
export const stacksFile = 'src/QueenZone.Mobile/src/navigation/stacks.tsx';
export const rootNavFile = 'src/QueenZone.Mobile/src/navigation/RootNavigator.tsx';
export const flowFile = 'src/QueenZone.Mobile/maestro/launch.yaml';

export function writeFixtureFile(root, relative, contents) {
  const full = path.join(root, relative);
  mkdirSync(path.dirname(full), { recursive: true });
  writeFileSync(full, contents);
}

export function writeFixtureJson(root, relative, value) {
  writeFixtureFile(root, relative, JSON.stringify(value));
}

export function changeEntry(root, surface, changes) {
  const relative = `docs/feature-map/${surface}/home.json`;
  const doc = JSON.parse(readFileSync(path.join(root, relative), 'utf8'));
  Object.assign(doc.entries[0], changes);
  writeFixtureJson(root, relative, doc);
  return doc.entries[0];
}

export function createFixture(t) {
  const root = mkdtempSync(path.join(tmpdir(), 'feature-map-regression-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  writeFixtureFile(root, stacksFile, '<Home.Screen name="Home" component={HomeScreen} />');
  writeFixtureFile(root, rootNavFile, '');
  writeFixtureFile(root, mobileSource, 'export function HomeScreen() {}');
  writeFixtureFile(root, 'src/QueenZone.Mobile/src/test/testIds.ts', 'export const testIds = {\n home: "home"\n} as const;');
  writeFixtureFile(root, flowFile, 'appId: org.queenzone.mobile\n');
  writeFixtureFile(root, webSource, '@page "/"\n<div id="hero" data-testid="banner"></div>');
  const mobile = {
    id: 'mobile.home', name: 'Home', aliases: ['home'], screen: 'HomeStack/Home',
    entry: 'Launch', sources: [mobileSource], testIds: ['home'], flows: [flowFile],
    drive: { launch: flowFile }, signIn: 'none',
  };
  const web = {
    id: 'web.home', name: 'Home', aliases: [], page: 'Pages/Index.cshtml', url: '/',
    entry: 'Open home', sources: [webSource], selectors: ['#hero'], specs: [], signIn: 'none',
  };
  const areas = ['home', 'news', 'photos', 'archive', 'forum', 'account', 'messages', 'auth'];
  for (const area of areas) {
    writeFixtureJson(root, `docs/feature-map/mobile/${area}.json`, { entries: area === 'home' ? [mobile] : [] });
  }
  for (const area of [...areas, 'static', 'admin']) {
    writeFixtureJson(root, `docs/feature-map/web/${area}.json`, { entries: area === 'home' ? [web] : [] });
  }
  return root;
}

export function addAdmin(root, page = 'Pages/Admin/Index.cshtml', changes = {}) {
  writeFixtureFile(root, `src/QueenZone.Web/${page}`, '@page\n@model FixtureModel\n');
  writeFixtureFile(root, 'tests/Admin.cs', '// fixture spec');
  const entry = {
    id: 'web.admin', name: 'Admin', aliases: [], page, url: '/admin', entry: 'Open admin',
    sources: [`src/QueenZone.Web/${page}`], selectors: [], selectorsReason: 'Role locators',
    specs: ['tests/Admin.cs'], signIn: 'admin', kind: 'handler',
    admin: { actions: [], externalEffects: [], verification: 'none', getWrites: false },
    ...changes,
  };
  writeFixtureJson(root, 'docs/feature-map/web/admin.json', { entries: [entry] });
  return entry;
}
