import { existsSync } from 'node:fs';
import path from 'node:path';
import { asList, toPosix, isNonBlankString } from './files.mjs';
import { entryScreens } from './map.mjs';
import { SIGN_IN } from './rules.mjs';
import { validateAdminEntry } from './validate-admin.mjs';

export function validateEntries(root, map, errors, warnings) {
  const ids = new Set();
  for (const entry of map.entries) {
    if (!entry.id || typeof entry.id !== 'string') {
      errors.push(`${entry._file}: an entry is missing id.`);
      continue;
    }
    if (ids.has(entry.id)) {
      errors.push(`Duplicate feature id ${entry.id}.`);
    }
    ids.add(entry.id);
    validateEntryMetadata(entry, errors);
    validateWebEntry(entry, errors);
    validateAdminEntry(root, entry, errors, warnings);
    validateEntryFiles(root, entry, errors);
  }
}

function validateEntryMetadata(entry, errors) {
  if (!entry.name) {
    errors.push(`${entry.id}: missing name.`);
  }
  if (!Array.isArray(entry.aliases)) {
    errors.push(`${entry.id}: aliases must be an array.`);
  }
  if (!entry.entry) {
    errors.push(`${entry.id}: missing entry (user path).`);
  }
  if (!Array.isArray(entry.sources) || entry.sources.length === 0) {
    errors.push(`${entry.id}: sources[] is required.`);
  }
  if (!SIGN_IN.has(entry.signIn)) {
    errors.push(`${entry.id}: signIn must be none|member|admin.`);
  }
  if (entry._surface === 'mobile' && entryScreens(entry).length === 0) {
    errors.push(`${entry.id}: mobile entries need screen.`);
  }
}

function validateWebOnlyFields(entry, errors) {
  for (const field of ['testIds', 'flows']) {
    if (Object.hasOwn(entry, field)) {
      errors.push(`${entry.id}: ${field} is mobile-only; web entries use selectors and specs.`);
    }
  }
}

function validateWebEntry(entry, errors) {
  if (entry._surface !== 'web') return;
  validateWebOnlyFields(entry, errors);
  validateSelectorMetadata(entry, errors);
  if (!entry.page) {
    errors.push(`${entry.id}: web entries need page.`);
  }
  if (typeof entry.url !== 'string') {
    errors.push(`${entry.id}: web entries need url.`);
  }
  if (isHandlerPage(entry.page) && entry.kind !== 'handler') {
    errors.push(`${entry.id}: Logout and */Action pages must set kind: handler.`);
  }
}

function validateSelectorMetadata(entry, errors) {
  if (!Array.isArray(entry.selectors)) {
    errors.push(`${entry.id}: web selectors must be an array.`);
  }
  if (asList(entry.selectors).length === 0 && !isNonBlankString(entry.selectorsReason)) {
    errors.push(`${entry.id}: empty web selectors require selectorsReason.`);
  }
}

function isHandlerPage(page) {
  const name = toPosix(page || '');
  return name.endsWith('/Action.cshtml') || name.endsWith('/Logout.cshtml');
}

function validateEntryFiles(root, entry, errors) {
  for (const [field, label] of [['sources', 'source'], ['flows', 'flow'], ['specs', 'spec']]) {
    validateReferencedFiles(root, `${entry.id}: ${label}`, asList(entry[field]), errors);
  }
  if (entry.recipe) {
    validateReferencedFiles(root, `${entry.id}: recipe`, [entry.recipe], errors);
  }
  validateDriveFiles(root, entry, errors);
}

function validateReferencedFiles(root, subject, files, errors) {
  for (const file of files) {
    if (!existsSync(path.join(root, file))) {
      errors.push(`${subject} missing ${file}.`);
    }
  }
}

function validateDriveFiles(root, entry, errors) {
  if (!entry.drive || typeof entry.drive !== 'object') return;
  for (const [name, flow] of Object.entries(entry.drive)) {
    validateReferencedFiles(root, `${entry.id}: drive.${name}`, [flow], errors);
  }
}
