# PC Agent controller (Muse side)

Python 3.12, **standard library only** — no pip packages. Implements
`docs/PROTOCOL.md` sections 1, 2, 3, 4 (pre-send policy check) and 6.

| File | What it is |
|---|---|
| `pc_agent.py` | CLI: `pair`, `pair-direct`, `send`, `direct`, `devices`, `status` |
| `crypto.py` | Pure-Python ChaCha20-Poly1305 (tag appended), PBKDF2 pairing payload, envelope build/verify (HMAC-SHA256 before decrypt, replay window), RSA PKCS#1 v1.5 + SHA-256 hello verification with minimal SPKI DER parsing |
| `policy.py` | Pre-send policy check (English + Roman Urdu), defense-in-depth, incl. `hack_back_retaliation` refusal |
| `security_alerts.py` | Roman Urdu security-alert formatter + IP-lookup approximate/VPN labelling |
| `tests/` | `unittest` suite incl. a fake agent + fake relay using the same crypto |

## How Muse uses it

### One-time pairing (relay)

The controller token must be in the environment — never on the command
line, never in chat, and it is never printed or logged:

```sh
export PC_AGENT_CONTROLLER_TOKEN='…'   # set by the deployment, not typed in chat
python3 controller/pc_agent.py pair --relay https://<relay>.workers.dev
```

This prints a pairing code like `ABCD-EFGH` (valid 5 minutes, single use).
**The user types that code into the PC Agent app on their PC.** The
controller then waits for the device to claim the pairing, sends the
encrypted pairing payload (shared secret encrypted under a PBKDF2 key
derived from the code — the relay never sees the secret), waits for the
device hello, verifies the hello's RSA signature against the device public
key in the hello, and only then saves the config.

Config: `~/.pc-agent-controller.json`, **chmod 600**, containing the relay
URL, `deviceId`, `sharedSecret` (base64), and the device public key.
Treat this file as a secret: anyone with it can command the PC.

### Sending commands

```sh
# Screenshot, saved to a file (printed JSON contains the path, not base64)
python3 controller/pc_agent.py send --type screen.screenshot \
  --task "screenshot lo, PC ki halat dekho" \
  --save-screenshot /tmp/pc-screen.png --timeout 60

# Mouse click
python3 controller/pc_agent.py send --type mouse.click \
  --params '{"x": 640, "y": 360, "button": "left", "count": 1}' \
  --task "CapCut mein video banana hai"

# Sensitive action the user approved in chat
python3 controller/pc_agent.py send --type file.delete \
  --params '{"path": "C:\\Users\\Aamir\\old.tmp"}' \
  --task "purani temp file delete karo" --approved

python3 controller/pc_agent.py devices   # devices known to the relay
python3 controller/pc_agent.py status    # status.ping the paired device
```

### Element-first commands (v0.11.0) — naam se kaam, andaza mana

```sh
# Screen ke elements (naam/role/jagah), tasveer ke baghair
python3 controller/pc_agent.py ui-digest --task "screen dekho"
# Naam se click/type — coordinate andaza kabhi nahi
python3 controller/pc_agent.py ui-click --name Settings --role Button --task "settings kholo"
python3 controller/pc_agent.py ui-type --name Search --text Settings --clear --task "search karo"
# Poora kaam ek command mein PC par, har step verify + waqt naapa
python3 controller/pc_agent.py ui-batch --steps '[{"action":"click","name":"Settings"},{"action":"assertText","text":"Updates"}]' --task "settings check"
# Foran search: apps/files/settings/processes/windows/elements parallel
python3 controller/pc_agent.py pc-search --query capcut --task "capcut dhoondo"
```

Always pass `--task` with the user's own task description: it is checked by
the policy pre-check before anything is sent. `--approved` may only be set
after the user approved that sensitive action in chat (delete, kill
process, power actions, destructive shell). The agent enforces the same
gate on its side; there is no mode that silently allows sensitive actions.

Result JSON is printed to stdout. Exit codes:

| Code | Meaning |
|---|---|
| 0 | command succeeded (`ok: true`) |
| 2 | usage or connection error (not paired, device offline, timeout, bad JSON…) |
| 3 | policy refusal — nothing was sent; JSON explains why (Roman Urdu + English) and gives a lawful alternative |
| 4 | command reached the agent and returned an error (`ok: false`, e.g. `approval_required`, `stopped`, `policy_refused`) |

