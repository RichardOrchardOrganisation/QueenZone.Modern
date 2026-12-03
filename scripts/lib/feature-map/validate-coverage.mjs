import { existsSync } from 'node:fs';
import path from 'node:path';
import { asList, toPosix, readText, walkFiles, minimatchPrefix } from './files.mjs';
import { entryScreens } from './map.mjs';
import { isAdminPattern } from './validate-exclusions.mjs';
import { parseScreenRegistrations, parseTestIdKeys, listScreenFiles, exportedNames, listPageFiles, pageDirective, parseWebSelector, hasHtmlAttribute } from './source-parsing.mjs';

function isLeafScreenComponent(name) {
  return name.endsWith('Screen') || name === 'SearchRouteScreen';
}

export function validateMobileScreens(root, map, errors) {
  const stacksPath = path.join(root, 'src/QueenZone.Mobile/src/navigation/stacks.tsx');
  const rootNavPath = path.join(root, 'src/QueenZone.Mobile/src/navigation/RootNavigator.tsx');
  const { registrations, usedComponents } = parseScreenRegistrations(readText(stacksPath), readText(rootNavPath));
  const mappedScreens = new Set(map.entries.flatMap(entryScreens));
  validateScreenRegistrations(registrations, mappedScreens, errors);
  validateScreenFiles(root, map, usedComponents, errors);
}

function validateScreenRegistrations(registrations, mappedScreens, errors) {
  for (const registration of registrations) {
    if (!isLeafScreenComponent(registration.component)) continue;
    if (!mappedScreens.has(registration.screen)) {
      errors.push(`Unmapped screen registration ${registration.screen} (${registration.component}).`);
    }
  }
}

export function validateTestIds(root, map, errors) {
  const testIdsPath = path.join(root, 'src/QueenZone.Mobile/src/test/testIds.ts');
  const testIdKeys = parseTestIdKeys(readText(testIdsPath));
  for (const entry of map.entries.filter((item) => item._surface === 'mobile')) {
    validateEntryTestIds(entry, testIdKeys, errors);
  }
}

function validateEntryTestIds(entry, testIdKeys, errors) {
  for (const key of asList(entry.testIds)) {
    if (!testIdKeys.has(key)) {
      errors.push(`${entry.id}: testIds key '${key}' is missing from testIds.ts.`);
    }
  }
}

export function validateWebPages(root, map, errors) {
  const webRoot = path.join(root, 'src/QueenZone.Web');
  const mappedPages = new Set(map.entries.filter((entry) => entry.page).map((entry) => toPosix(entry.page)));
  for (const file of listPageFiles(path.join(webRoot, 'Pages'))) {
    if (!pageDirective(readText(file))) continue;
    const page = toPosix(path.relative(webRoot, file));
    if (isDeferredPage(page, map)) continue;
    if (!mappedPages.has(page)) {
      errors.push(`Unmapped Razor page ${page}.`);
    }
  }
}

function isDeferredPage(page, map) {
  const excluded = map.excluded.some((item) => minimatchPrefix(page, item?.pattern));
  const pending = Array.isArray(map.pendingAdminAreas) && map.pendingAdminAreas.some((pattern) =>
    isAdminPattern(pattern) && minimatchPrefix(page, pattern));
  return excluded || pending;
}

export function validateSelectors(root, map, errors) {
  const sharedDir = path.join(root, 'src/QueenZone.Web/Pages/Shared');
  const sharedText = walkFiles(sharedDir, (full, name) => name.endsWith('.cshtml'))
    .map((file) => readText(file))
    .join('\n');
  for (const entry of map.entries.filter((item) => item._surface === 'web')) {
    validateEntrySelectors(root, entry, sharedText, errors);
  }
}

function validateEntrySelectors(root, entry, sharedText, errors) {
  for (const selector of asList(entry.selectors)) {
    const attribute = parseWebSelector(selector);
    if (!attribute) {
      errors.push(`${entry.id}: selector '${selector}' must be #id or [data-testid="value"].`);
      continue;
    }
    const inSources = asList(entry.sources).some((source) => {
      const full = path.join(root, source);
      return existsSync(full) && hasHtmlAttribute(readText(full), attribute);
    });
    if (!inSources && !hasHtmlAttribute(sharedText, attribute)) {
      errors.push(`${entry.id}: selector '${selector}' was not found in sources or Pages/Shared.`);
    }
  }
}

function validateScreenFiles(root, map, usedComponents, errors) {
  const screensDir = path.join(root, 'src/QueenZone.Mobile/src/screens');
  const mappedSourceFiles = new Set(map.entries.flatMap((entry) => asList(entry.sources).map(toPosix)));
  for (const file of listScreenFiles(screensDir)) {
    const rel = toPosix(path.relative(root, file));
    const names = exportedNames(readText(file));
    const registered = [...names].some((name) => usedComponents.has(name));
    if (!registered && !mappedSourceFiles.has(rel)) {
      errors.push(`Screen file is not registered or mapped: ${rel}.`);
    }
  }
}
