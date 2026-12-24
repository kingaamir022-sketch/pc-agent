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
// Email OTP provider (chat-session gate): set Worker secrets
//   EMAIL_API_URL   HTTPS endpoint of a transactional email API
//   EMAIL_API_KEY   API key for it (Bearer)
//   EMAIL_FROM      verified sender address
// The relay POSTs {from,to,subject,text} JSON with the Bearer key
// (Resend/Mailgun/SendGrid-style APIs or a tiny owner-run mail bridge;
// see relay/README.md). If any is missing, OTP request fails closed
// (503 email_not_configured) and no chat session can open.

import { RelayCore, RelayError, checkControllerAuth, LIMITS, utf8ByteLength } from './logic.js';

const STORAGE_KEY = 'relay-state-v1';
const AUTH_TIMEOUT_MS = 10 * 1000;
// Request bodies wrap an envelope/payload in JSON; allow a little overhead
// above the 12 MiB envelope cap that logic.js enforces exactly.
const MAX_BODY_BYTES = LIMITS.maxMessageBytes + 64 * 1024;

function jsonResponse(status, body, extraHeaders = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      'Content-Type': 'application/json; charset=utf-8',
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
      ...extraHeaders,
    },
  });
}

export function createEmailSender(env, fetchFn = fetch) {
  const url = env?.EMAIL_API_URL;
  const key = env?.EMAIL_API_KEY;
  const from = env?.EMAIL_FROM;
  if (!url || !key || !from) return null; // fail closed
  return async (to, code) => {
    const res = await fetchFn(url, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${key}`,
      },
      body: JSON.stringify({
        from,
        to,
        subject: 'PC Agent OTP code',
        text: 'Assalam-o-Alaikum,\n\n' +
          `Aap ka PC Agent OTP code hai: ${code}\n\n` +
          'Yeh code sirf PC par PC Agent app ki OTP screen mein likhein. ' +
          'Chat mein kabhi na likhein, kisi ko na dein. Code 5 minute mein ' +
          'expire ho jayega.\n\n' +
          `Your PC Agent OTP code is: ${code}\n` +
          'Enter it only in the PC Agent app on your PC. Never type it in ' +
          'chat. It expires in 5 minutes. If you did not request this, ' +
          'ignore this email and check who has access to your chat account.\n',
      }),
    });
    if (!res.ok) throw new Error(`email provider HTTP ${res.status}`);
  };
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
      const { commandId } = this.core.postCommand(deviceId, body.envelope);
      const configuredWait = Number.parseInt(this.env.COMMAND_WAIT_MS, 10);
      const waitMs = Math.min(
        LIMITS.commandWaitMs,
        Math.max(0, Number.isNaN(configuredWait) ? LIMITS.commandWaitMs : configuredWait),
      );
      const envelope = await this.core.waitForResult(deviceId, commandId, waitMs);
      if (envelope) {
        return jsonResponse(200, { commandId, status: 'done', envelope });
      }
      return jsonResponse(202, { commandId, status: 'pending' });
    }

    // GET /devices/:id/results/:commandId
    m = /^\/devices\/([^/]+)\/results\/([^/]+)$/.exec(path);
    if (m && method === 'GET') {
      const result = this.core.getResult(decodeURIComponent(m[1]), decodeURIComponent(m[2]));
      return jsonResponse(200, result);
    }

    // POST /devices/:id/otp/request — email an OTP to the address the user
    // set locally in the app. Response: masked email + expiry, never code.
    m = /^\/devices\/([^/]+)\/otp\/request$/.exec(path);
    if (m && method === 'POST') {
      await this.readJsonBody(request, { allowEmpty: true });
      const result = await this.core.requestOtp(
        decodeURIComponent(m[1]), createEmailSender(this.env));
      await this.persist();
      return jsonResponse(202, { ok: true, ...result });
    }

    // OTP verification is app-only. There is deliberately no controller
    // verify route: an OTP must never travel through chat/controller.
    m = /^\/devices\/([^/]+)\/otp\/verify$/.exec(path);
    if (m && method === 'POST') {
      throw new RelayError(403, 'otp_verify_local_only',
        'OTP sirf PC par app mein verify hota hai. Code chat/command mein kabhi nahi bhejna.');
    }

    // GET /devices/:id/session — masked OTP session state.
    m = /^\/devices\/([^/]+)\/session$/.exec(path);
    if (m && method === 'GET') {
      return jsonResponse(200, this.core.sessionStatus(decodeURIComponent(m[1])));
    }

    // POST /devices/:id/session/revoke — closing a session is always safe.
    m = /^\/devices\/([^/]+)\/session\/revoke$/.exec(path);
    if (m && method === 'POST') {
      await this.readJsonBody(request, { allowEmpty: true });
      const result = this.core.revokeSession(
        decodeURIComponent(m[1]), 'Controller/chat se session band kiya gaya.');
      await this.persist();
      return jsonResponse(200, { ok: true, ...result });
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
            server.send(JSON.stringify({ type: 'auth_ok', deviceId: authed.deviceId }));
            await this.persist(); // lastSeenAt refresh
          } else {
            throw new RelayError(400, 'auth_required', 'First message must be {type:"auth"} or {type:"claim"}.');
          }
          return;
        }

        // OTP request from the app itself (async email send).
        let peek = null;
        try { peek = JSON.parse(event.data); } catch { /* handled below */ }
        if (peek?.type === 'otp_request') {
          try {
            const sent = await this.core.requestOtp(
              deviceId, createEmailSender(this.env));
            server.send(JSON.stringify({ type: 'otp_sent', ...sent }));
          } catch (err) {
            server.send(JSON.stringify({
              type: 'otp_error',
              code: err instanceof RelayError ? err.code : 'internal',
              message: err instanceof RelayError ? err.message : 'OTP nahi bheja ja saka.',
            }));
          }
          await this.persist();
          return;
        }
        const outcome = this.core.handleDeviceMessage(deviceId, event.data);
        if (outcome.type === 'hello') await this.persist();
        if (outcome.type === 'otp_session' ||
            outcome.type === 'otp_email_register') {
          server.send(JSON.stringify(outcome));
          await this.persist();
        }
        if (outcome.type === 'otp_session_revoked') await this.persist();
        // ping/result need no reply (spec defines no pong/ack).
      } catch (err) {
        // OTP verify/register failures go back to the app UI as otp_error
        // and keep the socket open.
        let peekType = null;
        try { peekType = JSON.parse(event.data)?.type; } catch { /* ignore */ }
        if (authenticated &&
            (peekType === 'otp_verify' || peekType === 'otp_email_register')) {
          try {
            server.send(JSON.stringify({
              type: 'otp_error',
              code: err instanceof RelayError ? err.code : 'internal',
              message: err instanceof RelayError ? err.message : 'OTP error.',
            }));
          } catch { /* gone */ }
          await this.persist();
          return;
        }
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
