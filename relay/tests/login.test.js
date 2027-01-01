// App login status + origin rules (v0.3.0). Gmail + password login happens
// only inside the PC app; the device reports
// {type:"login_status", loggedIn, fresh, maskedEmail, expiresAt} and the
// relay stores/forwards that snapshot only. The old email-OTP system is
// removed: old messages answer 410 otp_removed, and a password/OTP field
// in login_status is rejected and never stored.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { RelayCore } from '../src/logic.js';
import {
  makeCore, pairDevice, commandEnvelope, assertRelayError, DEVICE_ID,
} from './helpers.js';

function sendLogin(core, fields) {
  return core.handleDeviceMessage(
    DEVICE_ID, JSON.stringify({ type: 'login_status', ...fields }));
}

test('login: default is logged out until the device reports', () => {
  const { core } = makeCore();
  pairDevice(core);
  const status = core.loginStatus(DEVICE_ID);
  assert.equal(status.deviceId, DEVICE_ID);
  assert.equal(status.online, true);
  assert.deepEqual(status.login, {
    loggedIn: false, fresh: false, maskedEmail: '',
    expiresAt: null, freshUntil: null,
  });
  assert.deepEqual(core.listDevices()[0].login, status.login);
});

test('login: login_status stored on device and forwarded to controller', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  const expiresAt = new Date(clock.value() + 15 * 60 * 60 * 1000).toISOString();
  const freshUntil = new Date(clock.value() + 30 * 60 * 1000).toISOString();
  const outcome = sendLogin(core, {
    loggedIn: true, fresh: true,
    maskedEmail: 'aa***@example.com', expiresAt, freshUntil,
  });
  assert.equal(outcome.type, 'login_status');
  assert.deepEqual(outcome.login, {
    loggedIn: true, fresh: true,
    maskedEmail: 'aa***@example.com', expiresAt, freshUntil,
  });
  assert.deepEqual(core.loginStatus(DEVICE_ID).login, outcome.login);
  assert.deepEqual(core.listDevices()[0].login, outcome.login);
  // Persisted with the device record (masked email only).
  const persisted = JSON.stringify(core.exportPersisted());
  assert.ok(persisted.includes('aa***@example.com'));
  assert.ok(!persisted.includes('"otp"'), 'legacy otp state persisted');
});

test('login: full email is masked before storing, epoch-ms expiry ok', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  const outcome = sendLogin(core, {
    loggedIn: true, fresh: false,
    maskedEmail: 'Aamir@Example.com', // device bug: full address
    expiresAt: clock.value() + 60 * 1000,
  });
  assert.equal(outcome.login.maskedEmail, 'aa***@example.com');
  assert.ok(!JSON.stringify(core.exportPersisted()).includes('aamir@example.com'));
  assert.equal(outcome.login.expiresAt,
    new Date(clock.value() + 60 * 1000).toISOString());
});

test('login: expiry flips loggedIn/fresh off, logout report stored', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  sendLogin(core, {
    loggedIn: true, fresh: true, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(clock.value() + 5 * 60 * 1000).toISOString(),
    freshUntil: new Date(clock.value() + 5 * 60 * 1000).toISOString(),
  });
  clock.advance(5 * 60 * 1000 + 1);
  let login = core.loginStatus(DEVICE_ID).login;
  assert.equal(login.loggedIn, false);
  assert.equal(login.fresh, false);

  // Fresh login, then the app reports logout (STOP/logout in the app).
  sendLogin(core, {
    loggedIn: true, fresh: true, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(clock.value() + 30 * 60 * 1000).toISOString(),
    freshUntil: new Date(clock.value() + 30 * 60 * 1000).toISOString(),
  });
  assert.equal(core.loginStatus(DEVICE_ID).login.loggedIn, true);
  sendLogin(core, {
    loggedIn: false, fresh: false, maskedEmail: '', expiresAt: null,
  });
  login = core.loginStatus(DEVICE_ID).login;
  assert.deepEqual(login, {
    loggedIn: false, fresh: false, maskedEmail: '',
    expiresAt: null, freshUntil: null,
  });
});

test('login: password/OTP field rejected, never stored, old snapshot kept', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  sendLogin(core, {
    loggedIn: true, fresh: true, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(clock.value() + 30 * 60 * 1000).toISOString(),
    freshUntil: new Date(clock.value() + 30 * 60 * 1000).toISOString(),
  });
  for (const bad of [
    { loggedIn: true, password: 'hunter2-secret' },
    { loggedIn: true, otp: '123456' },
    { loggedIn: true, nested: { apiKey: 'k-123' } },
  ]) {
    assertRelayError(assert, () => sendLogin(core, bad),
      'password_not_allowed', 400);
  }
  const login = core.loginStatus(DEVICE_ID).login;
  assert.equal(login.loggedIn, true, 'previous snapshot must survive');
  const persisted = JSON.stringify(core.exportPersisted());
  assert.ok(!persisted.includes('hunter2-secret'));
  assert.ok(!persisted.includes('k-123'));
});

test('login: malformed login_status rejected', () => {
  const { core } = makeCore();
  pairDevice(core);
  assertRelayError(assert,
    () => sendLogin(core, { fresh: true }), 'invalid_login_status', 400);
  assertRelayError(assert,
    () => sendLogin(core, { loggedIn: 'yes' }), 'invalid_login_status', 400);
  assertRelayError(assert,
    () => sendLogin(core, { loggedIn: true, expiresAt: 'kal' }),
    'invalid_login_status', 400);
  assertRelayError(assert,
    () => sendLogin(core, { loggedIn: true, freshUntil: 'kal' }),
    'invalid_login_status', 400);
  assertRelayError(assert,
    () => core.loginStatus('unknown-device'), 'unknown_device', 404);
});

