import { readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { resolveGitExecutable } from './lib/git-executable.mjs';

const registry = 'config/supported-mobile-clients.json';

export function parseClients(text) {
  const value = JSON.parse(text);
  if (value.version !== 1 || !Array.isArray(value.clients) || value.clients.length === 0) {
    throw new Error('Supported mobile clients require version 1 and a nonempty clients array.');
  }
  const ids = new Set();
  for (const client of value.clients) {
    if (!/^[a-z0-9-]+$/.test(client.id ?? '') || !/^[a-f0-9]{40}$/.test(client.commit ?? '') ||
        !/^https:\/\/github\.com\/RichardOrchardOrganisation\/QueenZone\.Modern\/actions\/runs\/\d+$/.test(client.evidence ?? '')) {
      throw new Error('Each client needs a safe id, immutable commit SHA and upload-run evidence.');
    }
    if (ids.has(client.id)) throw new Error(`Duplicate supported client: ${client.id}`);
    ids.add(client.id);
  }
  return value.clients;
}

// Test both registries: a PR cannot erase the old consumer and pass against only its replacement.
export function mergeClients(base, candidate) {
  return [...new Map([...base, ...candidate].map(client => [client.commit, client])).values()];
}

function git(args) {
  const result = spawnSync(resolveGitExecutable(), args, { encoding: 'utf8', timeout: 30000 });
  if (result.error || result.status !== 0) throw new Error(`Cannot read supported clients from Git: ${result.error?.message ?? result.stderr}`);
  return result.stdout;
}

export function main(args) {
  if (args.length !== 2 || args[0] !== '--base' || !/^[a-f0-9]{40}$/.test(args[1])) {
    throw new Error('Usage: node scripts/supported-mobile-clients.mjs --base <40-character SHA>');
  }
  const candidate = parseClients(readFileSync(registry, 'utf8'));
  const exists = git(['ls-tree', '--name-only', args[1], '--', registry]).trim();
  const base = exists ? parseClients(git(['show', `${args[1]}:${registry}`])) : [];
  for (const client of mergeClients(base, candidate)) console.log(`${client.id}\t${client.commit}`);
}

if (import.meta.main === undefined) {
  throw new Error('This mobile check requires Node 24 LTS with import.meta.main.');
}
if (import.meta.main) {
  try { main(process.argv.slice(2)); }
  catch (error) { console.error(error.message); process.exitCode = 1; }
}
