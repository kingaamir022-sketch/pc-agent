// HTTP routing tests for worker.js using a fake Durable Object state.
// This exercises the real route/auth/status-code code in Node, but NOT the
// real Cloudflare runtime: WebSocketPair upgrade, DO hibernation/eviction,
// and wrangler deployment can only be verified after an actual deploy.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { RelayDO } from '../src/worker.js';
import { DEVICE_ID, FakeSocket, commandEnvelope, resultEnvelope } from './helpers.js';

const TOKEN = 'test-controller-token-0123456789abcdef';

function makeRelay(env = {}) {
  const store = new Map();
  const state = {
    storage: {
      get: async (k) => store.get(k),
      put: async (k, v) => { store.set(k, v); },
    },
  };
  const relay = new RelayDO(state, { CONTROLLER_TOKEN: TOKEN, COMMAND_WAIT_MS: '30', ...env });
  return { relay, store };
}

function req(path, { method = 'GET', body, auth = TOKEN, headers = {} } = {}) {
  return new Request(`https://relay.example${path}`, {
    method,
    headers: {
      ...(auth ? { authorization: `Bearer ${auth}` } : {}),
      ...(body !== undefined ? { 'content-type': 'application/json' } : {}),
      ...headers,
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
}

test('health endpoint is public and reveals nothing', async () => {
  const { relay } = makeRelay();
  const res = await relay.fetch(req('/', { auth: null }));
  assert.equal(res.status, 200);
  assert.deepEqual(await res.json(), { ok: true, service: 'pc-agent-relay' });
});

test('controller API requires Bearer auth on every route', async () => {
  const { relay } = makeRelay();
  for (const [path, method] of [
    ['/pairing', 'POST'], ['/pairing/abc', 'GET'], ['/pairing/abc/payload', 'POST'],
    ['/devices', 'GET'], [`/devices/${DEVICE_ID}/commands`, 'POST'],
    [`/devices/${DEVICE_ID}/results/c1`, 'GET'], [`/devices/${DEVICE_ID}`, 'DELETE'],
    [`/devices/${DEVICE_ID}/login-status`, 'GET'],
  ]) {
    const noAuth = await relay.fetch(req(path, { method, auth: null, body: method === 'POST' ? {} : undefined }));
    assert.equal(noAuth.status, 401, `${method} ${path} without auth`);
    assert.equal((await noAuth.json()).error.code, 'unauthorized');
    const wrong = await relay.fetch(req(path, { method, auth: 'wrong-token', body: method === 'POST' ? {} : undefined }));
    assert.equal(wrong.status, 401, `${method} ${path} with wrong auth`);
  }
});

test('missing CONTROLLER_TOKEN secret fails closed with 503', async () => {
  const { relay } = makeRelay({ CONTROLLER_TOKEN: undefined });
  const res = await relay.fetch(req('/devices'));
  assert.equal(res.status, 503);
  assert.equal((await res.json()).error.code, 'server_misconfigured');
});

test('POST /pairing -> 201 with code; GET /pairing/:id waiting; persisted hash only', async () => {
  const { relay, store } = makeRelay();
  const res = await relay.fetch(req('/pairing', { method: 'POST', body: {} }));
  assert.equal(res.status, 201);
  const created = await res.json();
  assert.match(created.code, /^[A-Z2-9]{4}-[A-Z2-9]{4}$/);
  assert.ok(created.pairingId);
  assert.ok(created.expiresAt);

  const status = await relay.fetch(req(`/pairing/${created.pairingId}`));
  assert.equal(status.status, 200);
  assert.equal((await status.json()).status, 'waiting');

  const persisted = JSON.stringify([...store.values()]);
  assert.ok(!persisted.includes(created.code.replace('-', '')), 'plaintext code persisted');
});

test('full HTTP flow: claim via core, payload, command 202, result poll, delete', async () => {
  const { relay } = makeRelay();
  const created = await (await relay.fetch(req('/pairing', { method: 'POST', body: {} }))).json();

  // Simulate the device WebSocket claim (real WS upgrade is CF-only).
  await relay.init();
  const socket = new FakeSocket();
  relay.core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC', appVersion: '0.1.0' },
    socket,
  );

  let res = await relay.fetch(req(`/pairing/${created.pairingId}`));
  let body = await res.json();
  assert.equal(body.status, 'claimed');
  assert.equal(body.deviceId, DEVICE_ID);

  res = await relay.fetch(req(`/pairing/${created.pairingId}/payload`, {
    method: 'POST', body: { payload: { salt: 's', nonce: 'n', ciphertext: 'c' } },
  }));
  assert.equal(res.status, 200);
  assert.equal(socket.lastOfType('pairing_payload').payload.ciphertext, 'c');

  res = await relay.fetch(req('/devices'));
  body = await res.json();
  assert.ok(Array.isArray(body), 'GET /devices returns a bare array per spec');
  assert.equal(body[0].online, true);

  // Command: no result within the (test-shortened) wait -> 202 pending.
  res = await relay.fetch(req(`/devices/${DEVICE_ID}/commands`, {
    method: 'POST', body: { envelope: commandEnvelope('cmd-1') },
  }));
  assert.equal(res.status, 202);
  assert.deepEqual(await res.json(),
    { commandId: 'cmd-1', status: 'pending', queued: false });
  assert.equal(socket.lastOfType('command').envelope.id, 'cmd-1');

  res = await relay.fetch(req(`/devices/${DEVICE_ID}/results/cmd-1`));
  const pendingBody = await res.json();
  assert.equal(pendingBody.status, 'pending');
  assert.equal(pendingBody.commandId, 'cmd-1');
  assert.equal(typeof pendingBody.online, 'boolean');

  relay.core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-1') }));
  res = await relay.fetch(req(`/devices/${DEVICE_ID}/results/cmd-1`));
  body = await res.json();
  assert.equal(body.status, 'done');
  assert.equal(body.envelope.id, 'cmd-1');

  res = await relay.fetch(req(`/devices/${DEVICE_ID}`, { method: 'DELETE' }));
  assert.equal(res.status, 200);
  res = await relay.fetch(req('/devices'));
  assert.deepEqual(await res.json(), []);
});

test('command answered during wait -> 200 done with envelope', async () => {
  const { relay } = makeRelay({ COMMAND_WAIT_MS: '2000' });
  await relay.init();
  const created = relay.core.createPairing();
  relay.core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' }, new FakeSocket());

  const pending = relay.fetch(req(`/devices/${DEVICE_ID}/commands`, {
    method: 'POST', body: { envelope: commandEnvelope('cmd-fast') },
  }));
  // Let the route post the command, then deliver the result.
  await new Promise((r) => setTimeout(r, 20));
  relay.core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-fast') }));
  const res = await pending;
  assert.equal(res.status, 200);
  const body = await res.json();
  assert.equal(body.status, 'done');
  assert.equal(body.envelope.id, 'cmd-fast');
});

test('rabta v0.6.2: offline device command queue -> 202 queued over HTTP', async () => {
  const { relay } = makeRelay();
  await relay.init();
  const created = relay.core.createPairing();
  const socket = new FakeSocket();
  relay.core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' }, socket);
  relay.core.detachSocket(DEVICE_ID, socket);

  const res = await relay.fetch(req(`/devices/${DEVICE_ID}/commands`, {
    method: 'POST', body: { envelope: commandEnvelope('cmd-1') },
  }));
  assert.equal(res.status, 202);
  const body = await res.json();
  assert.equal(body.status, 'pending');
  assert.equal(body.queued, true);
});

test('unknown routes/devices/results and bad JSON get clean errors', async () => {
  const { relay } = makeRelay();
  let res = await relay.fetch(req('/nope'));
  assert.equal(res.status, 404);
  assert.equal((await res.json()).error.code, 'not_found');

  res = await relay.fetch(req(`/devices/${DEVICE_ID}`, { method: 'DELETE' }));
  assert.equal(res.status, 404);
  assert.equal((await res.json()).error.code, 'unknown_device');

  res = await relay.fetch(new Request('https://relay.example/pairing', {
    method: 'POST',
    headers: { authorization: `Bearer ${TOKEN}`, 'content-type': 'application/json' },
    body: '{not json',
  }));
  assert.equal(res.status, 400);
  assert.equal((await res.json()).error.code, 'invalid_json');
});

test('device WS endpoint without upgrade -> 426 (real upgrade is CF-only)', async () => {
  const { relay } = makeRelay();
  const res = await relay.fetch(req('/device/ws', { auth: null }));
  assert.equal(res.status, 426);
  assert.equal((await res.json()).error.code, 'upgrade_required');
});

test('login routes: login-status forwarded, old OTP routes 410', async () => {
  const { relay } = makeRelay();
  await relay.init();
  const created = relay.core.createPairing();
  relay.core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' },
    new FakeSocket());

  // Before any login_status report: logged out, still a clean 200.
  let res = await relay.fetch(req(`/devices/${DEVICE_ID}/login-status`));
  assert.equal(res.status, 200);
  let body = await res.json();
  assert.equal(body.deviceId, DEVICE_ID);
  assert.deepEqual(body.login, {
    loggedIn: false, fresh: false, maskedEmail: '',
    expiresAt: null, freshUntil: null,
  });

  // Device reports login over its socket; controller reads it back, and
  // GET /devices carries the same login snapshot.
  const expiresAt = new Date(Date.now() + 15 * 60 * 60 * 1000).toISOString();
  const freshUntil = new Date(Date.now() + 30 * 60 * 1000).toISOString();
  relay.core.handleDeviceMessage(DEVICE_ID, JSON.stringify({
    type: 'login_status', loggedIn: true, fresh: true,
    maskedEmail: 'aa***@example.com', expiresAt, freshUntil,
  }));
  res = await relay.fetch(req(`/devices/${DEVICE_ID}/login-status`));
  body = await res.json();
  assert.deepEqual(body.login, {
    loggedIn: true, fresh: true,
    maskedEmail: 'aa***@example.com', expiresAt, freshUntil,
  });
  res = await relay.fetch(req('/devices'));
  assert.deepEqual((await res.json())[0].login, body.login);

  // Old email-OTP routes are gone: 410 otp_removed with a clear message,
  // whatever the method — no email is ever sent by the relay.
  for (const [path, method] of [
    [`/devices/${DEVICE_ID}/otp/request`, 'POST'],
    [`/devices/${DEVICE_ID}/otp/verify`, 'POST'],
    [`/devices/${DEVICE_ID}/session`, 'GET'],
    [`/devices/${DEVICE_ID}/session/revoke`, 'POST'],
  ]) {
    res = await relay.fetch(req(path, {
      method, body: method === 'POST' ? {} : undefined,
    }));
    assert.equal(res.status, 410, `${method} ${path}`);
    const err = (await res.json()).error;
    assert.equal(err.code, 'otp_removed');
    assert.ok(err.message.includes('login'), err.message);
  }
});

test('result download Range se resume hota hai (206/416)', async () => {
  const { relay } = makeRelay();
  await relay.init();
  const created = relay.core.createPairing();
  relay.core.claimPairing(
    { code: created.code, deviceId: DEVICE_ID, deviceName: 'Aamir-PC' },
    new FakeSocket());
  relay.core.postCommand(DEVICE_ID, commandEnvelope('cmd-range'));
  relay.core.handleDeviceMessage(DEVICE_ID,
    JSON.stringify({ type: 'result', envelope: resultEnvelope('cmd-range') }));

  const full = await relay.fetch(req(`/devices/${DEVICE_ID}/results/cmd-range`));
  assert.equal(full.status, 200);
  assert.equal(full.headers.get('accept-ranges'), 'bytes');
  const fullText = await full.text();
  assert.equal(Number(full.headers.get('content-length')),
    new TextEncoder().encode(fullText).length);

  const cut = 40;
  const part = await relay.fetch(req(`/devices/${DEVICE_ID}/results/cmd-range`,
    { headers: { range: `bytes=${cut}-` } }));
  assert.equal(part.status, 206);
  assert.match(part.headers.get('content-range'),
    new RegExp(`^bytes ${cut}-\\d+/${fullText.length}$`));
  assert.equal(fullText.slice(0, cut) + await part.text(), fullText);

  const beyond = await relay.fetch(req(`/devices/${DEVICE_ID}/results/cmd-range`,
    { headers: { range: `bytes=${fullText.length + 10}-` } }));
  assert.equal(beyond.status, 416);
});
