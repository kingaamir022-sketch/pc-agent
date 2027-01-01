import { test } from 'node:test';
import assert from 'node:assert/strict';
import { LIMITS } from '../src/logic.js';
import {
  DEVICE_ID, DEVICE_ID_2, FakeSocket, assertRelayError, commandEnvelope,
  makeCore, pairDevice, resultEnvelope,
} from './helpers.js';

test('command flows to socket; result resolves waiter and is pollable', async () => {
  const { core } = makeCore();
  const { socket } = pairDevice(core);
  const envelope = commandEnvelope('cmd-1');
  const { commandId } = core.postCommand(DEVICE_ID, envelope);
  assert.equal(commandId, 'cmd-1');
  assert.deepEqual(socket.lastOfType('command'), { type: 'command', envelope });
  const pending = core.getResult(DEVICE_ID, 'cmd-1');
  assert.equal(pending.status, 'pending');
  // v0.9.7 rukna-report: wajah ke fields lazmi.
  assert.equal(pending.online, true);
  assert.equal(pending.delivered, false); // v0.11.0 enqueue != delivered
  assert.equal(pending.acked, false);
  core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'command_ack', commandId: 'cmd-1', accepted: true }));
  assert.equal(core.getResult(DEVICE_ID, 'cmd-1').delivered, true);
  assert.equal(core.getResult(DEVICE_ID, 'cmd-1').acked, true);
  assert.equal(typeof pending.queuedMs, 'number');

  const wait = core.waitForResult(DEVICE_ID, 'cmd-1', 5000);
  const result = resultEnvelope('cmd-1');
  core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'result', envelope: result }));
  assert.deepEqual(await wait, result);
  assert.deepEqual(core.getResult(DEVICE_ID, 'cmd-1'),
    { status: 'done', commandId: 'cmd-1', envelope: result });
  assert.equal(core.pendingCount(DEVICE_ID), 0);
});

test('waitForResult times out to null (controller then polls)', async () => {
  const { core } = makeCore();
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-slow'));
  const started = Date.now();
  const got = await core.waitForResult(DEVICE_ID, 'cmd-slow', 30);
  assert.equal(got, null);
  assert.ok(Date.now() - started >= 25);
  assert.equal(core.getResult(DEVICE_ID, 'cmd-slow').status, 'pending');
});

test('rabta v0.6.2: offline command queue mein, reconnect par pohanchta hai', () => {
  const { core } = makeCore();
  const { claimed, socket } = pairDevice(core);
  core.detachSocket(DEVICE_ID, socket);
  assert.equal(core.listDevices()[0].online, false);
  const out = core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assert.deepEqual(out, { commandId: 'cmd-1', queued: true });
  assert.equal(core.pendingCount(DEVICE_ID), 1);
  // Reconnect (auth) par queued command foran pohanchta hai.
  const s2 = new FakeSocket();
  core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, s2);
  assert.equal(s2.lastOfType('command').envelope.id, 'cmd-1');
});

test('rabta v0.6.2: queue hadd (60s) guzar jaye to command khatam', () => {
  const { core, clock } = makeCore();
  const { claimed, socket } = pairDevice(core);
  core.detachSocket(DEVICE_ID, socket);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-old'));
  clock.advance(LIMITS.offlineQueueMs + 1000);
  const s2 = new FakeSocket();
  core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, s2);
  assert.equal(s2.lastOfType('command'), undefined);
  assertRelayError(assert, () => core.getResult(DEVICE_ID, 'cmd-old'),
    'result_not_found', 404);
});

test('rabta v0.6.2: khamosh socket online nahi, command queue mein', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  clock.advance(LIMITS.socketStaleMs + 1000); // ping ana band
  assert.equal(core.isOnline(DEVICE_ID), false);
  assert.equal(core.listDevices()[0].online, false);
  const out = core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assert.equal(out.queued, true);
});

test('rabta v0.6.2: result par ack milta hai', () => {
  const { core } = makeCore();
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  const out = core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-1') }));
  assert.deepEqual(out.reply, { type: 'result_ack', commandId: 'cmd-1' });
});

test('unknown device rejected everywhere', () => {
  const { core } = makeCore();
  assertRelayError(assert,
    () => core.postCommand(DEVICE_ID_2, commandEnvelope('c', DEVICE_ID_2)),
    'unknown_device', 404);
  assertRelayError(assert, () => core.getResult(DEVICE_ID_2, 'c'), 'unknown_device', 404);
  assertRelayError(assert, () => core.deleteDevice(DEVICE_ID_2), 'unknown_device', 404);
  assertRelayError(assert,
    () => core.authDevice({ deviceId: DEVICE_ID_2, deviceToken: 'f'.repeat(64) }, new FakeSocket()),
    'unknown_device', 401);
  assertRelayError(assert,
    () => core.handleDeviceMessage(DEVICE_ID_2, JSON.stringify({ type: 'ping' })),
    'unknown_device', 401);
});

