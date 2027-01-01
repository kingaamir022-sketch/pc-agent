import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  LIMITS, formatPairingCode, generatePairingCode, normalizePairingCode, sha256Hex,
} from '../src/logic.js';
import {
  DEVICE_ID, FakeSocket, assertRelayError, makeCore, pairDevice, resultEnvelope,
} from './helpers.js';

test('pairing code: 8 chars, unambiguous alphabet, XXXX-XXXX display', () => {
  for (let i = 0; i < 200; i++) {
    const raw = generatePairingCode();
    assert.equal(raw.length, 8);
    for (const ch of raw) assert.ok(LIMITS.codeAlphabet.includes(ch), `bad char ${ch}`);
    assert.ok(!/[IO01]/.test(raw), 'ambiguous chars must never appear');
    assert.match(formatPairingCode(raw), /^[A-Z2-9]{4}-[A-Z2-9]{4}$/);
  }
  assert.equal(LIMITS.codeAlphabet.length, 32);
});

test('normalizePairingCode accepts human typing, rejects malformed', () => {
  assert.equal(normalizePairingCode('abcd-efgh'), 'ABCDEFGH');
  assert.equal(normalizePairingCode(' ABCD EFGH '), 'ABCDEFGH');
  assert.equal(normalizePairingCode('ABCDEFG'), null); // too short
  assert.equal(normalizePairingCode('ABCDEFGI'), null); // I not in alphabet
  assert.equal(normalizePairingCode('ABCD0FGH'), null); // 0 not in alphabet
  assert.equal(normalizePairingCode(12345678), null);
  assert.equal(normalizePairingCode(null), null);
});

test('full pairing lifecycle: create -> claim -> payload -> hello', () => {
  const { core } = makeCore();
  const created = core.createPairing();
  assert.match(created.code, /^[A-Z2-9]{4}-[A-Z2-9]{4}$/);
  assert.equal(created.expiresAtMs - Date.parse(created.expiresAt), 0);
  assert.equal(core.getPairing(created.pairingId).status, 'waiting');

  // Payload before claim is refused.
  assertRelayError(assert,
    () => core.sendPairingPayload(created.pairingId, { salt: 'x', nonce: 'y', ciphertext: 'z' }),
    'pairing_not_claimed', 409);

  // Device claims with the code (typed lowercase, no dash — human style).
  const socket = new FakeSocket();
  const claimed = core.claimPairing(
    { code: created.code.toLowerCase().replace('-', ''), deviceId: DEVICE_ID, deviceName: 'Aamir-PC', appVersion: '0.1.0' },
    socket,
  );
  assert.equal(claimed.deviceId, DEVICE_ID);
  assert.match(claimed.deviceToken, /^[0-9a-f]{64}$/, 'token is 32 random bytes hex');
  const afterClaim = core.getPairing(created.pairingId);
  assert.equal(afterClaim.status, 'claimed');
  assert.equal(afterClaim.deviceId, DEVICE_ID);
  assert.equal(afterClaim.hello, undefined);

  // Controller sends encrypted payload; relay forwards it verbatim.
  const payload = { salt: 'c2FsdA==', nonce: 'bm9uY2U=', ciphertext: 'ZW5jcnlwdGVk' };
  core.sendPairingPayload(created.pairingId, payload);
  assert.deepEqual(socket.lastOfType('pairing_payload'), { type: 'pairing_payload', payload });

  // Device replies hello (encrypted envelope + signature, opaque to relay).
  const helloEnvelope = resultEnvelope('hello-1');
  const outcome = core.handleDeviceMessage(DEVICE_ID, JSON.stringify({
    type: 'hello', envelope: helloEnvelope, helloSignature: 'c2lnbmF0dXJl',
  }));
  assert.equal(outcome.type, 'hello');
  const afterHello = core.getPairing(created.pairingId);
  assert.equal(afterHello.status, 'hello-ready');
  assert.deepEqual(afterHello.hello, { envelope: helloEnvelope, helloSignature: 'c2lnbmF0dXJl' });

  // Device shows in registry, online.
  const devices = core.listDevices();
  assert.equal(devices.length, 1);
  assert.equal(devices[0].deviceName, 'Aamir-PC');
  assert.equal(devices[0].online, true);
});

