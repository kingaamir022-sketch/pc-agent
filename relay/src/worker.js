// PC Agent relay — Cloudflare Worker + Durable Object wiring (PROTOCOL.md
// section 5). All decisions live in logic.js (pure, unit-tested); this file
// only translates HTTP/WebSocket events into logic calls and persists the
// small durable state (device registry + pairing sessions, hashes only).
//
// One Durable Object instance holds everything: there is exactly one
// controller (Aamir) and a handful of devices, so a single instance keeps
// sockets, pending commands, and waiters in one place with no cross-object
// coordination. Pending/results are in-memory (10-minute retention; see
// logic.js exportPersisted for why they are not stored).
//
// CONTROLLER_TOKEN is a Worker secret, set at deploy time:
//   npx wrangler secret put CONTROLLER_TOKEN
// It is never in wrangler.toml or in this repo.
//
// Login (v0.3.0): Gmail + password login happens ONLY inside the PC app;
// the password never reaches chat/controller/relay. The device reports
// {type:"login_status", loggedIn, fresh, maskedEmail, expiresAt,
// freshUntil} and the
// controller reads it via GET /devices/:id/login-status (and in
// GET /devices). The old email-OTP system is removed — EMAIL_* secrets
// are no longer used and can be deleted; old OTP routes answer
// 410 otp_removed.

import { RelayCore, RelayError, checkControllerAuth, LIMITS, utf8ByteLength } from './logic.js';

const STORAGE_KEY = 'relay-state-v1';
const AUTH_TIMEOUT_MS = 10 * 1000;
// Request bodies wrap an envelope/payload in JSON; allow a little overhead
// above the 12 MiB envelope cap that logic.js enforces exactly.
const MAX_BODY_BYTES = LIMITS.maxMessageBytes + 64 * 1024;

function jsonResponse(status, body, extraHeaders = {}, rangeHeader = null) {
  const bytes = new TextEncoder().encode(JSON.stringify(body));
  const headers = {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff',
    'Accept-Ranges': 'bytes',
    ...extraHeaders,
  };
  // Bari reply (screenshot result) raste mein kat jaye to controller
  // Range: bytes=N- se sirf baqi hissa maangta hai; result yahin
  // rehta hai, dobara command nahi bhejna padta.
  const range = rangeHeader && /^bytes=(\d+)-(\d*)$/.exec(rangeHeader.trim());
  if (range && status === 200) {
    const start = Number.parseInt(range[1], 10);
    if (start >= bytes.length) {
      return new Response(null, {
        status: 416,
        headers: { ...headers, 'Content-Range': `bytes */${bytes.length}` },
      });
    }
    const end = range[2]
      ? Math.min(Number.parseInt(range[2], 10), bytes.length - 1)
      : bytes.length - 1;
    const slice = bytes.slice(start, end + 1);
    return new Response(slice, {
      status: 206,
      headers: {
        ...headers,
        'Content-Range': `bytes ${start}-${end}/${bytes.length}`,
        'Content-Length': String(slice.length),
      },
    });
  }
  return new Response(bytes, {
    status,
    headers: { ...headers, 'Content-Length': String(bytes.length) },
  });
}

function errorResponse(err) {
  if (err instanceof RelayError) {
    return jsonResponse(err.status, { error: { code: err.code, message: err.message } });
  }
  // Never leak internals; the message is deliberately generic.
  return jsonResponse(500, { error: { code: 'internal', message: 'Relay internal error.' } });
}

export class RelayDO {
  constructor(state, env) {
    this.state = state;
    this.env = env;
    this.core = new RelayCore();
    this.ready = null;
  }

  async init() {
    if (!this.ready) {
      this.ready = (async () => {
        const saved = await this.state.storage.get(STORAGE_KEY);
        if (saved) this.core.importPersisted(saved);
      })();
    }
    return this.ready;
  }

  async persist() {
    await this.state.storage.put(STORAGE_KEY, this.core.exportPersisted());
  }

  async fetch(request) {
    await this.init();
    try {
      return await this.route(request);
    } catch (err) {
      return errorResponse(err);
    }
  }

