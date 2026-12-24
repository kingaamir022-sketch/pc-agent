import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import {
  LIMITS, checkControllerAuth, sha256Hex, timingSafeEqual,
} from '../src/logic.js';
import {
  DEVICE_ID, FakeSocket, assertRelayError, commandEnvelope, makeCore, pairDevice,
} from './helpers.js';

test('sha256Hex matches FIPS vectors and node:crypto', () => {
  assert.equal(sha256Hex(''),
    'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855');
  assert.equal(sha256Hex('abc'),
    'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad');
  for (const s of ['pc-agent', 'XXXX-XXXX', 'a'.repeat(1000), 'اردو ✓']) {
    assert.equal(sha256Hex(s), createHash('sha256').update(s, 'utf8').digest('hex'));
  }
  const bytes = new Uint8Array([0, 1, 2, 250, 255]);
  assert.equal(sha256Hex(bytes), createHash('sha256').update(bytes).digest('hex'));
});

test('timingSafeEqual: equality, inequality, length, types', () => {
  assert.equal(timingSafeEqual('secret-token', 'secret-token'), true);
  assert.equal(timingSafeEqual('secret-token', 'secret-tokeN'), false);
  assert.equal(timingSafeEqual('short', 'much-longer-value'), false);
  assert.equal(timingSafeEqual('', ''), true);
  assert.equal(timingSafeEqual(null, 'x'), false);
  assert.equal(timingSafeEqual('x', undefined), false);
});

test('controller auth: Bearer required, exact token, fail closed', () => {
  const token = 'a'.repeat(64);
  assert.equal(checkControllerAuth(`Bearer ${token}`, token), true);
  assert.equal(checkControllerAuth(`bearer ${token}`, token), true);
  assert.equal(checkControllerAuth(`Bearer ${'b'.repeat(64)}`, token), false);
  assert.equal(checkControllerAuth(token, token), false); // no Bearer scheme
  assert.equal(checkControllerAuth('Bearer', token), false);
  assert.equal(checkControllerAuth('', token), false);
  assert.equal(checkControllerAuth(null, token), false);
  assert.equal(checkControllerAuth(`Bearer ${token}`, ''), false); // no secret set
  assert.equal(checkControllerAuth(`Bearer ${token}`, undefined), false);
  assert.equal(checkControllerAuth(`Bearer ${token} extra`, token), false);
});

test('message size cap: default is 12 MiB and is enforced', () => {
  assert.equal(LIMITS.maxMessageBytes, 12 * 1024 * 1024);
  const { core } = makeCore();
  pairDevice(core);
  const huge = JSON.stringify({
    type: 'result',
    envelope: { v: 1, kind: 'result', id: 'big', deviceId: DEVICE_ID, ciphertext: 'A'.repeat(12 * 1024 * 1024) },
  });
  assert.ok(huge.length > LIMITS.maxMessageBytes);
  assertRelayError(assert, () => core.handleDeviceMessage(DEVICE_ID, huge), 'too_large', 413);
});

test('envelope size cap on command post (small-limit override)', () => {
  const { core } = makeCore({ limits: { maxMessageBytes: 200 } });
  pairDevice(core);
  const envelope = { ...commandEnvelope('cmd-1'), ciphertext: 'A'.repeat(500) };
  assertRelayError(assert, () => core.postCommand(DEVICE_ID, envelope), 'too_large', 413);
  assert.equal(core.pendingCount(DEVICE_ID), 0);
});

test('pairing payload size cap', () => {
  const { core } = makeCore({ limits: { maxMessageBytes: 200 } });
  const { created } = pairDevice(core);
  assertRelayError(assert,
    () => core.sendPairingPayload(created.pairingId, { ciphertext: 'A'.repeat(500) }),
    'too_large', 413);
});

test('rate limit: claim attempts per key', () => {
  const { core } = makeCore({ limits: { claimAttemptsPerMinute: 3 } });
  core.createPairing();
  for (let i = 0; i < 3; i++) {
    assert.throws(() => core.claimPairing(
      { code: 'ZZZZ-ZZZZ', deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket(), '1.2.3.4'));
  }
  assertRelayError(assert,
    () => core.claimPairing({ code: 'ZZZZ-ZZZZ', deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket(), '1.2.3.4'),
    'rate_limited', 429);
  // A different key is unaffected (still just a wrong code).
  assertRelayError(assert,
    () => core.claimPairing({ code: 'ZZZZ-ZZZZ', deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket(), '5.6.7.8'),
    'invalid_code', 401);
});

test('rate limit: command posts per device', () => {
  const { core } = makeCore({ limits: { commandsPerMinutePerDevice: 3 } });
  pairDevice(core);
  for (let i = 0; i < 3; i++) core.postCommand(DEVICE_ID, commandEnvelope(`cmd-${i}`));
  assertRelayError(assert,
    () => core.postCommand(DEVICE_ID, commandEnvelope('cmd-4')),
    'rate_limited', 429);
});

test('rate limit window resets after a minute', () => {
  const { core, clock } = makeCore({ limits: { commandsPerMinutePerDevice: 1 } });
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assert.throws(() => core.postCommand(DEVICE_ID, commandEnvelope('cmd-2')));
  clock.advance(60_001);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-2'));
});

test('rate limit: pairing creation per key', () => {
  const { core } = makeCore({ limits: { pairingCreatePerMinute: 2 } });
  core.createPairing('1.2.3.4');
  core.createPairing('1.2.3.4');
  assertRelayError(assert, () => core.createPairing('1.2.3.4'), 'rate_limited', 429);
});

test('invalid deviceId rejected on claim and auth', () => {
  const { core } = makeCore();
  const created = core.createPairing();
  for (const bad of ['', 'has space', 'a'.repeat(129), 42, null, 'semi;colon']) {
    assertRelayError(assert,
      () => core.claimPairing({ code: created.code, deviceId: bad, deviceName: 'X' }, new FakeSocket()),
      'invalid_device_id', 400);
  }
  // Failed validation must not consume/burn the pairing.
  const claimed = core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' }, new FakeSocket());
  assert.ok(claimed.deviceToken);
});
