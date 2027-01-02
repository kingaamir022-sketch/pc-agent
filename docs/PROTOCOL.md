# PC Agent Protocol v1 (internal spec — all components must match this)

> **v0.3.0 (2026-12-24):** OTP system khatam. Ab app mein Gmail + apna password
> login hai (password sirf app mein, PBKDF2 hash + DPAPI; relay/controller ko
> sirf login halat). STOP persistent hai — restart/update ke baad bhi auto ON
> nahi hota, sirf app mein "Dobara ON Karo" se ON hota hai. Mana-kaam: agent
> kisi Gmail ko kahin login nahi karti, FB Page/profile access kisi ko nahi
> deti, password/OTP kahin nahi dalti, account security settings nahi
> badalti, payment nahi karti. Neeche jahan purana OTP zikr reh gaya ho, woh
> isi login system se badla samjhein.

Version: app 0.1.0 (single source: `/VERSION` file at repo root).

## 1. Identities and pairing

- Each PC agent has a `deviceId` (UUID, generated on first run) and an RSA-2048
  keypair. Private key never leaves the PC; on Windows it is stored
  DPAPI-protected (CurrentUser). Public key is exported as SubjectPublicKeyInfo
  DER, base64.
- Pairing is one-time and beginner-friendly: the controller asks the relay to
  create a pairing session; the relay returns an 8-character code from the
  unambiguous alphabet `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`, displayed as
  `XXXX-XXXX`, valid 5 minutes, single use, max 5 wrong attempts then burned.
- The user types the code into the agent app. The agent connects to the relay
  over outbound WSS and presents the code. The relay binds the device to the
  controller session that created the code.
- The controller then sends a **pairing payload** through the relay:
  `{ "controllerName": "...", "sharedSecret": "<base64 32 random bytes>" }`
  encrypted with ChaCha20-Poly1305 under
  `key = PBKDF2-HMAC-SHA256(password = code without dash, uppercase,
  salt = 16 random bytes, iterations = 310000, keyLen = 32)`.
  Wire form: `{ "salt": b64, "nonce": b64(12), "ciphertext": b64 }`
  where ciphertext includes the 16-byte Poly1305 tag appended.
  AAD = ASCII `"pc-agent-pairing-v1"`.
- The agent decrypts, stores `sharedSecret` DPAPI-protected, and replies with
  a **device hello**: `{ "deviceId", "deviceName", "appVersion",
  "publicKey": b64 SPKI DER }` as a normal encrypted envelope (below), plus
  `helloSignature` = RSA PKCS#1 v1.5 + SHA-256 signature over
  ASCII `"pc-agent-hello-v1|" + deviceId + "|" + publicKeyB64`, base64.
- The relay never sees the shared secret or any command plaintext. It only
  routes opaque envelopes. The pairing code itself is only ever sent by the
  agent to the relay over TLS to claim the session; the relay stores only a
  SHA-256 hash of the code.
- Unpairing is local (button in app) and deletes the stored secret; the relay
  device record can be deleted by the controller.

## 2. Encrypted envelope (commands and results)

All command/result traffic, via relay or direct loopback HTTP, uses one JSON
envelope:

```json
{
  "v": 1,
  "kind": "command" | "result",
  "id": "<uuid>",
  "deviceId": "<uuid>",
  "origin": "chat" | "voice",
  "ts": 1735000000,
  "nonce": "<base64 12 random bytes>",
  "ciphertext": "<base64 ChaCha20-Poly1305 ciphertext+tag>",
  "mac": "<base64 HMAC-SHA256>"
}
```

- Key = `sharedSecret` (32 bytes) used directly as ChaCha20-Poly1305 key.
- Plaintext = UTF-8 JSON of the command or result object (section 3).
- AAD = ASCII `v|kind|id|deviceId|origin|ts` (ts as decimal string).
- `mac` = HMAC-SHA256(key = sharedSecret,
  msg = ASCII `v|kind|id|deviceId|origin|ts|nonceB64|ciphertextB64`).
  Verify MAC (constant-time) before decrypting.
- `origin` is authenticated metadata: flipping chat<->voice anywhere in
  transit (relay or device side) breaks MAC/AAD and the agent rejects the
  envelope without executing. Missing/unknown origin is treated as voice
  (most restrictive). Remote envelopes claiming `local` are rejected;
  `local` exists only for commands generated inside the app UI.
- Replay protection: receiver rejects `ts` more than 120 s from its clock,
  and remembers seen envelope `id`s for 10 minutes; duplicates rejected.
- Size caps: envelope JSON max 12 MiB (relay and agent enforce). Screenshot
  image is base64 inside the result plaintext; default is a scaled JPEG
  (maxWidth 1280, quality 70, capped ~900 KiB — a full PNG result flapped
  the relay socket live), full/PNG is opt-in and still capped.

Crypto test vector (RFC 8439 A.5) both implementations must assert:
key=`808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f`,
nonce=`070000004041424344454647`, AAD=`50515253c0c1c2c3c4c5c6c7`,
plaintext = the RFC "Ladies and Gentlemen..." text (114 bytes),
ciphertext starts `d31a8d34648e60db7b86afbc53ef7ec2`, tag
`1ae10b594f09e26a7e902ecbd0600691`. Tag is appended to ciphertext in our
wire form (C# `ChaCha20Poly1305` takes tag separately; Python impl returns
ciphertext+tag combined — keep that convention everywhere).

## 3. Command and result objects (plaintext, inside envelope)

Command:
```json
{ "id": "<uuid, same as envelope id>", "type": "mouse.click",
  "params": { }, "approved": false, "origin": "chat", "timeoutMs": 30000 }
```
`approved: true` is set by the controller only after the user approved a
sensitive action in chat. `origin` inside the command must match the
envelope origin, else the agent rejects (`origin_mismatch`). `timeoutMs` is clamped by the agent to
[1000, 300000].

Result:
```json
{ "id": "<command id>", "ok": true, "data": { },
  "error": null, "durationMs": 123 }
```
or `"ok": false, "data": null,
"error": { "code": "approval_required", "message": "..." }`.
Error codes: `invalid_command`, `unknown_type`, `approval_required`,
`policy_refused`, `stopped`, `rate_limited`, `timeout`, `os_error`,
`not_found`, `too_large`, `internal`, `voice_refused`, `otp_required`,
`otp_fresh_required`, `local_only`, `otp_in_chat`.

