// PC Agent relay — pure logic (PROTOCOL.md section 5).
//
// This module has NO Cloudflare APIs and NO Node APIs, so it runs unchanged
// in a Cloudflare Worker and under `node --test`. worker.js wires it to
// WebSocketPair / Durable Object storage; tests drive it with fake sockets.
//
// The relay only ever routes opaque encrypted envelopes. It never sees the
// shared secret, command plaintext, or screenshots. Pairing codes and device
// tokens are stored as SHA-256 hashes only; plaintext values exist only in
// the return value of the call that created them (shown once).
//
// Origin + email-OTP session (user rules 2026-12-24): every command
// envelope carries origin "chat" | "voice" inside its MAC/AAD, so flipping
// it anywhere in transit breaks agent authentication; the relay validates
// and passes it through unchanged and rejects "local" claims. Chat work
// needs an email-OTP verified session: the relay generates the OTP, stores
// only a salted hash, emails it via a provider interface (fail closed when
// unconfigured), and verification happens ONLY from the authenticated
// device socket (the app UI) — there is no controller verify path and an
// OTP must never be typed in chat. The OTP email address is registered
// only by the device (set locally in the app); no controller route can
// read or change it (status shows it masked).

export const LIMITS = Object.freeze({
  // Pairing (PROTOCOL.md section 1 + 5)
  codeLength: 8,
  codeAlphabet: 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789', // 32 chars, no I/O/0/1
  pairingTtlMs: 5 * 60 * 1000,
  maxWrongAttempts: 5,
  // Traffic
  maxMessageBytes: 12 * 1024 * 1024, // 12 MiB envelope/message cap
  maxPendingPerDevice: 20,
  maxResultsPerDevice: 100,
  resultRetentionMs: 10 * 60 * 1000,
  commandWaitMs: 25 * 1000,
  // Housekeeping: pairing records are kept a while after they finish so the
  // controller can still poll their final status, then pruned.
  pairingRecordRetentionMs: 24 * 60 * 60 * 1000,
  // Rate limits (fixed window, per key supplied by the caller, e.g. client IP)
  rateWindowMs: 60 * 1000,
  pairingCreatePerMinute: 10,
  claimAttemptsPerMinute: 10,
  authAttemptsPerMinute: 30,
  commandsPerMinutePerDevice: 60, // zero-cost: free-tier guardrail
  // Email OTP session
  otpTtlMs: 5 * 60 * 1000,
  otpMaxAttempts: 5,
  otpResendMinIntervalMs: 60 * 1000,
  otpMaxIssuesPerHour: 5,
  sessionTtlMs: 30 * 60 * 1000,
  sessionFreshMs: 5 * 60 * 1000,
  otpEventsCap: 100,
});

export class RelayError extends Error {
  constructor(status, code, message) {
    super(message);
    this.name = 'RelayError';
    this.status = status;
    this.code = code;
  }
}

const encoder = new TextEncoder();

export function utf8ByteLength(str) {
  return encoder.encode(str).length;
}

// ---------------------------------------------------------------------------
// SHA-256 (pure JS; WebCrypto is async-only and this logic is synchronous).
// Verified against FIPS 180-4 vectors in tests.
// ---------------------------------------------------------------------------

const SHA256_K = [
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1,
  0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
  0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786,
  0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
  0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
  0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
  0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
  0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
  0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a,
  0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
  0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
];

function rotr(x, n) {
  return (x >>> n) | (x << (32 - n));
}

/** SHA-256 of a string (UTF-8) or Uint8Array, as lowercase hex. */
export function sha256Hex(input) {
  const bytes = typeof input === 'string' ? encoder.encode(input) : input;
  const bitLen = bytes.length * 8;
  const paddedLen = Math.ceil((bytes.length + 9) / 64) * 64;
  const msg = new Uint8Array(paddedLen);
  msg.set(bytes);
  msg[bytes.length] = 0x80;
  const view = new DataView(msg.buffer);
  // 64-bit big-endian bit length (messages here are far below 2^32 bits).
  view.setUint32(paddedLen - 4, bitLen >>> 0);
  view.setUint32(paddedLen - 8, Math.floor(bitLen / 0x100000000));

  let h0 = 0x6a09e667, h1 = 0xbb67ae85, h2 = 0x3c6ef372, h3 = 0xa54ff53a;
  let h4 = 0x510e527f, h5 = 0x9b05688c, h6 = 0x1f83d9ab, h7 = 0x5be0cd19;
  const w = new Uint32Array(64);

  for (let block = 0; block < paddedLen; block += 64) {
    for (let i = 0; i < 16; i++) w[i] = view.getUint32(block + i * 4);
    for (let i = 16; i < 64; i++) {
      const s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
      const s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
      w[i] = (w[i - 16] + s0 + w[i - 7] + s1) | 0;
    }
    let a = h0, b = h1, c = h2, d = h3, e = h4, f = h5, g = h6, h = h7;
    for (let i = 0; i < 64; i++) {
      const S1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
      const ch = (e & f) ^ (~e & g);
      const t1 = (h + S1 + ch + SHA256_K[i] + w[i]) | 0;
      const S0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
      const maj = (a & b) ^ (a & c) ^ (b & c);
      const t2 = (S0 + maj) | 0;
      h = g; g = f; f = e; e = (d + t1) | 0;
      d = c; c = b; b = a; a = (t1 + t2) | 0;
    }
    h0 = (h0 + a) | 0; h1 = (h1 + b) | 0; h2 = (h2 + c) | 0; h3 = (h3 + d) | 0;
    h4 = (h4 + e) | 0; h5 = (h5 + f) | 0; h6 = (h6 + g) | 0; h7 = (h7 + h) | 0;
  }

  return [h0, h1, h2, h3, h4, h5, h6, h7]
    .map((x) => (x >>> 0).toString(16).padStart(8, '0'))
    .join('');
}

