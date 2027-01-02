# PC Agent — Security

> **v0.3.0 (2026-12-24):** OTP system khatam. Ab app mein Gmail + apna password
> login hai (password sirf app mein, PBKDF2 hash + DPAPI; relay/controller ko
> sirf login halat). STOP persistent hai — restart/update ke baad bhi auto ON
> nahi hota, sirf app mein "Dobara ON Karo" se ON hota hai. Mana-kaam: agent
> kisi Gmail ko kahin login nahi karti, FB Page/profile access kisi ko nahi
> deti, password/OTP kahin nahi dalti, account security settings nahi
> badalti, payment nahi karti. Neeche jahan purana OTP zikr reh gaya ho, woh
> isi login system se badla samjhein.

## Sab se ahem usool (policy rule)

> **PC Agent kabhi blackmail ya koi bhi qanoon ke khilaf kaam nahi karegi.**
> Blackmail/extortion, fraud/scam, kisi aur ka account ya device hack karna
> ya baghair ijazat us tak pohanchna, data ya paisay ki chori, kisi ko tang
> karna / us ka peecha karna / us ki zaati maloomat phailana, kisi aur ke
> naam se dhoka dena (impersonation), virus/malware/ransomware banana ya
> chalana, kisi ke password churana — yah sab sakhti se mana hai.
>
> Aisi koi command aye to inkaar hoga, inkaar activity log mein likha
> jayega, wajah aap ki zuban mein samjhayi jayegi, aur agar koi jaiz
> (qanooni) doosra rasta mojood ho to woh pesh kiya jayega.
>
> Pehla aur asal faisla Muse chat mein karta hai, command bhejne se pehle.
> App ke andar wala policy check doosri hifazati teh hai. **App akeli har
> qanooni sawal ka faisla nahi kar sakti** — is liye dono tehain lazmi hain.

## Attack ho to kya hoga (incident response — sirf defensive)

> Agar koi aap ke PC, apps ya data par hamla kare, to PC Agent yah karegi:
> hamlay ki koshish record karegi (source IP, waqt PKT mein, kis account/
> device se koshish hui), IP ki **takreeban** location aur ISP public data
> se dikhayegi, aap ko **foran alert** bhejegi, jahan mehfooz ho wahan us IP
> ko aap ke PC par block karegi, aur ek tap par **saboot (evidence) export**
> karegi — logs, IPs, timestamps, hashes, screenshots — FIA Cyber Crime
> Wing ya platform abuse report ke format mein.
>
> **Agent hamla-awar ko wapas hack nahi karegi.** Hack-back khud qanoon ke
> khilaf hai. IP ke peeche asal shakhs ka naam/pata sirf **police ya adalat
> ISP ke zariye** qanooni tareeqay se le sakti hai — koi app yah maloomat
> khud nahi nikaal sakti. IP location takreeban hoti hai; VPN/proxy ho to
> asal jagah chhupi ho sakti hai.
>
> Hamlay ke baad recovery checklist app mein milegi: network alag karo,
> Defender full scan chalao, passwords kisi saaf device se badlo, tamam
> sessions revoke karo, aur saboot sambhal kar report karo.

Monitored signals: failed pairing/login attempts, unknown-device
connections, repeated auth failures with source IP + PKT timestamp +
account/device info presented, suspicious processes/network connections
(heuristic, labelled as such), Windows Firewall and Defender status.
Alerts go in-app (balloon + Security section) and via the controller/chat
path in Roman Urdu. Local IP blocking uses a Windows Firewall rule and is a
sensitive action (approval + possibly admin rights; failure is reported
honestly). Evidence export contains no secrets.

## Threat model

Who we defend against:

1. **Random internet attackers** scanning for open ports — the PC opens no
   inbound port; the agent only dials out to the relay over TLS.