test('wrong device token rejected; right token attaches socket', () => {
  const { core } = makeCore();
  const { claimed, socket } = pairDevice(core);
  core.detachSocket(DEVICE_ID, socket);
  assertRelayError(assert,
    () => core.authDevice({ deviceId: DEVICE_ID, deviceToken: '0'.repeat(64) }, new FakeSocket()),
    'bad_device_token', 401);
  const s2 = new FakeSocket();
  core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, s2);
  assert.equal(core.isOnline(DEVICE_ID), true);
});

test('queue cap: 20 pending allowed, 21st is 429 queue_full', () => {
  const { core } = makeCore();
  pairDevice(core);
  for (let i = 0; i < LIMITS.maxPendingPerDevice; i++) {
    core.postCommand(DEVICE_ID, commandEnvelope(`cmd-${i}`));
  }
  assert.equal(core.pendingCount(DEVICE_ID), 20);
  assertRelayError(assert,
    () => core.postCommand(DEVICE_ID, commandEnvelope('cmd-21')),
    'queue_full', 429);
  // Completing one frees a slot.
  core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-0') }));
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-21'));
  assert.equal(core.pendingCount(DEVICE_ID), 20);
});

test('duplicate command id rejected (pending and completed)', () => {
  const { core } = makeCore();
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assertRelayError(assert,
    () => core.postCommand(DEVICE_ID, commandEnvelope('cmd-1')),
    'duplicate_command', 409);
  core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-1') }));
  assertRelayError(assert,
    () => core.postCommand(DEVICE_ID, commandEnvelope('cmd-1')),
    'duplicate_command', 409);
});

test('results retained 10 minutes, then gone', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-1') }));
  clock.advance(LIMITS.resultRetentionMs - 1000);
  assert.equal(core.getResult(DEVICE_ID, 'cmd-1').status, 'done');
  clock.advance(2000);
  assertRelayError(assert, () => core.getResult(DEVICE_ID, 'cmd-1'), 'result_not_found', 404);
});

test('stale pending command expires after retention window', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  clock.advance(LIMITS.resultRetentionMs + 1000);
  assertRelayError(assert, () => core.getResult(DEVICE_ID, 'cmd-1'), 'result_not_found', 404);
  assert.equal(core.pendingCount(DEVICE_ID), 0);
});

test('new socket replaces old: old closed, commands go to new only', () => {
  const { core } = makeCore();
  const { claimed, socket: oldSocket } = pairDevice(core);
  const newSocket = new FakeSocket();
  core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, newSocket);
  assert.deepEqual(oldSocket.closedWith, { code: 4000, reason: 'replaced by new connection' });
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assert.equal(newSocket.lastOfType('command')?.envelope.id, 'cmd-1');
  assert.equal(oldSocket.lastOfType('command'), undefined);
  // A late close event from the old socket must not detach the new one.
  core.detachSocket(DEVICE_ID, oldSocket);
  assert.equal(core.isOnline(DEVICE_ID), true);
});

test('ping refreshes lastSeen; any message counts as alive', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  const before = core.listDevices()[0].lastSeenAtMs;
  clock.advance(30_000);
  assert.deepEqual(core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'ping' })),
    { type: 'ping', reply: { type: 'pong', seq: null } });
  assert.equal(core.listDevices()[0].lastSeenAtMs, before + 30_000);
});

test('delete device: socket closed, registry/pending/results cleared, auth dead', () => {
  const { core } = makeCore();
  const { claimed, socket } = pairDevice(core);
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  const out = core.deleteDevice(DEVICE_ID);
  assert.equal(out.deleted, true);
  assert.equal(socket.closedWith.code, 4000);
  assert.equal(core.listDevices().length, 0);
  assertRelayError(assert,
    () => core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, new FakeSocket()),
    'unknown_device', 401);
});

test('rabta v0.6.2: bhejte hue rabta toote to command queue mein rehta hai', () => {
  const { core } = makeCore();
  const { socket } = pairDevice(core);
  socket.failSend = true;
  const out = core.postCommand(DEVICE_ID, commandEnvelope('cmd-1'));
  assert.deepEqual(out, { commandId: 'cmd-1', queued: true });
  assert.equal(core.pendingCount(DEVICE_ID), 1);
  assert.equal(core.isOnline(DEVICE_ID), false);
});

test('envelope validation: kind, id, deviceId mismatch, ciphertext', () => {
  const { core } = makeCore();
  pairDevice(core);
  const bad = (env) => () => core.postCommand(DEVICE_ID, env);
  assertRelayError(assert, bad(null), 'invalid_envelope', 400);
  assertRelayError(assert, bad({ ...commandEnvelope('c'), kind: 'result' }), 'invalid_envelope', 400);
  assertRelayError(assert, bad({ ...commandEnvelope('c'), id: '' }), 'invalid_envelope', 400);
  assertRelayError(assert, bad(commandEnvelope('c', DEVICE_ID_2)), 'invalid_envelope', 400);
  assertRelayError(assert, bad({ ...commandEnvelope('c'), ciphertext: '' }), 'invalid_envelope', 400);
  assertRelayError(assert, bad({ ...commandEnvelope('c'), v: 2 }), 'invalid_envelope', 400);
});

