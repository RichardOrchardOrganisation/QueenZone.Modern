// Extract only fixed labels from Maestro debug output. Never copy UI text,
// variables, typed input, URLs or raw artifact paths into a summary.
import { globSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { pathToFileURL } from 'node:url';

const screens = ['home-screen', 'news-screen', 'news-story-screen'];
const actions = new Set(['home-hero', 'tab-news', 'news-story-1003', 'news-story-back']);
const labels = new Set(['Loading article…', 'Unable to load', 'QueenZone is taking too long to respond. Check your connection and try again.']);

function visibleMarkers(root) {
  const seen = new Set();
  const nodes = [root];
  while (nodes.length) {
    const node = nodes.pop();
    const attrs = node?.attributes ?? {};
    if (screens.includes(attrs['resource-id'])) seen.add(attrs['resource-id']);
    for (const value of Object.values(attrs)) if (labels.has(value)) seen.add(value);
    if (Array.isArray(node?.children)) for (const child of node.children) nodes.push(child);
  }
  return seen;
}

export function diagnose(records, loadHierarchy) {
  if (!Array.isArray(records)) return null;
  const failure = records.findLastIndex(row => row.metadata?.status === 'FAILED'
    && row.command?.assertConditionCommand?.condition?.visible);
  if (failure === -1) return null;
  const record = records[failure];
  const target = record.command.assertConditionCommand.condition.visible.idRegex;
  const press = records.slice(0, failure).findLast(row =>
    row.metadata?.status === 'COMPLETED' && row.command?.tapOnElement);
  const id = press?.command.tapOnElement.selector?.idRegex;
  const path = record.metadata.artifacts?.find(file => file.type === 'SCREEN_HIERARCHY')?.path;
  if (typeof path !== 'string' || !/^screen-hierarchy\/step-[\w.-]+\.json$/.test(path)) return null;
  const seen = visibleMarkers(loadHierarchy(path));
  const visible = screens.filter(screen => seen.has(screen));
  const result = {
    expected: screens.includes(target) || actions.has(target) ? target : 'other',
    lastTap: actions.has(id) ? id : null, visible, symptom: 'missing-element',
  };
  if (target === 'news-story-screen' || target === 'home-hero') {
    if (seen.has('QueenZone is taking too long to respond. Check your connection and try again.')) {
      result.symptom = 'timeout-visible';
    } else if (seen.has('Loading article…')) {
      result.symptom = 'article-loading';
    } else if (seen.has('Unable to load')) {
      result.symptom = 'error-visible';
    } else if (target === 'news-story-screen' && visible.length === 1 &&
      ((id === 'news-story-1003' && visible[0] === 'news-screen') ||
       (id === 'home-hero' && visible[0] === 'home-screen'))) {
      result.symptom = 'source-still-visible';
    }
  }
  return result;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const root = process.argv[2];
  const results = [];
  const load = path => JSON.parse(readFileSync(path, 'utf8'));
  for (const file of globSync(join(root, 'debug', '**', 'commands.json'))) {
    try {
      const result = diagnose(load(file), path => load(join(dirname(file), path)));
      if (result) results.push(result);
    } catch {
      console.warn('Incomplete Maestro command or hierarchy data.');
    }
  }
  if (results.length) {
    const json = JSON.stringify(results);
    writeFileSync(join(root, 'transition-evidence.json'), json + '\n');
    console.log('transition_evidence=' + json);
  }
}
