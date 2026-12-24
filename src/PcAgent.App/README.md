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

`%AppData%\PcAgent\`: `settings.json` (no secrets), DPAPI-protected
`shared-secret.bin` / `device-token.bin` / `device-rsa.bin`,
`activity.jsonl`, `security.jsonl`, `evidence\` zips.
