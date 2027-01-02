import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { asList, readText, normalizeNewlines } from './files.mjs';
import { MOBILE_AREAS, WEB_AREAS, CONFIRM_ONLY_ADMIN_PAGES, PENDING_ADMIN_CEILING } from './rules.mjs';

export function generateIndexMarkdown(map) {
  const lines = [
    '# Feature map',
    '',
    'Machine-readable map of every mobile screen and web page (public, member and admin).',
    'Agents and the verify skills read these JSON files; do not hand-edit this index.',
    'Regenerate with `node scripts/check-feature-map.mjs --write`.',
    '',
    'Mobile `testIds` are keys from `src/QueenZone.Mobile/src/test/testIds.ts`; `flows` are Maestro paths.',
    'Web `selectors` map stable `#id` or `[data-testid="value"]` locators in sources or Pages/Shared.',
    'Web entries with no mapped identifiers require `selectorsReason`: explain role/text locators,',
    'a mapping gap, or handler/redirect behaviour. Empty selectors do not imply missing tests.',
    'Prefer role and text locators for clear headings and links; add identifiers only for fragile locators.',
    '`specs` links test files; it does not certify coverage. `--write` only regenerates this index.',
    '',
    'The [browser route inventory](browser-routes.json) maps page templates to exact NUnit cases.',
    'Run `node scripts/check-feature-map.mjs --routes` to report gaps and check route changes.',
    'See [browser coverage](../architecture/testing-policy.md#browser-route-coverage) for the discovery check.',
    '',
    'Admin entries require `signIn: "admin"`, at least one spec, and an `admin` block with',
    '`actions` (handler names without OnPost/Async; plain OnPost is Post), `verification`',
    '(none, confirm-only or fixture-record), `externalEffects`, `getWrites`, and optional `notes`.',
    'Proof uses a local Testing host with `X-Test-User-Email: admin@test.local` on `127.0.0.1` only.',
    'The following pages require confirm-only verification:',
    ...Object.entries(CONFIRM_ONLY_ADMIN_PAGES).map(([pattern, reason]) => `- \`${pattern}\` — ${reason}`),
    '',
  ];

  lines.push(...renderSurface('Mobile', MOBILE_AREAS, map.mobile));
  lines.push(...renderSurface('Web', WEB_AREAS, map.web));
  lines.push('## Excluded', '');
  if (map.excluded.length === 0) {
    lines.push('_None._');
  }
  for (const item of map.excluded) {
    lines.push(`- \`${item.pattern}\` — ${item.reason}`);
  }
  lines.push('');
  lines.push(`## Pending admin areas (ceiling ${PENDING_ADMIN_CEILING})`, '');
  const pending = Array.isArray(map.pendingAdminAreas) ? map.pendingAdminAreas : [];
  lines.push(...(pending.length ? pending.map((pattern) => `- \`${pattern}\``) : ['_None._']), '');
  return `${lines.join('\n')}`;
}

export function updateFeatureIndex(root, map, write, errors) {
  const indexPath = path.join(root, 'docs/feature-map/README.md');
  const expected = generateIndexMarkdown(map);
  const actual = existsSync(indexPath) ? normalizeNewlines(readText(indexPath)) : '';
  if (write) {
    mkdirSync(path.dirname(indexPath), { recursive: true });
    writeFileSync(indexPath, expected.endsWith('\n') ? expected : `${expected}\n`);
  } else if (normalizeNewlines(actual) !== normalizeNewlines(expected.endsWith('\n') ? expected : `${expected}\n`)) {
    errors.push('docs/feature-map/README.md is stale. Run node scripts/check-feature-map.mjs --write.');
  }

  return expected;
}
function renderSurface(title, areas, documents) {
  const lines = [`## ${title}`, ''];
  for (const area of areas) {
    const entries = asList(documents[area]?.entries).slice().sort((a, b) => String(a.id).localeCompare(String(b.id)));
    lines.push(`### ${area}`, '');
    lines.push(...(entries.length ? entries.map(renderEntry) : ['_No entries._']), '');
  }
  return lines;
}

function renderEntry(entry) {
  const target = entry.screen
    ? asList(entry.screen).join(', ')
    : [entry.page, entry.url].filter(Boolean).join(' — ');
  const targetLabel = target ? ' (' + target + ')' : '';
  return `- \`${entry.id}\` — ${entry.name || entry.id}${targetLabel}`;
}
