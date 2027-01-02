# PC Agent — Architecture

Version 0.1.0 (single source of truth: `/VERSION`).

## Pieces

```
Aamir (chat / voice, any language)
        │
        ▼
Muse (judgment: understands task, refuses illegal work, asks approval
        for sensitive actions, plans commands, verifies results)
        │  controller/pc_agent.py  (Python stdlib only, runs on Muse VM)
        ▼  HTTPS, opaque encrypted envelopes
Relay (Cloudflare Worker + Durable Object)  ── cannot read commands
        │  outbound WSS from PC (no inbound port on the PC)
        ▼
PC Agent app (Windows, .NET 8 WinForms tray app)
        ├─ PcAgent.Core: protocol, crypto, policy guard, sensitive gate,
        │  rate limits, emergency stop, activity log, dispatcher
        └─ Windows OS layer: screenshot, mouse/keyboard (SendInput),
           clipboard, windows, processes, shell, files, system info, power
```

A loopback HTTP mode (`127.0.0.1:47821`) feeds the same dispatcher for
testing/direct use. The command core is transport-agnostic.

## Why this shape

- **Outbound-only connection:** the PC opens a WebSocket to the relay; no
  port is opened on the home network, nothing to port-forward, works behind
  NAT/CGNAT (common in Pakistan).
- **End-to-end encryption:** commands/results are ChaCha20-Poly1305
  encrypted with a shared secret established at pairing (see PROTOCOL.md).
  The relay routes opaque envelopes and cannot read commands, screenshots,
  or file contents.
- **Beginner pairing:** one short code typed once in the app. No key files,
  no tokens for the user to handle. Secrets live in DPAPI (PC) and a
  chmod-600 config (controller).
- **Small and fast:** single-file self-contained .NET 8 EXE, per-user NSIS
  install (no admin), in-app one-tap update from GitHub Releases with a
  fresh check on open + manual check; banner clears only when the installed
  version reaches the offered one.
- **Defense in depth:** Muse judges every task in chat before sending a
  command (primary). The agent re-checks policy/sensitive/stop/rate limits
  locally (secondary). The app alone cannot judge every legal question.

## Command flow

1. User states a task in the "PC Agent Commands" chat (text/voice, any
   language). Muse refuses illegal work, asks approval for sensitive
   actions, and plans concrete commands.
2. Controller policy-pre-checks the task text, builds an encrypted,
   HMAC-authenticated envelope (nonce + timestamp, replay-protected), posts
   it to the relay.
3. Relay delivers over the device WebSocket (or 409 if PC offline).
4. Agent verifies MAC → decrypts → replay/rate/stop/policy/sensitive gates
   → dispatcher → OS layer, with per-command timeout; never hangs.
5. Result (structured JSON; screenshot PNG base64, size-capped) returns the
   same way. Muse verifies (e.g. screenshot/file check) and reports in the
   user's language.
6. Every step is written to the local activity log (no secrets, no
   clipboard/typed text, no screenshot/file contents).

## Layout

- `src/PcAgent.Core` — cross-platform core (net8.0), fully unit-tested on
  Linux with a fake OS layer.
- `src/PcAgent.App` — WinForms tray app + Windows OS layer + transports +
  updater (net8.0-windows; compiles on Linux with EnableWindowsTargeting,
  runs only on Windows).
- `tests/PcAgent.Tests` — console test runner (no external packages).
- `relay/` — Cloudflare Worker + Durable Object; pure logic in
  `relay/src/logic.js`, node-tested.
- `controller/` — Python stdlib CLI + crypto + policy pre-check, unittest.
- `installer/pc-agent.nsi`, `.github/workflows/build.yml` — windows-latest
  build: tests → single-file EXE → portable zip → NSIS installer → release
  on version tag.

## Known v1 limits

- Screenshot results travel base64-in-JSON (capped); fine for control loops,
  not a video stream.
- Self-contained single-file EXE is large (measured 155 MB; portable zip
  63 MB, installer similar); update downloads the full installer. Delta
  updates / trimming are a later optimization; the updater uses a long
  timeout with progress so slow connections still complete. First download
  on a slow connection will take a while — say so plainly to the user.
- No code-signing certificate yet: Windows SmartScreen will warn on first
  install (README explains More info → Run anyway).
- Voice input lives in the Muse (voice notes/dictation); the agent app
  itself has no microphone UI in v1.

## Remote Help

Remote Help reuses the same relay, encrypted envelopes, dispatcher
and OS layer instead of adding a second remote-control stack. The
host creates a one-time code, the controller joins with an
encrypted ephemeral session secret, and the host explicitly grants
consent on their own screen before any command is accepted.
Commands use origin `remote-help`, are bound to the consented
session, remain subject to policy/permission/STOP gates, and are
logged on the host. Sensitive/admin work requires host approval;
Windows UAC stays local to the host. Relay help sessions are
memory-only, so a relay restart ends them and leaves no permanent
access. See `docs/REMOTE-HELP.md` and PROTOCOL section 14.