2. **Someone who finds/guesses a pairing code** — codes are 8 characters
   from a 32-symbol alphabet (~1 trillion combinations), expire in 5
   minutes, are single-use, burn after 5 wrong attempts, and are stored at
   the relay only as SHA-256 hashes. The shared secret itself is sent
   encrypted under a PBKDF2 key derived from the code, so even the relay
   never sees it.
3. **A compromised or curious relay** — it routes opaque ChaCha20-Poly1305
   envelopes. It can see metadata (device online/offline, message sizes,
   timing) and can drop/delay messages, but cannot read commands,
   screenshots, or files, and cannot forge commands (HMAC + AEAD with a
   secret it does not have).
4. **Replayed commands** — every envelope carries a timestamp (120 s
   window) and a unique id remembered for 10 minutes; duplicates are
   rejected.
5. **Malicious instructions inside content** — the agent obeys only the
   paired controller. Text in websites, files, or emails is data, never
   commands. Muse applies the same rule in chat.
6. **A stolen controller config** — it contains the shared secret; treat
   `~/.pc-agent-controller.json` (chmod 600) like a key. Unpairing in the
   app (or deleting the device at the relay) revokes it immediately.
7. **Physical access to the unlocked PC** — out of scope for any software;
   the STOP button, activity log, and Windows lock screen are the tools.
8. **Voice imitation / someone speaking near the user** — voice commands
   can do normal work only. Sensitive actions, all security commands, and
   pairing/settings changes are refused on voice even with approval, so a
   faked voice cannot delete files, shut the PC down, block IPs, or change
   security settings. (Normal work on voice is still possible for anyone
   the chat accepts voice from — that is the accepted v1 tradeoff.)
9. **A hijacked chat account** — chat work additionally requires an email
   OTP verified in the app on the PC itself. Chat access alone is not
   enough; the attacker would also need the user's email inbox and someone
   at the PC to type the code.

## Controls

- One-time pairing code; device RSA-2048 keypair, private key DPAPI-protected
  (Windows CurrentUser); shared secret DPAPI-protected; relay device token
  stored hashed at relay, DPAPI on PC.
- Encrypted + authenticated commands (ChaCha20-Poly1305 + HMAC-SHA256),
  replay protection, unknown-device rejection at relay and agent.
- Policy guard (illegal-work refusal categories above) in controller
  pre-check and agent-side pattern guard; refusals logged with category.
- Sensitive-action gate: delete, process kill, power, destructive shell
  patterns require explicit user approval (`approved` flag set only after
  the user says yes in chat). No permission mode disables this.
- **Origin authentication:** every command carries origin chat|voice in
  the encrypted command and in envelope MAC/AAD metadata. Flipping origin
  in transit breaks authentication; remote claims of `local` are rejected;
  missing origin is treated as voice. Agent enforces, controller mirrors.
