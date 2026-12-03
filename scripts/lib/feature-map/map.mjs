import { existsSync } from 'node:fs';
import path from 'node:path';
import { asList, readText, toPosix } from './files.mjs';
import { MOBILE_AREAS, WEB_AREAS } from './rules.mjs';

function loadJsonFile(filePath) {
  try {
    return JSON.parse(readText(filePath));
  } catch (error) {
    throw new Error(`${toPosix(filePath)} is not valid JSON: ${error.message}`);
  }
}

export function loadFeatureMap(root) {
  const mapRoot = path.join(root, 'docs', 'feature-map');
  const excludedPath = path.join(mapRoot, 'excluded.json');
  const excluded = existsSync(excludedPath) ? asList(loadJsonFile(excludedPath).excluded) : [];
  const pendingPath = path.join(mapRoot, 'pending-admin.json');
  const pendingAdminAreas = existsSync(pendingPath) ? loadJsonFile(pendingPath).pendingAdminAreas : [];

  const entries = [];
  const files = [];
  const loadArea = (surface, area) => {
    const rel = `docs/feature-map/${surface}/${area}.json`;
    const full = path.join(root, rel);
    files.push(rel);
    if (!existsSync(full)) {
      throw new Error(`Missing feature-map file ${rel}.`);
    }
    const doc = loadJsonFile(full);
    const areaEntries = asList(doc.entries);
    for (const entry of areaEntries) {
      entries.push({ ...entry, _surface: surface, _area: area, _file: rel });
    }
    return doc;
  };

  const mobile = {};
  const web = {};
  for (const area of MOBILE_AREAS) {
    mobile[area] = loadArea('mobile', area);
  }
  for (const area of WEB_AREAS) {
    web[area] = loadArea('web', area);
  }

  return { root: mapRoot, excluded, pendingAdminAreas, entries, files, mobile, web };
}

export function entryScreens(entry) {
  return asList(entry.screen).filter(Boolean);
}

export function resolveFeature(map, idOrAlias) {
  const needle = String(idOrAlias || '').trim();
  if (!needle) {
    return null;
  }
  const exact = map.entries.find((entry) => entry.id === needle);
  if (exact) {
    return exact;
  }
  return (
    map.entries.find((entry) => asList(entry.aliases).includes(needle)) ||
    map.entries.find((entry) => {
      const drive = entry.drive;
      if (typeof drive === 'string') {
        return drive === needle;
      }
      if (drive && typeof drive === 'object') {
        return Object.prototype.hasOwnProperty.call(drive, needle);
      }
      return false;
    }) ||
    null
  );
}

export function resolveDriveFlow(entry, flowName) {
  if (!entry) return null;
  const drive = entry.drive;
  if (drive && typeof drive === 'object') {
    if (drive[flowName]) return drive[flowName];
  }
  // String drive names, aliases and unknown names all fall back to the first flow.
  return asList(entry.flows)[0] || null;
}

export function listUiSourcePaths(map) {
  const sources = new Set();
  for (const entry of map.entries) {
    if (entry._surface !== 'mobile') {
      continue;
    }
    for (const source of asList(entry.sources)) {
      sources.add(toPosix(source));
    }
  }
  return sources;
}
