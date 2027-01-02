// Remote Help relay tests: code -> join -> payload -> host consent
// -> command/result -> band. Ijazat se pehle command kabhi nahi.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { FakeSocket, assertRelayError, makeCore } from './helpers.js';

const HOST_ID = 'host-device-1';

function helpEnvelope(id, kind = 'command', origin = 'remote-help') {
  return {
    v: 1, kind, id, deviceId: HOST_ID, origin, ts: 1735000000,
    nonce: 'bm9uY2U=', ciphertext: 'Y2lwaGVydGV4dA==', mac: 'bWFj',
  };
}

function startSession(core) {
  const created = core.createHelpSession({
    hostDeviceId: HOST_ID, hostName: 'Team Laptop', appVersion: '0.14.2',
  });
  const socket = new FakeSocket();
  const authed = core.authHelpHost(
    { sessionId: created.sessionId, hostToken: created.hostToken },
    socket);
  assert.equal(authed.state, 'waiting');
  return { created, socket };
}

function joinSession(core, created) {
  const joined = core.joinHelpSession({
    code: created.code.toLowerCase(),
    controllerName: 'Aamir',
    controllerDeviceName: 'Aamir-PC',
  });
  assert.equal(joined.state, 'consent_pending');
  assert.equal(joined.hostDeviceId, HOST_ID);
  return joined;
}

test('remote-help: full lifecycle consent ke baad hi command', async () => {
  const { core } = makeCore();
  const { created, socket } = startSession(core);
  assert.match(created.code, /^[A-Z2-9]{4}-[A-Z2-9]{4}$/);
  assert.match(created.hostToken, /^[0-9a-f]{64}$/);

  const joined = joinSession(core, created);
  assert.equal(socket.lastOfType('help_join').controllerName, 'Aamir');

  // Ijazat se pehle command mana hai.
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId,
      joined.controllerToken, helpEnvelope('cmd-1')),
    'help_not_active', 409);

  // Payload sirf salt/nonce/ciphertext, host tak opaque jata hai.
  const payload = { salt: 'c2FsdA==', nonce: 'bm9uY2U=', ciphertext: 'ZW5j' };
  core.sendHelpPayload(created.sessionId, joined.controllerToken, payload);
  assert.deepEqual(socket.lastOfType('help_payload').payload, payload);
  assertRelayError(assert,
    () => core.sendHelpPayload(created.sessionId,
      joined.controllerToken, { ...payload, sharedSecret: 'x' }),
    'invalid_payload', 400);

  // Host consent de to active.
  const consent = core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({ type: 'help_consent', decision: 'allow' }));
  assert.equal(consent.state, 'active');
  assert.equal(core.getHelpSession(created.sessionId,
    joined.controllerToken).state, 'active');

  // Command host socket par, result wapas controller ko.
  const posted = core.postHelpCommand(created.sessionId,
    joined.controllerToken, helpEnvelope('cmd-1'));
  assert.equal(posted.queued, false);
  assert.equal(socket.lastOfType('help_command').envelope.id, 'cmd-1');
  const wait = core.waitForHelpResult(created.sessionId, 'cmd-1', 1000);
  const outcome = core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({
      type: 'help_result', envelope: helpEnvelope('cmd-1', 'result'),
    }));
  assert.equal(outcome.reply.type, 'result_ack');
  assert.equal((await wait).id, 'cmd-1');
  assert.equal(core.getHelpResult(created.sessionId,
    joined.controllerToken, 'cmd-1').status, 'done');

  // Host band kare to session khatam, command mana.
  core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({ type: 'help_end', reason: 'host_stop' }));
  const ended = core.getHelpSession(created.sessionId,
    joined.controllerToken);
  assert.equal(ended.state, 'ended');
  assert.equal(ended.endReason, 'host_stop');
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId,
      joined.controllerToken, helpEnvelope('cmd-2')),
    'help_not_active', 409);
});

test('remote-help: host reject kare to control kabhi nahi milta', () => {
  const { core } = makeCore();
  const { created } = startSession(core);
  const joined = joinSession(core, created);
  const outcome = core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({ type: 'help_consent', decision: 'reject' }));
  assert.equal(outcome.state, 'rejected');
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId,
      joined.controllerToken, helpEnvelope('cmd-1')),
    'help_not_active', 409);
});