  async readJsonBody(request, { allowEmpty = false } = {}) {
    const text = await request.text();
    if (!text) {
      if (allowEmpty) return {};
      throw new RelayError(400, 'invalid_json', 'Request body must be JSON.');
    }
    if (utf8ByteLength(text) > MAX_BODY_BYTES) {
      throw new RelayError(413, 'too_large', 'Request body exceeds the size limit.');
    }
    try {
      const parsed = JSON.parse(text);
      if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
        throw new RelayError(400, 'invalid_json', 'Request body must be a JSON object.');
      }
      return parsed;
    } catch (err) {
      if (err instanceof RelayError) throw err;
      throw new RelayError(400, 'invalid_json', 'Request body is not valid JSON.');
    }
  }

  async route(request) {
    const url = new URL(request.url);
    const path = url.pathname.replace(/\/+$/, '') || '/';
    const method = request.method.toUpperCase();
    const clientKey = request.headers.get('cf-connecting-ip') || 'unknown';

    // Public health check: reveals nothing beyond "the relay is up".
    if (path === '/' && method === 'GET') {
      return jsonResponse(200, { ok: true, service: 'pc-agent-relay' });
    }

    // Device WebSocket (auth is the first message, per spec).
    if (path === '/device/ws') {
      if (method !== 'GET') throw new RelayError(405, 'method_not_allowed', 'Use GET with a WebSocket upgrade.');
      return this.handleDeviceSocket(request, clientKey);
    }

    // Remote Help (team member ki madad): code + host consent wala
    // session. Yah routes CONTROLLER_TOKEN se nahi chalte — host/
    // controller ke apne session token (Bearer) se chalte hain, aur
    // join sirf ek-dafa code se hota hai (rate limit + burn logic
    // mein hai). Relay envelope nahi khol sakta.
    if (path === '/help' && method === 'POST') {
      const body = await this.readJsonBody(request);
      return jsonResponse(201,
        this.core.createHelpSession(body, clientKey));
    }
    if (path === '/help/join' && method === 'POST') {
      const body = await this.readJsonBody(request);
      return jsonResponse(200,
        this.core.joinHelpSession(body, clientKey));
    }
    {
      const bearer = (request.headers.get('authorization') || '')
        .replace(/^Bearer\s+/i, '');
      let hm = /^\/help\/([^/]+)$/.exec(path);
      if (hm && method === 'GET') {
        return jsonResponse(200, this.core.getHelpSession(
          decodeURIComponent(hm[1]), bearer));
      }
      hm = /^\/help\/([^/]+)\/payload$/.exec(path);
      if (hm && method === 'POST') {
        const body = await this.readJsonBody(request);
        return jsonResponse(200, this.core.sendHelpPayload(
          decodeURIComponent(hm[1]), bearer, body.payload));
      }
      hm = /^\/help\/([^/]+)\/commands$/.exec(path);
      if (hm && method === 'POST') {
        const sessionId = decodeURIComponent(hm[1]);
        const body = await this.readJsonBody(request);
        const { commandId, queued } = this.core.postHelpCommand(
          sessionId, bearer, body.envelope);
        const configuredWait =
          Number.parseInt(this.env.COMMAND_WAIT_MS, 10);
        const waitMs = Math.min(LIMITS.commandWaitMs,
          Math.max(0, Number.isNaN(configuredWait)
            ? LIMITS.commandWaitMs : configuredWait));
        const envelope = await this.core.waitForHelpResult(
          sessionId, commandId, waitMs);
        if (envelope) {
          return jsonResponse(200,
            { commandId, status: 'done', envelope });
        }
        return jsonResponse(202,
          { commandId, status: 'pending', queued: queued === true });
      }
      hm = /^\/help\/([^/]+)\/results\/([^/]+)$/.exec(path);
      if (hm && method === 'GET') {
        return jsonResponse(200, this.core.getHelpResult(
          decodeURIComponent(hm[1]), bearer,
          decodeURIComponent(hm[2])),
          {}, request.headers.get('range'));
      }
      hm = /^\/help\/([^/]+)\/end$/.exec(path);
      if (hm && method === 'POST') {
        const body = await this.readJsonBody(request,
          { allowEmpty: true });
        return jsonResponse(200, this.core.endHelpSession(
          decodeURIComponent(hm[1]), bearer, body.reason));
      }
    }

    // Everything below is the controller API: Bearer CONTROLLER_TOKEN.
    if (!this.env.CONTROLLER_TOKEN) {
      // Fail closed: a relay deployed without its secret serves nobody.
      throw new RelayError(503, 'server_misconfigured', 'Relay is not configured (CONTROLLER_TOKEN secret missing).');
    }
    if (!checkControllerAuth(request.headers.get('authorization'), this.env.CONTROLLER_TOKEN)) {
      return jsonResponse(
        401,
        { error: { code: 'unauthorized', message: 'Controller authentication required.' } },
        { 'WWW-Authenticate': 'Bearer' },
      );
    }

    this.core.prune();

    // POST /pairing
    if (path === '/pairing' && method === 'POST') {
      await this.readJsonBody(request, { allowEmpty: true });
      const created = this.core.createPairing(clientKey);
      await this.persist();
      return jsonResponse(201, created);
    }

    // GET /pairing/:id
    let m = /^\/pairing\/([^/]+)$/.exec(path);
    if (m && method === 'GET') {
      return jsonResponse(200, this.core.getPairing(decodeURIComponent(m[1])));
    }

    // POST /pairing/:id/payload
    m = /^\/pairing\/([^/]+)\/payload$/.exec(path);
    if (m && method === 'POST') {
      const body = await this.readJsonBody(request);
      const result = this.core.sendPairingPayload(decodeURIComponent(m[1]), body.payload);
      return jsonResponse(200, { ok: true, ...result });
    }

    // GET /devices  (bare array, per spec)
    if (path === '/devices' && method === 'GET') {
      return jsonResponse(200, this.core.listDevices());
    }

    // POST /devices/:id/commands — deliver over WS, wait up to 25 s for the
    // result; 200 with the result envelope if it lands, else 202 to poll.
    m = /^\/devices\/([^/]+)\/commands$/.exec(path);
    if (m && method === 'POST') {
      const deviceId = decodeURIComponent(m[1]);
      const body = await this.readJsonBody(request);
      const { commandId, queued } = this.core.postCommand(deviceId, body.envelope);
      const configuredWait = Number.parseInt(this.env.COMMAND_WAIT_MS, 10);
      const waitMs = Math.min(
        LIMITS.commandWaitMs,
        Math.max(0, Number.isNaN(configuredWait) ? LIMITS.commandWaitMs : configuredWait),
      );
      const envelope = await this.core.waitForResult(deviceId, commandId, waitMs);
      if (envelope) {
        return jsonResponse(200, { commandId, status: 'done', envelope });
      }
      // queued=true: device is waqt offline tha, command queue mein
      // hai aur reconnect par pohanch jayega (60s hadd) — controller
      // result poll karta rahe, fail na samjhe.
      return jsonResponse(202, { commandId, status: 'pending', queued: queued === true });
    }

    // GET /devices/:id/results/:commandId
    m = /^\/devices\/([^/]+)\/results\/([^/]+)$/.exec(path);
    if (m && method === 'GET') {
      const result = this.core.getResult(decodeURIComponent(m[1]), decodeURIComponent(m[2]));
      return jsonResponse(200, result, {}, request.headers.get('range'));
    }

    // GET /devices/:id/login-status — app login snapshot the device
    // reported ({loggedIn, fresh, maskedEmail, expiresAt, freshUntil});
  // read-only.
    // Login/logout themselves happen only inside the PC app.
    m = /^\/devices\/([^/]+)\/login-status$/.exec(path);
    if (m && method === 'GET') {
      return jsonResponse(200, this.core.loginStatus(decodeURIComponent(m[1])));
    }

    // Old email-OTP routes: removed in v0.3.0, answer 410 with a clear
    // reason so an old controller fails loudly instead of hanging.
    m = /^\/devices\/[^/]+\/(otp(\/.*)?|session(\/.*)?)$/.exec(path);
    if (m) {
      throw new RelayError(410, 'otp_removed',
        'OTP system khatam ho gaya hai. PC par app mein Gmail + password ' +
        'se login karein, phir login-status check karein — password ' +
        'chat/relay par kabhi nahi bhejna.');
    }

    // DELETE /devices/:id
    m = /^\/devices\/([^/]+)$/.exec(path);
    if (m && method === 'DELETE') {
      const result = this.core.deleteDevice(decodeURIComponent(m[1]));
      await this.persist();
      return jsonResponse(200, { ok: true, ...result });
    }

    throw new RelayError(404, 'not_found', 'No such relay route.');
  }

  handleDeviceSocket(request, clientKey) {
    if ((request.headers.get('upgrade') || '').toLowerCase() !== 'websocket') {
      throw new RelayError(426, 'upgrade_required', 'This endpoint requires a WebSocket upgrade.');
    }
    const pair = new WebSocketPair();
    const client = pair[0];
    const server = pair[1];
    server.accept();

    const socket = {
      send: (str) => server.send(str),
      close: (code, reason) => { try { server.close(code, reason); } catch { /* gone */ } },
      get readyState() { return server.readyState; },
    };

    let deviceId = null;
    let helpSessionId = null;
    let authenticated = false;
    const authTimer = setTimeout(() => {
      if (!authenticated) socket.close(4001, 'auth timeout');
    }, AUTH_TIMEOUT_MS);

    const sendError = (err) => {
      const body = err instanceof RelayError
        ? { type: 'error', code: err.code, message: err.message }
        : { type: 'error', code: 'internal', message: 'Relay internal error.' };
      try { server.send(JSON.stringify(body)); } catch { /* gone */ }
    };

    server.addEventListener('message', async (event) => {
      try {
        if (typeof event.data !== 'string') {
          throw new RelayError(400, 'invalid_message', 'Device messages must be JSON text.');
        }
        if (!authenticated) {
          // First message must be auth or claim (spec section 5). The
          // claim_ok reply carries the one-time deviceToken the agent
          // stores DPAPI-protected; auth_ok confirms a returning device.
          if (utf8ByteLength(event.data) > 64 * 1024) {
            throw new RelayError(413, 'too_large', 'First message is too large.');
          }
          let msg;
          try { msg = JSON.parse(event.data); } catch {
            throw new RelayError(400, 'invalid_message', 'First message must be JSON.');
          }
          if (msg?.type === 'claim') {
            const claimed = this.core.claimPairing(msg, socket, clientKey);
            deviceId = claimed.deviceId;
            authenticated = true;
            clearTimeout(authTimer);
            server.send(JSON.stringify({
              type: 'claim_ok',
              pairingId: claimed.pairingId,
              deviceId: claimed.deviceId,
              deviceToken: claimed.deviceToken,
            }));
            await this.persist();
          } else if (msg?.type === 'auth') {
            const authed = this.core.authDevice(msg, socket, clientKey);
            deviceId = authed.deviceId;
            authenticated = true;
            clearTimeout(authTimer);
            server.send(JSON.stringify({
              type: 'auth_ok', deviceId: authed.deviceId,
              appVersion: authed.appVersion,
            }));
            // v0.11.1: auth par persist SKIP. Sirf lastSeenAt
            // badla tha, aur login_status is ke foran baad ata
            // hai — material change ho to woh persist karega.
            // Har reconnect/swap par DO storage likhna pong/
            // auth ko sust karta tha (flap ki ek wajah).
            // v0.14.0: appVersion/deviceName asal mein badla ho
            // (update ke baad pehla auth) to yahi material
            // change hai — persist karo warna devices list
            // restart par phir purani version dikhayegi.
            if (authed.changed) await this.persist();
          } else if (msg?.type === 'help_auth') {
            // Remote Help host socket: session token se, device
            // pairing se alag. Consent/result/end isi par ate hain.
            const session = this.core.authHelpHost(msg, socket, clientKey);
            helpSessionId = session.sessionId;
            authenticated = true;
            clearTimeout(authTimer);
            server.send(JSON.stringify({
              type: 'help_auth_ok',
              sessionId: session.sessionId,
              state: session.state,
            }));
          } else {
            throw new RelayError(400, 'auth_required', 'First message must be {type:"auth"}, {type:"claim"} or {type:"help_auth"}.');
          }
          return;
        }

        const outcome = helpSessionId
          ? this.core.handleHelpHostMessage(helpSessionId, event.data)
          : this.core.handleDeviceMessage(deviceId, event.data);
        if (outcome.reply) {
          // pong (rabta zinda hai is ka saboot) aur result_ack
          // (result pohanch gaya, app dobara na bheje).
          try { server.send(JSON.stringify(outcome.reply)); } catch { /* gone */ }
        }
        // Persist sirf material change par: hello hamesha,
        // login_status sirf jab snapshot asal mein badla ho.
        // Ping fast-path yahan kabhi persist nahi karta, pong
        // upar foran bheja ja chuka hai.
        if (outcome.type === 'hello' ||
            (outcome.type === 'login_status' && outcome.changed)) {
          await this.persist();
        }
      } catch (err) {
        sendError(err);
        if (!authenticated) {
          // Failed claim/auth: close so the agent reconnects cleanly and
          // each guess costs a fresh connection (plus rate limits/burn).
          clearTimeout(authTimer);
          socket.close(4003, 'authentication failed');
        } else if (err instanceof RelayError && err.code === 'too_large') {
          socket.close(1009, 'message too large');
        }
      }
    });

    const onGone = () => {
      clearTimeout(authTimer);
      if (deviceId) this.core.detachSocket(deviceId, socket);
      if (helpSessionId) {
        this.core.detachHelpSocket(helpSessionId, socket);
      }
    };
    server.addEventListener('close', onGone);
    server.addEventListener('error', onGone);

    return new Response(null, { status: 101, webSocket: client });
  }
}

export default {
  async fetch(request, env) {
    const id = env.RELAY.idFromName('pc-agent-relay');
    return env.RELAY.get(id).fetch(request);
  },
};
