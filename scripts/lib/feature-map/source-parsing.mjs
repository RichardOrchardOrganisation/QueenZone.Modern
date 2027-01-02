import { existsSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { walkFiles, readText, compareText } from './files.mjs';

const STACK_ALIAS = {
  Home: 'HomeStack',
  News: 'NewsStack',
  Photos: 'PhotosStack',
  Archive: 'ArchiveStack',
  Forum: 'ForumStack',
  RootStack: 'RootStack',
};

export function parseTestIdKeys(source) {
  const keys = new Set();
  const block = String(source || '').match(/export const testIds\s*=\s*\{([\s\S]*?)\}\s*as const/);
  if (!block) {
    return keys;
  }
  for (const rawLine of block[1].split('\n')) {
    const name = identifierBeforeColon(rawLine);
    if (name) {
      keys.add(name);
    }
  }
  return keys;
}

function identifierBeforeColon(line) {
  // Only bare ASCII identifiers; CR is allowed before the key, not before ':'.
  return line.match(/^[ \t\r]*([A-Za-z_][A-Za-z0-9_]*)[ \t]*:/)?.[1] || '';
}

export function parseScreenRegistrations(stacksSource, rootSource) {
  const registrations = [
    ...directScreenRegistrations(stacksSource, null),
    ...directScreenRegistrations(rootSource, 'RootStack'),
  ];
  const usedComponents = new Set(registrations.map((item) => item.component));
  const common = commonScreenDefinitions(stacksSource);
  // Definitions count as used even when a particular story branch has no caller.
  for (const item of common) {
    usedComponents.add(item.component);
  }
  registrations.push(...commonScreenRegistrations(stacksSource, common));
  return { registrations, usedComponents };
}

function directStackName(name, defaultStack) {
  if (STACK_ALIAS[name]) return STACK_ALIAS[name];
  if (defaultStack && name === defaultStack.replace(/Stack$/, '')) return defaultStack;
  return name;
}

function directScreenRegistrations(source, defaultStack) {
  const registrations = [];
  for (const match of String(source).matchAll(/<(\w+)\.Screen\b([\s\S]*?)\/>/g)) {
    const attrs = match[2];
    const name = attrs.match(/\bname=["']([^"']+)["']/)?.[1];
    const component = attrs.match(/\bcomponent=\{(\w+)\}/)?.[1];
    if (!name || !component) continue;
    const stack = directStackName(match[1], defaultStack);
    registrations.push({ screen: `${stack}/${name}`, name, component, stack });
  }
  return registrations;
}

function commonScreenDefinitions(source) {
  const body = source.match(/export function commonScreens\([\s\S]*?\n\}/)?.[0] || '';
  // These are the supported shared-screen branches, not a general JSX parser.
  const definitions = [
    { name: 'Search', story: null, pattern: /<Screen name="Search" component=\{(\w+)\}/ },
    { name: 'Story', story: 'news', pattern: /story === ['"]news['"][\s\S]*?<Screen name="Story" component=\{(\w+)\}/ },
    { name: 'Story', story: 'archive', pattern: /story === ['"]archive['"][\s\S]*?<Screen name="Story" component=\{(\w+)\}/ },
  ];
  return definitions.flatMap(({ name, story, pattern }) => {
    const match = body.match(pattern);
    return match ? [{ name, story, component: match[1] }] : [];
  });
}

function commonScreenRegistrations(source, definitions) {
  const registrations = [];
  const always = definitions.filter((item) => item.story === null);
  const byStory = {
    news: definitions.filter((item) => item.story === 'news'),
    archive: definitions.filter((item) => item.story === 'archive'),
  };
  for (const match of source.matchAll(/commonScreens\((\w+)(?:,\s*\{\s*story:\s*['"](\w+)['"]\s*\})?\)/g)) {
    const stack = STACK_ALIAS[match[1]] || `${match[1]}Stack`;
    const selected = [...always, ...(byStory[match[2]] || [])];
    // Each invocation expands its always-present screens before its story branch.
    for (const { name, component } of selected) {
      registrations.push({ screen: `${stack}/${name}`, name, component, stack });
    }
  }
  return registrations;
}

export function listScreenFiles(screensDir) {
  return walkFiles(screensDir, (full, name) => name.endsWith('Screen.tsx') && !name.endsWith('.test.tsx')).sort(compareText);
}

export function exportedNames(source) {
  const names = new Set();
  for (const match of String(source || '').matchAll(/export function (\w+)/g)) {
    names.add(match[1]);
  }
  for (const match of String(source || '').matchAll(/export const (\w+)/g)) {
    names.add(match[1]);
  }
  return names;
}

export function listPageFiles(pagesDir) {
  return walkFiles(pagesDir, (full, name) => name.endsWith('.cshtml') && !name.startsWith('_')).sort(compareText);
}

export function pageDirective(source) {
  const match = String(source || '').match(/^[\t \uFEFF]*@page\b(?:[\t ]+"([^"]*)")?/m);
  if (!match) {
    return null;
  }
  return { url: match[1] || '' };
}

function classBodies(source, modelName) {
  const bodies = [];
  for (const match of source.matchAll(/\bclass\s+(\w+)\b/g)) {
    if (modelName && match[1] !== modelName) continue;
    const start = source.indexOf('{', match.index + match[0].length);
    if (start < 0) continue;
    bodies.push(source.slice(start + 1, classBodyEnd(source, start) - 1));
  }
  return bodies;
}

function classBodyEnd(source, start) {
  let depth = 1;
  let end = start + 1;
  while (end < source.length && depth > 0) {
    if (source[end] === '{') depth += 1;
    if (source[end] === '}') depth -= 1;
    end += 1;
  }
  return end;
}

/** Return declared OnPost handlers, preferring the page's own model directory. */
export function pageModelPostHandlers(root, pageRel) {
  const page = path.join(root, 'src/QueenZone.Web', pageRel);
  if (!existsSync(page)) {
    return [];
  }
  const model = readText(page).split(/[\r\n\u2028\u2029]/)
    .map(line => line.match(/^\s*@model\s+([^\s<]+)/)?.[1]).find(Boolean);
  const modelName = model?.split('.').at(-1);
  const sibling = `${page}.cs`;
  const localFiles = readdirSync(path.dirname(page)).filter((name) => name.endsWith('.cs'))
    .map((name) => path.join(path.dirname(page), name));
  const siblingBodies = existsSync(sibling) ? classBodies(readText(sibling), modelName) : [];
  const localBodies = modelName ? localFiles.flatMap((file) => classBodies(readText(file), modelName)) : [];
  const bodies = localBodies.length ? localBodies : siblingBodies;
  if (!bodies.length && modelName) {
    const files = walkFiles(path.join(root, 'src/QueenZone.Web/Pages/Admin'), (full, name) => name.endsWith('.cs'));
    bodies.push(...files.flatMap((file) => classBodies(readText(file), modelName)));
  }
  return [...new Set(bodies.flatMap((body) => [...body.matchAll(/\b(OnPost\w*)\s*\(/g)]
    .map((match) => match[1])))].sort(compareText);
}

export function parseWebSelector(selector) {
  if (typeof selector !== 'string') {
    return null;
  }
  const id = selector.match(/^#([A-Za-z_][A-Za-z0-9_-]*)$/);
  if (id) {
    return { name: 'id', value: id[1] };
  }
  const testId = selector.match(/^\[data-testid=(["'])([A-Za-z0-9_-]+)\1\]$/);
  return testId ? { name: 'data-testid', value: testId[2] } : null;
}

export function hasHtmlAttribute(source, attribute) {
  return [...source.matchAll(/\s(id|data-testid)\s*=\s*(["'])([^"']*)\2/g)]
    .some((match) => match[1] === attribute.name && match[3] === attribute.value);
}
