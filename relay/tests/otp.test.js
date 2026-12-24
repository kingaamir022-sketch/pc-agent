// Email-OTP session + origin rules (user rules 2026-12-24).
// Verification is device-socket only; controller can request/status/revoke
// but never verify, and never read/change the OTP email (masked only).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { RelayCore } from '../src/logic.js';
import { createEmailSender } from '../src/worker.js';
import {
  makeCore, pairDevice, commandEnvelope, assertRelayError, DEVICE_ID,
} from './helpers.js';

function pairedWithEmail() {
  const { core, clock } = makeCore();
  const { socket } = pairDevice(core);
  core.registerOtpEmail(DEVICE_ID, 'Aamir@Example.com');
  const sent = [];
  const sendEmail = async (to, code) => { sent.push({ to, code }); };
  return { core, clock, socket, sent, sendEmail };
}

test('otp: request emails code, stores hash only, status masked', async () => {
  const { core, sent, sendEmail } = pairedWithEmail();
  const out = await core.requestOtp(DEVICE_ID, sendEmail);
  assert.equal(out.sent, true);
  assert.equal(out.maskedEmail, 'aa***@example.com');
  assert.equal(sent.length, 1);
  assert.equal(sent[0].to, 'aamir@example.com');
  assert.match(sent[0].code, /^\d{6}$/);
  assert.ok(!JSON.stringify(out).includes(sent[0].code), 'code in response');
  const persisted = JSON.stringify(core.exportPersisted());
  assert.ok(!persisted.includes(sent[0].code), 'plaintext code persisted');
  const status = core.sessionStatus(DEVICE_ID);
  assert.equal(status.otpEmailConfigured, true);
  assert.equal(status.maskedEmail, 'aa***@example.com');
  assert.equal(status.verified, false);
});

test('otp: verify via device message opens session, single-use', async () => {
  const { core, sent, sendEmail } = pairedWithEmail();
  await core.requestOtp(DEVICE_ID, sendEmail);
  const outcome = core.handleDeviceMessage(
    DEVICE_ID, JSON.stringify({ type: 'otp_verify', code: sent[0].code }));
  assert.equal(outcome.type, 'otp_session');
  assert.equal(outcome.session.verified, true);
  assert.equal(outcome.session.fresh, true);
  assert.ok(outcome.session.remainingSec > 1700);
  // Single-use: same code again fails.
  assertRelayError(assert,
    () => core.verifyOtp(DEVICE_ID, sent[0].code), 'otp_not_issued', 409);
  // Events never contain the code.
  const events = JSON.stringify(core.sessionStatus(DEVICE_ID).recentEvents);
  assert.ok(!events.includes(sent[0].code));
});

test('otp: wrong attempts burn, expiry, resend limits', async () => {
  const { core, clock, sent, sendEmail } = pairedWithEmail();
  await core.requestOtp(DEVICE_ID, sendEmail);
  // Resend too soon.
  await assert.rejects(core.requestOtp(DEVICE_ID, sendEmail),
    (err) => err.code === 'otp_resend_limited' && err.status === 429);
  for (let i = 0; i < 5; i++) {
    assert.throws(() => core.verifyOtp(DEVICE_ID, '999999'));
  }
  assertRelayError(assert,
    () => core.verifyOtp(DEVICE_ID, sent[0].code), 'otp_not_issued', 409);

  clock.advance(61 * 1000);
  await core.requestOtp(DEVICE_ID, sendEmail);
  clock.advance(5 * 60 * 1000 + 1);
  assertRelayError(assert,
    () => core.verifyOtp(DEVICE_ID, sent[1].code), 'otp_expired', 410);
});

test('otp: unconfigured email/provider fails closed', async () => {
  const { core } = makeCore();
  pairDevice(core);
  await assert.rejects(core.requestOtp(DEVICE_ID, async () => {}),
    (err) => err.code === 'otp_email_not_configured');
  core.registerOtpEmail(DEVICE_ID, 'aamir@example.com');
  await assert.rejects(core.requestOtp(DEVICE_ID, null),
    (err) => err.code === 'email_not_configured' && err.status === 503);
  await assert.rejects(
    core.requestOtp(DEVICE_ID, async () => { throw new Error('smtp down'); }),
    (err) => err.code === 'email_send_failed');
  // Undelivered challenge must not verify.
  assertRelayError(assert,
    () => core.verifyOtp(DEVICE_ID, '000000'), 'otp_not_issued', 409);
});

test('otp: email change only from device, invalid rejected, revoke works', async () => {
  const { core, socket, sent, sendEmail } = pairedWithEmail();
  assertRelayError(assert,
    () => core.registerOtpEmail('unknown-device', 'x@example.com'),
    'unknown_device', 401);
  assertRelayError(assert,
    () => core.registerOtpEmail(DEVICE_ID, 'not-an-email'),
    'invalid_email', 400);
  const outcome = core.handleDeviceMessage(DEVICE_ID, JSON.stringify(
    { type: 'otp_email_register', email: 'new@example.com' }));
  assert.equal(outcome.maskedEmail, 'ne***@example.com');

  await core.requestOtp(DEVICE_ID, sendEmail);
  assert.equal(sent[0].to, 'new@example.com');
  core.verifyOtp(DEVICE_ID, sent[0].code);
  assert.equal(core.sessionStatus(DEVICE_ID).verified, true);
  const revoked = core.revokeSession(DEVICE_ID, 'test revoke');
  assert.equal(revoked.verified, false);
  assert.ok(socket.lastOfType('otp_session_revoked'));
});

test('otp: session expiry + fresh window', async () => {
  const { core, clock, sent, sendEmail } = pairedWithEmail();
  await core.requestOtp(DEVICE_ID, sendEmail);
  core.verifyOtp(DEVICE_ID, sent[0].code);
  clock.advance(6 * 60 * 1000);
  let status = core.sessionStatus(DEVICE_ID);
  assert.equal(status.verified, true);
  assert.equal(status.fresh, false);
  clock.advance(25 * 60 * 1000);
  status = core.sessionStatus(DEVICE_ID);
  assert.equal(status.verified, false);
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

test('email sender: unconfigured is null, configured posts provider JSON', async () => {
  assert.equal(createEmailSender({}), null);
  assert.equal(createEmailSender({ EMAIL_API_URL: 'https://x' }), null);
  const calls = [];
  const sender = createEmailSender({
    EMAIL_API_URL: 'https://mail.example/send',
    EMAIL_API_KEY: 'test-key',
    EMAIL_FROM: 'agent@example.com',
  }, async (url, opts) => {
    calls.push({ url, opts });
    return { ok: true, status: 200 };
  });
  await sender('aamir@example.com', '123456');
  assert.equal(calls.length, 1);
  assert.equal(calls[0].opts.headers.Authorization, 'Bearer test-key');
  const body = JSON.parse(calls[0].opts.body);
  assert.equal(body.to, 'aamir@example.com');
  assert.ok(body.text.includes('123456'));
  assert.ok(body.text.includes('Chat mein kabhi na likhein'));
});