test('otp: old device messages answer 410 otp_removed', () => {
  const { core } = makeCore();
  pairDevice(core);
  for (const type of [
    'otp_email_register', 'otp_request', 'otp_verify',
    'otp_session_revoke', 'otp_sent', 'otp_session', 'otp_error',
    'otp_session_revoked',
  ]) {
    assertRelayError(assert,
      () => core.handleDeviceMessage(DEVICE_ID, JSON.stringify({ type })),
      'otp_removed', 410);
  }
  // OTP machinery is gone from the core entirely.
  for (const gone of ['registerOtpEmail', 'requestOtp', 'verifyOtp',
    'sessionStatus', 'revokeSession']) {
    assert.equal(typeof core[gone], 'undefined', gone);
  }
});

test('login: legacy persisted otp state is dropped on import', () => {
  const { core } = makeCore();
  pairDevice(core);
  const legacy = core.exportPersisted();
  legacy.otp = { [DEVICE_ID]: { email: 'aamir@example.com', session: {} } };
  const restored = new RelayCore();
  restored.importPersisted(legacy);
  assert.ok(!JSON.stringify(restored.exportPersisted()).includes('"otp"'));
  assert.equal(restored.loginStatus(DEVICE_ID).login.loggedIn, false);
});

test('origin: local/invalid envelope origin rejected, chat/voice pass', () => {
  const { core } = makeCore();
  pairDevice(core);
  const local = { ...commandEnvelope('c1'), origin: 'local' };
  assertRelayError(assert, () => core.postCommand(DEVICE_ID, local),
    'invalid_origin', 403);
  const bogus = { ...commandEnvelope('c2'), origin: 'admin' };
  assertRelayError(assert, () => core.postCommand(DEVICE_ID, bogus),
    'invalid_origin', 403);
  const voice = { ...commandEnvelope('c3'), origin: 'voice' };
  assert.equal(core.postCommand(DEVICE_ID, voice).commandId, 'c3');
  const chat = { ...commandEnvelope('c4'), origin: 'chat' };
  assert.equal(core.postCommand(DEVICE_ID, chat).commandId, 'c4');
});

test('v0.11.1 login_status changed sirf material change par', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  const expiresAt = new Date(clock.value() + 30 * 60 * 1000).toISOString();
  const fields = {
    loggedIn: true, fresh: true,
    maskedEmail: 'aa***@example.com', expiresAt,
    freshUntil: expiresAt,
  };
  // Pehli dafa material hai (persist hoga).
  assert.equal(sendLogin(core, fields).changed, true);
  // Wahi snapshot har reconnect/swap par: changed=false,
  // worker DO storage nahi likhega.
  assert.equal(sendLogin(core, fields).changed, false);
  assert.equal(sendLogin(core, { ...fields }).changed, false);
  // Fresh badla to material.
  assert.equal(sendLogin(core, { ...fields, fresh: false }).changed, true);
  // Expiry badli to material.
  assert.equal(sendLogin(core, {
    ...fields, fresh: false,
    expiresAt: new Date(clock.value() + 60 * 60 * 1000).toISOString(),
  }).changed, true);
  // Logout material.
  assert.equal(sendLogin(core, {
    loggedIn: false, fresh: false, maskedEmail: '', expiresAt: null,
  }).changed, true);
});

test('login: fresh expiry session se alag, sliding renewal fresh nahi barhata', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  const t0 = clock.value();
  const freshUntil = new Date(t0 + 30 * 60 * 1000).toISOString();
  sendLogin(core, {
    loggedIn: true, fresh: true, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(t0 + 15 * 60 * 60 * 1000).toISOString(),
    freshUntil,
  });
  assert.equal(core.loginStatus(DEVICE_ID).login.fresh, true);
  // 31 minute baad: session zinda, fresh khatam (pehle relay
  // fresh ko 15 ghante tak true dikhata tha — jhoot).
  clock.advance(31 * 60 * 1000);
  let login = core.loginStatus(DEVICE_ID).login;
  assert.equal(login.loggedIn, true);
  assert.equal(login.fresh, false);
  // Sliding renewal: expiresAt aage, freshUntil wahi purana.
  const renewed = sendLogin(core, {
    loggedIn: true, fresh: false, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(clock.value() + 15 * 60 * 60 * 1000).toISOString(),
    freshUntil,
  });
  assert.equal(renewed.changed, true, 'renewal material change hai');
  login = core.loginStatus(DEVICE_ID).login;
  assert.equal(login.loggedIn, true);
  assert.equal(login.fresh, false, 'renewal se fresh wapas nahi');
  assert.equal(login.freshUntil, freshUntil);
});

test('login: purani app freshUntil na bheje to fresh jhoot nahi (false)', () => {
  const { core, clock } = makeCore();
  pairDevice(core);
  sendLogin(core, {
    loggedIn: true, fresh: true, maskedEmail: 'aa***@example.com',
    expiresAt: new Date(clock.value() + 15 * 60 * 60 * 1000).toISOString(),
  });
  const login = core.loginStatus(DEVICE_ID).login;
  assert.equal(login.loggedIn, true);
  assert.equal(login.fresh, false);
  assert.equal(login.freshUntil, null);
});
