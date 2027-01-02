#!/usr/bin/env node
/**
 * Feature-map coverage and freshness check (#1800).
 *
 * Node 24, no npm dependencies. Fails when a mobile screen or public/member/admin
 * Razor page is missing from docs/feature-map/, or when an entry points at a
 * file, flow, spec, mobile testId, or web identifier selector that no longer exists.
 *
 *   node scripts/check-feature-map.mjs
 *   node scripts/check-feature-map.mjs --write
 *   node scripts/check-feature-map.mjs --resolve mobile.photos.viewer
 *   node scripts/check-feature-map.mjs --flows mobile.photos.viewer
 */
import { validateBrowserRoutes } from './lib/feature-map/browser-routes.mjs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { asList } from './lib/feature-map/files.mjs';
import { loadFeatureMap, resolveFeature } from './lib/feature-map/map.mjs';
import { updateFeatureIndex } from './lib/feature-map/index.mjs';
import { validateExclusions } from './lib/feature-map/validate-exclusions.mjs';
import { validateEntries } from './lib/feature-map/validate-entries.mjs';
import { validateMobileScreens, validateTestIds, validateWebPages, validateSelectors } from './lib/feature-map/validate-coverage.mjs';

export { toPosix, compareText, normalizeNewlines, minimatchPrefix } from './lib/feature-map/files.mjs';
export { parseTestIdKeys, parseScreenRegistrations, listScreenFiles, exportedNames, listPageFiles, pageDirective, pageModelPostHandlers } from './lib/feature-map/source-parsing.mjs';
export { loadFeatureMap, entryScreens, resolveFeature, resolveDriveFlow, listUiSourcePaths } from './lib/feature-map/map.mjs';
export { generateIndexMarkdown } from './lib/feature-map/index.mjs';
export { PENDING_ADMIN_CEILING, CONFIRM_ONLY_ADMIN_PAGES, GET_WRITES_ADMIN_PAGES } from './lib/feature-map/rules.mjs';

export function repoRootFrom(moduleUrl = import.meta.url) {
  return path.resolve(path.dirname(fileURLToPath(moduleUrl)), '..');
}

export function checkFeatureMap({ root, write = false } = {}) {
  const errors = [];
  const map = loadFeatureMap(root);
  const warnings = [];
  validateExclusions(root, map, errors);
  validateEntries(root, map, errors, warnings);
  validateMobileScreens(root, map, errors);
  validateTestIds(root, map, errors);
  validateWebPages(root, map, errors);
  validateSelectors(root, map, errors);
  const index = updateFeatureIndex(root, map, write, errors);
  return { ok: errors.length === 0, errors, warnings, map, index };
}

function printFlows(entry) {
  for (const flow of asList(entry?.flows)) {
    console.log(flow);
  }
}

function parseArgs(argv) {
  const args = { write: false, resolve: null, flows: null };
  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg === '--routes') {
      args.routes = true;
    } else if (arg === '--write') {
      args.write = true;
    } else if (arg === '--resolve') {
      args.resolve = argv[i + 1] ?? '';
      i += 1;
    } else if (arg === '--flows') {
      args.flows = argv[i + 1] ?? '';
      i += 1;
    } else {
      throw new Error(`Unknown argument: ${arg}`);
    }
  }
  return args;
}

export function main(argv = process.argv.slice(2), { root = repoRootFrom(), stdout = console.log, stderr = console.error } = {}) {
  const args = parseArgs(argv);
  const map = loadFeatureMap(root);
  if (args.resolve != null) {
    const entry = resolveFeature(map, args.resolve);
    if (!entry) {
      stderr(`Unknown feature '${args.resolve}'.`);
      return 1;
    }
    stdout(JSON.stringify(entry, null, 2));
    return 0;
  }
  if (args.flows != null) {
    const entry = resolveFeature(map, args.flows);
    if (!entry) {
      stderr(`Unknown feature '${args.flows}'.`);
      return 1;
    }
    printFlows(entry);
    return 0;
  }
  const result = checkFeatureMap({ root, write: args.write });
  if (args.routes) {
    const gaps = validateBrowserRoutes(root, result.map, result.errors);
    stdout(gaps.length + ' browser coverage exceptions:');
    gaps.forEach(gap => stdout(gap));
  }
  for (const warning of result.warnings) {
    stderr(`Warning: ${warning}`);
  }
  if (result.errors.length) {
    stderr(result.errors.join('\n'));
    return 1;
  }
  stdout(args.write ? 'Feature map index written.' : 'Feature map ok.');
  return 0;
}

// Node resolves the entry module through symlinks, while argv can retain the alias.
if (import.meta.main === undefined) {
  throw new Error('The feature-map checker requires Node 24 LTS with import.meta.main.');
}
if (import.meta.main) {
  process.exitCode = main();
}
