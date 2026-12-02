import assert from 'node:assert/strict';
import { test } from 'node:test';
import { mergeClients, parseClients } from './supported-mobile-clients.mjs';

const client = { id: 'android-1', commit: 'a'.repeat(40), evidence: 'https://github.com/RichardOrchardOrganisation/QueenZone.Modern/actions/runs/123' };
const registry = clients => JSON.stringify({ version: 1, clients });

test('accepts immutable client provenance', () => assert.deepEqual(parseClients(registry([client])), [client]));
test('rejects empty registries, moving refs, unsafe ids and missing provenance', () => {
  for (const clients of [[], [{ ...client, commit: 'main' }], [{ ...client, id: '../escape' }], [{ ...client, evidence: '' }], [client, client]]) {
    assert.throws(() => parseClients(registry(clients)));
  }
});
test('a removal or replacement still tests the base consumer in the same PR', () => {
  const replacement = { ...client, commit: 'b'.repeat(40) };
  assert.deepEqual(mergeClients([client], [replacement]), [client, replacement]);
  assert.deepEqual(mergeClients([client], []), [client]);
  assert.deepEqual(mergeClients([client], [client]), [client]);
});
