# PC Agent v0.1.0 — Feature checklist (verify-before-reporting)

> **v0.3.0 (2026-12-24):** OTP system khatam. Ab app mein Gmail + apna password
> login hai (password sirf app mein, PBKDF2 hash + DPAPI; relay/controller ko
> sirf login halat). STOP persistent hai — restart/update ke baad bhi auto ON
> nahi hota, sirf app mein "Dobara ON Karo" se ON hota hai. Mana-kaam: agent
> kisi Gmail ko kahin login nahi karti, FB Page/profile access kisi ko nahi
> deti, password/OTP kahin nahi dalti, account security settings nahi
> badalti, payment nahi karti. Neeche jahan purana OTP zikr reh gaya ho, woh
> isi login system se badla samjhein.

Status key: **OK** = built + tested here · **Compile-only** = built, compiles,
runtime untested on real Windows · **Not built** = honestly absent in v1.
Test evidence (re-ran all suites 2026-12-24, checkpoint/resume + workspaces/
connectors/video-pipeline phase): Core/App C# 72/72, controller Python 66/66,
relay Node 59/59 — total 197/197.
Cross-language crypto verified live: Python envelope + pairing payload
decrypted by C# Core, C# envelope decrypted by Python.

## Windows app UI (WinForms, Roman Urdu, big buttons)
| Feature | Status |
|---|---|
| Tray icon + menu (Open/STOP/Exit), active-session indicator | Compile-only |
| Pairing status + code entry + Pair button | Compile-only (pairing crypto/state OK in Core tests) |
| Online status | Compile-only |
| Big STOP button + local-only re-enable | Compile-only (stop logic OK in Core tests) |
| Ctrl+Alt+Shift+S emergency hotkey | Compile-only |
| Activity log view | Compile-only (log + redaction OK in Core tests) |
| Settings: start with Windows, permission mode, relay URL | Compile-only (settings round-trip OK) |
| Update banner + manual check + one-tap update | Compile-only (checker logic OK: fresh check, stale cache, 404/offline, banner-clear states) |
| Security section: Firewall/Defender status, alerts, evidence export button, recovery checklist | Compile-only (monitor/alert/evidence OK in Core tests) |
| Email OTP section: email set (local only), OTP request, code entry, session logout, SMTP fields | Compile-only (OTP logic OK in Core tests; SMTP send Windows-runtime untested) |
| Balloon alert on high-severity event | Compile-only |
| "Ruka Hua Kaam" paused-task list + local delete | Compile-only (checkpoint logic OK in Core tests) |
| Workspaces section: list/create/switch/archive (Roman Urdu) | Compile-only (manager logic OK in Core tests) |
| Connectors section: registry list (masked, no secrets) | Compile-only (registry logic OK in Core tests) |
| Single-instance mutex | Compile-only |

## Commands (dispatcher + validation + structured errors)
| Command group | Status |
|---|---|
| status.ping | OK (fake OS layer) |
| screen.screenshot full/region/downscale cap | OK logic; real capture Compile-only |
| mouse move/click/double/right/drag/scroll | OK logic; SendInput Compile-only |
| keyboard type/key/hotkey | OK logic; SendInput Compile-only |
| clipboard get/set | OK logic; WinForms clipboard Compile-only |
| app.open, window.list/focus, process.list | OK logic; Windows layer Compile-only |
| process.kill (sensitive) | OK gate; real kill Compile-only |
| shell.run PowerShell/CMD timeout + 256 KiB cap | OK (tested with local shell abstraction) |
| file list/read/write/copy/move/mkdir/delete/zip/unzip/search + caps + zip-slip guard | OK (real temp dirs on Linux) |
| system.info/startup/services/events | OK logic; Windows data sources Compile-only |
| power lock/sleep/restart/shutdown (sensitive) | OK gate; real power Compile-only |
| security.status/events/ipLookup/blockIp/evidenceExport | OK logic+tests; netsh/Defender/Firewall parsing Compile-only |
| task.create/checkpoint/get/list/pause/resume/complete/cancel | OK (fake-OS dispatcher + checkpoint tests) |
| workspace.create/list/switch/archive/get | OK (isolation tests) |
| connector.register/list/get/remove/use | OK (registry/permission/cost-gate tests) |
| pipeline.create (v0.6.8 16-step workflow: title search/analyze/cloud title-ok, script analyze/cloud script-ok, cloud prompts, clips+thumbnail routing, clips folder, CapCut, destination-choice, deliver) | OK (tartib/gates/destination/resume tests pin) |
| care.status/check/report/folderReport/backupRun (+ backupConfigure local-only) | OK logic+tests (fake signals); Windows sensors/backup copy Compile-only |

