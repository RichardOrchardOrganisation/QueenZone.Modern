import { readFileSync } from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { checkFeatureMap, parseScreenRegistrations, parseTestIdKeys, pageModelPostHandlers } from './check-feature-map.mjs';
import { createFixture, writeFixtureFile, changeEntry, addAdmin, stacksFile, rootNavFile, mobileSource } from './test-support/feature-map-fixture.mjs';

function parseFixture(root) {
  return parseScreenRegistrations(readFileSync(path.join(root, stacksFile), 'utf8'), readFileSync(path.join(root, rootNavFile), 'utf8'));
}

function registration(stack, name, component) {
  return { screen: `${stack}/${name}`, name, component, stack };
}

const common = `export function commonScreens(Stack, options) {
  <Screen name="Search" component={SearchRouteScreen} />
  {options.story === 'news' ? <Screen name="Story" component={NewsStoryScreen} /> : null}
  {options.story === "archive" ? <Screen name="Story" component={ArchiveStoryScreen} /> : null}
}
`;

test('direct registrations preserve aliases, literal quotes, root fallback and unknown stack names in order', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, stacksFile, [
    '<Home.Screen name="Home" component={HomeScreen} />',
    "<News.Screen name='News' component={NewsScreen} />",
    '<Photos.Screen\n name="Photos"\n component={PhotosScreen} />',
    '<Archive.Screen name="Archive" component={ArchiveScreen} />',
    '<Forum.Screen name="Forum" component={ForumScreen} />',
    '<Custom.Screen name="Custom" component={CustomScreen} />',
    '<Root.Screen name="LocalRoot" component={LocalScreen} />',
  ].join('\n'));
  writeFixtureFile(root, rootNavFile, '<RootStack.Screen name="Tabs" component={MainTabs} />\n<Root.Screen name="SignIn" component={SignInScreen} />');
  const expected = [
    registration('HomeStack', 'Home', 'HomeScreen'), registration('NewsStack', 'News', 'NewsScreen'),
    registration('PhotosStack', 'Photos', 'PhotosScreen'), registration('ArchiveStack', 'Archive', 'ArchiveScreen'),
    registration('ForumStack', 'Forum', 'ForumScreen'), registration('Custom', 'Custom', 'CustomScreen'),
    registration('Root', 'LocalRoot', 'LocalScreen'), registration('RootStack', 'Tabs', 'MainTabs'),
    registration('RootStack', 'SignIn', 'SignInScreen'),
  ];
  assert.deepEqual(parseFixture(root), { registrations: expected, usedComponents: new Set(expected.map((item) => item.component)) });
  changeEntry(root, 'mobile', { screen: expected.map((item) => item.screen) });
  assert.deepEqual(checkFeatureMap({ root, write: true }).errors, []);
});

for (const [call, stack, story] of [
  ['commonScreens(Home)', 'HomeStack', null],
  ["commonScreens(News, { story: 'news' })", 'NewsStack', 'NewsStoryScreen'],
  ['commonScreens(Archive, { story: "archive" })', 'ArchiveStack', 'ArchiveStoryScreen'],
  ["commonScreens(Custom, { story: 'other' })", 'CustomStack', null],
]) {
  test(`shared registration branch: ${call}`, (t) => {
    const root = createFixture(t);
    writeFixtureFile(root, stacksFile, common + call);
    const expected = [registration(stack, 'Search', 'SearchRouteScreen')];
    if (story) expected.push(registration(stack, 'Story', story));
    assert.deepEqual(parseFixture(root), {
      registrations: expected,
      usedComponents: new Set(['SearchRouteScreen', 'NewsStoryScreen', 'ArchiveStoryScreen']),
    });
    changeEntry(root, 'mobile', { screen: expected.map((item) => item.screen) });
    assert.deepEqual(checkFeatureMap({ root, write: true }).errors, []);
  });
}

test('shared expansion follows all direct registrations and preserves repeated calls', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, stacksFile, `${common}\ncommonScreens(Home)\n<Home.Screen name="Home" component={HomeScreen} />\ncommonScreens(Home)`);
  writeFixtureFile(root, rootNavFile, '<Root.Screen name="Tabs" component={MainTabs} />');
  assert.deepEqual(parseFixture(root).registrations, [
    registration('HomeStack', 'Home', 'HomeScreen'), registration('RootStack', 'Tabs', 'MainTabs'),
    registration('HomeStack', 'Search', 'SearchRouteScreen'), registration('HomeStack', 'Search', 'SearchRouteScreen'),
  ]);
});

