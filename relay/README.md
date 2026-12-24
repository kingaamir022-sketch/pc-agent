# PC Agent Relay

Cloudflare Worker + Durable Object that routes messages between the
controller (Muse side) and the PC Agent app, per `../docs/PROTOCOL.md`
section 5. Plain JavaScript, no dependencies, no build step.

```
src/logic.js    Pure relay logic: pairing, device registry, command queue,
                results, rate limits, hashing. No Cloudflare/Node APIs —
                this is the source of truth and is unit-tested with node.
src/worker.js   Thin wiring: HTTP routes, WebSocket upgrade, DO storage.
tests/          node --test suites (logic + HTTP routing with fakes).
wrangler.toml   Deploy config (no secrets in the file).
```

Run tests: `npm test` (or `node --test tests/*.test.js`).

## What the relay can and cannot see

**Cannot see:** the shared secret, command/result plaintext, screenshots,
typed text, file contents. All of that travels inside ChaCha20-Poly1305
envelopes (PROTOCOL.md section 2) that the relay only forwards and briefly
holds. The pairing payload is encrypted under a key derived from the
pairing code; the relay never learns that key either.

**Can see (metadata):** device id/name/app version, when a device is
online, message timing and sizes, envelope ids, envelope origin
(chat|voice), and the pairing hello's public-key signature envelope
(still encrypted). Pairing codes and device tokens are stored only as
SHA-256 hashes; plaintext is returned exactly once, at creation/claim.
For email OTP the relay also stores the OTP email address (registered by
the app after the user sets it locally), a salted hash of the current OTP
(never the plaintext code), and session state/events. Status responses
show the email masked only. The email provider necessarily sees the OTP
code in the message it delivers.

**If the relay or its `CONTROLLER_TOKEN` were compromised:** an attacker
could create pairings, delete device records (denial of service — re-pair
to recover), see the metadata above, and submit envelopes — but without
the shared secret they cannot forge a command the agent will accept
(the agent verifies the envelope MAC), and they cannot read results.
This is defence in depth, **not** a claim that anything is "hack-proof":
no system is. Keep the controller token secret, and treat a leak as
"rotate the token and re-pair".

## API

Controller API — every route needs `Authorization: Bearer <CONTROLLER_TOKEN>`
(constant-time compared; missing secret on the relay = 503, fail closed).
Errors are `{ "error": { "code": "...", "message": "..." } }`.

| Route | Behaviour |
|---|---|
| `GET /` | Public health check: `{ok:true, service:"pc-agent-relay"}`. |
| `POST /pairing` | 201 `{pairingId, code, expiresAt, expiresAtMs}`. Code `XXXX-XXXX`, unambiguous alphabet, 5-minute expiry, single use. Shown once; only its hash is stored. |
| `GET /pairing/:id` | `{pairingId, status, burned, deviceId, deviceName, expiresAt, …}` where status is `waiting` / `claimed` / `hello-ready` / `expired`; includes `hello: {envelope, helloSignature}` once the device has sent it. A pairing burned by wrong attempts reports `expired` with `burned: true`. |
| `POST /pairing/:id/payload` `{payload}` | Forwards the encrypted pairing payload to the claimed device's socket. 409 `pairing_not_claimed` before claim, 409 `device_offline` if the device dropped. |
| `GET /devices` | Bare array `[{deviceId, deviceName, appVersion, online, lastSeenAt, lastSeenAtMs}]`. |
| `POST /devices/:id/commands` `{envelope}` | 404 unknown device; **409 `device_offline`** if no live socket (never queued for later); 429 `queue_full` at 20 pending; otherwise delivered over the socket and waits up to 25 s: 200 `{commandId, status:"done", envelope}` or 202 `{commandId, status:"pending"}`. |
| `GET /devices/:id/results/:commandId` | `{status:"pending"}` or `{status:"done", envelope}`; 404 `result_not_found` after the 10-minute retention. |
| `DELETE /devices/:id` | Unpair at the relay: registry, socket, pending and results removed. |
| `POST /devices/:id/otp/request` | Email a 6-digit OTP to the locally-set address: 202 `{sent, maskedEmail, expiresAt}` (never the code). 409 `otp_email_not_configured`, 503 `email_not_configured` (fail closed), 429 `otp_resend_limited`. |
| `POST /devices/:id/otp/verify` | Always 403 `otp_verify_local_only` — verification is app-UI only, OTP never goes through chat/controller. |
| `GET /devices/:id/session` | Masked OTP email + verified/fresh session state + recent OTP events (no code). |
| `POST /devices/:id/session/revoke` | Revoke the verified session; device socket gets `otp_session_revoked`. |

