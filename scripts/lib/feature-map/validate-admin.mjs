import { asList, toPosix, minimatchPrefix, isNonBlankString, isRecord, isStringArray } from './files.mjs';
import { pageModelPostHandlers } from './source-parsing.mjs';
import { CONFIRM_ONLY_ADMIN_PAGES, GET_WRITES_ADMIN_PAGES } from './rules.mjs';

export function validateAdminEntry(root, entry, errors, warnings) {
  const page = toPosix(entry.page);
  if (entry._surface !== 'web' || !page.startsWith('Pages/Admin/')) return;
  if (entry.signIn !== 'admin') {
    errors.push(`${entry.id}: Admin pages require signIn admin.`);
  }
  if (!hasAdminSpecs(entry.specs)) {
    errors.push(`${entry.id}: Admin pages require at least one spec.`);
  }
  validateAdminMetadata(entry, errors);
  validateAdminHandlers(root, entry, errors, warnings);
}

function hasAdminSpecs(specs) {
  if (!Array.isArray(specs) || specs.length === 0) return false;
  return specs.every(isNonBlankString);
}

function validateAdminMetadata(entry, errors) {
  const admin = entry.admin;
  if (!isRecord(admin)) {
    errors.push(`${entry.id}: Admin pages require an admin object.`);
    return;
  }
  const rules = [
    [isStringArray(admin.actions), 'admin.actions must be a string array.'],
    [isStringArray(admin.externalEffects), 'admin.externalEffects must be a string array.'],
    [['none', 'confirm-only', 'fixture-record'].includes(admin.verification), 'admin.verification must be none|confirm-only|fixture-record.'],
    [typeof admin.getWrites === 'boolean', 'admin.getWrites must be a boolean.'],
    [!Object.hasOwn(admin, 'notes') || typeof admin.notes === 'string', 'admin.notes must be a string.'],
  ];
  for (const [valid, message] of rules) {
    if (!valid) errors.push(`${entry.id}: ${message}`);
  }
}

function validateAdminHandlers(root, entry, errors, warnings) {
  if (!isRecord(entry.admin)) return;
  validatePostActions(entry, pageModelPostHandlers(root, toPosix(entry.page)), errors);
  validateAdminPagePolicy(entry, errors);
  if (needsFixtureRecordWarning(entry.admin)) {
    warnings.push(`${entry.id}: confirm the spec only completes on records it created.`);
  }
}

function validatePostActions(entry, handlers, errors) {
  const admin = entry.admin;
  if (handlers.length && admin.verification === 'none') {
    errors.push(`${entry.id}: verification none is not allowed with OnPost handlers.`);
  }
  for (const handler of handlers) {
    const action = handler.replace(/^OnPost/, '').replace(/Async$/, '') || 'Post';
    if (!Array.isArray(admin.actions) || !admin.actions.includes(action)) {
      errors.push(`${entry.id}: admin.actions is missing handler ${action} (${handler}).`);
    }
  }
}

function validateAdminPagePolicy(entry, errors) {
  const page = toPosix(entry.page);
  for (const [pattern, reason] of Object.entries(CONFIRM_ONLY_ADMIN_PAGES)) {
    if (minimatchPrefix(page, pattern) && entry.admin.verification !== 'confirm-only') {
      errors.push(`${entry.id}: ${entry.page} requires confirm-only verification: ${reason}.`);
    }
  }
  if (GET_WRITES_ADMIN_PAGES.includes(page) && entry.admin.getWrites !== true) {
    errors.push(`${entry.id}: ${entry.page} requires getWrites true (GET writes an audit row).`);
  }
}

function needsFixtureRecordWarning(admin) {
  if (admin.verification !== 'fixture-record') return false;
  return asList(admin.actions).some((action) =>
    typeof action === 'string' && /delete|ban|suspend|publish|hide|reject|purge/i.test(action));
}
