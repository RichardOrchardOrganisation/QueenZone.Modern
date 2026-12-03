import path from 'node:path';
import { readText, toPosix, minimatchPrefix, isNonBlankString } from './files.mjs';
import { listPageFiles, pageDirective } from './source-parsing.mjs';
import { PENDING_ADMIN_CEILING } from './rules.mjs';

export function isAdminPattern(pattern) {
  if (typeof pattern !== 'string') return false;
  if (!pattern.startsWith('Pages/Admin/') || pattern.includes('\\')) return false;
  return !pattern.split('/').some((part) => part === '..' || part === '.');
}

export function validateExclusions(root, map, errors) {
  validateExcludedBlocks(map.excluded, errors);
  validatePendingAdminAreas(root, map, errors);
}

function validateExcludedBlocks(excluded, errors) {
  for (const item of excluded) {
    if (!isNonBlankString(item?.pattern) || !isNonBlankString(item?.reason)) {
      errors.push('Each excluded block needs pattern and reason.');
    }
    if (toPosix(item?.pattern).startsWith('Pages/Admin')) {
      errors.push('Admin pages may not be excluded; map them or list the area in pendingAdminAreas');
    }
  }
}

function validatePendingAdminAreas(root, map, errors) {
  const pending = map.pendingAdminAreas;
  if (!Array.isArray(pending)) {
    errors.push('pendingAdminAreas must be an array.');
    return;
  }
  if (pending.length > PENDING_ADMIN_CEILING) {
    errors.push(`pendingAdminAreas exceeds ceiling ${PENDING_ADMIN_CEILING}.`);
  }
  const webRoot = path.join(root, 'src/QueenZone.Web');
  const pages = listPageFiles(path.join(webRoot, 'Pages'))
    .filter((file) => pageDirective(readText(file)))
    .map((file) => toPosix(path.relative(webRoot, file)));
  const mapped = new Set(map.entries.map((entry) => toPosix(entry.page)));
  const seen = new Set();
  for (const pattern of pending) {
    if (seen.has(pattern)) {
      errors.push(`Duplicate pending admin pattern ${pattern}.`);
    }
    seen.add(pattern);
    validatePendingPattern(pattern, pages, mapped, errors);
  }
}

function validatePendingPattern(pattern, pages, mapped, errors) {
  if (!isAdminPattern(pattern)) {
    errors.push(`Pending admin pattern ${pattern} must be under Pages/Admin/.`);
    return;
  }
  const matches = pages.filter((page) => minimatchPrefix(page, pattern));
  if (matches.length === 0) {
    errors.push(`Pending admin pattern ${pattern} matches no page files.`);
  }
  for (const page of matches.filter((page) => mapped.has(page))) {
    errors.push(`Pending admin pattern ${pattern} matches mapped page ${page}.`);
  }
}
