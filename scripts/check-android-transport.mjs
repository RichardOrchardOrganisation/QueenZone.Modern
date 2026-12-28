// Opt-in, app-independent diagnostic for #2751. Never reset a shared daemon.
import { spawnSync } from 'node:child_process';

const block = Buffer.alloc(65536 * 128);
const transfers = 16;

export function checkTransport(serial, run = spawnSync) {
  if (!/^emulator-[0-9]+$/.test(serial)) {
    throw new Error('Set ANDROID_SERIAL to the private emulator serial.');
  }
  for (let i = 1; i <= transfers; i++) {
    const result = run('adb', ['-s', serial, 'exec-out', 'dd if=/dev/zero bs=65536 count=128 2>/dev/null'],
      { timeout: 15000, maxBuffer: block.length + 65536 });
    const data = result.stdout;
    if (result.error || result.status !== 0 || !data?.equals(block)) {
      throw new Error(`ADB transfer ${i}/${transfers} failed (${result.error?.code ?? result.signal ?? result.status}). ` +
        `Received ${data?.length ?? 0} bytes, expected ${block.length} zero bytes.`);
    }
  }
  return transfers * block.length;
}

if (import.meta.main) {
  try {
    console.log(`Verified ${checkTransport(process.env.ANDROID_SERIAL)} bytes in ${transfers} ADB transfers.`);
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