### Direct loopback mode (testing / same machine)

When the controller runs on the same machine as the agent (or for tests),
the agent app shows a pairing code locally; the user gives that code to
Muse, who runs:

```sh
python3 controller/pc_agent.py pair-direct --code ABCD-EFGH \
  --host 127.0.0.1 --port 47821

python3 controller/pc_agent.py direct --host 127.0.0.1 --port 47821 \
  --type status.ping --task "PC slow hai theek karo"
# `direct send ...` is accepted as a synonym for `direct ...`
python3 controller/pc_agent.py status --direct
```

Direct pairing uses the identical section-1 crypto: the controller POSTs
`{code, payload}` to the agent's loopback `POST /pair`, where `payload` is
the pairing payload encrypted under the code the app displayed; the agent
replies with the device hello envelope + `helloSignature`, verified the
same way as relay pairing. Commands go to `POST /command` as the same
encrypted envelopes. The agent binds loopback only.

### Security monitoring / incident response (defensive only)

```sh
python3 controller/pc_agent.py security-status --task "firewall status check karo"
python3 controller/pc_agent.py security-events --limit 20 --task "security events dikhao"
python3 controller/pc_agent.py security-ip-lookup --ip 203.0.113.7 \
  --task "attacker ka IP lookup karo"
python3 controller/pc_agent.py security-block-ip --ip 203.0.113.7 --approved \
  --task "attacker ki IP block karo"
python3 controller/pc_agent.py evidence --save /tmp/evidence.zip \
  --task "FIA report ke liye saboot banao"
python3 controller/pc_agent.py security-alert --event '{"type":"failed_login","timeUtc":"2026-12-24T00:15:00Z","sourceIp":"203.0.113.7"}'
```

These send `security.status` / `security.events` (`{limit}`) /
`security.ipLookup` (`{ip}`) / `security.blockIp` (`{ip}`) /
`security.evidenceExport` commands. `evidence --save PATH` writes the
exported archive (base64 in the result) to PATH and prints JSON with
`evidencePath` instead of the base64; if the agent returns JSON data
instead of an archive, that JSON is saved. All security commands accept
`--direct/--host/--port` for loopback and `--task/--approved` like `send`.

`security-alert` turns one security event JSON (from `security-events`,
via `--event`, `--event-file`, or stdin) into a Roman Urdu chat alert:
what happened, when in PKT, source IP, approximate location/ISP, and what
to do next.

**No hack-back, ever.** Retaliating against an attacker — hacking them
back, DDoS, accessing their device/account, tracking them down to punish
them — is illegal, even against someone who attacked first, and can hit
an innocent person whose IP/device was spoofed or compromised. The policy
check refuses it (`hack_back_retaliation`, English + Roman Urdu, e.g.
"us hacker ko hack karo", "hack them back") with the lawful alternative:
**block the IP locally, preserve/export evidence, secure accounts, and
report to the FIA Cyber Crime Wing / platform abuse.** Legitimate
defensive tasks pass: "attacker ki IP block karo", "evidence export
karo", "Defender scan chalao", "firewall status check karo", "FIA report
ke liye saboot banao".

IP location is **approximate** and can be wrong, especially with
VPN/proxy; lookup output and alerts say so explicitly. The exact
identity/address behind an IP can only be obtained by police/court
through the ISP — Muse cannot and must not claim to identify the person.

### Voice origin + app login gate

Commands carry `--origin chat|voice` (default chat) on send/direct/
status/security-*. Voice may do normal work only: sensitive actions,
security commands, and pairing/settings changes are refused pre-send
(exit 3, `voice_security_refused`) and again by the agent — origin is
inside the envelope MAC/AAD, so it cannot be flipped in transit.

Chat **and** voice work need the Gmail + password login inside the PC
Agent app. The password is typed ONLY in the app — it never reaches
chat, this controller or the relay. The device reports
`{loggedIn, fresh, maskedEmail, expiresAt}` to the relay; before sending
any command except `status.ping` (always allowed), the controller reads
that snapshot and refuses pre-send when logged out (exit 3,
`login_required`, Roman Urdu guidance: log in in the app, never send
the password in chat). Sensitive actions additionally need a *fresh*
login plus `--approved` at the agent.

