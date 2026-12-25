// Zero-cost rule (2026-12-24): relay is free-tier only for one user.
// Guardrails keep worst-case usage inside Cloudflare Workers free limits;
// direct loopback mode needs no relay at all.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { LIMITS } from '../src/logic.js';

test('relay free-tier guardrails stay bounded', () => {
  // 60 commands/min sustained = 86,400/day worst case, inside the
  // 100k requests/day Workers free tier for a single user.
  assert.ok(LIMITS.commandsPerMinutePerDevice <= 60);
  assert.ok(LIMITS.commandsPerMinutePerDevice * 60 * 24 <= 100_000);
  assert.ok(LIMITS.maxPendingPerDevice <= 20);
  assert.ok(LIMITS.maxResultsPerDevice <= 100);
  assert.ok(LIMITS.pairingCreatePerMinute <= 10);
  // No email-OTP limits remain: login is in-app, relay sends no email.
  assert.ok(!Object.keys(LIMITS).some((k) => /otp|email/i.test(k)));
  assert.ok(LIMITS.maxMessageBytes <= 12 * 1024 * 1024);
});
