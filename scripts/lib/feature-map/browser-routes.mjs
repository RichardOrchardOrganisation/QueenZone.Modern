import path from 'node:path';
import { readText, toPosix } from './files.mjs';
import { listPageFiles, pageDirective } from './source-parsing.mjs';

const inventory = 'docs/feature-map/browser-routes.json';
const kinds = new Set(['page-load', 'workflow', 'confirm-only', 'redirect']);
const suites = new Set(['Deterministic', 'RealData', 'DevJourney', 'DeployedAuth']);

export function routeTemplates(page, template) {
  if (template.startsWith('/')) return [template];
  if (template.startsWith('~/')) return [template.slice(1)];
  const stem = page.slice('Pages'.length, -'.cshtml'.length);
  const paths = [stem];
  if (stem.endsWith('/Index')) paths.push(stem.slice(0, -6));
  return paths.map(base => (template ? base + '/' + template : base || '/'));
}

// Sibling PRs can merge in either order. Only an explicitly reviewed case can
// replace an exception, and only once that same page has the corresponding mapping.
export function mappedCase(row, map) {
  const candidate = row.whenMapped;
  if (!candidate || row.kind !== 'exception') return false;
  return map.entries.some(entry => {
    if (entry._surface !== 'web') return false;
    if (candidate.suite === 'RealData') {
      return (entry.page === row.page || entry.realDataPages?.includes(row.page))
        && entry.realDataCases?.includes(candidate.test);
    }
    const fixture = String(candidate.test).split('.')[0];
    return entry.page === row.page && entry.specs?.includes('tests/QueenZone.Web.E2E/' + fixture + '.cs');
  });
}

function checkEvidence(row, errors) {
  const where = row.page + ' ' + row.route;
  if (row.kind === 'exception') {
    if (!row.reason?.trim() || !/^#[1-9]\d*$/.test(row.followUp) || row.test || row.suite) {
      errors.push(where + ': give the exception a reason and #issue, or replace it with a browser case.');
    }
    if ('whenMapped' in row) {
      if (!['Deterministic', 'RealData'].includes(row.whenMapped?.suite) || !kinds.has(row.whenMapped?.kind)) {
        errors.push(where + ': specify an exact pending Deterministic or RealData case.');
      } else {
        const { kind, suite, test } = row.whenMapped;
        checkEvidence({ page: row.page, route: row.route, kind, suite, test }, errors);
      }
    }
    return;
  }
  if ('whenMapped' in row || !kinds.has(row.kind) || !suites.has(row.suite) || !/^\w+\.\w+(\(.*\))?$/.test(row.test)
      || 'reason' in row || 'followUp' in row) {
    errors.push(where + ': specify coverage kind, suite and exact Fixture.TestCase without exception fields.');
  }
}

function checkMappedUrl(entry, routes, errors) {
  // Handler entries navigate to a parent form. Their actual POST template is checked in the inventory.
  if (entry.kind === 'handler' || !routes.length || typeof entry.url !== 'string') return;
  const segments = entry.url.split('/');
  const matches = routes.some(route => {
    const parts = route.split('/');
    return parts.length === segments.length && parts.every((part, i) => {
      if (!part.startsWith('{')) return part === segments[i];
      if (!segments[i].startsWith('{')) return segments[i].length > 0;
      const name = value => value.split(/[:?}]/)[0];
      return name(part) === name(segments[i]);
    });
  });
  if (!matches) errors.push(entry.page + ': update ' + entry.id + ' url to match ' + routes.join(' or '));
}

export function checkBrowserRoutes(root, map, rows, errors) {
  const web = path.join(root, 'src/QueenZone.Web');
  const pages = new Map();
  const missing = new Set();
  for (const file of listPageFiles(path.join(web, 'Pages'))) {
    const directive = pageDirective(readText(file));
    if (!directive) continue;
    const page = toPosix(path.relative(web, file));
    const routes = routeTemplates(page, directive.url);
    pages.set(page, routes);
    for (const route of routes) missing.add(page + ' ' + route);
  }
  for (const entry of map.entries.filter(e => e._surface === 'web')) {
    if (!pages.has(entry.page)) errors.push(entry.id + ': remove stale page ' + entry.page);
    else checkMappedUrl(entry, pages.get(entry.page), errors);
  }
  for (const row of rows) {
    const key = row.page + ' ' + row.route;
    if (!missing.delete(key)) errors.push(key + ': remove duplicate or stale entry in ' + inventory);
    checkEvidence(row, errors);
  }
  for (const key of missing) errors.push(key + ': add a case or a reviewed exception to ' + inventory);
}

export function validateBrowserRoutes(root, map, errors) {
  const rows = JSON.parse(readText(path.join(root, inventory)));
  checkBrowserRoutes(root, map, rows, errors);
  return rows.filter(row => row.kind === 'exception' && !mappedCase(row, map))
    .map(row => row.page + ' ' + row.route + ' — ' + row.reason + ' ' + row.followUp);
}