```bash
python3 pc_agent.py login-status   # loggedIn/fresh/masked email/expiry
```

The old email-OTP system is removed: `otp-request` / `session-status` /
`session-revoke` answer `otp_removed` (exit 3). There is no
`--password`/`--otp` option by design; password/OTP material in
`--task` or `--params` is refused (`password_otp_entry` / `otp_in_chat`,
exit 3). Never ask the user to paste a password or OTP in chat.

### Tasks, workspaces, connectors, video pipeline

```bash
# Checkpointed task with approved scope (steps + credit budget).
# A started approved task COMPLETES in scope; the login fresh window
# expiring blocks only new sensitive approvals, not the started work.
python3 pc_agent.py task-create --title "Video edit" \
  --steps-json '["clips","voice","export"]' \
  --approved-cost-credits 100 --approved --task "video edit karo"
python3 pc_agent.py task-checkpoint --task-id <id> --step-index 0 \
  --step-action complete --source claude --cost-credits 12
python3 pc_agent.py task-list
# Crash/restart/decision pause: fresh login first (user logs in in the
# app), then resume exactly where it stopped.
python3 pc_agent.py task-resume --task-id <id>
python3 pc_agent.py task-complete --task-id <id> --report "Video tayyar hai"

python3 pc_agent.py workspace-create --name "Channel A"
python3 pc_agent.py workspace-list
python3 pc_agent.py workspace-switch --workspace-id <id>
python3 pc_agent.py workspace-archive --workspace-id <id>

# Connectors: never a password/API key here or in chat.
python3 pc_agent.py connector-add --label "ElevenLabs main" \
  --platform elevenlabs --account-label aamir@example.com \
  --login-route api-key-secure-entry --allowed-tasks-json '["voice"]' \
  --workspace-id <id>
python3 pc_agent.py connector-use --connector-id <id> --workspace-id <id> \
  --task-kind voice --estimated-credits 50 --approved

# v0.6.8 workflow: title search -> analyze -> cloud title (title-ok)
# -> script analyze -> cloud script (script-ok) -> cloud prompts ->
# clips generator + thumbnail ChatGPT -> clips folder -> CapCut ->
# save destination select -> deliver. Gate step complete karte waqt
# task-checkpoint --gate-approved lazmi hai (voice par refused).
python3 pc_agent.py pipeline-create --workspace-id <id> \
  --material-source Downloads --competitor-or-niche "tech shorts" \
  --clip-source clip-generator --save-destination google-drive \
  --approved-cost-credits 200 --approved
```

ElevenLabs account rotation / limit evasion (multiple Gmail accounts for
free voices, switching on quota exhaustion) is refused by the policy
pre-check and by the agent; use one legitimate paid plan for commercial
work.

## Policy pre-check — honest scope

**Primary judgment is Muse's, in chat, before any command is sent.**
`policy.py` is defense-in-depth: a high-precision pattern check on the
`--task` text and on text inside command params, in English and Roman
Urdu. It refuses blackmail/extortion, fraud/scams, hacking or
unauthorised access to others' accounts/devices, theft of data/money,
harassment/stalking/doxxing, impersonation, malware/ransomware,
credential theft, other clearly illegal tasks, and the narrow
mana-kaam (agent never logs any Gmail/account in, never grants Facebook
Page/profile access, never types a password/OTP, never changes account
security settings, never makes a payment) — with a category, a
plain explanation (Roman Urdu + English), and a lawful alternative where
one exists (exit code 3, nothing sent).

It is **not a legal oracle**: it will miss paraphrases and novel schemes,
and a pass here never makes a task lawful. Muse must still refuse illegal
work in chat even if the check passes, and the agent app has its own
matching guard (PROTOCOL.md section 4). Legitimate own-PC work is meant to
pass: CapCut video banana, Chrome mein Gmail kholna, PC slow hai theek
karo, folder banao, file copy karo, apna password reset karna, and
victim/help phrasings like "mera account hack ho gaya hai, recover karo".

## Health + shell + zero-cost commands

