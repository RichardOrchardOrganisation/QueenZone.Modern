import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { test } from 'node:test';

const mobile = new URL('../src/QueenZone.Mobile/', import.meta.url);
const read = file => readFileSync(new URL(file, mobile), 'utf8').replaceAll('\r\n', '\n');
const dependency = '@react-navigation/bottom-tabs';
const policy = read('../../.github/dependabot.yml').split(/^  - package-ecosystem: /m)
  .find(section => section.startsWith('"npm"') && section.includes('directory: "/src/QueenZone.Mobile"'));

test('the reviewed pin, lock, patch and native-view test must move together', () => {
  const version = JSON.parse(read('package.json')).dependencies[dependency];
  assert.match(version, /^\d+\.\d+\.\d+$/);
  const { packages } = JSON.parse(read('package-lock.json'));
  assert.equal(packages[''].dependencies[dependency], version);
  assert.equal(packages['node_modules/' + dependency].version, version);
  const patches = readdirSync(new URL('patches/', mobile)).filter(name => name.startsWith('@react-navigation+bottom-tabs+'));
  assert.deepEqual(patches, ['@react-navigation+bottom-tabs+' + version + '.patch']);
  const patch = read('patches/' + patches[0]);
  assert.equal(patch.match(/^\+.*collapsable=\{false\}/gm)?.length, 2);
  assert.equal(patch.match(/^\+.*collapsable: false/gm)?.length, 2);
  assert.ok(read('src/navigation/TabBarIconPatch.test.tsx').includes("expect(manifest.version).toBe('" + version + "')"));
});

test('only bottom-tabs leaves the ordinary and security npm batches, with no blanket ignore', () => {
  assert.ok(policy);
  const [beforeGroups, groups] = policy.split('\n    groups:\n');
  assert.doesNotMatch(beforeGroups, /dependency-name: ["']?(?:@react-navigation\/(?:bottom-tabs|\*)|\*)/);
  for (const [group, appliesTo] of [
    ['mobile-npm-minor-patch', 'version-updates'],
    ['mobile-npm-security-minor-patch', 'security-updates'],
  ]) {
    const block = groups.split('      ' + group + ':\n')[1].split(/^      \S/m)[0];
    const lines = block.split('\n').map(line => line.trim()).filter(line => line && !line.startsWith('#'));
    assert.ok(lines.includes('applies-to: ' + appliesTo));
    const items = key => {
      const start = lines.indexOf(key + ':');
      assert.notEqual(start, -1);
      const values = [];
      for (const line of lines.slice(start + 1)) {
        if (!line.startsWith('- ')) break;
        values.push(JSON.parse(line.slice(2)));
      }
      return values;
    };
    assert.deepEqual(items('patterns'), ['*']);
    assert.deepEqual(items('exclude-patterns'), [dependency]);
    assert.deepEqual(items('update-types').sort(), ['minor', 'patch']);
  }
});
