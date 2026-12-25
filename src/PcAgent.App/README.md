# PC Agent — Windows agent app

WinForms tray app (`net8.0-windows`, zero external NuGet packages).
Implements `docs/PROTOCOL.md` sections 1–4, 7 and the section 8 security
monitoring module (defensive only — no hack-back, ever).

## Honest testing status

- `PcAgent.Core` (protocol, crypto, policy guard, dispatcher, file/shell,
  update check, security monitor/evidence) is covered by
  `tests/PcAgent.Tests` and runs on Linux.
- This app **compiles** on Linux with `EnableWindowsTargeting=true`, but it
  only **runs** on Windows. The following are **untested on real Windows**
  until verified on Aamir's PC: screenshot/mouse/keyboard (SendInput),
  clipboard, window focus, DPAPI storage, global hotkey, tray/balloon,
  relay WebSocket against the live relay, loopback HTTP pairing with the
  controller, `netsh` IP block (may need admin), Defender/Firewall status
  PowerShell, services/events PowerShell, power actions, one-tap update.
- No system is 100% hack-proof; this app does not claim to be. The policy
  guard is defense-in-depth and cannot judge every legal question.

## Pairing

- Relay: type the `XXXX-XXXX` code Muse shows; the app claims it over WSS,
  stores the relay `deviceToken` DPAPI-protected, decrypts the pairing
  payload, and replies with the signed device hello (envelope kind `result`).
- Direct: press "Direct Pairing Code Banao", give the displayed code to
  Muse; the controller POSTs `{code, payload}` to
  `http://127.0.0.1:47821/pair` and gets `{envelope, helloSignature}` back.

## Data

`%AppData%\PcAgent\`: `settings.json` (no secrets; STOP halat +
login Gmail yahin save hotay hain taake restart/update ke baad bhi
STOP barqarar rahe), DPAPI-protected `shared-secret.bin` /
`device-token.bin` / `device-rsa.bin` / `login.bin` (Gmail+password
login ka salt+hash, password kabhi save nahi hota),
`activity.jsonl`, `security.jsonl`, `evidence\` zips.

## Login (v0.3.0, OTP/SMTP khatam)

Gmail+password login sirf is PC par app ki Login page se hota hai
(setup/login/logout/password-change/reset sab local UI). Relay aur
loopback ko sirf login halat jati hai (`login_status` /
`GET /login-status`: loggedIn/fresh/maskedEmail/expiry) — password
ya hash kabhi nahi. `POST /login*` loopback par refused hai.