Command types (v1):
- `status.ping` → {appVersion, deviceName, paired, stopped, permissionMode,
  otpEmailConfigured, otpEmailMasked, session:{verified, fresh, maskedEmail,
  verifiedAt, expiresAt, freshUntil, remainingSec}, uptimeSec,
  screen:{width,height}} — allowed without OTP session (both origins)
- `screen.screenshot` params {x?,y?,width?,height?, maxWidth?, format?
  ("jpeg"|"png", default jpeg), quality? (30-95, default 70), full?
  (true = no downscale), fast?} → {format, width, height, imageBase64,
  physicalWidth, physicalHeight, scale, originX, originY,
  regionWidth, regionHeight}. width/height image (resized) ke dims
  hain; regionWidth/regionHeight asal capture region ke physical
  dims (resize se pehle) — image point se click ka hisaab inhi se
  hota hai. Default maxWidth 1280 unless full or explicit maxWidth.
  `fast:true` (v0.6.4) = maxWidth 960, quality 55 — chhoti tez tasveer
  GUI check ke liye; x/y/width/height se sirf region bhi milta hai.
- `mouse.move` {x,y} ; `mouse.click` {x?,y?,button:"left|right|middle",
  count:1|2, expectName?} (x/y ke saath move+click ek hi command) ya
  screenshot image point se {imageX,imageY,imageWidth,imageHeight,
  regionWidth?,regionHeight?,originX?,originY?,button?,count?,
  expectName?} — imageWidth/Height screenshot ke width/height,
  region/origin screenshot result se; asal physical point agent
  khud hisaab karti hai aur result mein {x,y,convertedFromImage,
  regionWidth,regionHeight,originX,originY} wapas deti hai.
  Image point image se bahir ho ya dims adhooray hon to
  invalid_command, click nahi hota. `mouse.drag`
  {fromX,fromY,toX,toY,durationMs?} ; `mouse.scroll` {x?,y?,deltaY,deltaX?}
- `keyboard.type` {text} (max 10000 chars); `keyboard.key` {key};
  `keyboard.hotkey` {keys:[...]}