/**
 * Constant-time string comparison. Both sides are hashed first so neither
 * length nor matching-prefix information leaks through timing.
 */
export function timingSafeEqual(a, b) {
  if (typeof a !== 'string' || typeof b !== 'string') return false;
  const ha = sha256Hex(a);
  const hb = sha256Hex(b);
  let diff = 0;
  for (let i = 0; i < ha.length; i++) diff |= ha.charCodeAt(i) ^ hb.charCodeAt(i);
  return diff === 0;
}

/** Controller auth: `Authorization: Bearer <CONTROLLER_TOKEN>`. Fail closed. */
export function checkControllerAuth(authorizationHeader, expectedToken) {
  if (!expectedToken || typeof authorizationHeader !== 'string') return false;
  const match = /^Bearer[ \t]+(.+)$/i.exec(authorizationHeader.trim());
  if (!match) return false;
  return timingSafeEqual(match[1].trim(), expectedToken);
}

// ---------------------------------------------------------------------------
// Pairing codes
// ---------------------------------------------------------------------------

function defaultRandomBytes(n) {
  const bytes = new Uint8Array(n);
  globalThis.crypto.getRandomValues(bytes);
  return bytes;
}

/**
 * 8 chars from the 32-char unambiguous alphabet. 32 is a power of two, so
 * `byte & 31` is perfectly uniform — no modulo bias, no rejection loop.
 */
export function generatePairingCode(randomBytes = defaultRandomBytes) {
  const bytes = randomBytes(LIMITS.codeLength);
  let code = '';
  for (let i = 0; i < LIMITS.codeLength; i++) {
    code += LIMITS.codeAlphabet[bytes[i] & 31];
  }
  return code;
}

export function formatPairingCode(rawCode) {
  return `${rawCode.slice(0, 4)}-${rawCode.slice(4, 8)}`;
}

/**
 * Accepts what a human might type: any case, with or without the dash,
 * stray spaces. Returns the raw 8-char code, or null if malformed.
 */
export function normalizePairingCode(input) {
  if (typeof input !== 'string') return null;
  const cleaned = input.toUpperCase().replace(/[\s-]/g, '');
  if (cleaned.length !== LIMITS.codeLength) return null;
  for (const ch of cleaned) {
    if (!LIMITS.codeAlphabet.includes(ch)) return null;
  }
  return cleaned;
}

export function bytesToHex(bytes) {
  return [...bytes].map((b) => b.toString(16).padStart(2, '0')).join('');
}