test('result for unknown command id is still stored (late/restart tolerance)', () => {
  const { core } = makeCore();
  pairDevice(core);
  core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-ghost') }));
  assert.equal(core.getResult(DEVICE_ID, 'cmd-ghost').status, 'done');
});

test('device message validation: bad JSON, unknown type, re-auth', () => {
  const { core } = makeCore();
  pairDevice(core);
  assertRelayError(assert, () => core.handleDeviceMessage(DEVICE_ID, 'not json'), 'invalid_message', 400);
  assertRelayError(assert, () => core.handleDeviceMessage(DEVICE_ID, '{"type":"wat"}'), 'unknown_message_type', 400);
  assertRelayError(assert,
    () => core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'auth', deviceId: DEVICE_ID })),
    'already_authenticated', 400);
  assertRelayError(assert, () => core.handleDeviceMessage(DEVICE_ID, 42), 'invalid_message', 400);
});

test('hello without a claimed pairing is refused', () => {
  const { core } = makeCore();
  const { created } = pairDevice(core);
  // Simulate pairing record aged out / already consumed elsewhere.
  delete core.pairings[created.pairingId];
  assertRelayError(assert,
    () => core.handleDeviceMessage(DEVICE_ID, JSON.stringify({
      type: 'hello', envelope: resultEnvelope('h'), helloSignature: 'c2ln',
    })),
    'no_active_pairing', 409);
});

test('v0.10.0: delivered magar result na aya to reconnect par redeliver', () => {
  const { core } = makeCore();
  const { claimed, socket } = pairDevice(core);
  const envelope = commandEnvelope('cmd-redeliver');
  core.postCommand(DEVICE_ID, envelope);
  assert.equal(socket.lastOfType('command').envelope.id, 'cmd-redeliver');
  core.detachSocket(DEVICE_ID, socket);
  const s2 = new FakeSocket();
  core.authDevice({ deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, s2);
  assert.equal(s2.lastOfType('command').envelope.id, 'cmd-redeliver');
});

test('v0.11.1 ping seq echo + fast-path: prune se pehle pong, touch throttle', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  // Seq waisa hi wapas taake agent RTT naap sake.
  assert.deepEqual(
    core.handleDeviceMessage(DEVICE_ID,
      JSON.stringify({ type: 'ping', seq: 42 })),
    { type: 'ping', reply: { type: 'pong', seq: 42 } });
  // Kharab seq qabool nahi, pong phir bhi jata hai.
  assert.deepEqual(
    core.handleDeviceMessage(DEVICE_ID,
      JSON.stringify({ type: 'ping', seq: { evil: 1 } })).reply,
    { type: 'pong', seq: null });
  // Touch throttle: 500ms baad ping lastSeen nahi badalta,
  // 1s guzarne par badalta hai (stale hadd 10s, farq nahi).
  const t0 = core.listDevices()[0].lastSeenAtMs;
  clock.advance(500);
  core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'ping', seq: 43 }));
  assert.equal(core.listDevices()[0].lastSeenAtMs, t0);
  clock.advance(600);
  core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'ping', seq: 44 }));
  assert.equal(core.listDevices()[0].lastSeenAtMs, t0 + 1100);
  // Fast-path saboot: ping par prune nahi chalta — purana
  // pending command ping ke baad bhi waisa hi hai, prune
  // wali safai sirf material message/controller par hoti hai.
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-keep'));
  clock.advance(LIMITS.offlineQueueMs + 1000);
  core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type: 'ping', seq: 45 }));
  assert.equal(core.pendingCount(DEVICE_ID), 1,
    'ping ne prune chalaya, fast-path toota');
});

test('v0.11.1 socketStale agent policy se match: replacement mein offline nahi', () => {
  const { core, clock } = makeCore();
  const { claimed } = pairDevice(core);
  // Agent: 2s degraded, swap zyada se zyada 5s, abort 6s,
  // reconnect ~2.75s. Relay stale 10s in sab se bara hai.
  assert.equal(LIMITS.socketStaleMs, 10 * 1000);
  clock.advance(6_000); // agent offline declare tak bhi
  assert.equal(core.isOnline(DEVICE_ID), true,
    'replacement/reconnect doran jhooti offline');
  clock.advance(3_900); // kul 9.9s khamoshi
  assert.equal(core.isOnline(DEVICE_ID), true);
  clock.advance(200); // 10.1s: asal band, honest offline
  assert.equal(core.isOnline(DEVICE_ID), false);
  // Replacement auth purane ki jagah leta hai, online barqarar,
  // pending command naye socket par redeliver (duplicate par
  // agent cached result deta hai, kaam dobara nahi).
  core.postCommand(DEVICE_ID, commandEnvelope('cmd-swap'));
  const s2 = new FakeSocket();
  core.authDevice(
    { deviceId: DEVICE_ID, deviceToken: claimed.deviceToken }, s2);
  assert.equal(core.isOnline(DEVICE_ID), true);
  assert.equal(s2.lastOfType('command').envelope.id, 'cmd-swap');
});
