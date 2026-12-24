// Shared test harness: fake clock, fake socket, envelope builders.
import { RelayCore } from '../src/logic.js';

export function makeClock(start = 1_735_000_000_000) {
  let t = start;
  return {
    now: () => t,
    advance: (ms) => { t += ms; },
    value: () => t,
  };
}

export class FakeSocket {
  constructor() {
    this.sent = []; // parsed JSON messages received from the relay
    this.rawSent = [];
    this.closedWith = null;
    this.readyState = 1; // OPEN
    this.failSend = false;
  }
  send(str) {
    if (this.failSend) throw new Error('socket dead');
    this.rawSent.push(str);
    this.sent.push(JSON.parse(str));
  }
  close(code, reason) {
    this.closedWith = { code, reason };
    this.readyState = 3; // CLOSED
  }
  lastOfType(type) {
    return [...this.sent].reverse().find((m) => m.type === type);
  }
}

export function makeCore(opts = {}) {
  const clock = opts.clock || makeClock();
  const core = new RelayCore({ now: clock.now, limits: opts.limits });
  return { core, clock };
}

export const DEVICE_ID = '11111111-2222-4333-8444-555555555555';
export const DEVICE_ID_2 = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';

export function commandEnvelope(id, deviceId = DEVICE_ID) {
  return {
    v: 1, kind: 'command', id, deviceId, ts: 1735000000,
    nonce: 'bm9uY2U=', ciphertext: 'Y2lwaGVydGV4dA==', mac: 'bWFj',
  };
}

export function resultEnvelope(id, deviceId = DEVICE_ID) {
  return {
    v: 1, kind: 'result', id, deviceId, ts: 1735000001,
    nonce: 'bm9uY2U=', ciphertext: 'cmVzdWx0', mac: 'bWFj',
  };
}

/** Create a pairing and claim it; returns everything a test needs. */
export function pairDevice(core, { deviceId = DEVICE_ID, deviceName = 'Aamir-PC' } = {}) {
  const created = core.createPairing();
  const socket = new FakeSocket();
  const claimed = core.claimPairing(
    { code: created.code, deviceId, deviceName, appVersion: '0.1.0' },
    socket,
  );
  return { created, socket, claimed };
}

/** Assert a function throws a RelayError with the given code/status. */
export function assertRelayError(assert, fn, code, status) {
  assert.throws(fn, (err) => {
    assert.equal(err.code, code, `expected error code ${code}, got ${err.code} (${err.message})`);
    if (status !== undefined) assert.equal(err.status, status);
    return true;
  });
}