Device WebSocket — `GET /device/ws` (upgrade). First message within 10 s
must be one of:

- `{type:"claim", code, deviceId, deviceName, appVersion}` — first pairing.
  Reply `{type:"claim_ok", pairingId, deviceId, deviceToken}`; the token
  (32 random bytes, hex) is shown once, the relay keeps only its hash, the
  agent stores it DPAPI-protected. Code entry is forgiving: any case, dash
  optional.
- `{type:"auth", deviceId, deviceToken}` — returning device.
  Reply `{type:"auth_ok", deviceId}`.

Failed first message → `{type:"error", code, message}` then the socket is
closed (4003); each guess costs a fresh connection. After auth:

- relay → device: `{type:"command", envelope}`,
  `{type:"pairing_payload", payload}`, `{type:"otp_sent", …}`,
  `{type:"otp_session", session}`, `{type:"otp_error", code, message}`,
  `{type:"otp_session_revoked"}`
- device → relay: `{type:"result", envelope}`,
  `{type:"hello", envelope, helloSignature}`, `{type:"ping"}` (heartbeat
  ~every 30 s; refreshes `lastSeenAt`; no pong is defined by the spec),
  `{type:"otp_email_register", email}` (address set locally in the app),
  `{type:"otp_request"}`, `{type:"otp_verify", code}` (typed in the app
  UI only), `{type:"otp_session_revoke"}`

Envelope origin must be `chat` or `voice` when present; `local`/invalid
is rejected 403 `invalid_origin`. Origin is inside the envelope MAC/AAD,
so the relay (or anyone) flipping it breaks agent authentication.

Rules enforced: one socket per device (a new connection closes the old
with code 4000), 12 MiB cap on every message/envelope, max 20 pending
commands per device, results kept 10 minutes, max 5 wrong pairing-code
attempts then the pairing is burned (a claim carries no pairing id, so a
wrong guess counts against every waiting pairing — normally there is
exactly one), rate limits per client IP (pairing creation 20/min, claims
10/min, auth 30/min) and per device (commands 120/min).

## Deploy (later — not done yet)

Needs a Cloudflare account (free tier is enough for one user). From this
`relay/` folder:

```bash
npx wrangler login
npx wrangler deploy
# Set the controller secret (generate one first, e.g. openssl rand -hex 32):
npx wrangler secret put CONTROLLER_TOKEN
# Email OTP provider (HTTPS email API; without these, OTP request fails
# closed with email_not_configured and chat work stays blocked):
npx wrangler secret put EMAIL_API_URL    # provider send endpoint
npx wrangler secret put EMAIL_API_KEY    # provider API key
npx wrangler secret put EMAIL_FROM       # verified sender address
```

Email setup options: any provider whose send API accepts a JSON POST
`{from, to, subject, text}` with `Authorization: Bearer <key>` (e.g. a
Resend/Mailgun/SendGrid-style endpoint or a small owner mail bridge).
Secrets go only through `wrangler secret put` — never in code, git, or
chat. Alternative for direct/loopback mode: owner SMTP configured locally
in the app settings (password DPAPI-protected).

Then give the controller the relay URL (`https://pc-agent-relay.<account>.workers.dev`)
and put the same token in its `PC_AGENT_CONTROLLER_TOKEN` environment
variable. The token must never be committed to git or pasted into chat.
Optional: set `COMMAND_WAIT_MS` in `wrangler.toml` `[vars]` to shorten the
command wait (default/clamp 25000).

## Honest limits

- **One Durable Object instance** holds all state. Right-sized for one
  controller and a few PCs; not a multi-tenant design.
- **Pending commands and results are in-memory only** (device registry and
  pairing sessions persist in DO storage). Envelopes can be 12 MiB
  (screenshots), far over DO per-value storage limits, and retention is
  only 10 minutes. If the object restarts mid-command, the controller
  polls, gets 404, and re-sends; devices simply reconnect and re-auth.
- **No WebSocket hibernation API**: the object stays awake while a device
  is connected. Fine at personal scale (and keeps socket handling simple);
  hibernation is a possible later optimisation.
- `lastSeenAt` is persisted on auth/claim/hello/delete, so after a restart
  it may be slightly stale until the device next connects.
- The relay cannot judge whether a command *should* run — that is the
  controller's and agent's job (PROTOCOL.md sections 4 and 6). It only
  authenticates the controller token and the device token and routes
  opaque envelopes.
- `worker.js` HTTP routing is tested in Node with fake DO storage, but the
  real Cloudflare runtime (WebSocket upgrade, DO lifecycle, deploy) can
  only be verified after an actual `wrangler deploy`.
