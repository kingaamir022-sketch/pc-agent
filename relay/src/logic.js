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
// Origin + app login status (user rules, v0.3.0): every command envelope
// carries origin "chat" | "voice" inside its MAC/AAD, so flipping it
// anywhere in transit breaks agent authentication; the relay validates
// and passes it through unchanged and rejects "local" claims. The old
// email-OTP system is REMOVED: the user now logs in with Gmail + password
// inside the PC app only — the password never reaches chat, the controller
// or this relay. The device only reports
// {type:"login_status", loggedIn, fresh, maskedEmail, expiresAt,
// freshUntil} over its
// authenticated socket; the relay stores that snapshot on the device
// record and shows it to the controller. A login_status carrying a
// password/OTP/secret field is rejected outright and never stored. Old
// OTP messages/routes answer 410 otp_removed.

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
  // Rabta stability (v0.6.2): device pal bhar offline ho to command
  // phenka nahi jata — itni der queue mein rehta hai aur reconnect
  // par pohanch jata hai. Envelope ki replay hadd 120s hai, is liye
  // queue us se chhoti rakhi hai.
  offlineQueueMs: 100 * 1000, // v0.10.0: 60s par Excel scroll command queue mein mar gaya (80s timeout); replay hadd 120s ke andar
  // App har 500ms ping (seq ke saath) bhejti hai; itni der koi
  // message na aye to socket mara hua (half-open) samjho.
  // v0.11.1 agent policy se match: 2s khamoshi par degraded +
  // parallel replacement (swap zyada se zyada 5s mein), 6s par
  // offline declare, phir reconnect 0.25+1.5+1s. socketStale
  // 10s in sab se bara hai, is liye replacement/reconnect ke
  // doran controller ko jhooti offline nahi dikhti; asal band
  // network par relay zyada se zyada 10s mein honest offline
  // dikhata hai (15s/60s jhooti online bohat dair thi, 1.5s
  // agent abort flap ki jad tha).
  socketStaleMs: 10 * 1000,
  // Ping har 500ms ata hai; lastSeen har ping par likhna
  // bekaar hai. Touch throttle: 1s se pehle dobara nahi
  // (stale hadd 10s hai, 1s lag se koi farq nahi padta).
  touchThrottleMs: 1000,
  // Housekeeping: pairing records are kept a while after they finish so the
  // controller can still poll their final status, then pruned.
  pairingRecordRetentionMs: 24 * 60 * 60 * 1000,
  // Rate limits (fixed window, per key supplied by the caller, e.g. client IP)
  rateWindowMs: 60 * 1000,
  pairingCreatePerMinute: 10,
  claimAttemptsPerMinute: 10,
  // 180: tez reconnect (5s offline lock) par sahi auth bhi
  // ginna jata hai; 30 par flap mein app minute bhar ruk jati thi.
  authAttemptsPerMinute: 180,
  commandsPerMinutePerDevice: 60, // zero-cost: free-tier guardrail
  // Remote Help (team member ki madad, host ki ijazat se full
  // control): code ek dafa ka, consent host ki screen par, session
  // ki sakht hadd. Interactive control hai is liye command hadd
  // bari hai, lekin phir bhi hadd hai.
  helpCodeTtlMs: 10 * 60 * 1000,
  helpConsentTtlMs: 3 * 60 * 1000,
  helpMaxSessionMs: 4 * 60 * 60 * 1000,
  helpRecordRetentionMs: 10 * 60 * 1000, // band session ki halat poll ke liye
  helpCreatePerMinute: 10,
  helpJoinPerMinute: 10,
  helpCommandsPerMinute: 600,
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
    // App login snapshot lives on each device record as
    // device.login = {loggedIn, fresh, maskedEmail, expiresAt,
    // freshUntil} — reported
    // by the device only; never a password/OTP (rejected, see below).

    // Remote Help sessions: memory-only by design. Relay restart =
    // sab help session band (host ko naya code + nayi ijazat deni
    // hogi) — permanent access kabhi save nahi hota. Code aur
    // host/controller token sirf hash mein rehte hain.
    this.helpSessions = {}; // sessionId -> record (hashes only)
    this.helpPending = {}; // sessionId -> { commandId -> entry }
    this.helpResults = {}; // sessionId -> { commandId -> entry }

    // Live-only state (never serialized).
    this.sockets = new Map(); // deviceId -> socket {send(str), close(code, reason), readyState?}
    this.helpSockets = new Map(); // sessionId -> host socket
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
      // Re-pairing the same device keeps its last reported login snapshot;
      // the app re-reports login_status after connecting anyway.
      login: existing?.login ?? null,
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
  authDevice({ deviceId, deviceToken, appVersion, deviceName } = {},
      socket, rateKey) {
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
    // v0.14.0 jad fix: appVersion pehle sirf claim (pairing) par
    // likha jata tha, is liye devices list hamesha pairing wali
    // purani version (masalan 0.1.0) dikhati thi jabke asal app
    // status mein nayi version (0.13.2) batati thi. Har auth
    // (har reconnect/update ke baad pehla message) par asal
    // appVersion + deviceName taaza karo; khali/ghalat value
    // purani ko nahi urayegi. changed=true par worker persist
    // karega, warna auth persist skip wala purana usool rahega.
    let changed = false;
    const nextVersion = cleanShortString(appVersion, 50, null);
    if (nextVersion && nextVersion !== device.appVersion) {
      device.appVersion = nextVersion;
      changed = true;
    }
    const nextName = cleanShortString(deviceName, 100, null);
    if (nextName && nextName !== device.deviceName) {
      device.deviceName = nextName;
      changed = true;
    }
    if (socket) this.attachSocket(deviceId, socket);
    return {
      deviceId, deviceName: device.deviceName,
      appVersion: device.appVersion ?? null, changed,
    };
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
      login: this.#loginSnapshot(d),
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
    delete this.devices[deviceId]; // login snapshot goes with the record
    delete this.pending[deviceId];
    delete this.results[deviceId];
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
    // Offline queue + delivered-magar-result-na-aya commands
    // dobara pohancha do (tartib se). v0.10.0: app duplicate par
    // cached result wapas karti hai, kaam dobara nahi hota —
    // is liye redelivery se command gum nahi hota aur duplicate
    // action bhi nahi hota.
    const pendingForDevice = this.pending[deviceId] ?? {};
    const queued = Object.values(pendingForDevice)
      .sort((a, b) => a.createdAt - b.createdAt);
    for (const entry of queued) {
      // v0.11.0 command_ack: delivered sirf app ke ack par. Ack na aya
      // ho to reconnect par dobara bhejo (app duplicate par cached
      // result deti hai, kaam dobara nahi hota). Ack ho chuka aur
      // result baqi ho to bhi dobara bhejo taake cached result aye.
      const age = this.now() - entry.createdAt;
      if (age >= this.limits.resultRetentionMs) continue;
      if (!entry.sentAt && !entry.acked && age >= this.limits.offlineQueueMs) continue;
      try {
        socket.send(JSON.stringify({ type: 'command', envelope: entry.envelope }));
        entry.sentAt = this.now();
      } catch {
        this.detachSocket(deviceId, socket);
        break;
      }
    }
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
    // Half-open socket: kagaz par open, asal mein mara hua (NAT/DO
    // restart/sleep). App har 500ms ping bhejti hai aur v0.11.1
    // mein 2s par replacement, 6s par offline declare karti hai;
    // socketStaleMs (10s) us se bara hai taake replacement ke
    // doran jhooti offline na dikhe, magar us ke baad khamoshi
    // ka matlab rabta khatam — online dikhana jhoot hoga aur
    // command khala mein chala jayega. Band karke offline mano;
    // command queue mein rahega aur reconnect par pohanch jayega.
    const device = this.devices[deviceId];
    if (device?.lastSeenAt &&
        this.now() - device.lastSeenAt > this.limits.socketStaleMs) {
      this.sockets.delete(deviceId);
      try { socket.close(4000, 'stale connection'); } catch { /* gone */ }
      return null;
    }
    return socket;
  }

  isOnline(deviceId) {
    return this.#liveSocket(deviceId) !== null;
  }

  // lastSeen refresh, throttled: ping har 500ms ata hai, har
  // dafa likhna bekaar kaam hai. force = material message
  // (result/login_status/command_ack) par hamesha likho.
  // Wapas: lastSeen asal mein badla ya nahi.
  touch(deviceId, force = false) {
    const device = this.devices[deviceId];
    if (!device) return false;
    const t = this.now();
    if (!force && device.lastSeenAt &&
        t - device.lastSeenAt < this.limits.touchThrottleMs) {
      return false;
    }
    device.lastSeenAt = t;
    return true;
  }

  // -- commands / results ---------------------------------------------------

  /**
   * Controller posts a command envelope. Online: recorded as pending
   * and pushed over the device socket. Offline (v0.6.2): the command
   * is QUEUED for up to offlineQueueMs and delivered the moment the
   * device reconnects — a socket that flaps for a few seconds no
   * longer fails every other command with device_offline. The
   * controller polls for the result either way.
   */
  postCommand(deviceId, envelope) {
    this.prune();
    const device = this.devices[deviceId];
    if (!device) throw new RelayError(404, 'unknown_device', 'No such device.');
    this.#rateCheck(`commands:${deviceId}`, this.limits.commandsPerMinutePerDevice, 'commands');
    this.#validateEnvelope(envelope, 'command', deviceId);

    const pendingForDevice = (this.pending[deviceId] ??= {});
    if (pendingForDevice[envelope.id] || this.results[deviceId]?.[envelope.id]) {
      throw new RelayError(409, 'duplicate_command', 'A command with this id already exists.');
    }
    if (Object.keys(pendingForDevice).length >= this.limits.maxPendingPerDevice) {
      throw new RelayError(429, 'queue_full', `Device already has ${this.limits.maxPendingPerDevice} pending commands.`);
    }
    const entry = {
      commandId: envelope.id,
      envelope,
      createdAt: this.now(),
      delivered: false,
    };
    pendingForDevice[envelope.id] = entry;
    const socket = this.#liveSocket(deviceId);
    if (!socket) {
      return { commandId: envelope.id, queued: true };
    }
    try {
      socket.send(JSON.stringify({ type: 'command', envelope }));
      entry.sentAt = this.now(); // delivered ack par hoga, enqueue par nahi
    } catch {
      // Bhejte hue rabta toota: command queue mein rehne do,
      // reconnect par pohanch jayega (phenka nahi).
      this.detachSocket(deviceId, socket);
      return { commandId: envelope.id, queued: true };
    }
    return { commandId: envelope.id, queued: false };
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
    const pending = this.pending[deviceId]?.[commandId];
    if (pending) {
      // v0.9.7 rukna-report: controller ko wajah mile — device
      // online hai ya nahi, command pohancha ya queue mein hai,
      // kitni der se ruka hai. Khamosh timeout nahi.
      const device = this.devices[deviceId];
      return {
        status: 'pending', commandId,
        online: !!this.#liveSocket(deviceId),
        delivered: !!pending.delivered,
        acked: !!pending.acked,
        queuedMs: Math.max(0, this.now() - pending.createdAt),
        lastSeenAt: device?.lastSeenAt ?? null,
      };
    }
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
    // v0.11.1 ping FAST-PATH: pong prune/housekeeping se PEHLE
    // foran wapas. Pehle har ping par prune() chalta tha (sab
    // pending/results/pairings scan) — DO par yahi dair pong ko
    // sust karti thi aur agent 1.5s par zinda socket kaat deta
    // tha. Touch bhi throttled hai. Seq waisa hi wapas taake
    // agent RTT naap sake (sirf number/short string qabool).
    if (msg.type === 'ping') {
      this.touch(deviceId);
      const seq = (typeof msg.seq === 'number' &&
          Number.isFinite(msg.seq)) ||
        (typeof msg.seq === 'string' && msg.seq.length <= 32)
        ? msg.seq : null;
      return { type: 'ping', reply: { type: 'pong', seq } };
    }
    this.touch(deviceId, true);
    this.prune();

    switch (msg.type) {

      case 'command_ack': {
        const entry = this.pending[deviceId]?.[msg.commandId];
        if (entry) {
          entry.acked = msg.accepted !== false;
          entry.delivered = entry.acked;
          entry.ackedAt = this.now();
        }
        return { type: 'command_ack', commandId: msg.commandId ?? null };
      }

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
        // Ack (v0.6.2): app result ko tab tak sambhalti hai jab tak
        // ack na mile; rabta beech mein toote to reconnect par
        // dobara bhej deti hai — screenshot jaisi bari reply bhi
        // flap mein zaya nahi hoti.
        return { type: 'result', commandId, reply: { type: 'result_ack', commandId } };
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

      case 'login_status': {
        const { login, changed } =
          this.recordLoginStatus(deviceId, msg);
        // changed=false par worker persist nahi karega: har
        // reconnect/swap par wahi login_status DO storage mein
        // dobara likhna bekaar aur sust tha.
        return { type: 'login_status', login, changed };
      }

      // Old email-OTP system: removed in v0.3.0. Answer loudly (410) so an
      // old app/controller fails with a clear reason instead of hanging.
      case 'otp_email_register':
      case 'otp_request':
      case 'otp_verify':
      case 'otp_session_revoke':
      case 'otp_sent':
      case 'otp_session':
      case 'otp_error':
      case 'otp_session_revoked':
        throw new RelayError(410, 'otp_removed',
          'OTP system khatam ho gaya hai. PC par app mein Gmail + password ' +
          'se login karein — password chat/relay par kabhi nahi bhejna.');

      case 'auth':
      case 'claim':
        throw new RelayError(400, 'already_authenticated', 'This connection is already authenticated.');

      default:
        throw new RelayError(400, 'unknown_message_type', `Unknown device message type "${msg.type}".`);
    }
  }

  // -- app login status -----------------------------------------------------
  // Gmail + password login happens ONLY inside the PC app. The device
  // reports a snapshot {loggedIn, fresh, maskedEmail, expiresAt,
  // freshUntil}; the
  // relay stores it on the device record and shows it to the controller.
  // There is no route/message that can log in, log out, or carry a
  // password/OTP — a secret field in login_status is rejected, not stored.

  static maskEmail(email) {
    if (!email || typeof email !== 'string' || !email.includes('@')) return '';
    const [local, domain] = email.split('@');
    if (!local || !domain) return '';
    if (local.includes('*')) return `${local.slice(0, 64)}@${domain.slice(0, 128)}`;
    return `${local.slice(0, Math.min(2, local.length))}***@${domain.slice(0, 128)}`;
  }

  /** Current login snapshot for a device record (expiry applied). */
  #loginSnapshot(device) {
    const login = isPlainObject(device?.login) ? device.login : null;
    if (!login) {
      return {
        loggedIn: false, fresh: false, maskedEmail: '',
        expiresAt: null, freshUntil: null,
      };
    }
    const expiresAt = typeof login.expiresAt === 'string' ? login.expiresAt : null;
    const freshUntil =
      typeof login.freshUntil === 'string' ? login.freshUntil : null;
    const expired = expiresAt !== null && this.now() >= Date.parse(expiresAt);
    // Fresh (sensitive 30 minute) ki expiry session expiry se
    // ALAG hai: pehle fresh session ke 15 ghante tak true dikhta
    // raha, jo jhoot tha. freshUntil na ho (purani app) to fresh
    // maloom nahi — jhoot ki jagah false (fail closed); agent
    // khud fresh gate enforce karta hai, yah sirf report hai.
    const freshAlive = freshUntil !== null &&
      this.now() < Date.parse(freshUntil);
    return {
      loggedIn: login.loggedIn === true && !expired,
      fresh: login.loggedIn === true && login.fresh === true &&
        !expired && freshAlive,
      maskedEmail: RelayCore.maskEmail(login.maskedEmail),
      expiresAt,
      freshUntil,
    };
  }

  /**
   * Device-only: record the app login snapshot. Only the five contract
   * fields are kept; any password/OTP/secret-looking field (top level or
   * nested) rejects the whole message and leaves the old snapshot intact.
   */
  recordLoginStatus(deviceId, msg) {
    const device = this.devices[deviceId];
    if (!device) {
      throw new RelayError(401, 'unknown_device', 'This device is not paired with the relay.');
    }
    if (!isPlainObject(msg)) {
      throw new RelayError(400, 'invalid_login_status', 'login_status must be a JSON object.');
    }
    const secretKey = /(password|passwd|pwd|otp|secret|credential|api[-_]?key|access[-_]?token|refresh[-_]?token)/i;
    const scan = (value) => {
      if (Array.isArray(value)) return value.some(scan);
      if (!isPlainObject(value)) return false;
      return Object.entries(value).some(([k, v]) => secretKey.test(k) || scan(v));
    };
    if (scan(msg)) {
      throw new RelayError(400, 'password_not_allowed',
        'Password/OTP relay par kabhi nahi bhejna. Login sirf PC par app ' +
        'ke andar hota hai; relay ko sirf login_status bhejein.');
    }
    if (typeof msg.loggedIn !== 'boolean') {
      throw new RelayError(400, 'invalid_login_status', 'login_status.loggedIn must be true or false.');
    }
    if (msg.fresh !== undefined && typeof msg.fresh !== 'boolean') {
      throw new RelayError(400, 'invalid_login_status', 'login_status.fresh must be true or false.');
    }
    if (msg.maskedEmail !== undefined && typeof msg.maskedEmail !== 'string') {
      throw new RelayError(400, 'invalid_login_status', 'login_status.maskedEmail must be a string.');
    }
    const parseTimeField = (value, field) => {
      if (value === undefined || value === null) return null;
      const ms = typeof value === 'number'
        ? value
        : (typeof value === 'string' ? Date.parse(value) : NaN);
      if (!Number.isFinite(ms)) {
        throw new RelayError(400, 'invalid_login_status',
          `login_status.${field} must be an ISO time, epoch ms, or null.`);
      }
      return new Date(ms).toISOString();
    };
    const expiresAt = parseTimeField(msg.expiresAt, 'expiresAt');
    // Fresh ki alag expiry (sliding renewal par expiresAt barhta
    // hai, freshUntil nahi barhta).
    const freshUntil = parseTimeField(msg.freshUntil, 'freshUntil');
    const next = {
      loggedIn: msg.loggedIn,
      fresh: msg.loggedIn && msg.fresh === true,
      // Masked again here: even if a device sent the full address, only
      // the masked form is ever stored or shown.
      maskedEmail: RelayCore.maskEmail(
        typeof msg.maskedEmail === 'string' ? msg.maskedEmail.trim().toLowerCase() : ''),
      expiresAt,
      freshUntil: msg.loggedIn ? freshUntil : null,
    };
    // Persist sirf material change par: wahi snapshot dobara
    // aye (har reconnect/swap par ata hai) to changed=false,
    // worker DO storage nahi likhega.
    const prev = isPlainObject(device.login) ? device.login : null;
    const changed = !prev ||
      prev.loggedIn !== next.loggedIn ||
      prev.fresh !== next.fresh ||
      prev.maskedEmail !== next.maskedEmail ||
      prev.expiresAt !== next.expiresAt ||
      (prev.freshUntil ?? null) !== next.freshUntil;
    device.login = next;
    return { login: this.#loginSnapshot(device), changed };
  }

  /** Controller read: login snapshot + online flag for one device. */
  loginStatus(deviceId) {
    const device = this.devices[deviceId];
    if (!device) {
      throw new RelayError(404, 'unknown_device', 'No such device.');
    }
    return {
      deviceId,
      online: this.isOnline(deviceId),
      login: this.#loginSnapshot(device),
    };
  }

  // -- Remote Help sessions ------------------------------------------------
  //
  // Host (team member) code banata hai, controller (Aamir) code se
  // join karta hai, lekin control sirf tab milta hai jab host apni
  // screen par consent de (help_consent allow). Relay command/screen
  // nahi dekh sakta: envelope opaque hai, origin "remote-help" hai,
  // aur session secret code-derived key mein lapeta payload se banta
  // hai jo relay khol hi nahi sakta. Host kabhi bhi band kar sakta
  // hai (help_end / banner); band session dobara zinda nahi hota.

  #helpRecord(sessionId) {
    const record = this.helpSessions[sessionId];
    if (!record) {
      throw new RelayError(404, 'help_session_not_found',
        'No such Remote Help session. Host se naya code lein.');
    }
    return record;
  }

  #helpAuth(record, token, role) {
    const hash = role === 'host' ? record.hostTokenHash
      : record.controllerTokenHash;
    if (!hash || typeof token !== 'string' ||
        !timingSafeEqual(sha256Hex(token), hash)) {
      throw new RelayError(401, 'help_unauthorized',
        'Remote Help session token nahi mila. Dobara join karein.');
    }
  }

  #helpPublic(record) {
    return {
      sessionId: record.sessionId,
      state: record.state, // waiting|consent_pending|active|rejected|ended|expired
      hostDeviceId: record.hostDeviceId,
      hostName: record.hostName,
      controllerName: record.controllerName,
      controllerDeviceName: record.controllerDeviceName,
      hostOnline: this.#helpLiveSocket(record.sessionId) !== null,
      createdAt: new Date(record.createdAt).toISOString(),
      codeExpiresAt: new Date(record.codeExpiresAt).toISOString(),
      consentExpiresAt: record.consentExpiresAt
        ? new Date(record.consentExpiresAt).toISOString() : null,
      consentAt: record.consentAt
        ? new Date(record.consentAt).toISOString() : null,
      sessionExpiresAt: record.consentAt
        ? new Date(record.consentAt + this.limits.helpMaxSessionMs)
            .toISOString()
        : null,
      endedAt: record.endedAt
        ? new Date(record.endedAt).toISOString() : null,
      endReason: record.endReason || null,
    };
  }

  #helpLiveSocket(sessionId) {
    const socket = this.helpSockets.get(sessionId);
    if (!socket) return null;
    if (socket.readyState !== undefined && socket.readyState !== 1) {
      this.helpSockets.delete(sessionId);
      return null;
    }
    return socket;
  }

  #helpEnd(record, state, reason) {
    if (record.state === 'ended' || record.state === 'rejected' ||
        record.state === 'expired') return false;
    record.state = state;
    record.endedAt = this.now();
    record.endReason = reason;
    // Rukay hue command jawab ke baghair khatam: controller poll
    // par session band dekhega, jhooti kamyabi kabhi nahi.
    const keyPrefix = `help:${record.sessionId}\n`;
    for (const [key, resolvers] of this.waiters) {
      if (key.startsWith(keyPrefix)) {
        for (const resolve of resolvers) resolve(null);
        this.waiters.delete(key);
      }
    }
    delete this.helpPending[record.sessionId];
    return true;
  }

  #helpNotifyHost(record, message) {
    const socket = this.#helpLiveSocket(record.sessionId);
    if (!socket) return false;
    try {
      socket.send(JSON.stringify(message));
      return true;
    } catch {
      this.helpSockets.delete(record.sessionId);
      return false;
    }
  }

  /** Host code banata hai. Code sirf is jawab mein ek dafa ata hai. */
  createHelpSession({ hostDeviceId, hostName, appVersion } = {}, rateKey) {
    if (rateKey) this.#rateCheck(`help-create:${rateKey}`,
      this.limits.helpCreatePerMinute, 'Remote Help code requests');
    this.#validateDeviceId(hostDeviceId);
    this.prune();
    for (const record of Object.values(this.helpSessions)) {
      if (record.hostDeviceId !== hostDeviceId) continue;
      if (record.state === 'active') {
        throw new RelayError(409, 'help_already_active',
          'Is laptop par pehle se Remote Help session chal raha hai. ' +
          'Pehle use band karein.');
      }
      if (record.state === 'waiting' ||
          record.state === 'consent_pending') {
        this.#helpEnd(record, 'ended', 'replaced_by_new_code');
        this.#helpNotifyHost(record,
          { type: 'help_ended', reason: 'replaced_by_new_code' });
      }
    }
    const rawCode = generatePairingCode(this.randomBytes);
    const sessionId = uuidFromBytes(this.randomBytes(16));
    const hostToken = bytesToHex(this.randomBytes(32));
    const t = this.now();
    const record = {
      sessionId,
      codeHash: sha256Hex(rawCode),
      hostTokenHash: sha256Hex(hostToken),
      controllerTokenHash: null,
      hostDeviceId,
      hostName: cleanShortString(hostName, 100, 'Team member laptop'),
      appVersion: cleanShortString(appVersion, 50, null),
      controllerName: null,
      controllerDeviceName: null,
      state: 'waiting',
      attempts: 0,
      createdAt: t,
      codeExpiresAt: t + this.limits.helpCodeTtlMs,
      consentExpiresAt: null,
      consentAt: null,
      endedAt: null,
      endReason: null,
      payloadDelivered: false,
    };
    this.helpSessions[sessionId] = record;
    return {
      ...this.#helpPublic(record),
      code: formatPairingCode(rawCode),
      hostToken,
    };
  }

  /**
   * Controller code se join karta hai. Join = control NAHI; host ki
   * consent screen abhi baqi hai. Ghalat code waiting session par
   * gina jata hai, 5 ghalti par code jal jata hai (pairing jaisa).
   */
  joinHelpSession({ code, controllerName, controllerDeviceName } = {},
      rateKey) {
    if (rateKey) this.#rateCheck(`help-join:${rateKey}`,
      this.limits.helpJoinPerMinute, 'Remote Help join attempts');
    this.prune();
    const rawCode = normalizePairingCode(code);
    const codeHash = rawCode ? sha256Hex(rawCode) : null;
    let matched = null;
    if (codeHash) {
      for (const record of Object.values(this.helpSessions)) {
        if (timingSafeEqual(record.codeHash, codeHash)) {
          matched = record;
          break;
        }
      }
    }
    if (!matched) {
      for (const record of Object.values(this.helpSessions)) {
        if (record.state === 'waiting') {
          record.attempts += 1;
          if (record.attempts >= this.limits.maxWrongAttempts) {
            this.#helpEnd(record, 'expired', 'code_burned');
            this.#helpNotifyHost(record,
              { type: 'help_ended', reason: 'code_burned' });
          }
        }
      }
      throw new RelayError(401, 'invalid_code',
        'Yah Remote Help code sahi nahi hai. Host se code dobara ' +
        'check karke likhein.');
    }
    if (matched.state !== 'waiting') {
      throw new RelayError(409, 'help_code_already_used',
        'Yah code pehle istemal ho chuka hai ya session band hai. ' +
        'Host se naya code lein.');
    }
    const controllerToken = bytesToHex(this.randomBytes(32));
    matched.controllerTokenHash = sha256Hex(controllerToken);
    matched.controllerName =
      cleanShortString(controllerName, 60, 'Madad karne wala');
    matched.controllerDeviceName =
      cleanShortString(controllerDeviceName, 60, '');
    matched.state = 'consent_pending';
    matched.consentExpiresAt = this.now() + this.limits.helpConsentTtlMs;
    this.#helpNotifyHost(matched, {
      type: 'help_join',
      controllerName: matched.controllerName,
      controllerDeviceName: matched.controllerDeviceName,
    });
    return { ...this.#helpPublic(matched), controllerToken };
  }

  /** Controller ya host apne token se session ki halat dekhta hai. */
  getHelpSession(sessionId, token) {
    this.prune();
    const record = this.#helpRecord(sessionId);
    const isController = record.controllerTokenHash &&
      typeof token === 'string' &&
      timingSafeEqual(sha256Hex(token), record.controllerTokenHash);
    if (!isController) this.#helpAuth(record, token, 'host');
    return this.#helpPublic(record);
  }

  /**
   * Controller ka encrypted session-secret payload host tak pohanchta
   * hai. Payload opaque hai (salt/nonce/ciphertext sirf); relay
   * secret nahi dekh sakta. Consent is ke baad host ki screen par.
   */
  sendHelpPayload(sessionId, token, payload) {
    this.prune();
    const record = this.#helpRecord(sessionId);
    this.#helpAuth(record, token, 'controller');
    if (record.state !== 'consent_pending') {
      throw new RelayError(409, 'help_not_consent_pending',
        'Session ijazat ke intezar mein nahi hai.');
    }
    if (!isPlainObject(payload)) {
      throw new RelayError(400, 'invalid_payload',
        'payload must be a JSON object.');
    }
    for (const key of Object.keys(payload)) {
      if (!['salt', 'nonce', 'ciphertext'].includes(key) ||
          typeof payload[key] !== 'string') {
        throw new RelayError(400, 'invalid_payload',
          'payload mein sirf salt/nonce/ciphertext ho sakta hai.');
      }
    }
    const message = JSON.stringify({
      type: 'help_payload',
      payload,
      controllerName: record.controllerName,
      controllerDeviceName: record.controllerDeviceName,
    });
    this.#checkSize(message, 'Remote Help payload message');
    if (!this.#helpNotifyHost(record, JSON.parse(message))) {
      throw new RelayError(409, 'help_host_offline',
        'Host laptop is waqt relay se jura nahi hai. Host ko app ' +
        'khula rakhne ko kahein, phir dobara try karein.');
    }
    record.payloadDelivered = true;
    return this.#helpPublic(record);
  }

  #validateHelpEnvelope(envelope, expectedKind, record) {
    if (!isPlainObject(envelope)) {
      throw new RelayError(400, 'invalid_envelope',
        'envelope must be a JSON object.');
    }
    if (envelope.v !== undefined && envelope.v !== 1) {
      throw new RelayError(400, 'invalid_envelope',
        'envelope.v must be 1.');
    }
    if (envelope.kind !== expectedKind) {
      throw new RelayError(400, 'invalid_envelope',
        `envelope.kind must be "${expectedKind}".`);
    }
    if (typeof envelope.id !== 'string' || envelope.id.length === 0 ||
        envelope.id.length > 128) {
      throw new RelayError(400, 'invalid_envelope',
        'envelope.id must be a non-empty string.');
    }
    if (envelope.deviceId !== record.hostDeviceId) {
      throw new RelayError(400, 'invalid_envelope',
        'envelope.deviceId host laptop se match nahi karta.');
    }
    if (envelope.origin !== 'remote-help') {
      throw new RelayError(403, 'invalid_origin',
        'Remote Help envelope ka origin "remote-help" lazmi hai.');
    }
    if (typeof envelope.ciphertext !== 'string' ||
        envelope.ciphertext.length === 0) {
      throw new RelayError(400, 'invalid_envelope',
        'envelope.ciphertext must be a non-empty string.');
    }
    this.#checkSize(JSON.stringify(envelope), 'Envelope');
  }

  /**
   * Controller command bhejta hai — sirf Active (ijazat shuda)
   * session mein. Host pal bhar offline ho to command thodi der
   * queue mein rehta hai aur reconnect par pohanchta hai.
   */
  postHelpCommand(sessionId, token, envelope) {
    this.prune();
    const record = this.#helpRecord(sessionId);
    this.#helpAuth(record, token, 'controller');
    if (record.state !== 'active') {
      throw new RelayError(409, 'help_not_active',
        'Host ne abhi ijazat nahi di ya session band hai. ' +
        'Command nahi bheja gaya.');
    }
    this.#rateCheck(`help-commands:${sessionId}`,
      this.limits.helpCommandsPerMinute, 'Remote Help commands');
    this.#validateHelpEnvelope(envelope, 'command', record);
    const pending = (this.helpPending[sessionId] ??= {});
    if (pending[envelope.id] ||
        this.helpResults[sessionId]?.[envelope.id]) {
      throw new RelayError(409, 'duplicate_command',
        'A command with this id already exists.');
    }
    if (Object.keys(pending).length >= this.limits.maxPendingPerDevice) {
      throw new RelayError(429, 'queue_full',
        'Bohat zyada command rukay hue hain, thodi dair ruken.');
    }
    const entry = {
      commandId: envelope.id, envelope, createdAt: this.now(),
      delivered: false,
    };
    pending[envelope.id] = entry;
    const sent = this.#helpNotifyHost(record,
      { type: 'help_command', envelope });
    if (sent) entry.sentAt = this.now();
    return { commandId: envelope.id, queued: !sent };
  }

  waitForHelpResult(sessionId, commandId, timeoutMs) {
    const existing = this.helpResults[sessionId]?.[commandId];
    if (existing) return Promise.resolve(existing.envelope);
    if (!this.helpPending[sessionId]?.[commandId]) {
      return Promise.resolve(null);
    }
    return new Promise((resolve) => {
      const key = `help:${sessionId}\n${commandId}`;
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

  getHelpResult(sessionId, token, commandId) {
    this.prune();
    const record = this.#helpRecord(sessionId);
    this.#helpAuth(record, token, 'controller');
    const done = this.helpResults[sessionId]?.[commandId];
    if (done) {
      return { status: 'done', commandId, envelope: done.envelope };
    }
    const pending = this.helpPending[sessionId]?.[commandId];
    if (pending) {
      return {
        status: 'pending', commandId,
        hostOnline: this.#helpLiveSocket(sessionId) !== null,
        queuedMs: Math.max(0, this.now() - pending.createdAt),
        sessionState: record.state,
      };
    }
    throw new RelayError(404, 'result_not_found',
      'Is command ka result nahi mila (session band ho gaya ho ' +
      'sakta hai).');
  }

  /** Controller ya host HTTP se session band karta hai. */
  endHelpSession(sessionId, token, reason) {
    this.prune();
    const record = this.#helpRecord(sessionId);
    const isController = record.controllerTokenHash &&
      typeof token === 'string' &&
      timingSafeEqual(sha256Hex(token), record.controllerTokenHash);
    if (!isController) this.#helpAuth(record, token, 'host');
    const cleanReason = cleanShortString(reason, 60,
      isController ? 'controller_end' : 'host_stop');
    if (this.#helpEnd(record, 'ended', cleanReason) && isController) {
      this.#helpNotifyHost(record,
        { type: 'help_ended', reason: cleanReason });
    }
    return this.#helpPublic(record);
  }

  /** Host apni help socket jorta hai (session token se). */
  authHelpHost({ sessionId, hostToken } = {}, socket, rateKey) {
    if (rateKey) this.#rateCheck(`help-auth:${rateKey}`,
      this.limits.authAttemptsPerMinute, 'Remote Help auth attempts');
    this.prune();
    const record = this.#helpRecord(sessionId);
    this.#helpAuth(record, hostToken, 'host');
    if (record.state === 'ended' || record.state === 'rejected' ||
        record.state === 'expired') {
      throw new RelayError(410, 'help_session_ended',
        'Yah Remote Help session band ho chuka hai. Naya code banayein.');
    }
    if (socket) {
      const old = this.helpSockets.get(sessionId);
      if (old && old !== socket) {
        try { old.close(4000, 'replaced by new connection'); }
        catch { /* already gone */ }
      }
      this.helpSockets.set(sessionId, socket);
      // Queue walay command reconnect par dobara pohancha do
      // (host duplicate par cached result deta hai).
      const queued = Object.values(this.helpPending[sessionId] ?? {})
        .sort((a, b) => a.createdAt - b.createdAt);
      for (const entry of queued) {
        if (this.now() - entry.createdAt >=
            this.limits.offlineQueueMs && !entry.sentAt) continue;
        try {
          socket.send(JSON.stringify(
            { type: 'help_command', envelope: entry.envelope }));
          entry.sentAt = this.now();
        } catch {
          this.helpSockets.delete(sessionId);
          break;
        }
      }
    }
    return this.#helpPublic(record);
  }

  detachHelpSocket(sessionId, socket) {
    if (this.helpSockets.get(sessionId) === socket) {
      this.helpSockets.delete(sessionId);
    }
  }

  /**
   * Host socket se aya message: consent, result, end, ping.
   * Consent sirf consent_pending halat mein qabool hai — relay par
   * bhi ijazat ke baghair Active nahi banta.
   */
  handleHelpHostMessage(sessionId, raw) {
    if (typeof raw !== 'string') {
      throw new RelayError(400, 'invalid_message',
        'Device messages must be JSON text.');
    }
    this.#checkSize(raw, 'Remote Help message');
    let msg;
    try { msg = JSON.parse(raw); } catch {
      throw new RelayError(400, 'invalid_message',
        'Device message is not valid JSON.');
    }
    if (!isPlainObject(msg) || typeof msg.type !== 'string') {
      throw new RelayError(400, 'invalid_message',
        'Device message must be an object with a type.');
    }
    const record = this.#helpRecord(sessionId);
    if (msg.type === 'ping') {
      const seq = (typeof msg.seq === 'number' &&
          Number.isFinite(msg.seq)) ||
        (typeof msg.seq === 'string' && msg.seq.length <= 32)
        ? msg.seq : null;
      return { type: 'ping', reply: { type: 'pong', seq } };
    }
    this.prune();
    switch (msg.type) {
      case 'help_consent': {
        if (record.state !== 'consent_pending') {
          throw new RelayError(409, 'help_not_consent_pending',
            'Ijazat is waqt nahi di ja sakti (session ki halat: ' +
            record.state + ').');
        }
        if (msg.decision === 'allow') {
          record.state = 'active';
          record.consentAt = this.now();
          return { type: 'help_consent', state: 'active' };
        }
        if (msg.decision === 'reject') {
          this.#helpEnd(record, 'rejected', 'host_rejected');
          return { type: 'help_consent', state: 'rejected' };
        }
        throw new RelayError(400, 'invalid_consent',
          'decision "allow" ya "reject" hona chahiye.');
      }
      case 'help_result': {
        this.#validateHelpEnvelope(msg.envelope, 'result', record);
        const commandId = msg.envelope.id;
        const results = (this.helpResults[sessionId] ??= {});
        results[commandId] = {
          commandId, envelope: msg.envelope,
          completedAt: this.now(),
        };
        const entries = Object.values(results)
          .sort((a, b) => a.completedAt - b.completedAt);
        while (entries.length > this.limits.maxResultsPerDevice) {
          delete results[entries.shift().commandId];
        }
        if (this.helpPending[sessionId]) {
          delete this.helpPending[sessionId][commandId];
        }
        const key = `help:${sessionId}\n${commandId}`;
        const resolvers = this.waiters.get(key);
        if (resolvers) {
          this.waiters.delete(key);
          for (const resolve of resolvers) resolve(msg.envelope);
        }
        return {
          type: 'help_result', commandId,
          reply: { type: 'result_ack', commandId },
        };
      }
      case 'help_end': {
        const reason = cleanShortString(msg.reason, 60, 'host_stop');
        this.#helpEnd(record, 'ended', reason);
        return { type: 'help_end', state: record.state };
      }
      default:
        throw new RelayError(400, 'unknown_message_type',
          `Unknown Remote Help message type "${msg.type}".`);
    }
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
        // Queue mein para (na pohancha) command offlineQueueMs ke
        // baad khatam: envelope ki replay hadd 120s hai, us ke baad
        // pohanchana bhi bekaar aur hairan-kun hoga.
        const expired = entry.delivered
          ? t - entry.createdAt >= this.limits.resultRetentionMs
          : t - entry.createdAt >= this.limits.offlineQueueMs;
        if (expired) {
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
    // Remote Help expiry: code/consent waqt par khatam, active
    // session zyada se zyada helpMaxSessionMs. Band record thodi
    // der rehta hai taake controller ko wajah mil jaye.
    for (const [sessionId, record] of Object.entries(this.helpSessions)) {
      if (record.state === 'waiting' && t >= record.codeExpiresAt) {
        this.#helpEnd(record, 'expired', 'code_expired');
        this.#helpNotifyHost(record,
          { type: 'help_ended', reason: 'code_expired' });
      } else if (record.state === 'consent_pending' &&
          record.consentExpiresAt && t >= record.consentExpiresAt) {
        this.#helpEnd(record, 'expired', 'consent_expired');
        this.#helpNotifyHost(record,
          { type: 'help_ended', reason: 'consent_expired' });
      } else if (record.state === 'active' && record.consentAt &&
          t >= record.consentAt + this.limits.helpMaxSessionMs) {
        this.#helpEnd(record, 'ended', 'session_timeout');
        this.#helpNotifyHost(record,
          { type: 'help_ended', reason: 'session_timeout' });
      }
      if ((record.state === 'ended' || record.state === 'rejected' ||
           record.state === 'expired') && record.endedAt &&
          t - record.endedAt >= this.limits.helpRecordRetentionMs) {
        delete this.helpSessions[sessionId];
        delete this.helpPending[sessionId];
        delete this.helpResults[sessionId];
        this.helpSockets.delete(sessionId);
      }
    }
    for (const [sessionId, pending] of Object.entries(this.helpPending)) {
      for (const [commandId, entry] of Object.entries(pending)) {
        const expired = entry.sentAt
          ? t - entry.createdAt >= this.limits.resultRetentionMs
          : t - entry.createdAt >= this.limits.offlineQueueMs;
        if (expired) delete pending[commandId];
      }
      if (Object.keys(pending).length === 0) {
        delete this.helpPending[sessionId];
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
      // Device records carry the login snapshot (masked email only).
      devices: this.devices,
    }));
  }

  importPersisted(state) {
    if (!isPlainObject(state)) return;
    if (isPlainObject(state.pairings)) this.pairings = state.pairings;
    if (isPlainObject(state.devices)) this.devices = state.devices;
    // Legacy state.otp (pre-v0.3.0 email-OTP) is deliberately dropped:
    // never read back, never re-exported.
  }

  /** Full state including pending/results (tests, debugging).
   * Remote Help sessions yahan sirf test/debug ke liye hain;
   * exportPersisted mein woh kabhi nahi jate (restart = band). */
  exportState() {
    return JSON.parse(JSON.stringify({
      version: 1,
      pairings: this.pairings,
      devices: this.devices,
      pending: this.pending,
      results: this.results,
      helpSessions: this.helpSessions,
    }));
  }

  importState(state) {
    this.importPersisted(state);
    if (isPlainObject(state?.pending)) this.pending = state.pending;
    if (isPlainObject(state?.results)) this.results = state.results;
  }
}
