import test from 'node:test';
import assert from 'node:assert/strict';
import { checkTransport } from './check-android-transport.mjs';

const serial = 'emulator-5558';
const zeros = Buffer.alloc(8388608);

test('targets only the explicit emulator and verifies every transfer', () => {
  for (const other of [undefined, '', 'phone', 'emulator-5558 extra']) {
    assert.throws(() => checkTransport(other, assert.fail), /ANDROID_SERIAL/);
  }
  let calls = 0;
  assert.equal(checkTransport(serial, (tool, args, opts) => {
    calls++;
    assert.equal(tool, 'adb');
    assert.deepEqual(args, ['-s', serial, 'exec-out', 'dd if=/dev/zero bs=65536 count=128 2>/dev/null']);
    assert.ok(opts.timeout > 0);
    return { status: 0, stdout: zeros };
  }), 134217728);
  assert.equal(calls, 16);
});

test('stops at the first short read even when adb exits successfully (#2751)', () => {
  let calls = 0;
  assert.throws(() => checkTransport(serial, () => ({
    status: 0, stdout: ++calls === 1 ? zeros : zeros.subarray(0, 5216256),
  })), /transfer 2\/16 failed .*5216256 bytes/);
  assert.equal(calls, 2);
});

test('fails closed on corrupt data, timeout and adb failure without printing device output', () => {
  const corrupt = Buffer.from(zeros);
  corrupt[0] = 1;
  for (const result of [
    { status: 0, stdout: corrupt }, { error: { code: 'ETIMEDOUT' } }, { status: 1, stdout: zeros },
  ]) {
    assert.throws(() => checkTransport(serial, () => ({ ...result, stderr: 'private' })),
      error => /transfer 1\/16 failed/.test(error.message) && !error.message.includes('private'));
  }
});