- **Voice rule:** voice = normal work only (see threat model #8). Refusals
  are logged and explained in Roman Urdu with "use chat + OTP" guidance.
- **Email-OTP chat session:** before chat work, a 6-digit OTP is emailed
  to the single address set locally in the app (remote change refused;
  status shows masked address only). Only a salted hash is stored
  (relay or agent direct mode), 5-min expiry, max 5 attempts, single-use,
  resend 60 s apart and max 5/hour. Verification happens only in the app
  UI; the controller has no verify route (403) and OTP material arriving
  as chat text/params is refused. Verified session lasts 30 minutes;
  sensitive actions need fresh verification (5 minutes) plus approval;
  STOP/logout/unpair/email-change revoke it. Unverified chat executes
  nothing except status ping. Email sending is behind a provider
  interface and fails closed when unconfigured: relay HTTPS email API
  via Worker secrets (EMAIL_API_URL/EMAIL_API_KEY/EMAIL_FROM) or owner
  SMTP in direct mode (password DPAPI-protected, never in code/chat).
  OTP events are logged without the code.
- Emergency stop: big button + Ctrl+Alt+Shift+S; blocks everything except
  status; only re-enabled locally at the PC, never remotely.
- Rate limits per device (commands/screenshots/shell per minute).
- Full local activity log (JSONL): time, command type/id, outcome. Never
  logs secrets, clipboard content, typed text, screenshots, or file
  contents.
- Tray indicator while connected/session active; beginner-visible status.
- No secrets in code, logs, or chat. Controller token only via environment
  variable / Worker secret. Pairing code is the only thing the user types.

## Honest limits

- **No system is 100% hack-proof, and we do not claim otherwise.** The goal
  is: without the user's account, pairing, and approval, nobody gets in;
  every action is visible in the log; the user can stop everything
  instantly.
- The policy guard uses high-confidence patterns; it is defense-in-depth.
  Primary legal/ethical judgment is Muse's in chat before any command is
  sent. Novel phrasings of illegal requests are Muse's responsibility to
  refuse, not the pattern list's.
- The relay sees connection metadata and could deny service; it cannot read
  or forge content.
- The app is not code-signed yet (SmartScreen warning on first install).
  Download only from the official GitHub release / Drive archive.
- If the PC itself is infected with malware, no agent can guarantee safety;
  PC cleanup/repair is one of the tasks Muse can help with, but a deeply
  compromised Windows may need reinstall.
- Password/OTP/payment steps always need the user; the agent never enters
  credentials on its own and Muse never asks for codes in chat.
- **Email account security is part of the chain.** Anyone who can read the
  OTP inbox can read codes; the email account needs a strong password and
  2-step verification. The email provider necessarily sees the OTP code in
  the message it delivers, and the relay stores the OTP email address plus
  challenge hash/session metadata (never command plaintext or the shared
  secret). OTP never belongs in chat: anyone who can read the chat could
  reuse it inside its 5-minute window.

## Task scope, resume, workspaces, connectors (2026-12-24)

- **Completion rule (user correction):** an already-started, approved task
  (especially a CapCut video edit / video pipeline run) runs to completion
  inside its recorded authorization scope even if the OTP session expires
  while the user is away. Scope recorded at `task.create`/`pipeline.create`:
  approved step indexes, `approvedSensitive`, `approvedCostCredits` budget
  (spend tracked). Session expiry blocks only NEW tasks/commands and NEW
  sensitive approvals. A step outside scope pauses the task at that step
  (`awaiting_fresh_otp_approval`, pendingApproval recorded) for fresh OTP +
  approval. STOP halts immediately and pauses; explicit logout/unpair/
  email-change pauses. Natural expiry never pauses a running task.
- **Checkpoint/resume:** durable local store (`tasks.bin`), DPAPI-protected
  at rest on Windows, redacted (OTP/password/API-key/bearer/long-base64
  shapes stripped; clipboard/typed secrets/screenshot contents never
  stored). Survives app/PC restart. Crash/restart/power-loss recovery
  pauses interrupted active tasks; a begun-but-unfinished step is
  `uncertain` and must be verified, not blindly repeated. Chat resume
  requires a FRESH OTP session; voice may resume only normal-work tasks
  (any sensitive remaining step refuses on voice). Resume payload carries
  completed/uncertain step indexes, `requiresStateRecheck`, last verified
  state summary vs current screen/window summary (`stateMayHaveChanged`).
  Completed steps can never be re-begun. Retention: non-active checkpoints
  expire after 7 days (logged). Completion while user away queues a
  completion report (surfaced on `status.ping`).
- **Workspaces:** per-task/project isolation — own folder
  (`workspaces/<slug>-<id>` under the data dir), own checkpoints (task list
  filtered by workspace), own allowed-connector list, own `activity.jsonl`.
  Output paths for a workspace task must stay inside that workspace folder
  or the command is refused. Archive is chat-only (voice refused).
- **Connector registry:** stores only label, platform, masked account label
  (full label never stored), login route (`browser-profile`,
  `api-key-secure-entry`, `oauth`, `desktop-app`), allowed tasks,
  credit/cost notes, policy flags, attestation flag. Password/API-key/
  token params in any remote command are refused. `connector.use` is a
  gate/record step: connector must exist, workspace must allow it, task
  kind must be allowed, positive credits need approval (or an approved
  in-scope task budget); spend is recorded against the task. Voice can
  never use/register/remove connectors.
- **ElevenLabs policy guard:** account-rotation/limit-evasion workflows
  (multiple Gmail accounts for free voices, switching on quota exhaustion,
  auto-rotation) are refused in agent + controller policy with a Roman
  Urdu explanation and the lawful alternative (one legitimate paid plan
  for commercial use; voice library/design within plan). Basis: ElevenLabs
  prohibits multiple accounts to abuse free plans/evade limits, one free
  account per user/IP, free plan non-commercial. Multiple accounts on one
  platform register only with `policyAttestation` (legitimately-owned
  paid/work accounts); never auto-rotation on quota exhaustion.
- **Video pipeline:** checkpointed ordered steps; script step cannot
  complete without the full YouTube policy checklist (reused/repetitious
  content, AI disclosure, copyright, advertiser-friendly); thumbnail step
  completes only with source `chatgpt`; each external step records source,
  cost/credits and output path in the checkpoint.

## Health monitor, 3-alert auto-shutdown, boot repair (2026-12-24)

- **Severity discipline (amended 2026-12-24, user: "auto shut down
  jab hi ho jab pc bhut hi bada khatra ho, agr koi problem milti hy to
  usy solve kardy"):** auto-shutdown ONLY for extreme danger
  (`ShutdownEligible` = emergency + critical: active malware/intrusion,
  critical overheating, protection off during an attack, mass
  unauthorized attempts). Every other finding — serious included
  (BSOD history, disk SMART, RAM/CPU pressure, Defender/firewall off,
  failed services) — NEVER shuts the PC down: alert + automatic safe
  auto-repair attempt + report fixed/approval-pending, work continues.
  The old serious threshold is normalized to critical. Extreme danger
  enters the flow:
  exactly 3 alerts (default 5 min apart, app popup+sound, structured
  chat payload in `status.ping`/`health.status`, email if SMTP
  configured), then a visible 2-minute countdown, then safe shutdown.
  Any genuine response cancels (app button = physical presence, or
  chat ack inside a verified OTP session). Voice can request
  `health.status` but can never cancel/confirm a shutdown
  (`health.alertAck`, `health.repairApprove` voice-refused).
- **Thresholds (local-only settings):** CPU temp warning 85°C / serious
  95°C / critical 100°C (emergency), sustained CPU load and RAM ≥90%
  warning (RAM ≥98% serious), disk free ≤10% warning / ≤2% serious,
  SMART failure prediction critical, battery ≤15% warning / ≤5%
  serious, Defender/Firewall off alone = warning, off during attack
  signs = critical emergency, active malware/intrusion = critical
  emergency, unauthorized attempts ≥3/10/20 = warning/serious/critical,
  BSOD pattern ≥2 serious / ≥3 critical, critical events ≥5/10.
  Unknown sensors stay null and are never treated as faults.
- **Safe shutdown:** checkpoint all running tasks first; non-emergency
  waits (bounded, default 30 min) for a running video edit/pipeline to
  complete/export; emergency isolates the network (adapters recorded,
  restored at boot when safe), checkpoints, gracefully closes apps
  (never force-kills), exports evidence, logs the reason, persists
  boot state, then shuts down via the OS layer exactly once.
- **Boot order (solve first, then resume):** agent auto-starts on
  boot/login (default ON, local opt-out), health re-check FIRST,
  diagnose the recorded shutdown cause, run only the documented
  pre-approved safe repairs (re-enable Defender/Firewall, restart
  failed services, Defender scan/quarantine, block attacker IP, clear
  temp/cache, reduce startup load, free disk from temp only),
  re-verify health, and only then allow resume (fresh OTP, exact
  checkpoint step, completed steps never repeated, uncertain step
  verified). Destructive repairs (deleting user files/Recycle Bin,
  driver install) need fresh OTP + explicit approval
  (`health.repairApprove`); hardware faults (SMART disk, overheat/fan,
  battery) alert in Roman Urdu with the exact cause and user action,
  keep work paused, and block resume (`health_critical`). Repair
  failure is reported honestly; "solved" is claimed only after a
  clean re-check. Health settings are local-only
  (`health.settings` remote/voice refused).
- **Windows runtime untested:** sensor reads (thermal zone/SMART/
  battery/Defender threats/event log), popup+sound, network
  isolation/restore, graceful close, repair scripts (several need
  Administrator) and the actual shutdown are compile-verified only
  until the live PC test.

## Muse-like shell (2026-12-24)

Honest scope: the Muse brain stays in Muse via the secure
relay/controller; the local app is hands + shell, with no embedded
model. Chats are isolated per task/workspace (one history file per
chat, no cross-mixing). Memory stores durable user rules/preferences,
redacted, local-edit-only (`shell.memorySet` remote/voice refused);
secret-shaped keys and OTP/password material are refused/redacted and
never stored. Goals carry progress counts/next step/blocked-on.
Schedules are PKT, run only approved scope, missed runs catch up once
(stale one-time runs skip), voice cannot create sensitive/security
schedules. Proactive check-ins (morning/afternoon/evening) respect
user on/off, quiet hours and STOP, and send only on meaningful change.
Approval cards show the exact action with expiry; sensitive approvals
still need fresh OTP, voice cannot approve/deny. Progress reports
queue for the user's return.


## Zero-cost rule (2026-12-24)

PC Agent itself costs nothing: no tokens, subscription or paid APIs.
Core/chats/workspaces/memory/goals/schedules/proactive/health/alerts/
resume have zero paid dependency. Relay is free-tier-only with
guardrails (60 commands/min/device worst case inside Workers free
limits, capped queues/payloads, OTP resend limits); direct loopback
needs no relay. OTP email uses a free route (owner Gmail SMTP
app-password via secure entry, or a free-tier provider; provider free
limits apply, fail-closed when unconfigured). Connectors are labelled
free/local/credits/paid; paid/credit use is optional, cost is shown
before use with a free/local alternative first (Windows local TTS
instead of ElevenLabs, local/CapCut free tools instead of paid
generation), explicit approval is required, and there is no code path
that purchases, upgrades or subscribes (purchase text is refused in
agent + controller). External platforms' plans/credits are theirs and
optional; Muse AI chat uses the user's existing Muse access. Free
tiers are used lawfully within terms — no limit evasion.

## Remote Help — consent-first full control

Remote Help is separate from permanent pairing and creates no
permanent access. A one-time code is not consent: no command runs
until the host approves on the consent screen on their own laptop.
The code is short-lived and single-use; wrong joins burn it; the
relay stores only hashes and cannot read the session secret or
command envelopes. During an active session the host sees a
persistent banner with the controller name, elapsed time, last
action and a stop button. The host can stop at any time; STOP,
app/PC restart, disconnect, idle timeout and the maximum session
limit also end control and require a new code and new consent.

Full repair scope is available only inside that consented session
and remains subject to PolicyGuard, permission categories,
local-only restrictions and host approval for sensitive/admin
work. Password/OTP entry, payment, illegal work, clipboard
reading, persistence, hiding/disabling the agent, deleting logs,
disabling Defender/Firewall and work that outlives consent are
refused. Windows UAC and any admin password stay local to the
host; the controller cannot see or operate the secure desktop.
Every Remote Help event and command name/result is written to the
host's append-only `remote-help.jsonl`; codes, typed text, scripts,
file contents, screenshots and secrets are not logged. Relay help
sessions are memory-only and are never persisted. No system is
100% hack-proof; the protection is consent, visibility, logging,
short-lived sessions and no access remaining after the session.