## Security
| Control | Status |
|---|---|
| One-time 8-char pairing code, 5-min expiry, single-use, 5-attempt burn, hash-only at relay | OK (relay + core tests) |
| Device RSA-2048 keypair, DPAPI private key | OK crypto; DPAPI Compile-only |
| Encrypted+authenticated envelopes (ChaCha20-Poly1305 + HMAC), relay sees opaque only | OK (RFC vector + cross-language live check) |
| Replay protection (120 s window + id cache), unknown-device rejection | OK |
| Rate limits (commands/screenshots/shell; relay pairing/command limits) | OK |
| Sensitive gate (delete/kill/power/destructive shell need approved) | OK |
| Emergency stop blocks all but ping; local-only re-enable | OK logic |
| Activity log JSONL, no secrets/clipboard/typed text/screenshots/file contents | OK |
| Policy guard: blackmail/extortion, fraud, hacking others, theft, harassment/stalking/doxxing, impersonation, malware/ransomware, credential theft, hack-back/retaliation | OK (agent + controller tests, EN + Roman Urdu; legit CapCut/Chrome/repair/defensive pass) |
| Security monitor: failed pairing/auth, unknown device, suspicious process/connection heuristics, Firewall/Defender status | OK logging/alert/evidence tests; Windows signal sources Compile-only |
| Roman Urdu alert payload + controller chat formatter (IP, PKT time) | OK |
| Evidence export zip (logs, IPs, timestamps, SHA-256, report.txt for FIA/platform) | OK |
| Approx IP geolocation/ISP, labelled approximate/VPN-aware; exact identity only via police/court→ISP | OK (offline/private handled) |
| Local IP block via Windows Firewall | OK gate; netsh execution Compile-only (may need admin, reported honestly) |
| No hack-back anywhere; lawful alternative offered | OK (tests) |
| Origin chat/voice in command + envelope MAC/AAD (flip breaks auth); remote "local" claim rejected | OK (C# + Python tamper tests; relay validates/passes through) |
| Voice rule: sensitive/security/pairing/settings refused on voice even approved; normal voice work passes | OK (agent + controller tests per category) |
| Email OTP session: 6-digit, hash-only, 5-min expiry, 5 attempts, single-use, resend limits | OK (Core + relay lifecycle tests) |
| Chat gate: unverified blocks work (ping only), verified 30 min, sensitive needs fresh (5 min) OTP | OK (dispatcher tests) |
| OTP verify only in app UI (device socket / local); controller verify route 403; OTP-in-chat refused | OK (relay + controller + agent tests) |
| OTP email set/change local-only; remote change refused; status masked only | OK (tests) |
| Email provider interface, fail closed unconfigured (relay API secrets / owner SMTP direct) | OK logic; live provider/SMTP **untested** (needs deploy + user email) |
| OTP events logged without code; STOP/logout revokes session | OK logic; UI Compile-only |
| No secrets in code/logs; no hack-proof claims | OK (grep-verified) |
| Completion rule: started approved task completes in scope despite OTP expiry; expiry blocks new tasks/sensitive approvals; out-of-scope pauses | OK (expiry-mid-edit, new-blocked, out-of-scope tests) |
| Checkpoint store DPAPI at rest, redacted, survives restart, 7-day retention | OK logic+redaction tests; DPAPI Compile-only |
| Crash recovery: interrupted task paused, begun step uncertain, fresh-OTP resume exact step, done steps never repeated | OK (crash-resume test) |
| Voice resume normal-only; sensitive resume refused on voice | OK |
| Workspace isolation (tasks/outputs/activity log), output-path containment | OK |
| Connector registry masked-only, secret params refused, attestation for 2nd account, workspace+kind+cost gates, spend recorded | OK |
| ElevenLabs rotation/limit-evasion refusal + lawful alternative (agent + controller) | OK |
| Pipeline: ordered steps, approval gates (title-ok/script-ok/paid/destination, voice gate refused), script policy checklist required, thumbnail ChatGPT-only, final title/script/prompts Claude-only, connector+halat per step, resume mid-pipeline | OK logic; live platform generation **untested** (live phase with user) |

## Transports / relay / controller
| Piece | Status |
|---|---|
| Relay Worker+DO: pairing, device registry, command queue, result return, size caps, offline 409 | OK logic+routing tests in Node; real Cloudflare runtime **untested** (needs deploy) |
| Agent relay WSS client (reconnect backoff, heartbeat) | Compile-only |
| Loopback HTTP (status/command/pair) | Compile-only (protocol OK via controller fake-agent tests) |
| Controller CLI pair/pair-direct/send/direct/devices/status/security-*/evidence + --origin + otp-request/session-status/session-revoke | OK vs fake agent+relay |
| Controller CLI task-*/workspace-*/connector-*/pipeline-create | OK (mocked-send CLI tests + policy mirror tests) |
| Controller CLI care-status/care-check [--deep]/care-report/care-folders/care-backup-run | OK (mocked-send CLI tests: type/params, voice backup refusal, backupConfigure bhejne ka koi rasta nahi, care.status login-exempt) |
| Controller config chmod 600, token env-only never printed | OK |

| Health monitor severity (serious = solve+alert never shutdown; only extreme danger 3-alert flow) | OK (simulated clock/sensors tests) |
| 3 alerts 5-min apart (popup+sound, chat payload, email) + 2-min countdown + safe shutdown once | OK logic; Windows sensors/popup/shutdown Compile-only |
| Response cancel at alert 1/2/3/countdown; voice ack refused, voice status OK | OK |
| Emergency isolate+checkpoint+evidence before extreme-danger shutdown | OK logic; isolation/graceful-close Compile-only |
| Boot: auto-start, health first, shutdown reason + paused tasks, fresh-OTP exact-step resume, no repeat | OK logic; registry auto-start Compile-only |
| Boot repair stage: safe auto-repairs, destructive fresh-OTP+approval, hardware alert (work continues unless extreme), honest failure | OK logic; repair scripts Compile-only (admin may be needed) |
| Muse-like shell: isolated named chats, memory redacted/local-only, goals counts | OK |
| Schedules PKT due/missed-catch-up-once/cancel; voice sensitive schedule refused | OK logic; due-work execution via approved task scope |
| Proactive check-ins quiet-hours/no-spam/STOP; approval cards expiry/deny/fresh-OTP | OK |
| Zero-cost: Kharcha 0, connector free/local/credits/paid labels, paid blocked without approval, free fallback default, no purchase path | OK (agent + controller tests) |
| Relay free-tier guardrails (60 cmd/min, capped queues/payloads/OTP) | OK (relay test); real Cloudflare runtime untested |

## Khyal guardian — "har cheez ka khyal" (v0.4.0)
App mein **Khyal** page hai jahan har cheez ki halat ek jagah dikhti hai:
temperature, disk, RAM/CPU, battery, Defender/Firewall, Windows Update,
drivers, startup bojh, internet, crashes, disk safai, backup aur kaam ki
hifazat — har ek ki apni tile, upar kul halat ka score (0–100).

- **Har ghante halka check, roz gehra check** agent khud karti hai. Gehre
  check mein Windows Update, drivers aur disk safai bhi check hoti hai.
- **Safe masla khud solve:** jo masla mehfooz tareeqay se khud theek ho
  sakta hai (misal temp/cache safai, Defender/Firewall wapas ON), agent
  khud solve karke likh deti hai ke kya theek kiya.
- **Approval queue:** jis kaam mein aap ki ijazat lazmi hai (Recycle Bin
  khali karna, Windows Update lagana, driver install), woh approval queue
  mein aa jata hai — aap ki haan ke baghair woh kaam nahi hota.
- **Backup sirf aap ki choice par:** backup ke folder aur jagah aap khud
  Khyal page par chunte hain (rozana ya hafta). Jab tak aap na chunein,
  agent khud se koi copy shuru nahi karti, sirf Documents/Desktop ka size
  dikhta hai. Backup set karna door se (chat/voice/controller) kabhi nahi
  hota; backup chalana chat se fresh login + approval ke saath hota hai,
  voice par nahi.
- **Roz subah report:** subah 6 bajay (Pakistan time) ke baad "PC ka
  khyal" report banti hai — kul halat, kya theek hai, agent ne khud kya
  solve kiya, aap ko kya karna hai.
- **"Maloom nahi" usool:** jis cheez ka data/sensor na mile, wahan tile
  par saaf "Maloom nahi" likha aata hai. Andaza kabhi nahi lagaya jata
  aur woh cheez score mein shamil nahi hoti — jhoota score kabhi nahi.
- **STOP par auto khyal band:** STOP dabayein to auto check, backup aur
  report sab ruk jate hain, sirf halat dikhti hai. Dobara ON karne par
  khyal phir shuru ho jata hai. Khyal kabhi PC band nahi karta — band
  sirf bohat bade khatray par health wala usool hai.

| Khyal piece | Status |
|---|---|
| Tiles + score (maloom-nahi tile score se bahir) | OK (evaluator tests) |
| Halka har ghante / gehra roz check, safe solve khud, approval queue (24h cooldown) | OK logic (fake signals/clock tests); Windows signals Compile-only |
| Backup config local-only, destination source ke andar mana, rozana/hafta schedule, purani backup par alert tile | OK logic; asal copy Windows par Compile-only |
| Roz subah 06:00 PKT report | OK (clock tests) |
| STOP par auto care band, care.status phir bhi halat deti hai | OK (dispatcher tests) |
| care.backupRun sensitive (fresh login + approval), voice refused; care.backupConfigure remote hamesha refused | OK (agent + controller tests) |
| Crash peshkash (app saaf band na hui ho to resume ki peshkash) | OK logic; UI Compile-only |

## Delivery
| Piece | Status |
|---|---|
| VERSION 0.1.0 single source → assembly version | OK (test-asserted) |
| Single-file win-x64 self-contained EXE publish | OK (built here: 155 MB PE32+ GUI; deleted after verify, script/CI recreates) |
| Portable zip | OK (63 MB measured) |
| NSIS installer script (per-user, update-in-place, data preserved) | Written; **untested** (needs Windows/CI makensis run) |
| GitHub Actions workflow (tests→EXE→zip→installer→release on tag) | Written; **untested** (repo does not exist yet) |
| In-app update from GitHub Releases | Logic OK; live release **untested** (no repo/release yet) |
| Code signing | **Not built** (no certificate; SmartScreen warning documented) |
| Voice UI inside agent app | **Not built** (voice lives in Muse chat; v2 candidate) |
| Schedules / multi-PC | **Not built** (v2) |

## Honest summary
Everything that can run on this Linux VM is built and tested (227/227: C# 94, controller 73, relay 60).

Phase status: Phase 1 (v0.1.0 code) done; voice + email-OTP security phase
done in code/tests/docs; checkpoint/resume (corrected completion rule) +
per-task workspaces + connector registry + video pipeline + ElevenLabs
policy guard + health 3-alert auto-shutdown + boot repair/resume +
Muse-like shell + zero-cost done in code/tests/docs. Live platform logins/generations
(Claude/ChatGPT/ElevenLabs/CapCut/YouTube/Facebook) happen only in the
live phase with the user and are untested. Remaining phases need the user: GitHub repo +
EXE/Drive, relay deploy + email provider secrets + user's OTP email,
install/pairing/live test on his PC, then final report after his confirm.
Everything Windows-runtime (UI, SendInput, screenshot, DPAPI, hotkey, tray,
netsh, Defender/Firewall parsing, power, live relay WSS, installer, CI,
live update) is compile-verified or script-written only and must be
verified on Aamir's real PC + after relay deploy before claiming it works.

## Ijazat — permission center (v0.5.0)

| Ijazat piece | Status |
| --- | --- |
| Ijazat page: 10 categories toggle + Roman Urdu tafseel, default sab ON | OK logic+tests; Windows UI compile-only, PC verdict pending |
| Category OFF = `permission_off` + wajah + Ijazat ishara; ON = kaam | OK (dispatcher tests har category ON/OFF) |
| Hamesha-mana (login/access/password/payment/blackmail) sab ON par bhi mana | OK (dispatcher tests) |
| Ijazat sirf app se; `permission.set` remote/voice refused, `permission.status` login-exempt | OK (agent + controller tests) |
| Custom ijazat/mana add/edit/delete app se, log ke saath; custom mana task match par mana | OK (settings + dispatcher tests) |
| Comment reply policy: spam/link/dawa/duplicate/rate limit, hash-only store | OK (guard + dispatcher + controller tests) |
| Controller mirror: classify + `permissionCategory`, OFF mana, `permissions` CLI | OK (controller tests) |
| Startup speed: splash pehle, lazy pages, relay boot-check se pehle, doosri click par window saamne, `startup.log` timing | OK structure tests; asal PC timing `startup.log` se verify hogi |