- `gui.batch` (v0.6.4 speed) params {actions:[...], task?, purpose?,
  permissionCategory?, replyText?} — 1-50 GUI actions ek command mein
  tartib se, ek hi reply. Action: {action:"click|move|drag|scroll|
  type|key|hotkey|wait|screenshot", ...us action ke params}
  (wait {ms}, kul wait max 30000ms; screenshot batch mein default
  fast). Reply {ok, completed, total, results:[{index,action,ok,
  data}]}; ek action rukay to baqi nahi chalte aur reply mein
  {ok:false, completed, total, failedIndex, error:{code,message},
  results} ata hai. Har action se pehle STOP + policy + custom
  mana/ijazat + category Ijazat + comment policy + voice check
  dobara hota hai — batch koi gate bypass nahi karta.
- `clipboard.get` → {text}; `clipboard.set` {text}
- `app.open` {target, args?} target = exe path, app name, file path or URL;
  friendly names (CapCut, Chrome, Edge, Notepad, ...) resolve via known
  install paths, registry App Paths and Start Menu shortcuts;
  result {opened, launched} carries the resolved path;
  `window.list` → [{handle,title,processName,pid}];
  `window.focus` {handle?|titleContains?}
- `process.list` → [{pid,name,workingSetBytes}];
  `process.kill` {pid} — SENSITIVE
- `shell.run` {shell:"powershell|cmd", script, cwd?} →
  {exitCode, stdout, stderr, truncated} output capped 256 KiB each stream
- `file.list` {path} → [{name,path,isDir,sizeBytes,modifiedUtc}];
  `file.read` {path, maxBytes?} → {contentBase64, sizeBytes, truncated}
  cap 4 MiB; `file.write` {path, contentBase64, overwrite?};
  `file.copy` {from,to,overwrite?}; `file.move` {from,to,overwrite?};
  `file.mkdir` {path}; `file.delete` {path, recursive?} — SENSITIVE;
  `file.zip` {sources:[...], zipPath}; `file.unzip` {zipPath, destDir};
  `file.search` {root, nameContains, maxResults?}
- `system.info` → {os, machineName, cpuPercent, ramTotalBytes, ramFreeBytes,
  disks:[{name,totalBytes,freeBytes}], uptimeSec};
  `system.startup` → [{name,command,location}];
  `system.services` → [{name,displayName,status,startType}];
  `system.events` {count?} → [{timeUtc, level, source, message}] recent
  Error/Critical from System+Application logs
- `power.lock`, `power.sleep`, `power.restart`, `power.shutdown` — SENSITIVE

## 4. Safety layers (agent-side, defense in depth)

Primary judgment is Muse's, in chat, before any command is sent. The agent
additionally enforces, and logs every refusal:

1. **Policy guard** — refuse clearly illegal/wrongdoing work, including
   blackmail/extortion, fraud/scams, hacking or unauthorized access to
   others' accounts/devices, theft of data/money, harassment/stalking/
   doxxing, impersonation, malware/ransomware, credential theft. It inspects
   command text fields (shell script, typed text, clipboard text, open
   target/URL, file paths) for high-confidence malicious patterns
   (e.g. mimikatz, LSASS dumping, browser-password extraction,
   `vssadmin delete shadows`, ransom-note + mass-encrypt patterns,
   blackmail threat text with money demand). Legitimate own-PC repair/admin
   (sfc, DISM, ipconfig, driver/service management, CapCut/Chrome/file work)
   must pass. Refusal error code `policy_refused` with a plain-language
   message; the controller/Muse explains in the user's language and offers
   a lawful alternative where one exists. The app alone cannot judge every
   legal question — docs must say so.
2. **Sensitive gate** — `file.delete`, `process.kill`, `power.*`, and
   destructive shell patterns (recursive delete, format, diskpart clean,
   registry delete, shutdown commands, etc.) require `approved: true`,
   else `approval_required`. In permission mode `ask` (default), the same
   applies; mode `normal` still requires approval for the listed types
   (approval comes from the user in chat via the controller). There is no
   mode that silently allows sensitive actions.
3. **Emergency stop** — local button + Ctrl+Alt+Shift+S hotkey. While
   stopped, every command except `status.ping` is refused with `stopped`.
   Only the user at the PC can re-enable (local button); no remote command
   can clear the stop.
4. **Rate limits** — token bucket: 60 commands/min overall,
   20 screenshots/min, 10 shell/min per device; excess → `rate_limited`.
5. **Activity log** — local append-only JSONL: time, command id/type,
   ok/error code, duration, origin. Never log secrets, clipboard content,
   typed text, screenshot data, file contents, or OTP codes. Policy/voice/
   OTP refusals are logged with category only.
6. **Voice rule** — voice-origin commands may do normal work only.
   Sensitive-gated actions, every `security.*` command, and pairing/
   settings/session changes are refused on voice (`voice_refused`) even
   with `approved: true`. Policy-refused categories are refused for every
   origin. Agent enforces server-side; controller pre-check mirrors it.
7. **Email-OTP chat session** — chat-origin work (except `status.ping`)
   executes only inside a verified session: OTP emailed to the single
   address set locally in the app (changeable only locally; remote change
   refused `local_only`), 6 digits, salted-hash storage only, 5-min expiry,
   max 5 attempts, single-use, resend 60 s apart / max 5 per hour, session
   30 min, sensitive actions additionally need fresh verification (5 min)
   plus approval. Verification happens ONLY in the app UI (device socket
   to relay, or local direct mode); there is no controller/chat verify
   path, OTP material in command params/text is refused (`otp_in_chat`),
   and unverified chat commands return `otp_required` /
   `otp_fresh_required`. Email sending is behind a provider interface
   (relay HTTPS email API via Worker secrets, or owner SMTP in direct
   mode) and fails closed when unconfigured. STOP/logout revokes the
   session. OTP events are logged without the code.

## 5. Relay (Cloudflare Worker + Durable Object)

- HTTPS API (controller auth: `Authorization: Bearer <CONTROLLER_TOKEN>`,
  a Worker secret; constant-time compare):
  - `POST /pairing` → {pairingId, code, expiresAt} (code shown once to
    controller; relay stores SHA-256 hash only)
  - `POST /pairing/:id/payload` {payload} — controller uploads encrypted
    pairing payload after device claims; relay forwards to device socket.
    (Ordering: device claims with code → relay marks pairing claimed with
    deviceId → controller polls `GET /pairing/:id` → sends payload →
    device replies hello → controller polls `GET /pairing/:id` for hello.)
  - `GET /devices` → [{deviceId, deviceName, online, lastSeenAt}]
  - `POST /devices/:id/commands` {envelope} → {commandId} (online:
    deliver over WS and wait up to 25 s for result, else 202 with
    commandId for polling. Offline, v0.6.2: command 60 s queue mein
    rehta hai, reconnect par pohanchta hai, jawab 202 {queued:true};
    purana relay 409 device_offline deta tha)
  - `GET /devices/:id/results/:commandId` → {status:"pending|done", envelope?}
  - `POST /devices/:id/otp/request` → emails OTP to the locally-set
    address; {sent, maskedEmail, expiresAt} (never the code);
    409 `otp_email_not_configured`, 503 `email_not_configured` (fail closed),
    429 `otp_resend_limited`
  - `POST /devices/:id/otp/verify` → always 403 `otp_verify_local_only`
    (verification is app-UI only; OTP never travels through chat/controller)
  - `GET /devices/:id/session` → masked OTP session state + recent events
  - `POST /devices/:id/session/revoke` → revoke verified session
  - `DELETE /devices/:id` → unpair at relay
- Device WebSocket: `GET /device/ws` upgrade; first message
  `{type:"auth", deviceId, deviceToken, appVersion, deviceName}` where deviceToken is issued by the
  relay at pairing claim (random 32 bytes, relay stores hash; agent stores
  it DPAPI-protected) — OR `{type:"claim", code, deviceId, deviceName,
  appVersion}` for first pairing. v0.14.0: auth par appVersion/deviceName
  relay devices list mein taaza ho jata hai (stale pairing version nahi
  rehti). Then messages:
  relay→device `{type:"command", envelope}`, `{type:"pairing_payload",
  payload}`, `{type:"pong"}` (ping ka jawab, v0.6.2),
  `{type:"result_ack", commandId}` (result pohanch gaya),
  `{type:"otp_sent", maskedEmail, expiresAt}`,
  `{type:"otp_session", session}`, `{type:"otp_error", code, message}`,
  `{type:"otp_session_revoked"}`; device→relay `{type:"result", envelope}`,
  `{type:"hello", envelope, helloSignature}`, `{type:"ping"}` heartbeat,
  `{type:"otp_email_register", email}` (locally-set address only),
  `{type:"otp_request"}`, `{type:"otp_verify", code}` (app UI only),
  `{type:"otp_session_revoke"}`; ping har 5 s, 20 s pong/message na
  aye to app khud reconnect karti hai; result ack milne tak app ke
  paas rehta hai aur reconnect par dobara jata hai
  every 30 s. Relay caps message size 12 MiB, one socket per device
  (new socket replaces old), command queue per device max 20 pending,
  results kept 10 minutes.
- The relay stores: device registry (id, name, token hash, last seen),
  pairing sessions (code hash, expiry, attempts), pending commands/results
  (opaque envelopes), OTP state (email, salted OTP hash, session, events —
  never a plaintext code). It cannot read commands or screenshots. It
  validates envelope origin is chat|voice and passes it through unchanged;
  it cannot flip origin without breaking the agent MAC check.

## 6. Controller (Python, stdlib only)

CLI `controller/pc_agent.py`:
- `pair --relay URL` → creates pairing, prints code for the user to type in
  the app, waits for claim, sends encrypted payload, waits for hello,
  verifies hello signature, saves `~/.pc-agent-controller.json`
  (chmod 600) with relay URL, deviceId, sharedSecret, device public key.
  Controller token from env `PC_AGENT_CONTROLLER_TOKEN` (never printed).
- `send --type mouse.click --params '{"x":10,"y":20}' [--approved]
  [--task "user's task description"]` → policy pre-check on --task text
  (refuse + explain + lawful alternative, exit code 3), builds envelope,
  posts to relay, waits/polls result, prints result JSON. Screenshot results:
  `--save-screenshot PATH` writes the image (JPEG by default) and replaces imageBase64 with the path
  in printed JSON.
- `direct --host 127.0.0.1 --port 47821 ...` same send path over loopback
  HTTP for testing/direct use; pairing secret can be provisioned with
  `pair-direct` writing the same config (agent shows/accepts code locally:
  agent loopback `POST /pair` {code} returns device hello; payload exchange
  identical crypto).
- `devices`, `status` convenience commands. `--origin chat|voice` on
  send/direct/status/security-* (default chat); voice sensitive/security
  is refused pre-send (exit 3) and again by the agent.
- `otp-request`, `session-status`, `session-revoke` for the email-OTP
  chat gate. There is deliberately no OTP verify command and no `--otp`
  option; OTP-in-task/params is refused (`otp_in_chat`, exit 3).
- Pure-Python ChaCha20-Poly1305 + PBKDF2 (hashlib) + RSA PKCS#1 v1.5 verify
  (pow) — no third-party packages.

## 7. Agent transports

- Relay client: outbound WSS to relay, auto-reconnect with backoff
  (1s→60s), heartbeat, tray indicator while connected/session active.
- Loopback HTTP: `http://127.0.0.1:47821/` — `GET /status` (minimal:
  {app, version, paired, stopped}), `POST /command` {envelope} →
  {envelope result}, `POST /pair` for direct pairing,
  `POST /otp/request` (trigger OTP email, code never in response),
  `GET /session` (masked state), `POST /otp/verify` → 403 local-only.
  Binds loopback only.
- Both feed the same transport-agnostic dispatcher in PcAgent.Core.

## 8. Security monitoring + incident response (defensive only)

Added 2026-12-24 (user requirement). Explicitly NO hack-back/retaliation/
unauthorized access to any attacker — that is itself illegal; only law
enforcement with legal process can compel identity from an ISP. The agent
policy guard refuses hack-back requests (`policy_refused`,
category `hack_back_retaliation`) with the lawful alternative: block the IP
(with approval), preserve/export evidence, report to FIA Cyber Crime Wing /
the platform.

- Security log: separate append-only JSONL (`security.jsonl` next to the
  activity log). Events: failed pairing attempts, unknown-device connection
  attempts, repeated auth failures (source IP where known), suspicious
  process/network heuristics (labelled heuristic, not proof), firewall/
  Defender status snapshots, IP blocks. Each event: UTC + PKT timestamp,
  category, severity, source IP, account/device presented, detail.
  Never secrets.
- Alert payload: Roman Urdu text (what happened, when PKT, source IP, what
  the agent did, what the user should do) + structured JSON for the
  controller/chat; the app also shows a balloon notification on
  high-severity events.
- Evidence export: zip with security log, activity log excerpt,
  `report.txt` formatted for FIA Cyber Crime Wing / platform abuse reports
  (complainant placeholders, incident summary, timeline, IPs), `hashes.txt`
  (SHA-256 of included files), optional screenshot. No secrets in export.
- IP lookup: approximate geolocation/ISP from a public no-key endpoint
  (ipapi.co), clearly labelled approximate + VPN/proxy-aware, graceful
  offline failure. Exact identity/address behind an IP can only be obtained
  by police/court through the ISP.
- Local IP block: `netsh advfirewall` rule add — sensitive action, requires
  `approved: true`, may need admin (reported honestly if elevation fails).
- Recovery checklist: isolate network, STOP, Defender full scan, change
  passwords from a clean device, revoke sessions, check startup/apps,
  evidence + report, restore from backup.

New command types (section 3 list extended):
- `security.status` → {firewallEnabled, defenderEnabled,
  defenderRealTimeProtection, detail, recentEventCount, highSeverityCount,
  lastEventPkt, recoveryChecklist, note}
- `security.events` {limit?} → recent security events (newest first)
- `security.ipLookup` {ip} → {ip, lookupOk, city, region, country, isp,
  approximate, note}
- `security.blockIp` {ip} — SENSITIVE (approval required)
- `security.evidenceExport` {includeScreenshot?} → {path, sha256,
  sizeBytes, contentBase64?} (contentBase64 included when zip ≤ 4 MiB so
  the controller can save it directly)

Correction (2026-12-24): the RFC 8439 A.5 ciphertext prefix in section 2
reads `d31a8d34648d60db...`; the actual RFC value is
`d31a8d34648e60db7b86afbc53ef7ec2` (tag `1ae10b594f09e26a7e902ecbd0600691`
as written). Implementations must assert the RFC value.

## 9. Task checkpoints, workspaces, connectors, video pipeline

New command types (same envelope/origin/OTP gates as section 4):
`task.create/checkpoint/get/list/pause/resume/complete/cancel`,
`workspace.create/list/switch/archive/get`,
`connector.register/list/get/remove/use`, `pipeline.create`.

- `task.create {title, goalSummary, workspaceId, steps[], paths[],
  approvedCostCredits, scopeNote}` + command `approved` flag records the
  authorization scope (approved step indexes = steps at start,
  `approvedSensitive = approved`, credit budget). Steps are titles or
  `{title, detail, commandType, sensitive, source}`.
- Any work command may carry `{taskId, stepIndex}` binding: step is marked
  begun before execution, done on success, `uncertain` on failure/timeout.
- **Expiry rule:** unverified chat is refused EXCEPT commands bound to an
  active task inside its scope (plus that task's checkpoint/complete/get
  bookkeeping). Out-of-scope bound work pauses the task
  (`awaiting_fresh_otp_approval`) and is refused `otp_required`. Sensitive
  fresh-OTP/approval gates likewise exempt in-scope approved work.
- `task.checkpoint {taskId, stepIndex, stepAction: begin|complete|fail|
  uncertain, detail, pendingApproval, stateSummary, source, costCredits,
  outputPath, policyChecklist[], note, gateApproved?}` — completion is
  strictly ordered; done steps cannot re-begin; approval-gate steps
  need `gateApproved:true` (voice refused); `pipeline.thumbnail`
  completes only with source `chatgpt`; `pipeline.script` only with
  the full policy checklist.
- `task.resume {taskId}` — chat needs FRESH OTP session; voice only when no
  sensitive step remains. Returns task, `resumeFromStepIndex`, next step,
  `completedStepIndexes`, `uncertainStepIndexes`,
  `requiresStateRecheck: true`, recheck instructions (Roman Urdu),
  `lastVerifiedStateSummary`, `currentStateSummary`, `stateMayHaveChanged`,
  `pendingApproval`. State re-check (status/screenshot) is required before
  executing the resumed step.
- `task.complete {taskId, completionReport}` — report is queued
  (`reportQueued`) when the session is unverified; `status.ping` returns
  `pausedTasks[]` (PKT+UTC pause times) and `queuedReports[]`.
- `task.cancel` requires verified session; voice refused. Checkpoints:
  DPAPI-protected `tasks.bin`, redacted, 7-day retention for non-active.
  Startup recovery pauses interrupted active tasks (`crash_or_restart`),
  begun step -> `uncertain`.
- Workspaces: `workspace.create {name, contextSummary}`, `list
  {includeArchived}`, `switch`, `archive {archived}` (voice refused),
  `get`. Folder `workspaces/<slug>-<shortid>` under data dir; per-workspace
  `activity.jsonl`; task output paths must remain inside the folder.
- Connectors: `connector.register {label, platform, accountLabel,
  loginRoute, allowedTasks[], creditCostNotes, policyFlags[],
  policyAttestation, workspaceId?}` — account label stored masked only;
  secret-shaped params (`password/apiKey/token/...`) refused on any remote
  command; second account on a platform needs `policyAttestation`;
  rotation/limit-evasion text refused (`account_rotation_evasion`).
  `connector.use {connectorId, workspaceId, taskId, stepIndex, taskKind,
  estimatedCredits, purpose}` — workspace permission + allowed task kind +
  cost approval (or in-scope task budget) required; spend recorded.
  All `connector.*` refused on voice.
- Connector catalog (v0.6.7): `connector.catalog` har catalog
  platform (Canva, CapCut, ChatGPT, Claude, ElevenLabs, Facebook,
  Gemini, Google Drive, Ideogram, Leonardo, Pexels, Pixabay, Suno,
  Udio, YouTube) ki halat deta hai — maqsad (script/thumbnail/
  voice/music/stock/upload...), connect tareeqa (browser login user
  khud / API key secure entry / desktop app), free ya paid saaf,
  connect hai ya nahi. `connector.connect/disconnect {platform}`
  LOCAL-ONLY hai: app ke Connectors page se, browser mein khud
  login ke baad user tasdeeq dabata hai; remote se jhooti halat
  nahi ban sakti, agent password/OTP kabhi nahi dalti, koi secret
  store nahi hota. `connector.test {platform}` halat check ka
  natija likhta hai. `connector.choose {purpose}` pipeline maqsad
  ka connector chunta hai: script/title/description=Claude,
  thumbnail=ChatGPT, design=Canva, voice=ElevenLabs,
  music=Suno/Udio, stock=Pexels/Pixabay, edit=CapCut,
  upload=YouTube/Facebook, storage=Google Drive — connect shuda
  free pehle, paid par approval note, connect na ho to pehle
  connect karne ka saaf paigham.
- `pipeline.create {workspaceId, title, materialSource,
  competitorOrNiche, clipSource, saveDestination?,
  approvedCostCredits}` creates the v0.6.8 16-step checkpointed
  workflow, isi tartib mein: material/topic -> title search ->
  title analyze tools -> cloud AI (Claude) final title
  (gate `title-ok`) -> script analyze tools -> cloud AI final
  script+description + policy checklist (gate `script-ok`) ->
  cloud AI prompts (clips scene-by-scene + thumbnail) -> clips
  prompts tartib se clip generator ko (gate `paid-approval`) ->
  thumbnail prompt ChatGPT ko (ChatGPT-only) -> stock -> music
  (paid gate) -> ElevenLabs voice (paid gate) -> agent clips
  folder bana kar sab save+verify -> CapCut editing
  animation/effect sab + export verify -> save jagah select
  (gate `destination-choice`: `muse|google-drive|pc-folder|
  youtube|facebook`) -> chuni jagah save/upload+verify.
  Har step par `connectorPurpose`, `source` (connector),
  `approvalGate`, `gateApproved`, halat (status) checkpoint mein
  hai; resume wahin se, done steps dobara nahi. Gate wala step
  `task.checkpoint {..., gateApproved:true}` ke baghair complete
  nahi hota (`approval_required`); voice se gate approve refused.
  Analyze steps sirf source `analyze-tools`, final
  title/script/prompts sirf `claude`, thumbnail sirf `chatgpt`,
  destination sirf upar wali list se. `saveDestination` pehle
  select ho to destination gate approved rehta hai. Reply mein
  `workflow` tartib, `gates[]`, `saveDestinations[]` ate hain.
- Channels (v0.7.2): har channel ke apne connectors. `channel.list`
  (dictionary tartib, active channel), `channel.create {name}` /
  `channel.rename {channelId, name}` / `channel.delete {channelId}` /
  `channel.select {channelId}` LOCAL-ONLY (naam user app mein likhta/
  chunta hai); voice par `channel.*`/`connector.*` refused. Har
  connector record par `channelId`+`channelName`; connect/test/
  catalog/choose/use/register/pipeline se pehle channel lazmi
  (`channel`/`channelName`/`channelId` param ya app mein chuna
  active channel; task bound ho to usi task ka channel) — na ho to
  `channel_required`, doosre channel ka connector ho to
  `channel_mismatch` saaf rok. `connector.catalog/choose/test/use`
  aur `pipeline.create` channel naam reply mein dete hain.
  Pipeline task par `channelId`/`channelName`; PC par workspace
  mein channel naam ka folder + `clips` auto-create+verify, reply
  mein `channelFolder`/`clipsFolder`/`driveChannelFolderName`.
  Destination `google-drive`/`pc-folder` ho to wahan channel naam
  ka folder auto bana kar verify aur `outputPath` usi folder ka
  lazmi hai — galat channel folder mein save checkpoint completion
  par `channel_mismatch` rok (clipsSave par bhi).
- Channels best + schedule (v0.7.3): `channel.list {search?}`
  har channel ka khulasa deta hai (avatarInitial/avatarColorHex,
  connectorsConnected/Total, videoCount/completedVideoCount,
  lastWorkAtUtc/lastWorkLabel, countsLine, folder naam).
  `channel.calendar {from?, to?, productionDate?}` tarikh ke
  hisaab se days[] (entries dictionary tartib, ready/remaining
  counts) + productionPlan (ek production din sab channels ki
  videos) deta hai; voice par refused. `pipeline.create`
  `uploadDate?` (yyyy-MM-dd; na dein to channel ki agli khali
  tarikh — pehli upload aaj PKT+15, production upload−10) aur
  `confirmChannel?` leta hai: kaam ka channel active channel
  se alag ho aur tasdeeq na ho to `channel_confirm_required`
  warning, kaam shuru nahi hota. Reply mein uploadDate,
  productionDate, dateFolder, driveDateFolderPath,
  materialPaths (script/title/caption/thumbnail/clipsFolder),
  channelFolderCheck (PC/Drive naam+count verify). Folder
  tartib `Channel Naam/tarikh/` dono jagah; galat tarikh folder
  mein save bhi `channel_mismatch` rok hai.
- Direct voice (v0.7.4): `voice.directPlan {channel,
  script?, uploadDate?, includeChunks?}` channel lazmi;
  reply mein buttonLabel, url (AnyVoiceLab long-form),
  channelName, accountLabelMasked/accountNote (isi channel
  ka Gmail/profile, login user khud), voiceName,
  maxCharacters (50000), scriptCharacters, chunkCount,
  chunkCharacters (includeChunks par chunks bhi),
  estimatedVoiceMinutes, videoDurationNote (video voice
  jitni, script ke mutabiq), voiceFileRelativePath
  (`Channel/tarikh/voice.mp3`), clipsNote (clips mein
  voice nahi), capCutSteps (voice track pehle, clips
  trim/sync), termsNote. `voice.save {channel, sourcePath,
  destinationRoot, uploadDate?, overwrite?}` download ki
  hui voice ko `destinationRoot/Channel/tarikh/voice.mp3`
  save + verify karta hai; galat folder `channel_mismatch`,
  maujooda voice.mp3 overwrite bina tasdeeq rok. Dono
  voice-origin par refused.
- Controller CLI equivalents: `task-create`, `task-checkpoint`,
  `task-list`, `task-resume`, `task-complete`, `task-pause`, `task-cancel`,
  `workspace-create/list/switch/archive`, `connector-add/list/use/catalog/choose/test`,
  `channel-list [--search]`, `channel-calendar`,
  `voice-plan [--script-file]`, `voice-save`
  [--production-date]`, `pipeline-create [--upload-date]
  [--confirm-channel]` (channel wale commands par
  `--channel "Channel Naam"`; all with `--origin`, `--approved`,
  `--task`).

## 10. Health monitor, boot repair, Muse-like shell (2026-12-24)

- `health.status` → {state, severity, emergency, autoShutdownEnabled,
  shutdownSeverityThreshold, alertCount/totalAlerts, nextAlertAtUtc,
  countdownSecondsLeft, findings[], pendingAlert, bootBlocked,
  bootAlertText, repairPlan[], repairLog[], lastRepairResult,
  lastShutdownReason, responseOptions}. Voice may request status;
  chat status is allowed unverified (like ping).
- `health.alertAck {response: watching|dont_shutdown|shutdown_now}` —
  chat needs a verified OTP session; `shutdown_now` additionally
  needs `approved=true`. Voice refused. Any cancel response stops the
  3-alert/countdown flow and is logged.
- `health.settings` — LOCAL-ONLY (remote/voice refused). Settings:
  extreme-danger auto-shutdown on/off, alert interval (default 5 min),
  final countdown (default 120 s), severity threshold (always critical;
  serious problems are solve+alert, never shutdown),
  temperature/disk/battery thresholds, video-completion wait.
- `health.repairApprove` — approval-gated boot repairs only; chat
  needs FRESH OTP + `approved=true`; voice refused. Boot order:
  health re-check → diagnose → safe auto-repairs → re-verify →
  fresh OTP → exact-step resume. Still-extreme-danger blocks
  `task.resume` with `health_critical`.
- `status.ping` additionally returns `health` {state, severity,
  alertCount, totalAlerts, countdownSecondsLeft, bootBlocked,
  pendingAlertText} (the controller/chat alert payload).
- Shell: `shell.chatCreate/List/Rename/Archive/Post/History`
  (isolated per-chat history files), `shell.memoryList`,
  `shell.memorySet` (LOCAL-ONLY), `shell.goalCreate/List/Update`
  (progress counts, next step, blocked-on),
  `shell.scheduleCreate/List/Cancel` (PKT once/daily/weekly/interval,
  approved scope only, missed-run single catch-up; voice cannot
  create sensitive/security schedules), `shell.proactiveStatus`,
  `shell.proactiveConfigure` (LOCAL-ONLY; quiet hours, meaningful
  updates only, respects STOP), `shell.approvalCreate/List/Approve/
  Deny` (exact action, expiry; sensitive approve needs fresh OTP;
  voice refused), `shell.progress` (per-task step counts, goals,
  queued reports, health summary).
- Controller: `health-status`, `alert-ack --response
  watching|dont-shutdown|shutdown-now`, `health-repair-approve`,
  `shell-chats/chat-create/chat-history/memory/goals/goal-create/
  goal-update/schedules/schedule-create/schedule-cancel/proactive/
  approvals/approve/deny/progress`. Policy mirror refuses the same
  voice/local-only cases before sending; the agent remains
  authoritative.


## 11. Zero-cost (2026-12-24)

`status.ping` returns `kharcha: "Kharcha: 0"` and `zeroCost` {note,
connector cost tiers + free alternatives, relay free-tier guardrails}.
Connector records carry `costTier` (free|local|credits|paid) and
`freeAlternative`. `connector.use` on a paid/credits connector (or
estimatedCredits > 0) without approval returns `approval_required`
with the cost warning + free/local alternative; with no connectorId,
the free/local connector is selected by default. Purchase/upgrade/
subscribe text is refused (`zero_cost_purchase_refused`); no purchase
command type exists.

## 12. Care guardian — "har cheez ka khyal" (v0.4.0, 2026-12-24)

User rule: "yah meri har ek chiz ka khyal rakhy chahy kuch bi". Care
dashboard har cheez ki halat ek jagah (Khyal page) dikhata hai, waqt
par khud check karta hai, masla mile to pehle khud safe tareeqay se
solve karta hai, approval wala kaam approval queue mein dalta hai,
aham folders ki backup halat rakhta hai, aur roz subah "PC ka khyal"
report deta hai. Shutdown care kabhi nahi karta — woh sirf health
monitor ka extreme-danger rule hai (section 10). Mana-kaam policy
(section 4) waisi hi lagu hai.

Schedule (agent khud, host tick har minute):
- **Halka check har ghante**, **gehra check roz** (24 ghante). Gehra
  check bhaari signals bhi parhta hai (Windows Update pending/restart,
  driver maslay/purane driver, temp/Recycle Bin size, Defender scan
  age); halka check health sensors + startup bojh + internet waghera.
- **Roz subah report:** 06:00 PKT ke baad pehli dafa "PC ka khyal"
  report banti hai (kul halat, kya theek hai, agent ne khud kya solve
  kiya, aap ko kya karna hai, kya maloom nahi).
- **Backup schedule par** (rozana/hafta, neeche dekhein).
- **STOP par auto care band:** halka/gehra check, backup aur report
  sab ruk jate hain; sirf halat dikhti hai (`care.status` STOP par
  bhi chalti hai). Dobara ON karne par khyal phir shuru hota hai.

Tiles aur score:
- Har cheez ek tile: temperature, disk (jagah + SMART), RAM/CPU,
  battery, Defender/Firewall, Windows Update, drivers, startup bojh,
  internet, crashes, disk safai (temp/Recycle Bin), backup, kaam ki
  hifazat (checkpoint/crash peshkash). Tile = {id, label, icon,
  status, value, detail, userAction}; status `theek` (sab theek),
  `dhyan` (dhyan dein), `masla` (masla hai) ya `maloom_nahi`.
- **"Maloom nahi" usool:** jo sensor/data na mile wahan tile par saaf
  "Maloom nahi" likha aata hai, andaza kabhi nahi lagaya jata, aur
  woh tile score mein shamil nahi hoti. Score 0..100 sirf maloom
  tiles se banta hai (masla −18, dhyan −6); sab maloom-na-hon to
  score null ("Halat maloom nahi"), jhoota score kabhi nahi.
- **Safe solve khud:** health safe-repair list hi istemal hoti hai
  (ek hi safe list, do jagah nahi) + temp bohat zyada ho to temp/
  cache safai. Solve ki gayi cheezein solved log mein likhi jati
  hain; repair fail ho to jhooti kamyabi nahi dikhti.
- **Approval queue:** Recycle Bin khali karna, Windows Update lagana,
  driver install/update aur destructive repairs approval queue mein
  jate hain (24 ghante cooldown, bar bar nahi bante). Approval ke
  baghair yah kaam nahi hote.

Backup (sirf user ki choice par):
- Backup tabhi set/chalta hai jab user khud app ke Khyal page par
  folder + destination + schedule (`rozana`|`hafta`) chune. Jab tak
  set na ho, agent khud se koi copy shuru nahi karti — sirf
  Documents/Desktop ka size report dikhta hai. Destination source
  folder ke andar (ya source destination ke andar) nahi ho sakti.
- Schedule due ho to backup khud chalti hai (STOP par nahi); aakhri
  backup ka waqt/nateeja tile + status mein dikhta hai, purani
  backup par tile `masla` ho jati hai.

Command types aur gates (section 4 ke gates ke ilawa):
- `care.status` → {score, scoreWords, tiles[], stopped,
  lastLightCheckUtc, lastDeepCheckUtc, nextLightCheckUtc,
  nextDeepCheckUtc, solvedRecent[], alertsRecent[],
  dailyReport{pktDate, text}, backup{enabled, folders, destination,
  schedule, lastRunUtc, lastResult}, crashOfferPending, note}.
  **Login-exempt read** (status.ping/health.status ki tarah): chat
  aur voice dono, login ke baghair bhi, STOP par bhi. Naya check
  nahi chalata, aakhri check ki halat deta hai. `status.ping` mein
  bhi `care` field yahi status deta hai.
- `care.check {deep?: bool}` → {score, scoreWords, tiles[], solved[],
  approvalsCreated[], alerts[], deep, skippedStopped, care}.
  Login lazmi (chat/voice dono; voice par allowed hai). STOP par
  remote check `stopped` se refuse hota hai; local manual check
  halat dikha sakta hai lekin solve nahi karta.
- `care.report` → {pktDate, text, care} — rozana report ka text
  (aaj ki bani hui, warna abhi bana kar). Login lazmi; voice allowed.
- `care.folderReport` → {folders[{name, path, bytes, size}], note}
  — Documents/Desktop size report, sirf report. Login lazmi; voice
  allowed.
- `care.backupConfigure {folders[], destination, schedule}` —
  **LOCAL-ONLY, remote hamesha refused** (`local_only`, chat aur
  voice dono, approval ke saath bhi). Sirf app UI (local origin) se
  chalta hai; controller se bhejne ka koi rasta nahi hai.
- `care.backupRun` → {ok, message, care} — **SENSITIVE**: fresh
  login (30 minute ke andar password app mein) + `approved: true`
  lazmi, **voice par refused** (`voice_refused`) approval ke saath
  bhi. Backup set na ho ya STOP ho to saaf wajah ke saath fail hota
  hai, copy shuru nahi hoti.

Controller CLI: `care-status`, `care-check [--deep]`, `care-report`,
`care-folders`, `care-backup-run [--approved]` (sab par `--origin`,
`--approved`, `--task`, `--direct`/`--relay` waisay hi). Controller
policy mirror voice par `care.backupRun` aur har origin par
`care.backupConfigure` bhejne se pehle refuse karti hai, aur
`care.status` par login check skip karti hai (baaki care commands
par login check pehle hota hai). Relay command type nahi dekhta —
sirf opaque envelope route karta hai (koi command allowlist nahi),
is liye care.* ke liye relay change nahi chahiye; gates agent par
enforce hote hain.

## 13. Permission center — "Ijazat" (v0.5.0, 2026-12-24)

User ijazat: "jo kam karny ki permission hin jinko karny ko mein
kahon — Videos editing, profiles par, pages par ko dekhna, un par
agr comment hon unka reply dyna policy rules ky mutabik, agr pc mein
kuch agy pechy krna ho shutdown yah on karna ho settings karni hon,
yah kisi mein mein jo kam kahon woh krna and wagyra". Mazeed:
"ijazat add krna ur jo kam nhi krny waly new add krny wala bi karo
taky new permission dyni hon to wahin sy add kar skon".

App mein **Ijazat** page hai. Har category toggle ke saath, default
sab ON: `video_editing`, `profiles_pages_view` (sirf dekhna),
`comment_reply`, `pc_settings`, `pc_power`, `files_folders`,
`apps`, `chrome_web`, `downloads_uploads`, `system_repair`.
Hamesha mana (toggle se bhi ON nahi): kisi account login, Page
access dena, password/OTP dalna, payment, blackmail/ghalat kaam —
yeh PolicyGuard se pehle hi mana hai, permission center kabhi
allow nahi karta.

- Har command/task se pehle category check: OFF ho to
  `permission_off` error + saaf Roman Urdu wajah + Ijazat page ka
  ishara. Running task scope/approval isay bypass nahi karta.
  Sensitive kaam par fresh login + approval waisa hi.
- Ijazat sirf app ke Ijazat page se badalti hai. `permission.status`
  remote ho sakta hai (login-exempt, STOP par bhi halat dikhti hai,
  `status.ping` mein bhi `permissions` aata hai);
  `permission.set` **LOCAL-ONLY** hai — remote/chat/voice hamesha
  refused. Har tabdeeli activity + security log mein.
- Custom entries (sirf app se, log ke saath): user nayi ijazat
  (naam + tafseel + ON/OFF) aur naya mana-kaam (naam + tafseel +
  kin alfaaz par mana) add/edit/delete kar sakta hai. Custom
  mana task text match par `policy_refused` + wajah; custom ijazat
  OFF ho aur task us se mile to `permission_off`. Builtin
  hamesha-mana delete nahi hota.
- Comment reply policy: har reply se pehle check — link spam,
  follow/like CTA spam, phone/WhatsApp contact spam, ghalat dawa
  (100% guarantee/pakka ilaaj/free paisay), badtameezi, official
  team ka jhoota dawa mana; ek jaisa/milta julta reply 24 ghante
  mein dobara nahi; rate limit (20 second gap, 12/ghhanta). Sirf
  reply ka hash + waqt save hota hai, text kabhi nahi.
- Controller mirror: category classify karke
  `params.permissionCategory` bhejta hai (agent asal gate hai),
  halat maloom ho to OFF par pehle hi mana, comment policy aur
  custom mana mirror, `permissions` CLI = `permission.status`.
  Relay opaque envelope hai, change nahi chahiye.

Startup speed (v0.5.0, user: "app double click krny pr forn open
nhi hoti"): splash window sab se pehle, sirf Home page pehle banta
hai (baaki pages lazy, pehli dafa khulne par), relay/loopback
health boot check ka intezar nahi karte, crash recovery/khyal note
background mein, doosri dafa double-click par maujooda window
foran saamne (named event). Har startup step ka waqt
`%AppData%\PcAgent\startup.log` mein likha jata hai.

## 14. Remote Help — ijazat wala full control (team member ki madad)

Design + sach: `docs/REMOTE-HELP.md`. Short protocol:

- Host (team member) app ke Remote Help page se code banata hai:
  `POST /help {hostDeviceId, hostName, appVersion}` ->
  `{sessionId, code, hostToken, codeExpiresAt}`. Code `XXXX-XXXX`,
  10 minute, single use, 5 ghalat join par burn; relay sirf hash
  rakhta hai. Host socket wahi `/device/ws`, pehla message
  `{type:"help_auth", sessionId, hostToken}`.
- Controller (Aamir) `POST /help/join {code, controllerName,
  controllerDeviceName}` -> `{sessionId, controllerToken,
  hostDeviceId, hostName, state:"consent_pending"}`. Join control
  NAHI hai. Phir `POST /help/:id/payload {payload}` (Bearer
  controllerToken): session secret code-derived PBKDF2 key mein
  (pairing wala tareeqa, AAD `pc-agent-remote-help-v1`), payload
  `{controllerName, controllerDeviceName, sessionId,
  sharedSecret}`. Relay payload nahi khol sakta; sirf
  salt/nonce/ciphertext qabool hai.
- Host payload khol kar **consent screen** dikhata hai (kaun, scope,
  hamesha-mana, tasdeeqi nishan = HMAC fingerprint, scam warning).
  Host ka faisla socket par `{type:"help_consent",
  decision:"allow"|"reject"}`; sirf `consent_pending` se `active`
  banta hai, consent ka waqt 3 minute. Reject/expire par koi
  command kabhi nahi chalti.
- Active session mein controller `POST /help/:id/commands
  {envelope}` bhejta hai: envelope origin lazmi `remote-help`
  (MAC/AAD mein bandha), deviceId host ka, command params mein
  `helpSessionId`. Host dispatcher check karta hai: session
  Active + wahi sessionId, warna `remote_help_not_active`. Login
  gate ki jagah consent hai; STOP, PolicyGuard (password/OTP/
  payment/ghalat kaam), Ijazat page aur local-only gate waisay
  hi lagu hain. Result `GET /help/:id/results/:commandId` se
  (ya commands jawab mein hi), host `{type:"help_result",
  envelope}` bhejta hai.
- Hamesha-mana Remote Help mein: `clipboard.get`, task/schedule/
  pipeline/connector-use jaisa session se aage rehne wala kaam,
  PC Agent band karna, log mitana, Defender/Firewall band karna,
  scheduled task/Run key persistence. Sensitive/admin kaam
  (delete/kill/power/destructive shell/installer/`elevated:true`)
  par host ke laptop par ijazat prompt (60s, jawab na aye to
  mana); controller ka `approved` kafi nahi. Admin elevation ke
  baad Windows UAC host khud dega (secure desktop controller ko
  nazar nahi ata); host mana kare to `approval_required`.
- Banner host ki screen par hamesha (kaun, waqt, aakhri action,
  "Band karo"); har action host ke `remote-help.jsonl` mein
  (naam + nateeja, content kabhi nahi). Band: host
  `{type:"help_end", reason}` ya controller `POST /help/:id/end`;
  STOP/app band/idle 30 minute/session 4 ghante par bhi band.
  Secret sirf host memory mein; relay session memory-only hai
  (restart = band, persisted state mein kabhi nahi).
- `remoteHelp.status` command session ki halat + scope deti hai;
  `status.ping` mein bhi `remoteHelp` snapshot ata hai (code sirf
  host ki WaitingJoin halat mein). Rate limit remote-help ke liye
  alag bucket: 600 command/min, 90 screenshot/min, 30 shell/min
  (host par); relay par 600 command/min per session.
- Controller CLI: `remote-help-join/send/status/end` (session
  file chmod 600). App mein host card + controller panel dono
  Remote Help page par hain.