test('remote-help: code single-use, ghalat code burn, token lazmi', () => {
  const { core } = makeCore();
  const { created } = startSession(core);
  assertRelayError(assert,
    () => core.joinHelpSession({ code: 'WXYZ-2345' }),
    'invalid_code', 401);
  const joined = joinSession(core, created);
  assertRelayError(assert,
    () => core.joinHelpSession({ code: created.code }),
    'help_code_already_used', 409);
  assertRelayError(assert,
    () => core.getHelpSession(created.sessionId, 'ghalat-token'),
    'help_unauthorized', 401);
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId, 'ghalat-token',
      helpEnvelope('cmd-1')),
    'help_unauthorized', 401);
  assert.ok(joined.controllerToken);

  // 5 ghalat koshish par waiting code jal jata hai.
  const second = makeCore();
  const created2 = second.core.createHelpSession({
    hostDeviceId: HOST_ID, hostName: 'Team Laptop',
  });
  for (let i = 0; i < 5; i++) {
    assertRelayError(assert,
      () => second.core.joinHelpSession({ code: 'WXYZ-2345' }),
      'invalid_code', 401);
  }
  assertRelayError(assert,
    () => second.core.joinHelpSession({ code: created2.code }),
    'help_code_already_used', 409);
});

test('remote-help: expiry — code, consent, session hadd', () => {
  const { core, clock } = makeCore();
  const { created } = startSession(core);
  clock.advance(10 * 60 * 1000 + 1);
  assertRelayError(assert,
    () => core.joinHelpSession({ code: created.code }),
    'help_code_already_used', 409);

  const second = makeCore();
  const created2 = startSession(second.core).created;
  const joined2 = joinSession(second.core, created2);
  second.clock.advance(3 * 60 * 1000 + 1);
  assert.equal(second.core.getHelpSession(created2.sessionId,
    joined2.controllerToken).state, 'expired');

  const third = makeCore();
  const created3 = startSession(third.core).created;
  const joined3 = joinSession(third.core, created3);
  third.core.handleHelpHostMessage(created3.sessionId,
    JSON.stringify({ type: 'help_consent', decision: 'allow' }));
  third.clock.advance(4 * 60 * 60 * 1000 + 1);
  const state = third.core.getHelpSession(created3.sessionId,
    joined3.controllerToken);
  assert.equal(state.state, 'ended');
  assert.equal(state.endReason, 'session_timeout');
});

test('remote-help: origin/device bandha, controller end host ko khabar', () => {
  const { core } = makeCore();
  const { created, socket } = startSession(core);
  const joined = joinSession(core, created);
  core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({ type: 'help_consent', decision: 'allow' }));
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId,
      joined.controllerToken, helpEnvelope('c1', 'command', 'chat')),
    'invalid_origin', 403);
  const wrongDevice = { ...helpEnvelope('c2'), deviceId: 'doosra' };
  assertRelayError(assert,
    () => core.postHelpCommand(created.sessionId,
      joined.controllerToken, wrongDevice),
    'invalid_envelope', 400);
  const ended = core.endHelpSession(created.sessionId,
    joined.controllerToken, 'controller_end');
  assert.equal(ended.state, 'ended');
  assert.equal(socket.lastOfType('help_ended').reason,
    'controller_end');
});

test('remote-help: persisted state mein session kabhi nahi', () => {
  const { core } = makeCore();
  const { created } = startSession(core);
  joinSession(core, created);
  const persisted = JSON.stringify(core.exportPersisted());
  assert.ok(!persisted.includes(created.sessionId),
    'restart par session band hona chahiye, save nahi');
  assert.ok(!persisted.includes(created.code.replace('-', '')),
    'code save nahi hota');
});

test('remote-help: active session ke hote naya code mana', () => {
  const { core } = makeCore();
  const { created } = startSession(core);
  joinSession(core, created);
  core.handleHelpHostMessage(created.sessionId,
    JSON.stringify({ type: 'help_consent', decision: 'allow' }));
  assertRelayError(assert,
    () => core.createHelpSession({ hostDeviceId: HOST_ID }),
    'help_already_active', 409);
});
