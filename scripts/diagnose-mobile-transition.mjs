// Extract only fixed labels from Maestro debug output. Never copy UI text,
// variables, typed input, URLs or raw artifact paths into a summary.
import { globSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';

const screens = ['home-screen', 'news-screen', 'news-story-screen', 'forum-screen', 'photos-screen', 'search-screen'];
const masthead = ['home-profile', 'home-messages'];
const markers = new Set([...screens, ...masthead]);
const storySources = new Map([
  ['home-hero', 'home-screen'],
  ['news-story-1003', 'news-screen'],
  ['search-result-news-1003', 'search-screen'],
]);
const actions = new Set([...storySources.keys(), 'tab-news', 'news-story-back']);
const labels = new Set(['Loading article…', 'Unable to load', 'QueenZone is taking too long to respond. Check your connection and try again.']);

function visibleMarkers(root) {
  const seen = new Set();
  const nodes = [root];
  while (nodes.length) {
    const node = nodes.pop();
    const attrs = node?.attributes ?? {};
    if (markers.has(attrs['resource-id'])) seen.add(attrs['resource-id']);
    for (const value of Object.values(attrs)) if (labels.has(value)) seen.add(value);
    if (Array.isArray(node?.children)) for (const child of node.children) nodes.push(child);
  }
  return seen;
}

function previousActions(records, failure) {
  let lastTap;
  for (let i = failure - 1; i >= 0; i--) {
    const { command, metadata } = records[i];
    if (metadata?.status !== 'COMPLETED') continue;
    if (command?.openLinkCommand) return { lastTap, lastLaunch: 'open-link' };
    if (command?.launchAppCommand) return { lastTap, lastLaunch: 'launch' };
    if (command?.stopAppCommand) break;
    if (command?.tapOnElement && lastTap === undefined) {
      lastTap = command.tapOnElement.selector?.idRegex ?? null;
    }
  }
  return { lastTap, lastLaunch: null };
}

export function diagnose(records, loadHierarchy) {
  if (!Array.isArray(records)) return null;
  const failure = records.findLastIndex(row => row.metadata?.status === 'FAILED'
    && row.command?.assertConditionCommand?.condition?.visible);
  if (failure === -1) return null;
  const record = records[failure];
  const target = record.command.assertConditionCommand.condition.visible.idRegex;
  const { lastTap: id, lastLaunch } = previousActions(records, failure);
  const path = record.metadata.artifacts?.find(file => file.type === 'SCREEN_HIERARCHY')?.path;
  if (typeof path !== 'string' || !/^screen-hierarchy\/step-[\w.-]+\.json$/.test(path)) return null;
  const seen = visibleMarkers(loadHierarchy(path));
  const visible = screens.filter(screen => seen.has(screen));
  const result = {
    expected: markers.has(target) || actions.has(target) ? target : 'other',
    lastTap: actions.has(id) ? id : null, visible, symptom: 'missing-element',
  };
  if (target === 'home-messages') {
    result.lastLaunch = lastLaunch;
    result.masthead = masthead.filter(marker => seen.has(marker));
    if (seen.has(target)) result.symptom = 'target-in-hierarchy';
  }
  if (target === 'news-story-screen' || target === 'home-hero') {
    if (seen.has('QueenZone is taking too long to respond. Check your connection and try again.')) {
      result.symptom = 'timeout-visible';
    } else if (seen.has('Loading article…')) {
      result.symptom = 'article-loading';
    } else if (seen.has('Unable to load')) {
      result.symptom = 'error-visible';
    } else if (target === 'news-story-screen' && visible.length === 1 &&
      storySources.get(id) === visible[0]) {
      result.symptom = 'source-still-visible';
    }
  }
  return result;
}

if (import.meta.main === undefined) throw new Error('Use Node 24 LTS to diagnose mobile transitions.');
if (import.meta.main) {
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
