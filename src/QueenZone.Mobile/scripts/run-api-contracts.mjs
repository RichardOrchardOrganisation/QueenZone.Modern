/**
 * Run the mobile API consumer-contract suite against a live Testing host.
 * Requires QUEENZONE_MOBILE_CONTRACT_FIXTURE (or contracts/host.json) written
 * by the ASP.NET Testing bootstrap.
 */
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const mobileRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const clientRoot = process.env.QUEENZONE_CONTRACT_CLIENT_ROOT ?? mobileRoot;
const contractsDir = path.join(clientRoot, 'contracts');
const registerHooks = path.join(contractsDir, 'register-hooks.mjs');
const suite = path.join(contractsDir, 'consumer.test.ts');

const result = spawnSync(
  process.execPath,
  [
    '--experimental-strip-types',
    '--disable-warning=MODULE_TYPELESS_PACKAGE_JSON',
    '--import',
    pathToFileURL(registerHooks).href,
    '--test',
    '--test-reporter=spec',
    suite,
  ],
  { cwd: clientRoot, stdio: 'inherit', env: process.env },
);

process.exit(result.status ?? 1);
