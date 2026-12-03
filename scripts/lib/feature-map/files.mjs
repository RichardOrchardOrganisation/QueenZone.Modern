import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';

export function toPosix(filePath) {
  return String(filePath || '').replaceAll('\\', '/');
}

/** Locale-independent order, including values that need string conversion. */
export function compareText(left, right) {
  const a = String(left);
  const b = String(right);
  if (a < b) {
    return -1;
  }
  if (a > b) {
    return 1;
  }
  return 0;
}

export function normalizeNewlines(text) {
  return String(text || '').replaceAll('\r\n', '\n');
}

export function walkFiles(dir, predicate, out = []) {
  if (!existsSync(dir)) {
    return out;
  }
  for (const name of readdirSync(dir)) {
    const full = path.join(dir, name);
    const stat = statSync(full);
    if (stat.isDirectory()) {
      walkFiles(full, predicate, out);
    } else if (predicate(full, name)) {
      out.push(full);
    }
  }
  return out;
}

export function readText(filePath) {
  return readFileSync(filePath, 'utf8');
}

export function asList(value) {
  if (value == null) {
    return [];
  }
  return Array.isArray(value) ? value : [value];
}

export function minimatchPrefix(relativePosix, pattern) {
  const spec = String(pattern || '').replaceAll('\\', '/');
  if (spec.endsWith('/**')) {
    const prefix = spec.slice(0, -3);
    return relativePosix === prefix || relativePosix.startsWith(`${prefix}/`);
  }
  return relativePosix === spec;
}

export function isNonBlankString(value) {
  return typeof value === 'string' && Boolean(value.trim());
}

export function isRecord(value) {
  if (!value || typeof value !== 'object') return false;
  return !Array.isArray(value);
}

export function isStringArray(value) {
  return Array.isArray(value) && value.every((item) => typeof item === 'string');
}
