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
Login is Gmail + password **inside the PC app only** (v0.3.0); the
password never reaches chat, the controller or this relay. The device
only reports a login snapshot `{loggedIn, fresh, maskedEmail, expiresAt}`,
which the relay stores on the device record and shows to the controller
(masked email only — a full address is masked before storing, and a
`login_status` carrying a password/OTP/secret field is rejected, never
stored). The old email-OTP system is removed; the relay sends no email.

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
| `GET /devices` | Bare array `[{deviceId, deviceName, appVersion, online, lastSeenAt, lastSeenAtMs, login}]` where `login` is `{loggedIn, fresh, maskedEmail, expiresAt}`. |
| `POST /devices/:id/commands` `{envelope}` | 404 unknown device; **409 `device_offline`** if no live socket (never queued for later); 429 `queue_full` at 20 pending; otherwise delivered over the socket and waits up to 25 s: 200 `{commandId, status:"done", envelope}` or 202 `{commandId, status:"pending"}`. |
| `GET /devices/:id/results/:commandId` | `{status:"pending"}` or `{status:"done", envelope}`; 404 `result_not_found` after the 10-minute retention. |
| `DELETE /devices/:id` | Unpair at the relay: registry, socket, pending and results removed. |
| `GET /devices/:id/login-status` | `{deviceId, online, login:{loggedIn, fresh, maskedEmail, expiresAt}}` — the snapshot the device reported. Read-only; login/logout happen only in the PC app. Expired `expiresAt` reads as logged out. |
| `POST /devices/:id/otp/*`, `GET/POST /devices/:id/session*` | Removed (old email-OTP): always **410 `otp_removed`** with guidance to log in in the app. |

Remote Help API — team member ki madad, host ki ijazat se full
control (`../docs/REMOTE-HELP.md`). Yah routes CONTROLLER_TOKEN se
nahi chalte; host/controller ke apne session token (Bearer) se
chalte hain. Session memory-only hai (relay restart = band), code
aur token sirf hash mein rehte hain, envelope opaque hai:

| Route | Behaviour |
|---|---|
| `POST /help` `{hostDeviceId, hostName, appVersion}` | 201 `{sessionId, code, hostToken, state:"waiting", codeExpiresAt}`. Code `XXXX-XXXX`, 10-minute, single use. Active session ho to 409. |
| `POST /help/join` `{code, controllerName, controllerDeviceName}` | 200 `{sessionId, controllerToken, hostDeviceId, hostName, state:"consent_pending"}`. Join control nahi hai; host consent baqi hai. Ghalat code 401, 5 ghalti par code burn, reuse 409. |
| `POST /help/:id/payload` `{payload}` (controller Bearer) | Encrypted session-secret payload host socket par; sirf salt/nonce/ciphertext. Host offline 409. |
| `GET /help/:id` (host ya controller Bearer) | Session halat: waiting/consent_pending/active/rejected/ended/expired + wajah. |
| `POST /help/:id/commands` `{envelope}` (controller Bearer) | Sirf `active` (ijazat shuda) session mein; envelope origin lazmi `remote-help`, deviceId host ka. 25 s wait, warna 202 poll. |
| `GET /help/:id/results/:commandId` (controller Bearer) | `{status:"pending"\|"done", envelope?}`. |
| `POST /help/:id/end` `{reason}` (host ya controller Bearer) | Session band; controller band kare to host ko `help_ended` khabar. |

Host socket wahi `GET /device/ws` hai, pehla message
`{type:"help_auth", sessionId, hostToken}`; phir relay se
`help_join`/`help_payload`/`help_command`/`help_ended`, host se
`help_consent` (allow/reject, sirf consent_pending se),
`help_result`, `help_end`, `ping`.

Device WebSocket — `GET /device/ws` (upgrade). First message within 10 s
must be one of:

- `{type:"claim", code, deviceId, deviceName, appVersion}` — first pairing.
  Reply `{type:"claim_ok", pairingId, deviceId, deviceToken}`; the token
  (32 random bytes, hex) is shown once, the relay keeps only its hash, the
  agent stores it DPAPI-protected. Code entry is forgiving: any case, dash
  optional.
- `{type:"auth", deviceId, deviceToken, appVersion, deviceName}` — returning device.
  Reply `{type:"auth_ok", deviceId, appVersion}`. v0.14.0: auth par
  bheja gaya appVersion/deviceName devices list mein taaza ho jata hai
  (pairing wali purani version par atka nahi rehta); badla ho to persist.

Failed first message → `{type:"error", code, message}` then the socket is
closed (4003); each guess costs a fresh connection. After auth:

- relay → device: `{type:"command", envelope}`,
  `{type:"pairing_payload", payload}`
- device → relay: `{type:"result", envelope}`,
  `{type:"hello", envelope, helloSignature}`, `{type:"ping"}` (heartbeat
  ~every 30 s; refreshes `lastSeenAt`; no pong is defined by the spec),
  `{type:"login_status", loggedIn, fresh, maskedEmail, expiresAt}` (app
  login snapshot; a password/OTP field in it is rejected
  `password_not_allowed` and never stored). Old OTP message types
  (`otp_email_register`, `otp_request`, `otp_verify`, …) answer
  `{type:"error", code:"otp_removed"}` (410).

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
# No email provider needed anymore: login is Gmail + password inside the
# PC app. Old EMAIL_* secrets are unused and can be deleted:
npx wrangler secret delete EMAIL_API_URL
npx wrangler secret delete EMAIL_API_KEY
npx wrangler secret delete EMAIL_FROM
```

Secrets go only through `wrangler secret put` — never in code, git, or
chat.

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