for (const source of [
  'commonScreens(Home)',
  'export function commonScreens(Stack) {\n}\ncommonScreens(Home)',
  "export function commonScreens(Stack) {\n <Screen name='Search' component={SearchRouteScreen} />\n}\ncommonScreens(Home)",
  common + "commonScreens(Home, { story: 'news', extra: true })",
]) {
  test(`shared syntax does not infer unsupported registrations: ${source.split('\n').at(-1)}`, (t) => {
    const root = createFixture(t);
    writeFixtureFile(root, stacksFile, source);
    assert.deepEqual(parseFixture(root).registrations, []);
  });
}

for (const tag of [
  '<Home.Screen component={HomeScreen} />',
  '<Home.Screen name="Home" />',
  '<Home.Screen name={routeName} component={HomeScreen} />',
  '<Home.Screen name="Home" component={Screens.HomeScreen} />',
  '<Home.Screen name ="Home" component={HomeScreen} />',
  '<Home.Screen name="Home" component={HomeScreen}></Home.Screen>',
]) {
  test(`unresolved screen syntax leaves an orphan and fails: ${tag}`, (t) => {
    const root = createFixture(t);
    writeFixtureFile(root, stacksFile, tag);
    writeFixtureFile(root, 'other-source.ts', '// mapped supporting source');
    changeEntry(root, 'mobile', { sources: ['other-source.ts'] });
    assert.deepEqual(parseFixture(root), { registrations: [], usedComponents: new Set() });
    const result = checkFeatureMap({ root, write: true });
    assert.equal(result.ok, false);
    assert.deepEqual(result.errors, [`Screen file is not registered or mapped: ${mobileSource}.`]);
  });
}

test('an unreferenced common story definition still counts its component as used', (t) => {
  const root = createFixture(t);
  writeFixtureFile(root, stacksFile, common);
  writeFixtureFile(root, 'src/QueenZone.Mobile/src/screens/NewsStoryScreen.tsx', 'export const NewsStoryScreen = () => null;');
  assert.deepEqual(checkFeatureMap({ root, write: true }).errors, []);
});

test('test-id keys keep the exact identifier and whitespace grammar', () => {
  const source = `export const testIds = {
\r\t _Key9 \t: 'valid',
 A: 'valid',
 key\r: 'invalid',
 $key: 'invalid',
 9key: 'invalid',
 'quoted': 'invalid',
 [computed]: 'invalid',
 é: 'invalid',
 \vvertical: 'invalid',
 noColon
} as const;`;
  assert.deepEqual([...parseTestIdKeys(source)], ['_Key9', 'A']);
  assert.deepEqual([...parseTestIdKeys('const testIds = {\n key: 1\n};')], []);
});

for (const [model, source, expected] of [
  ['FixtureModel', 'class FixtureModel { void OnPostSaveAsync() { if (true) { } } void OnPost() {} } class Other { void OnPostWrong() {} }', ['OnPost', 'OnPostSaveAsync']],
  ['FixtureModel', 'class FixtureModel', []],
  ['', 'class First { void OnPostZ() {} } class Second { void OnPostA() {} }', ['OnPostA', 'OnPostZ']],
]) {
  test(`page model body scanning: ${source}`, (t) => {
    const root = createFixture(t);
    const { page } = addAdmin(root);
    writeFixtureFile(root, `src/QueenZone.Web/${page}`, `@page\n${model ? `@model ${model}` : ''}`);
    writeFixtureFile(root, `src/QueenZone.Web/${page}.cs`, source);
    assert.deepEqual(pageModelPostHandlers(root, page), expected);
    assert.deepEqual(pageModelPostHandlers(root, 'Pages/Admin/Missing.cshtml'), []);
  });
}

for (const story of ['constructor', '__proto__', 'toString']) {
  test(`inherited story lookup remains rejected: ${story}`, (t) => {
    const root = createFixture(t);
    writeFixtureFile(root, stacksFile, common + `commonScreens(Home, { story: '${story}' })`);
    assert.throws(() => parseFixture(root), TypeError);
  });
}
