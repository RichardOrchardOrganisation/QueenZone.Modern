import { spawnSync } from 'node:child_process';
import { accessSync, constants, statSync } from 'node:fs';
import { homedir } from 'node:os';
import { isAbsolute, join } from 'node:path';

const defaultTimeoutMs = 60_000;
const knownPwshExecutables = [
  '/usr/bin/pwsh',
  '/usr/local/bin/pwsh',
  '/opt/microsoft/powershell/7/pwsh',
  '/opt/homebrew/bin/pwsh',
  join(homedir(), '.local', 'bin', 'pwsh'),
];

function resolveTimeoutMs(explicit) {
  if (explicit != null) {
    return explicit;
  }

  const configured = Number.parseInt(process.env.QZ_PWSH_TEST_TIMEOUT_MS ?? '', 10);
  return Number.isFinite(configured) && configured > 0 ? configured : defaultTimeoutMs;
}

function isExecutable(file) {
  try {
    accessSync(file, constants.X_OK);
    return statSync(file).isFile();
  } catch {
    return false;
  }
}

// Keep the absolute-location policy from #2168. Never search the caller's PATH.
export function resolvePwshExecutable(configured = process.env.PWSH, usable = isExecutable) {
  if (configured && isAbsolute(configured)) {
    return configured;
  }

  const found = knownPwshExecutables.find(candidate => isAbsolute(candidate) && usable(candidate));
  if (found) {
    return found;
  }

  throw new Error(
    `pwsh not found. Set PWSH to an absolute path or install PowerShell in a supported system location or ~/.local/bin.`,
  );
}

export function spawnPwsh(args, options = {}) {
  return spawnSync(resolvePwshExecutable(), ['-NoProfile', ...args], {
    ...options,
    timeout: resolveTimeoutMs(options.timeout),
  });
}