test('pairing code is single-use', () => {
  const { core } = makeCore();
  const { created } = pairDevice(core);
  assertRelayError(assert,
    () => core.claimPairing({ code: created.code, deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()),
    'pairing_already_used', 409);
});

test('five wrong attempts burn the pairing; correct code then fails too', () => {
  const { core } = makeCore();
  const created = core.createPairing();
  const wrong = created.code === 'AAAA-AAAA' ? 'BBBB-BBBB' : 'AAAA-AAAA';
  for (let i = 0; i < 5; i++) {
    assertRelayError(assert,
      () => core.claimPairing({ code: wrong, deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()),
      'invalid_code', 401);
  }
  const status = core.getPairing(created.pairingId);
  assert.equal(status.status, 'expired');
  assert.equal(status.burned, true);
  assertRelayError(assert,
    () => core.claimPairing({ code: created.code, deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()),
    'pairing_burned', 410);
});

test('four wrong attempts do not burn; correct code still works', () => {
  const { core } = makeCore();
  const created = core.createPairing();
  const wrong = created.code === 'AAAA-AAAA' ? 'BBBB-BBBB' : 'AAAA-AAAA';
  for (let i = 0; i < 4; i++) {
    assert.throws(() => core.claimPairing({ code: wrong, deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()));
  }
  const claimed = core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' }, new FakeSocket());
  assert.ok(claimed.deviceToken);
});

test('pairing expires after 5 minutes', () => {
  const { core, clock } = makeCore();
  const created = core.createPairing();
  clock.advance(LIMITS.pairingTtlMs - 1000);
  assert.equal(core.getPairing(created.pairingId).status, 'waiting');
  clock.advance(2000); // now past expiry
  assert.equal(core.getPairing(created.pairingId).status, 'expired');
  assertRelayError(assert,
    () => core.claimPairing({ code: created.code, deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()),
    'pairing_expired', 410);
});

test('claim with no pairing waiting is a plain invalid_code', () => {
  const { core } = makeCore();
  assertRelayError(assert,
    () => core.claimPairing({ code: 'AAAA-AAAA', deviceId: DEVICE_ID, deviceName: 'X' }, new FakeSocket()),
    'invalid_code', 401);
});

test('unknown pairing id is 404 for status and payload', () => {
  const { core } = makeCore();
  assertRelayError(assert, () => core.getPairing('nope'), 'pairing_not_found', 404);
  assertRelayError(assert, () => core.sendPairingPayload('nope', {}), 'pairing_not_found', 404);
});

test('payload to claimed-but-disconnected device is 409 device_offline', () => {
  const { core } = makeCore();
  const { created, socket } = pairDevice(core);
  core.detachSocket(DEVICE_ID, socket);
  assertRelayError(assert,
    () => core.sendPairingPayload(created.pairingId, { salt: 'x' }),
    'device_offline', 409);
});

test('only hashes are stored: plaintext code and token never in state', () => {
  const { core } = makeCore();
  const { created, claimed } = pairDevice(core);
  const serialized = JSON.stringify(core.exportState());
  const rawCode = created.code.replace('-', '');
  assert.ok(!serialized.includes(rawCode), 'plaintext code leaked into state');
  assert.ok(!serialized.includes(created.code), 'formatted code leaked into state');
  assert.ok(!serialized.includes(claimed.deviceToken), 'plaintext device token leaked into state');
  // …and what IS stored is exactly the SHA-256 hashes.
  assert.ok(serialized.includes(sha256Hex(rawCode)));
  assert.ok(serialized.includes(sha256Hex(claimed.deviceToken)));
});

test('re-pairing same device rotates the token; old token stops working', () => {
  const { core } = makeCore();
  const first = pairDevice(core);
  const second = pairDevice(core); // fresh pairing, same deviceId
  assert.notEqual(first.claimed.deviceToken, second.claimed.deviceToken);
  assertRelayError(assert,
    () => core.authDevice({ deviceId: DEVICE_ID, deviceToken: first.claimed.deviceToken }, new FakeSocket()),
    'bad_device_token', 401);
  const ok = core.authDevice(
    { deviceId: DEVICE_ID, deviceToken: second.claimed.deviceToken }, new FakeSocket());
  assert.equal(ok.deviceId, DEVICE_ID);
});

test('persisted state round-trips: auth still works after restore', () => {
  const { core } = makeCore();
  const { claimed, created } = pairDevice(core);
  const saved = core.exportPersisted();
  assert.ok(!JSON.stringify(saved).includes(claimed.deviceToken));

  const { core: restored } = makeCore();
  restored.importPersisted(JSON.parse(JSON.stringify(saved)));
  assert.equal(restored.getPairing(created.pairingId).status, 'claimed');
  const socket = new FakeSocket();
  const ok = restored.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, socket);
  assert.equal(ok.deviceName, 'Aamir-PC');
  assert.equal(restored.listDevices()[0].online, true);
});

test('v0.14.0 devices appVersion: auth par taaza, pairing wali purani nahi', () => {
  const { core } = makeCore();
  const { claimed } = pairDevice(core); // claim appVersion 0.1.0
  assert.equal(core.listDevices()[0].appVersion, '0.1.0');

  // Update ke baad pehla auth asal version + naam lata hai.
  const authed = core.authDevice(
    {
      deviceId: DEVICE_ID, deviceToken: claimed.deviceToken,
      appVersion: '0.14.0', deviceName: 'Aamir-PC-Naya',
    },
    new FakeSocket(),
  );
  assert.equal(authed.changed, true);
  assert.equal(authed.appVersion, '0.14.0');
  const listed = core.listDevices()[0];
  assert.equal(listed.appVersion, '0.14.0');
  assert.equal(listed.deviceName, 'Aamir-PC-Naya');

  // Wahi version dobara: changed nahi (worker persist skip).
  const again = core.authDevice(
    {
      deviceId: DEVICE_ID, deviceToken: claimed.deviceToken,
      appVersion: '0.14.0', deviceName: 'Aamir-PC-Naya',
    },
    new FakeSocket(),
  );
  assert.equal(again.changed, false);

  // Purana app version bheje hi nahi / khali bheje to taaza
  // version purani par wapas nahi jayegi.
  const oldApp = core.authDevice(
    { deviceId: DEVICE_ID, deviceToken: claimed.deviceToken },
    new FakeSocket(),
  );
  assert.equal(oldApp.changed, false);
  assert.equal(core.listDevices()[0].appVersion, '0.14.0');
  const blank = core.authDevice(
    {
      deviceId: DEVICE_ID, deviceToken: claimed.deviceToken,
      appVersion: '   ', deviceName: '',
    },
    new FakeSocket(),
  );
  assert.equal(blank.changed, false);
  assert.equal(core.listDevices()[0].appVersion, '0.14.0');
  assert.equal(core.listDevices()[0].deviceName, 'Aamir-PC-Naya');
});