function uuidFromBytes(bytes) {
  const b = Uint8Array.from(bytes.slice(0, 16));
  b[6] = (b[6] & 0x0f) | 0x40; // version 4
  b[8] = (b[8] & 0x3f) | 0x80; // variant
  const hex = bytesToHex(b);
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

// ---------------------------------------------------------------------------
// Rate limiter: fixed window per key. In-memory only (a relay restart resets
// windows; the per-pairing attempt burn is the durable brute-force defence).
// ---------------------------------------------------------------------------

export class RateLimiter {
  constructor(now = () => Date.now()) {
    this.now = now;
    this.buckets = new Map(); // key -> {windowStart, count}
  }

  /** Records one hit; returns true if within `limit` per `windowMs`. */
  check(key, limit, windowMs) {
    const t = this.now();
    let bucket = this.buckets.get(key);
    if (!bucket || t - bucket.windowStart >= windowMs) {
      bucket = { windowStart: t, count: 0 };
      this.buckets.set(key, bucket);
    }
    bucket.count += 1;
    if (this.buckets.size > 10000) this.prune(windowMs);
    return bucket.count <= limit;
  }

  prune(windowMs) {
    const t = this.now();
    for (const [key, bucket] of this.buckets) {
      if (t - bucket.windowStart >= windowMs) this.buckets.delete(key);
    }
  }
}

// ---------------------------------------------------------------------------
// Relay core
// ---------------------------------------------------------------------------

function isPlainObject(v) {
  return typeof v === 'object' && v !== null && !Array.isArray(v);
}

function cleanShortString(v, maxLen, fallback) {
  if (typeof v !== 'string') return fallback;
  const trimmed = v.trim().slice(0, maxLen);
  return trimmed || fallback;
}

export class RelayCore {
  /**
   * @param {object} [opts]
   * @param {() => number} [opts.now] clock, ms epoch (injectable for tests)
   * @param {(n:number)=>Uint8Array} [opts.randomBytes]
   * @param {object} [opts.limits] overrides merged over LIMITS (tests)
   */
  constructor(opts = {}) {
    this.now = opts.now || (() => Date.now());
    this.randomBytes = opts.randomBytes || defaultRandomBytes;
    this.limits = { ...LIMITS, ...(opts.limits || {}) };
    this.rate = new RateLimiter(this.now);

    // Serializable state (plain objects so DO storage / JSON just works).
    this.pairings = {}; // pairingId -> pairing record (code hash only)
    this.devices = {}; // deviceId -> device record (token hash only)
    this.pending = {}; // deviceId -> { commandId -> {commandId, envelope, createdAt} }
    this.results = {}; // deviceId -> { commandId -> {commandId, envelope, completedAt} }
    // deviceId -> {email, challenge:{salt,hash,expiresAt,attempts,issuedAt},
    //   session:{sessionId,verifiedAt,expiresAt,freshUntil},
    //   issueHistory:[ms], events:[{event,at,detail}]} — hash only, never code.
    this.otp = {};

    // Live-only state (never serialized).
    this.sockets = new Map(); // deviceId -> socket {send(str), close(code, reason), readyState?}
    this.waiters = new Map(); // `${deviceId}\n${commandId}` -> Set<resolve>
  }

  // -- internal helpers -----------------------------------------------------

  #rateCheck(key, limit, what) {
    if (!this.rate.check(key, limit, this.limits.rateWindowMs)) {
      throw new RelayError(429, 'rate_limited', `Too many ${what}; try again in a minute.`);
    }
  }

  #checkSize(serialized, what) {
    if (utf8ByteLength(serialized) > this.limits.maxMessageBytes) {
      throw new RelayError(413, 'too_large', `${what} exceeds the 12 MiB limit.`);
    }
  }

  #pairingStatus(record) {
    if (record.status === 'waiting' && this.now() >= record.expiresAt) return 'expired';
    if (record.status === 'burned') return 'expired'; // burned flag carries detail
    return record.status; // waiting | claimed | hello-ready
  }

  #validateDeviceId(deviceId) {
    if (typeof deviceId !== 'string' || !/^[A-Za-z0-9-]{1,128}$/.test(deviceId)) {
      throw new RelayError(400, 'invalid_device_id', 'deviceId must be a non-empty id string.');
    }
    return deviceId;
  }

  #validateEnvelope(envelope, expectedKind, deviceId) {
    if (!isPlainObject(envelope)) {
      throw new RelayError(400, 'invalid_envelope', 'envelope must be a JSON object.');
    }
    if (envelope.v !== undefined && envelope.v !== 1) {
      throw new RelayError(400, 'invalid_envelope', 'envelope.v must be 1.');
    }
    const allowedKinds = Array.isArray(expectedKind) ? expectedKind : [expectedKind];
    if (!allowedKinds.includes(envelope.kind)) {
      throw new RelayError(400, 'invalid_envelope', `envelope.kind must be ${allowedKinds.map((k) => `"${k}"`).join(' or ')}.`);
    }
    if (typeof envelope.id !== 'string' || envelope.id.length === 0 || envelope.id.length > 128) {
      throw new RelayError(400, 'invalid_envelope', 'envelope.id must be a non-empty string.');
    }
    if (envelope.deviceId !== undefined && envelope.deviceId !== deviceId) {
      throw new RelayError(400, 'invalid_envelope', 'envelope.deviceId does not match the device.');
    }
    if (envelope.origin !== undefined &&
        envelope.origin !== 'chat' && envelope.origin !== 'voice') {
      // Includes "local": a remote envelope can never claim local origin.
      throw new RelayError(403, 'invalid_origin', 'envelope.origin must be "chat" or "voice".');
    }
    if (typeof envelope.ciphertext !== 'string' || envelope.ciphertext.length === 0) {
      throw new RelayError(400, 'invalid_envelope', 'envelope.ciphertext must be a non-empty string.');
    }
    this.#checkSize(JSON.stringify(envelope), 'Envelope');
  }

  // -- pairing --------------------------------------------------------------

  /**
   * Controller creates a pairing session. The plaintext code is returned
   * here exactly once; only its SHA-256 hash is kept.
   */
  createPairing(rateKey) {
    if (rateKey) this.#rateCheck(`pairing-create:${rateKey}`, this.limits.pairingCreatePerMinute, 'pairing requests');
    this.prune();
    const rawCode = generatePairingCode(this.randomBytes);
    const pairingId = uuidFromBytes(this.randomBytes(16));
    const t = this.now();
    this.pairings[pairingId] = {
      pairingId,
      codeHash: sha256Hex(rawCode),
      status: 'waiting',
      createdAt: t,
      expiresAt: t + this.limits.pairingTtlMs,
      attempts: 0,
      burned: false,
      deviceId: null,
      deviceName: null,
      claimedAt: null,
      hello: null, // {envelope, helloSignature, receivedAt}
    };
    return {
      pairingId,
      code: formatPairingCode(rawCode),
      expiresAt: new Date(t + this.limits.pairingTtlMs).toISOString(),
      expiresAtMs: t + this.limits.pairingTtlMs,
    };
  }

  getPairing(pairingId) {
    this.prune();
    const record = this.pairings[pairingId];
    if (!record) throw new RelayError(404, 'pairing_not_found', 'No such pairing session.');
    const out = {
      pairingId: record.pairingId,
      status: this.#pairingStatus(record),
      burned: record.burned === true,
      deviceId: record.deviceId,
      deviceName: record.deviceName,
      createdAt: new Date(record.createdAt).toISOString(),
      expiresAt: new Date(record.expiresAt).toISOString(),
      expiresAtMs: record.expiresAt,
    };
    if (record.hello) {
      out.hello = {
        envelope: record.hello.envelope,
        helloSignature: record.hello.helloSignature,
      };
    }
    return out;
  }

  /**
   * Device claims a pairing by presenting the code over its WebSocket.
   * On success the device is registered, a fresh deviceToken (32 random
   * bytes, hex) is issued — plaintext returned once, hash stored — and the
   * socket becomes the device's live socket.
   *
   * Wrong-code handling: a claim carries no pairingId, so a failed claim is
   * counted against every currently-waiting pairing. After 5 wrong attempts
   * a waiting pairing is burned and even the correct code no longer works.
   * (In practice there is one waiting pairing at a time; this is what makes
   * online guessing of the 32^8 code space hopeless within 5 minutes.)
   */
  claimPairing({ code, deviceId, deviceName, appVersion } = {}, socket, rateKey) {
    if (rateKey) this.#rateCheck(`claim:${rateKey}`, this.limits.claimAttemptsPerMinute, 'pairing attempts');
    this.#validateDeviceId(deviceId);
    this.prune();

    const rawCode = normalizePairingCode(code);
    const codeHash = rawCode ? sha256Hex(rawCode) : null;
    let matched = null;
    if (codeHash) {
      for (const record of Object.values(this.pairings)) {
        if (timingSafeEqual(record.codeHash, codeHash)) { matched = record; break; }
      }
    }

    if (!matched) {
      // Wrong (or malformed) code: count against every waiting pairing.
      for (const record of Object.values(this.pairings)) {
        if (record.status === 'waiting' && this.now() < record.expiresAt) {
          record.attempts += 1;
          if (record.attempts >= this.limits.maxWrongAttempts) {
            record.status = 'burned';
            record.burned = true;
          }
        }
      }
      throw new RelayError(401, 'invalid_code', 'That pairing code is not valid.');
    }
    if (matched.status === 'burned') {
      throw new RelayError(410, 'pairing_burned', 'This pairing code was burned after too many wrong attempts. Create a new code.');
    }
    if (matched.status === 'claimed' || matched.status === 'hello-ready') {
      throw new RelayError(409, 'pairing_already_used', 'This pairing code was already used. Create a new code.');
    }
    if (this.now() >= matched.expiresAt) {
      throw new RelayError(410, 'pairing_expired', 'This pairing code has expired. Create a new code.');
    }

    const t = this.now();
    const deviceToken = bytesToHex(this.randomBytes(32));
    const name = cleanShortString(deviceName, 100, 'Unknown PC');
    matched.status = 'claimed';
    matched.deviceId = deviceId;
    matched.deviceName = name;
    matched.claimedAt = t;

    const existing = this.devices[deviceId];
    this.devices[deviceId] = {
      deviceId,
      deviceName: name,
      appVersion: cleanShortString(appVersion, 50, existing?.appVersion || null),
      tokenHash: sha256Hex(deviceToken), // plaintext token is never stored
      createdAt: existing?.createdAt ?? t,
      lastSeenAt: t,
      pairingId: matched.pairingId,
    };
    if (socket) this.attachSocket(deviceId, socket);
    return { pairingId: matched.pairingId, deviceId, deviceToken };
  }

  /**
   * Controller uploads the encrypted pairing payload after the claim; the
   * relay forwards it verbatim to the claimed device's socket. The payload
   * is opaque here (encrypted under a key derived from the pairing code).
   */
  sendPairingPayload(pairingId, payload) {
    this.prune();
    const record = this.pairings[pairingId];
    if (!record) throw new RelayError(404, 'pairing_not_found', 'No such pairing session.');
    if (record.status === 'waiting') {
      throw new RelayError(409, 'pairing_not_claimed', 'No device has claimed this pairing yet.');
    }
    if (record.status === 'burned' || (record.status === 'waiting' && this.now() >= record.expiresAt)) {
      throw new RelayError(410, 'pairing_expired', 'This pairing session is no longer usable.');
    }
    if (!isPlainObject(payload)) {
      throw new RelayError(400, 'invalid_payload', 'payload must be a JSON object.');
    }
    const message = JSON.stringify({ type: 'pairing_payload', payload });
    this.#checkSize(message, 'Pairing payload message');
    const socket = this.#liveSocket(record.deviceId);
    if (!socket) {
      throw new RelayError(409, 'device_offline', 'The claimed device is not connected right now.');
    }
    try {
      socket.send(message);
    } catch {
      this.detachSocket(record.deviceId, socket);
      throw new RelayError(409, 'device_offline', 'The claimed device is not connected right now.');
    }
    return { pairingId, deviceId: record.deviceId };
  }

  // -- device auth / registry ----------------------------------------------

  /**
   * Returning device authenticates with the token issued at claim time.
   * Unknown device and wrong token are both rejected; comparison is
   * constant-time over hashes.
   */
  authDevice({ deviceId, deviceToken } = {}, socket, rateKey) {
    if (rateKey) this.#rateCheck(`auth:${rateKey}`, this.limits.authAttemptsPerMinute, 'auth attempts');
    this.#validateDeviceId(deviceId);
    const device = this.devices[deviceId];
    if (!device) {
      throw new RelayError(401, 'unknown_device', 'This device is not paired with the relay.');
    }
    if (typeof deviceToken !== 'string' || !timingSafeEqual(sha256Hex(deviceToken), device.tokenHash)) {
      throw new RelayError(401, 'bad_device_token', 'Device token does not match. Pair again.');
    }
    device.lastSeenAt = this.now();
    if (socket) this.attachSocket(deviceId, socket);
    return { deviceId, deviceName: device.deviceName };
  }

  listDevices() {
    this.prune();
    return Object.values(this.devices).map((d) => ({
      deviceId: d.deviceId,
      deviceName: d.deviceName,
      appVersion: d.appVersion ?? null,
      online: this.isOnline(d.deviceId),
      lastSeenAt: d.lastSeenAt ? new Date(d.lastSeenAt).toISOString() : null,
      lastSeenAtMs: d.lastSeenAt ?? null,
    }));
  }

  /** Unpair at the relay: registry, socket, pending and results all go. */
  deleteDevice(deviceId) {
    const device = this.devices[deviceId];
    if (!device) throw new RelayError(404, 'unknown_device', 'No such device.');
    const socket = this.sockets.get(deviceId);
    if (socket) {
      this.sockets.delete(deviceId);
      try { socket.close(4000, 'unpaired'); } catch { /* already gone */ }
    }
    delete this.devices[deviceId];
    delete this.pending[deviceId];
    delete this.results[deviceId];
    delete this.otp[deviceId];
    for (const [key, resolvers] of this.waiters) {
      if (key.startsWith(`${deviceId}\n`)) {
        for (const resolve of resolvers) resolve(null);
        this.waiters.delete(key);
      }
    }
    return { deviceId, deleted: true };
  }

  // -- sockets --------------------------------------------------------------

  /**
   * One socket per device: a new connection replaces (and closes) the old.
   * Socket interface: { send(string), close(code, reason), readyState? }.
   */
  attachSocket(deviceId, socket) {
    const old = this.sockets.get(deviceId);
    if (old && old !== socket) {
      try { old.close(4000, 'replaced by new connection'); } catch { /* already gone */ }
    }
    this.sockets.set(deviceId, socket);
    const device = this.devices[deviceId];
    if (device) device.lastSeenAt = this.now();
  }

  detachSocket(deviceId, socket) {
    if (this.sockets.get(deviceId) === socket) this.sockets.delete(deviceId);
  }

  #liveSocket(deviceId) {
    const socket = this.sockets.get(deviceId);
    if (!socket) return null;
    // readyState: 1 = OPEN (WebSocket spec). Undefined in simple fakes = open.
    if (socket.readyState !== undefined && socket.readyState !== 1) {
      this.sockets.delete(deviceId);
      return null;
    }
    return socket;
  }

  isOnline(deviceId) {
    return this.#liveSocket(deviceId) !== null;
  }

  touch(deviceId) {
    const device = this.devices[deviceId];
    if (device) device.lastSeenAt = this.now();
  }

  // -- commands / results ---------------------------------------------------

  /**
   * Controller posts a command envelope. Offline devices are rejected
   * (409 device_offline) rather than queued — per spec. Online: the
   * envelope is recorded as pending and pushed over the device socket.
   */
  postCommand(deviceId, envelope) {
    this.prune();
    const device = this.devices[deviceId];
    if (!device) throw new RelayError(404, 'unknown_device', 'No such device.');
    this.#rateCheck(`commands:${deviceId}`, this.limits.commandsPerMinutePerDevice, 'commands');
    this.#validateEnvelope(envelope, 'command', deviceId);

    const socket = this.#liveSocket(deviceId);
    if (!socket) {
      throw new RelayError(409, 'device_offline', 'Device is offline. The PC and agent app must be on and connected.');
    }
    const pendingForDevice = (this.pending[deviceId] ??= {});
    if (pendingForDevice[envelope.id] || this.results[deviceId]?.[envelope.id]) {
      throw new RelayError(409, 'duplicate_command', 'A command with this id already exists.');
    }
    if (Object.keys(pendingForDevice).length >= this.limits.maxPendingPerDevice) {
      throw new RelayError(429, 'queue_full', `Device already has ${this.limits.maxPendingPerDevice} pending commands.`);
    }
    pendingForDevice[envelope.id] = {
      commandId: envelope.id,
      envelope,
      createdAt: this.now(),
    };
    try {
      socket.send(JSON.stringify({ type: 'command', envelope }));
    } catch {
      delete pendingForDevice[envelope.id];
      this.detachSocket(deviceId, socket);
      throw new RelayError(409, 'device_offline', 'Device connection dropped while sending.');
    }
    return { commandId: envelope.id };
  }

  /**
   * Wait up to timeoutMs for a result envelope. Resolves with the envelope,
   * or null on timeout / device deletion / pending expiry. Never rejects.
   */
  waitForResult(deviceId, commandId, timeoutMs) {
    const existing = this.results[deviceId]?.[commandId];
    if (existing) return Promise.resolve(existing.envelope);
    if (!this.pending[deviceId]?.[commandId]) return Promise.resolve(null);
    return new Promise((resolve) => {
      const key = `${deviceId}\n${commandId}`;
      let resolvers = this.waiters.get(key);
      if (!resolvers) {
        resolvers = new Set();
        this.waiters.set(key, resolvers);
      }
      const timer = setTimeout(() => {
        resolvers.delete(done);
        if (resolvers.size === 0) this.waiters.delete(key);
        resolve(null);
      }, Math.max(0, timeoutMs));
      const done = (envelope) => {
        clearTimeout(timer);
        resolve(envelope);
      };
      resolvers.add(done);
    });
  }

  getResult(deviceId, commandId) {
    this.prune();
    if (!this.devices[deviceId]) {
      throw new RelayError(404, 'unknown_device', 'No such device.');
    }
    const done = this.results[deviceId]?.[commandId];
    if (done) return { status: 'done', commandId, envelope: done.envelope };
    if (this.pending[deviceId]?.[commandId]) return { status: 'pending', commandId };
    throw new RelayError(404, 'result_not_found', 'No pending or retained result with this command id (results are kept 10 minutes).');
  }

  pendingCount(deviceId) {
    return Object.keys(this.pending[deviceId] ?? {}).length;
  }

  // -- device -> relay messages --------------------------------------------

  /**
   * Handle one post-auth device message (raw string from the socket).
   * Returns a small descriptor of what happened; throws RelayError on
   * invalid input. Sending any reply is the caller's job (spec defines no
   * pong; ping only refreshes lastSeen).
   */
  handleDeviceMessage(deviceId, raw) {
    if (typeof raw !== 'string') {
      throw new RelayError(400, 'invalid_message', 'Device messages must be JSON text.');
    }
    this.#checkSize(raw, 'Device message');
    let msg;
    try {
      msg = JSON.parse(raw);
    } catch {
      throw new RelayError(400, 'invalid_message', 'Device message is not valid JSON.');
    }
    if (!isPlainObject(msg) || typeof msg.type !== 'string') {
      throw new RelayError(400, 'invalid_message', 'Device message must be an object with a type.');
    }
    if (!this.devices[deviceId]) {
      throw new RelayError(401, 'unknown_device', 'This device is not paired with the relay.');
    }
    this.touch(deviceId);
    this.prune();

    switch (msg.type) {
      case 'ping':
        return { type: 'ping' };

      case 'result': {
        this.#validateEnvelope(msg.envelope, 'result', deviceId);
        const commandId = msg.envelope.id;
        const resultsForDevice = (this.results[deviceId] ??= {});
        resultsForDevice[commandId] = {
          commandId,
          envelope: msg.envelope,
          completedAt: this.now(),
        };
        // Bound memory: keep only the newest results per device.
        const entries = Object.values(resultsForDevice)
          .sort((a, b) => a.completedAt - b.completedAt);
        while (entries.length > this.limits.maxResultsPerDevice) {
          delete resultsForDevice[entries.shift().commandId];
        }
        if (this.pending[deviceId]) delete this.pending[deviceId][commandId];
        const key = `${deviceId}\n${commandId}`;
        const resolvers = this.waiters.get(key);
        if (resolvers) {
          this.waiters.delete(key);
          for (const resolve of resolvers) resolve(msg.envelope);
        }
        return { type: 'result', commandId };
      }

      case 'hello': {
        // Spec: hello is "a normal encrypted envelope" (kind command|result);
        // accept "result", and tolerate "hello" so a labelling difference in
        // the agent cannot break pairing. The envelope stays opaque here.
        this.#validateEnvelope(msg.envelope, ['result', 'hello'], deviceId);
        if (typeof msg.helloSignature !== 'string' || msg.helloSignature.length === 0 || msg.helloSignature.length > 4096) {
          throw new RelayError(400, 'invalid_hello', 'helloSignature must be a non-empty string.');
        }
        // Attach to this device's most recent claimed pairing. A repeat
        // hello (retry) simply overwrites — idempotent.
        let target = null;
        for (const record of Object.values(this.pairings)) {
          if (record.deviceId === deviceId && (record.status === 'claimed' || record.status === 'hello-ready')) {
            if (!target || record.claimedAt >= target.claimedAt) target = record;
          }
        }
        if (!target) {
          throw new RelayError(409, 'no_active_pairing', 'No claimed pairing is waiting for a hello from this device.');
        }
        target.hello = {
          envelope: msg.envelope,
          helloSignature: msg.helloSignature,
          receivedAt: this.now(),
        };
        target.status = 'hello-ready';
        return { type: 'hello', pairingId: target.pairingId };
      }

      case 'otp_email_register': {
        const out = this.registerOtpEmail(deviceId, msg.email);
        return { type: 'otp_email_register', ...out };
      }

      case 'otp_verify': {
        // App UI only, over the authenticated device socket. There is no
        // controller/chat verify path anywhere in this relay.
        const session = this.verifyOtp(deviceId, msg.code);
        return { type: 'otp_session', session };
      }

      case 'otp_session_revoke': {
        this.revokeSession(deviceId, 'User ne app se session band kiya (logout/STOP).');
        return { type: 'otp_session_revoked' };
      }

      case 'auth':
      case 'claim':
        throw new RelayError(400, 'already_authenticated', 'This connection is already authenticated.');

      default:
        throw new RelayError(400, 'unknown_message_type', `Unknown device message type "${msg.type}".`);
    }
  }

  // -- email OTP session ----------------------------------------------------
  // Verification is device-socket only (app UI). Controller routes can
  // request an OTP, read masked session status, and revoke — never verify,
  // never read/change the email address.

  #otpRecord(deviceId) {
    return (this.otp[deviceId] ??= {
      email: null, challenge: null, session: null, issueHistory: [], events: [],
    });
  }

  #otpEvent(record, event, detail) {
    record.events.push({ event, at: new Date(this.now()).toISOString(), detail });
    while (record.events.length > this.limits.otpEventsCap) record.events.shift();
  }

  static maskEmail(email) {
    if (!email || !email.includes('@')) return '';
    const [local, domain] = email.split('@');
    return `${local.slice(0, Math.min(2, local.length))}***@${domain}`;
  }

  /** Device-only: register/change the OTP email (set locally in the app). */
  registerOtpEmail(deviceId, email) {
    if (!this.devices[deviceId]) {
      throw new RelayError(401, 'unknown_device', 'This device is not paired with the relay.');
    }
    const clean = typeof email === 'string' ? email.trim().toLowerCase() : '';
    if (clean && !/^[^@\s]{1,64}@[^@\s]+\.[^@\s]{2,}$/.test(clean)) {
      throw new RelayError(400, 'invalid_email', 'OTP email address is not valid.');
    }
    const record = this.#otpRecord(deviceId);
    record.email = clean || null;
    this.#otpEvent(record, 'otp_email_registered',
      clean ? `OTP email app se set hua: ${RelayCore.maskEmail(clean)}` : 'OTP email hata diya gaya.');
    return { maskedEmail: RelayCore.maskEmail(record.email) };
  }

  #generateOtpCode() {
    // Rejection sampling: uniform 000000-999999, no modulo bias.
    for (;;) {
      const b = this.randomBytes(4);
      const n = ((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]) >>> 0;
      if (n < 4294000000) return String(n % 1000000).padStart(6, '0');
    }
  }

  /**
   * Generate + email an OTP. `sendEmail(email, code)` is the provider
   * interface; when it is missing/not configured this fails closed and no
   * challenge is left active. The code is never returned or stored plain.
   */
  async requestOtp(deviceId, sendEmail) {
    if (!this.devices[deviceId]) {
      throw new RelayError(404, 'unknown_device', 'No such device.');
    }
    const record = this.#otpRecord(deviceId);
    if (!record.email) {
      this.#otpEvent(record, 'otp_issue_failed', 'OTP email app settings mein set nahi hai.');
      throw new RelayError(409, 'otp_email_not_configured',
        'OTP email app settings mein set nahi hai. PC par app mein email likh kar save karein.');
    }
    if (typeof sendEmail !== 'function') {
      this.#otpEvent(record, 'otp_issue_failed', 'Email bhejne wala system set nahi hai (fail closed).');
      throw new RelayError(503, 'email_not_configured',
        'Email sending is not configured on the relay; OTP not sent (fail closed).');
    }
    const t = this.now();
    record.issueHistory = record.issueHistory.filter((x) => t - x < 60 * 60 * 1000);
    const last = record.issueHistory[record.issueHistory.length - 1];
    if (last !== undefined && t - last < this.limits.otpResendMinIntervalMs) {
      this.#otpEvent(record, 'otp_resend_limited', 'Bohat jaldi dobara OTP manga gaya.');
      throw new RelayError(429, 'otp_resend_limited',
        'Thodi dair ruk kar dobara OTP mangein (1 minute).');
    }
    if (record.issueHistory.length >= this.limits.otpMaxIssuesPerHour) {
      this.#otpEvent(record, 'otp_resend_limited', 'Ek ghante mein OTP ki had poori ho gayi.');
      throw new RelayError(429, 'otp_resend_limited',
        'Ek ghante mein bohat zyada OTP mange gaye. Baad mein try karein.');
    }
    const code = this.#generateOtpCode();
    const salt = bytesToHex(this.randomBytes(16));
    record.challenge = {
      salt,
      hash: sha256Hex(`pc-agent-otp-v1|${deviceId}|${salt}|${code}`),
      issuedAt: t,
      expiresAt: t + this.limits.otpTtlMs,
      attempts: 0,
    };
    record.issueHistory.push(t);
    try {
      await sendEmail(record.email, code);
    } catch {
      record.challenge = null; // fail closed: undelivered code must not verify
      this.#otpEvent(record, 'otp_issue_failed', 'OTP email bhejna fail ho gaya.');
      throw new RelayError(502, 'email_send_failed', 'OTP email nahi bheji ja saki.');
    }
    this.#otpEvent(record, 'otp_issued',
      `OTP email par bhej diya gaya: ${RelayCore.maskEmail(record.email)}`);
    return {
      sent: true,
      maskedEmail: RelayCore.maskEmail(record.email),
      expiresAt: new Date(record.challenge.expiresAt).toISOString(),
      expiresAtMs: record.challenge.expiresAt,
      message: 'OTP email par bhej diya hai. Code PC par app ki OTP screen ' +
        'mein likhein — chat mein kabhi nahi.',
    };
  }

  /**
   * Verify an OTP. Called ONLY from the authenticated device socket (app
   * UI). Returns the new session snapshot on success.
   */
  verifyOtp(deviceId, code) {
    if (!this.devices[deviceId]) {
      throw new RelayError(401, 'unknown_device', 'This device is not paired with the relay.');
    }
    const record = this.#otpRecord(deviceId);
    const challenge = record.challenge;
    const entered = typeof code === 'string' ? code.trim() : '';
    if (!challenge) {
      this.#otpEvent(record, 'otp_verify_failed', 'Koi OTP challenge active nahi tha.');
      throw new RelayError(409, 'otp_not_issued', 'Pehle OTP mangein, phir code app mein likhein.');
    }
    if (this.now() >= challenge.expiresAt) {
      record.challenge = null;
      this.#otpEvent(record, 'otp_expired', 'OTP expire ho gaya tha.');
      throw new RelayError(410, 'otp_expired', 'OTP expire ho gaya hai. Naya OTP mangein.');
    }
    if (challenge.attempts >= this.limits.otpMaxAttempts) {
      record.challenge = null;
      this.#otpEvent(record, 'otp_burned', 'Zyada ghalat koshishon par OTP band kar diya gaya.');
      throw new RelayError(410, 'otp_burned', 'Bohat zyada ghalat koshishen. Naya OTP mangein.');
    }
    const candidate = sha256Hex(`pc-agent-otp-v1|${deviceId}|${challenge.salt}|${entered}`);
    if (!timingSafeEqual(candidate, challenge.hash)) {
      challenge.attempts += 1;
      const burned = challenge.attempts >= this.limits.otpMaxAttempts;
      if (burned) record.challenge = null;
      this.#otpEvent(record, burned ? 'otp_burned' : 'otp_verify_failed',
        burned ? 'Zyada ghalat koshishon par OTP band kar diya gaya.'
               : 'Ghalat OTP likha gaya (app mein).');
      throw new RelayError(401, burned ? 'otp_burned' : 'otp_wrong',
        burned ? 'Bohat zyada ghalat koshishen. Naya OTP mangein.'
               : 'Code ghalat hai. Email wala code dobara check karke likhein.');
    }
    record.challenge = null; // single-use
    const t = this.now();
    record.session = {
      sessionId: uuidFromBytes(this.randomBytes(16)),
      verifiedAt: t,
      expiresAt: t + this.limits.sessionTtlMs,
      freshUntil: t + this.limits.sessionFreshMs,
    };
    this.#otpEvent(record, 'otp_verified', 'OTP verify ho gaya; chat session khul gaya (30 minute).');
    return this.sessionStatus(deviceId);
  }

  sessionStatus(deviceId) {
    if (!this.devices[deviceId]) {
      throw new RelayError(404, 'unknown_device', 'No such device.');
    }
    const record = this.otp[deviceId];
    const t = this.now();
    const session = record?.session ?? null;
    const verified = !!session && t < session.expiresAt;
    return {
      deviceId,
      otpEmailConfigured: !!record?.email,
      maskedEmail: RelayCore.maskEmail(record?.email),
      verified,
      fresh: verified && t < session.freshUntil,
      verifiedAt: session ? new Date(session.verifiedAt).toISOString() : null,
      verifiedAtMs: session?.verifiedAt ?? null,
      expiresAt: session ? new Date(session.expiresAt).toISOString() : null,
      expiresAtMs: session?.expiresAt ?? null,
      freshUntil: session ? new Date(session.freshUntil).toISOString() : null,
      freshUntilMs: session?.freshUntil ?? null,
      remainingSec: verified ? Math.max(0, Math.floor((session.expiresAt - t) / 1000)) : 0,
      recentEvents: (record?.events ?? []).slice(-10),
    };
  }

  revokeSession(deviceId, reason = 'Session band kar diya gaya.') {
    if (!this.devices[deviceId]) {
      throw new RelayError(404, 'unknown_device', 'No such device.');
    }
    const record = this.#otpRecord(deviceId);
    record.session = null;
    record.challenge = null;
    this.#otpEvent(record, 'otp_session_revoked', reason);
    const socket = this.#liveSocket(deviceId);
    if (socket) {
      try { socket.send(JSON.stringify({ type: 'otp_session_revoked' })); } catch { /* gone */ }
    }
    return this.sessionStatus(deviceId);
  }

  // -- housekeeping / persistence ------------------------------------------

  /**
   * Drop expired results and stale pending commands (10-minute retention),
   * and pairing records long past use. Devices are never pruned.
   */
  prune() {
    const t = this.now();
    for (const [deviceId, resultsForDevice] of Object.entries(this.results)) {
      for (const [commandId, entry] of Object.entries(resultsForDevice)) {
        if (t - entry.completedAt >= this.limits.resultRetentionMs) {
          delete resultsForDevice[commandId];
        }
      }
      if (Object.keys(resultsForDevice).length === 0) delete this.results[deviceId];
    }
    for (const [deviceId, pendingForDevice] of Object.entries(this.pending)) {
      for (const [commandId, entry] of Object.entries(pendingForDevice)) {
        if (t - entry.createdAt >= this.limits.resultRetentionMs) {
          delete pendingForDevice[commandId];
          const key = `${deviceId}\n${commandId}`;
          const resolvers = this.waiters.get(key);
          if (resolvers) {
            this.waiters.delete(key);
            for (const resolve of resolvers) resolve(null);
          }
        }
      }
      if (Object.keys(pendingForDevice).length === 0) delete this.pending[deviceId];
    }
    for (const [pairingId, record] of Object.entries(this.pairings)) {
      if (t - record.createdAt >= this.limits.pairingRecordRetentionMs) {
        delete this.pairings[pairingId];
      }
    }
  }

  /**
   * State that survives a relay restart: device registry + pairing
   * sessions (hashes only). Pending commands and results are deliberately
   * NOT persisted — envelopes can be up to 12 MiB (screenshots), far over
   * Durable Object per-value storage limits, and they are only retained
   * 10 minutes anyway. After a restart the controller simply re-sends.
   */
  exportPersisted() {
    return JSON.parse(JSON.stringify({
      version: 1,
      pairings: this.pairings,
      devices: this.devices,
      otp: this.otp, // email + OTP hash + session only; never a plaintext code
    }));
  }

  importPersisted(state) {
    if (!isPlainObject(state)) return;
    if (isPlainObject(state.pairings)) this.pairings = state.pairings;
    if (isPlainObject(state.devices)) this.devices = state.devices;
    if (isPlainObject(state.otp)) this.otp = state.otp;
  }

  /** Full state including pending/results (tests, debugging). */
  exportState() {
    return JSON.parse(JSON.stringify({
      version: 1,
      pairings: this.pairings,
      devices: this.devices,
      pending: this.pending,
      results: this.results,
      otp: this.otp,
    }));
  }

  importState(state) {
    this.importPersisted(state);
    if (isPlainObject(state?.pending)) this.pending = state.pending;
    if (isPlainObject(state?.results)) this.results = state.results;
  }
}