`health-status`, `alert-ack --response watching|dont-shutdown|shutdown-now`,
`health-repair-approve --approved`, `shell-chats`, `shell-chat-create`,
`shell-memory`, `shell-goals`, `shell-goal-create/update`,
`shell-schedules`, `shell-schedule-create/cancel`, `shell-proactive`,
`shell-approvals`, `shell-approve/deny`, `shell-progress`. Voice may ask
health status only; alert-ack/repair-approve/approvals and sensitive
schedules are voice-refused here and at the agent. Health/shell settings
are local-only. Zero-cost: purchase/upgrade/subscribe text is refused;
paid connectors need cost approval at the agent, free/local first.

## Honest limits

- The PC, its internet connection, and the agent app must all be on; a
  relay send to an offline device fails with `device_offline` (exit 2).
  There is no offline queue.
- The agent never logs any Gmail/account in, grants Facebook
  Page/profile access, types a password/OTP, changes account security
  settings, or makes a payment — those are always done by the user
  (opening the page and guiding is fine). Deletes/format/admin actions
  need the user's approval; some bank/game apps may block automation.
  No physical tasks. No 100% hack-proof or every-task guarantee.
- Pure-Python ChaCha20-Poly1305 is not constant-time. That is acceptable
  here (controller side, keys never leave it, no third-party packages
  allowed by the spec), but `crypto.py` should not be reused as a
  general-purpose crypto library in hostile environments. Screenshot-sized
  payloads (up to the 8 MiB agent cap) decrypt fine but are slower than a
  native implementation.
- Envelope replay protection on this side is the 120-second timestamp
  window plus result-id matching; the agent additionally remembers seen
  command ids for 10 minutes (section 2).
- The relay pairing poll tolerates the hello shapes allowed by section 5
  (`{hello: {envelope, helloSignature}}` or top-level `envelope` +
  `helloSignature`); if the relay's final shape differs, adjust
  `_extract_hello` in `pc_agent.py`.
- **Spec erratum:** PROTOCOL.md section 2 prints the RFC 8439 A.5
  ciphertext prefix as `d31a8d34648d60db…`; the correct RFC value is
  `d31a8d34648e60db…` (one byte differs). The tag printed in the spec
  (`1ae10b59…`) matches the correct ciphertext, verified against an
  independent implementation (Node/OpenSSL). The tests assert the correct
  RFC value; other components should do the same and the spec line should
  be fixed.

### Remote Help (team member ke laptop ki madad)

Host (team member) app ke Remote Help page se code banata hai.
Join karne se control nahi milta: host ki screen par consent
screen ati hai, woh "Ijazat do" dabaye tab hi command chalti hai.
Banner host ki screen par hamesha nazar ata hai, har action host
ke log mein likha jata hai, password/OTP host khud likhta hai,
admin/UAC ijazat host apne laptop par deta hai.

```sh
python3 controller/pc_agent.py remote-help-join \
  --relay https://<relay>.workers.dev --code ABCD-EFGH --name Aamir
# tasdeeqi nishan dono taraf mila lein, host ki ijazat ka intezar karein
python3 controller/pc_agent.py remote-help-send \
  --type screen.screenshot --task "driver masla dekho" \
  --save-screenshot /tmp/host-screen.jpg
python3 controller/pc_agent.py remote-help-send \
  --type shell.run \
  --params '{"shell":"powershell","script":"pnputil /scan-devices","elevated":true}' \
  --task "driver theek karo"
python3 controller/pc_agent.py remote-help-status
python3 controller/pc_agent.py remote-help-end
```

Session file `~/.pc-agent-remote-help.json` chmod 600 hai.
Sensitive/admin kaam par asal ijazat host apne laptop par dega;
`--approved` wahan kafi nahi. Tafseel: `../docs/REMOTE-HELP.md`.

## Tests

```sh
cd controller
python3 -m unittest discover -s tests -v
```

Covers: RFC 8439 A.5 vector, envelope round-trip/tamper/replay fields,
pairing payload round-trip and wrong-code rejection, RSA hello
verification with a TEST ONLY generated keypair (never used elsewhere),
policy refusals per category (incl. Roman Urdu blackmail) and legitimate
tasks passing, CLI pairing + send against a local fake agent/relay
(including `--save-screenshot` writing the PNG and printed JSON carrying
the path instead of base64), config file permissions (600), exit codes,
and that the controller token is never printed.
