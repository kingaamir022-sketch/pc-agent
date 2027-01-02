#!/usr/bin/env python3
"""PC Agent controller CLI (PROTOCOL.md section 6).  Stdlib only.

Muse uses this to pair with the user's PC agent once, then send encrypted
commands via the relay (or directly over loopback HTTP for testing).

Exit codes: 0 ok, 2 usage/connection error, 3 policy refusal,
4 command returned an error result.

The controller token is read ONLY from env PC_AGENT_CONTROLLER_TOKEN and
is never printed or logged.  Config (relay URL, deviceId, sharedSecret,
device public key) lives at ~/.pc-agent-controller.json with chmod 600.

Primary policy judgment is Muse's, in chat, before sending; the pre-send
check in policy.py is defense-in-depth, not a legal oracle.

Origin + login rules (user, v0.3.0): --origin voice may do normal work
only (security/sensitive refused, agent enforces too). Chat AND voice
work need the Gmail + password login inside the PC Agent app on the PC:
the password is typed ONLY in the app and never reaches chat, this
controller or the relay (there is deliberately NO way to pass a
password/OTP to this CLI). Before sending any command except
status.ping, the controller checks the login snapshot the device
reported to the relay (`login-status`); not logged in = refuse with
Roman Urdu guidance, nothing sent. The old email-OTP system is removed
(otp-request/session-status/session-revoke answer otp_removed).

Resume rule (corrected 2026-12-24): an already-started approved task
(e.g. a CapCut video edit) COMPLETES inside its recorded scope; the
login "fresh" window expiring blocks only new sensitive approvals, not
the started work. Checkpoint/resume after a fresh login is for crash /
restart / power loss or a step needing a user decision. Use task-create
+ task-checkpoint to record scope/steps, task-resume after fresh login.
Workspaces isolate each project; connectors never carry passwords/keys;
credits need --approved before spending.

Care / "har cheez ka khyal" (v0.4.0): care-status (care.status,
login-exempt read, STOP par bhi halat dikhti hai), care-check [--deep]
(care.check), care-report (care.report), care-folders
(care.folderReport) aur care-backup-run (care.backupRun, sensitive:
fresh login + --approved lazmi, voice par refused). Backup set karna
(care.backupConfigure) LOCAL-ONLY hai: folder/jagah user khud app ke
Khyal page par chunta hai, controller se yah command kabhi nahi bheja
jata (generic send se bhi policy local_only refuse karti hai, agent
bhi remote hamesha refuse karta hai).
"""

from __future__ import annotations

import argparse
import base64
import http.client
import json
import os
import sys
import time
import urllib.error
import urllib.request
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import crypto  # noqa: E402
import policy  # noqa: E402
import security_alerts  # noqa: E402

DEFAULT_RELAY_URL = (
    "https://pc-agent-relay.kingaamir022-804.workers.dev")

EXIT_OK = 0
EXIT_USAGE = 2
EXIT_POLICY = 3
EXIT_COMMAND_ERROR = 4

DEFAULT_CONFIG_PATH = os.path.expanduser("~/.pc-agent-controller.json")
TOKEN_ENV = "PC_AGENT_CONTROLLER_TOKEN"
DEFAULT_DIRECT_HOST = "127.0.0.1"
DEFAULT_DIRECT_PORT = 47821


class ControllerError(Exception):
    """Usage/connection error -> exit 2.  Message must never contain secrets."""

    def __init__(self, message: str = "", report: dict | None = None):
        super().__init__(message)
        self.report = report


# v0.9.7 rukna-report: kaam darmiyan mein rukay to khamoshi
# nahi — wajah, kahan ruka, kya ho gaya, kya baqi, agla step.
_STOP_NEXT = {
    "device_offline": ("PC Agent offline hai (PC/app band ya "
                       "internet nahi)",
                       "PC on karke app kholein; online hote hi "
                       "kaam wahin se dobara hoga", True),
    "login_required": ("app mein login nahi hai ya session "
                       "khatam ho gaya",
                       "PC par app mein Gmail+password se login "
                       "karein (password chat mein kabhi nahi)",
                       False),
    "timeout": ("jawab waqt par nahi aaya (agent atak sakta "
                "hai ya rabta toota)",
                "pehle halat check karke sirf baqi hissa "
                "dobara karein, ho gaya hissa dobara nahi",
                False),
    "command_expired": ("command queue mein rehte hue muddat "
                        "khatam ho gayi, PC tak nahi pohancha",
                        "PC/app on check karke kaam dobara "
                        "bhejein", True),
    "stopped": ("agent STOP mode mein hai",
                "PC par app se Dobara ON karein, phir login",
                False),
}


def stop_report(code: str, where: str, message: str = "",
                done: str = "yeh step mukammal nahi hua",
                remaining: str = "baqi kaam wahin se hoga "
                                 "jahan ruka") -> dict:
    reason, nxt, retry = _STOP_NEXT.get(code, (
        "kaam ke darmiyan masla aa gaya",
        "wajah dekh kar sirf baqi hissa dobara karein", False))
    return {
        "stopped": True, "reasonCode": code, "reason": reason,
        "where": where, "done": done, "remaining": remaining,
        "nextStep": nxt, "retrySafe": retry, "resumeSafe": True,
        "message": message,
        "report": (f"Kaam ruk gaya — wajah: {reason}. "
                   f"Kahan: {where}. Ho gaya: {done}. "
                   f"Baqi: {remaining}. Agla step: {nxt}"),
    }


# Sirf parhne walay commands: timeout par ek dobara koshish
# mehfooz hai (PC par kuch badalta nahi).
READ_ONLY_COMMANDS = {
    "status.ping", "screen.screenshot", "window.list",
    "process.list", "system.info", "system.startup",
    "system.services", "system.events", "file.list",
    "file.read", "file.search", "clipboard.get",
    "security.status", "security.events", "care.status",
    "permission.status", "health.status", "task.list",
    "task.get", "channel.list", "connector.list",
    "connector.catalog", "shell.progress",
    "ui.digest", "ui.find", "pc.search",
}


class LoginRequiredError(ControllerError):
    """Not logged in in the PC app -> exit 3, nothing was sent."""

    def __init__(self, login: dict):
        super().__init__("login required")
        self.login = login


# ---------------------------------------------------------------------------
# Config
# ---------------------------------------------------------------------------

def config_path(args) -> str:
    return (getattr(args, "config", None)
            or os.environ.get("PC_AGENT_CONFIG")
            or DEFAULT_CONFIG_PATH)


def save_config(path: str, config: dict) -> None:
    directory = os.path.dirname(os.path.abspath(path))
    os.makedirs(directory, exist_ok=True)
    tmp_path = path + ".tmp"
    # Create with 600 from the start so the secret is never world-readable.
    fd = os.open(tmp_path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(config, handle, indent=2)
            handle.write("\n")
        os.chmod(tmp_path, 0o600)
        os.replace(tmp_path, path)
        os.chmod(path, 0o600)
    except BaseException:
        try:
            os.unlink(tmp_path)
        except OSError:
            pass
        raise


def load_config(path: str) -> dict:
    try:
        with open(path, encoding="utf-8") as handle:
            config = json.load(handle)
    except FileNotFoundError:
        raise ControllerError(
            f"not paired yet: no config at {path}. Run `pair` (relay) or "
            "`pair-direct` (loopback) first.")
    except (OSError, json.JSONDecodeError) as exc:
        raise ControllerError(f"cannot read config {path}: {exc.__class__.__name__}")
    for field in ("deviceId", "sharedSecret"):
        if not config.get(field):
            raise ControllerError(f"config {path} is missing {field}; pair again.")
    try:
        secret = crypto.b64d(config["sharedSecret"])
    except crypto.EnvelopeError:
        raise ControllerError("config sharedSecret is not valid base64; pair again.")
    if len(secret) != 32:
        raise ControllerError("config sharedSecret must be 32 bytes; pair again.")
    return config


# ---------------------------------------------------------------------------
# HTTP helpers (token from env only, never printed)
# ---------------------------------------------------------------------------

def _controller_token() -> str:
    token = os.environ.get(TOKEN_ENV, "")
    if not token:
        raise ControllerError(
            f"{TOKEN_ENV} is not set. Set it in the environment (never pass "
            "it on the command line or in chat).")
    return token


def _read_body_chunks(response, into: bytearray) -> None:
    """Body chunk chunk karke ``into`` mein jama karo. Rabta beech mein
    kat jaye (IncompleteRead / reset) to jo bytes aa chuke hain woh
    ``into`` mein mehfooz rehte hain aur exception upar jata hai, taake
    caller Range se wahi se aage maang sake — shuru se nahi."""
    while True:
        try:
            chunk = response.read(64 * 1024)
        except http.client.IncompleteRead as exc:
            if exc.partial:
                into.extend(exc.partial)
            raise
        if not chunk:
            return
        into.extend(chunk)


def _content_range_total(headers) -> int | None:
    """Content-Range: bytes start-end/total se kul size, warna None."""
    value = headers.get("Content-Range") if headers else None
    if value and "/" in value:
        total = value.rsplit("/", 1)[1].strip()
        if total.isdigit():
            return int(total)
    return None


def http_json(method: str, url: str, body: dict | None = None, *,
              use_token: bool = False, bearer: str | None = None,
              timeout: float = 30.0, retries: int = 4):
    """Returns (status, parsed_json_or_None).  Raises ControllerError on
    connection failure.  HTTP error statuses are returned, not raised, so
    callers can distinguish e.g. 409 device_offline / 202 pending.

    Bari reply (screenshot result) egress par beech mein kat sakti hai
    (IncompleteRead: 137429 bytes read, 6712 more expected). GET par jo
    bytes aa chuke hon woh sambhal kar Range header se sirf baqi hissa
    dobara maanga jata hai (relay results endpoint 206 deta hai); server
    Range na maane (200) to body shuru se parhi jati hai. Har nakami par
    thoda ruk kar dobara koshish hoti hai — ek koshish par fail nahi."""
    data = None
    # Cloudflare edge blocks the default Python-urllib user agent (403).
    headers = {"Accept": "application/json", "User-Agent": "PC-Agent-Controller/0.1"}
    if body is not None:
        data = json.dumps(body).encode("utf-8")
        headers["Content-Type"] = "application/json"
    if use_token:
        headers["Authorization"] = "Bearer " + _controller_token()
    elif bearer:
        # Remote Help session token (controller token se alag).
        headers["Authorization"] = "Bearer " + bearer
    resumable = method.upper() == "GET"
    # GET zyada koshishein: har koshish pichli se aage barhti hai.
    attempts = max(1, retries) * (3 if resumable else 1)
    partial = bytearray()
    total_expected: int | None = None
    last_exc = None
    for attempt in range(attempts):
        if not resumable:
            partial = bytearray()
            total_expected = None
        attempt_headers = dict(headers)
        if resumable and partial:
            attempt_headers["Range"] = f"bytes={len(partial)}-"
        request = urllib.request.Request(url, data=data,
                                         headers=attempt_headers, method=method)
        try:
            with urllib.request.urlopen(request, timeout=timeout) as response:
                status = response.status
                if resumable and partial and status == 200:
                    # Server ne Range nahi mana: poori body dobara aa
                    # rahi hai, purana hissa phenk do.
                    partial = bytearray()
                    total_expected = None
                if status == 206:
                    total_expected = _content_range_total(response.headers) \
                        or total_expected
                elif response.headers.get("Content-Length", "").isdigit():
                    total_expected = int(response.headers["Content-Length"]) \
                        + (len(partial) if status == 206 else 0)
                _read_body_chunks(response, partial)
                if total_expected is not None and len(partial) < total_expected:
                    # Saaf band lekin body adhoori: baqi hissa maango.
                    raise http.client.IncompleteRead(
                        bytes(partial), total_expected - len(partial))
                # Range resume ke baad poori body mil gayi: caller ke
                # liye yah aam 200 hi hai.
                return (200 if status == 206 else status), \
                    _parse_json(bytes(partial), url)
        except urllib.error.HTTPError as exc:
            if exc.code == 416 and partial and total_expected is not None \
                    and len(partial) >= total_expected:
                return 200, _parse_json(bytes(partial), url)
            try:
                raw = exc.read() if exc.fp else b""
            except (http.client.IncompleteRead, OSError) as read_exc:
                last_exc = read_exc
                raw = None
            if raw is not None:
                return exc.code, _parse_json(raw, url, allow_empty=True)
        except (urllib.error.URLError, TimeoutError, OSError,
                http.client.HTTPException) as exc:
            last_exc = exc
            if isinstance(exc, http.client.IncompleteRead) and not resumable:
                # POST ki body kat jaye to dobara POST nahi (duplicate
                # command); caller result poll karke le leta hai.
                break
        if attempt + 1 < attempts:
            time.sleep(min(0.2 * (attempt + 1), 1.0))
    # Deliberately do not include headers/token in the message.
    raise ControllerError(f"connection error talking to {url}: {last_exc}")


def _parse_json(raw: bytes, url: str, allow_empty: bool = False):
    if not raw:
        if allow_empty:
            return None
        raise ControllerError(f"empty response from {url}")
    try:
        return json.loads(raw.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError):
        raise ControllerError(f"non-JSON response from {url}")


def _relay_base(config: dict | None, relay_arg: str | None) -> str:
    relay = relay_arg or (config or {}).get("relayUrl")
    if not relay:
        raise ControllerError("no relay URL: pass --relay or pair first.")
    return relay.rstrip("/")


def _print_json(obj) -> None:
    print(json.dumps(obj, indent=2, ensure_ascii=False))


# ---------------------------------------------------------------------------
# Pairing
# ---------------------------------------------------------------------------

def _finish_pairing(config_file: str, base_config: dict, shared_secret: bytes,
                    hello_envelope: dict, hello_signature: str) -> dict:
    """Verify hello envelope + RSA signature, then save config (chmod 600)."""
    hello = crypto.verify_and_decrypt_envelope(
        hello_envelope, shared_secret, expected_kind="result")
    for field in ("deviceId", "publicKey"):
        if not hello.get(field):
            raise ControllerError(f"device hello is missing {field}")
    if hello_envelope.get("deviceId") != hello["deviceId"]:
        raise ControllerError("device hello deviceId does not match its envelope")
    if not crypto.verify_device_hello(hello, hello_signature or ""):
        raise ControllerError(
            "device hello signature verification FAILED; not saving pairing. "
            "The device may not be the one that showed the code.")
    config = dict(base_config)
    config.update({
        "deviceId": hello["deviceId"],
        "deviceName": hello.get("deviceName"),
        "appVersion": hello.get("appVersion"),
        "sharedSecret": crypto.b64e(shared_secret),
        "devicePublicKey": hello["publicKey"],
    })
    save_config(config_file, config)
    return config


def cmd_pair(args) -> int:
    relay = _relay_base(None, args.relay)
    status, created = http_json("POST", f"{relay}/pairing", {}, use_token=True,
                                timeout=args.timeout)
    if status not in (200, 201) or not isinstance(created, dict):
        raise ControllerError(f"relay refused to create pairing (HTTP {status})")
    pairing_id = created.get("pairingId") or created.get("id")
    code = created.get("code")
    if not pairing_id or not code:
        raise ControllerError("relay pairing response missing pairingId/code")
    # The code is shown to the user, who types it into the agent app.
    _print_json({"pairingId": pairing_id, "code": code,
                 "expiresAt": created.get("expiresAt"),
                 "instruction": "Type this code into the PC Agent app on the PC."})
    sys.stdout.flush()

    shared_secret = os.urandom(32)
    payload = crypto.make_pairing_payload(code, args.controller_name, shared_secret)
    deadline = time.monotonic() + args.timeout
    payload_sent = False
    while time.monotonic() < deadline:
        status, state = http_json("GET", f"{relay}/pairing/{pairing_id}",
                                  use_token=True, timeout=30)
        if status != 200 or not isinstance(state, dict):
            raise ControllerError(f"relay pairing poll failed (HTTP {status})")
        hello_envelope, hello_signature = _extract_hello(state)
        if hello_envelope is not None:
            if not payload_sent:
                raise ControllerError("relay returned a hello before payload was sent")
            config = _finish_pairing(
                config_path(args), {"relayUrl": relay, "controllerName": args.controller_name},
                shared_secret, hello_envelope, hello_signature)
            _print_json({"paired": True, "deviceId": config["deviceId"],
                         "deviceName": config.get("deviceName"),
                         "appVersion": config.get("appVersion")})
            return EXIT_OK
        claimed = bool(state.get("deviceId") or state.get("claimed")
                       or state.get("status") in ("claimed", "device_claimed"))
        if claimed and not payload_sent:
            status, _ = http_json("POST", f"{relay}/pairing/{pairing_id}/payload",
                                  {"payload": payload}, use_token=True, timeout=30)
            if status not in (200, 201, 202, 204):
                raise ControllerError(f"relay refused pairing payload (HTTP {status})")
            payload_sent = True
        if state.get("status") in ("expired", "burned", "failed"):
            raise ControllerError(f"pairing {state['status']}; run pair again for a new code")
        time.sleep(args.poll_interval)
    raise ControllerError(
        "pairing timed out waiting for the device. Check the code was typed "
        "into the app within 5 minutes, then run pair again.")


def _extract_hello(state: dict):
    """Tolerate the hello shapes allowed by PROTOCOL.md section 5."""
    hello = state.get("hello")
    if isinstance(hello, dict):
        envelope = hello.get("envelope") or (hello if "ciphertext" in hello else None)
        signature = hello.get("helloSignature") or state.get("helloSignature")
        if envelope is not None:
            return envelope, signature
    if isinstance(state.get("envelope"), dict):
        return state["envelope"], state.get("helloSignature")
    return None, None


def cmd_pair_direct(args) -> int:
    """Direct loopback pairing.

    The agent app shows a pairing code locally; the user gives that code to
    Muse, who runs this command.  We POST {code, payload} to the agent's
    loopback /pair endpoint, where payload is the same encrypted pairing
    payload as the relay flow (section 1 crypto, keyed by the code).  The
    agent decrypts it with the code it displayed, stores the shared secret,
    and replies with the device hello envelope + helloSignature, which we
    verify exactly as in relay pairing.
    """
    if not args.code:
        raise ControllerError(
            "pair-direct needs --code XXXX-XXXX (the code shown in the PC "
            "Agent app on the PC).")
    shared_secret = os.urandom(32)
    payload = crypto.make_pairing_payload(args.code, args.controller_name, shared_secret)
    url = f"http://{args.host}:{args.port}/pair"
    status, response = http_json(
        "POST", url,
        {"code": crypto.normalize_pairing_code(args.code), "payload": payload},
        timeout=args.timeout)
    if status != 200 or not isinstance(response, dict):
        raise ControllerError(
            f"agent refused direct pairing (HTTP {status}). Is the PC Agent "
            f"app running and showing that code?")
    hello_envelope, hello_signature = _extract_hello(response)
    if hello_envelope is None:
        raise ControllerError("agent /pair response did not contain a device hello")
    config = _finish_pairing(
        config_path(args),
        {"relayUrl": None, "controllerName": args.controller_name,
         "direct": {"host": args.host, "port": args.port}},
        shared_secret, hello_envelope, hello_signature)
    _print_json({"paired": True, "direct": True, "deviceId": config["deviceId"],
                 "deviceName": config.get("deviceName"),
                 "appVersion": config.get("appVersion")})
    return EXIT_OK


# ---------------------------------------------------------------------------
# Sending commands
# ---------------------------------------------------------------------------

def _parse_params(text: str | None) -> dict:
    if not text:
        return {}
    try:
        params = json.loads(text)
    except json.JSONDecodeError as exc:
        raise ControllerError(f"--params is not valid JSON: {exc}")
    if not isinstance(params, dict):
        raise ControllerError("--params must be a JSON object")
    return params


def _policy_gate(task: str | None, command_type: str, params: dict,
                 origin: str = "chat") -> int | None:
    decision = policy.check_command(task, command_type, params, origin=origin)
    if decision.allowed:
        return None
    _print_json({
        "ok": False,
        "error": {"code": "policy_refused", "category": decision.category},
        "explanation": {
            "en": decision.explanation_en,
            "roman_urdu": decision.explanation_roman_urdu,
        },
        "lawful_alternative": decision.lawful_alternative or None,
        "note": "Primary judgment is Muse's in chat; this pre-send check is "
                "defense-in-depth, not a legal oracle.",
    })
    return EXIT_POLICY



def _wait_device_online(relay: str, device_id: str, deadline: float,
                        max_wait: float = 2.0) -> bool:
    """Device online honay ka thodi der intezar (rabta flap par command
    zaya na ho). Online ho jaye to True; waqt khatam ho to False —
    phir bhi command bheja jata hai, relay use queue kar leta hai."""
    wait_until = min(deadline - 1.0, time.monotonic() + max_wait)
    while True:
        try:
            status, devices = http_json("GET", f"{relay}/devices",
                                        use_token=True, timeout=10)
        except ControllerError:
            return False
        if status == 200 and isinstance(devices, list):
            for device in devices:
                if (isinstance(device, dict)
                        and device.get("deviceId") == device_id):
                    if device.get("online"):
                        return True
                    break
            else:
                return False  # device hi nahi, intezar bekaar
        if time.monotonic() >= wait_until:
            return False
        time.sleep(0.2)


def _send_once(args, config: dict, command_type: str, params: dict,
                   direct: tuple[str, int] | None) -> dict:
    """Build envelope, deliver via relay or direct HTTP, return result object."""
    # Login gate (chat + voice): every command except status.ping and
    # care.status needs the Gmail login inside the PC app. status.ping
    # and care.status (khyal ki halat, sirf parhna) are always allowed
    # so Muse can still check the PC/app state while logged out; the
    # agent enforces the same exemption (care.check/report/folderReport/
    # backupRun still need login, backupRun fresh login + approval).
    known_online = False
    if command_type not in ("status.ping", "care.status",
                            "permission.status"):
        # v0.9.6 speed: login jawab mein online halat bhi aati
        # hai — online ho to alag /devices check ka ek aur
        # round-trip har command par bekaar dair tha.
        known_online = _require_login(args, config, direct)
    shared_secret = crypto.b64d(config["sharedSecret"])
    device_id = config["deviceId"]
    command_id = str(uuid.uuid4())
    origin = (getattr(args, "origin", None) or "chat").lower()
    command = {
        "id": command_id,
        "type": command_type,
        "params": params,
        "approved": bool(getattr(args, "approved", False)),
        "origin": origin,
        "timeoutMs": int(max(1.0, min(float(args.timeout), 300.0)) * 1000),
    }
    envelope = crypto.build_envelope("command", device_id, shared_secret,
                                     command, env_id=command_id, origin=origin)
    deadline = time.monotonic() + args.timeout
    result_envelope = None

    if direct is not None:
        host, port = direct
        status, response = http_json("POST", f"http://{host}:{port}/command",
                                     {"envelope": envelope}, timeout=args.timeout)
        if status != 200 or not isinstance(response, dict):
            raise ControllerError(f"agent direct command failed (HTTP {status})")
        result_envelope = response.get("envelope") or (
            response if "ciphertext" in response else None)
        if result_envelope is None:
            raise ControllerError("agent response did not contain a result envelope")
    else:
        relay = _relay_base(config, getattr(args, "relay", None))
        # Rabta stability (v0.6.2): pehle device ke online honay ka
        # thodi der intezar karo (socket flap ho raha ho to command
        # khala mein na jaye), phir bhejo. Relay khud bhi offline
        # command 60s queue rakhta hai aur reconnect par pohanchata
        # hai, is liye 202 queued par result poll hota rehta hai.
        if not known_online:
            _wait_device_online(relay, device_id, deadline)
        status, response = None, None
        offline_since = None
        while True:
            remaining = max(1.0, deadline - time.monotonic())
            try:
                # POST ki andhi retry nahi: jawab kho jaye to wahi
                # envelope dobara bhejna duplicate_command deta tha
                # aur asal result kabhi poll hi nahi hota tha.
                status, response = http_json(
                    "POST", f"{relay}/devices/{device_id}/commands",
                    {"envelope": envelope}, use_token=True,
                    timeout=remaining, retries=1)
            except ControllerError:
                # Command shayad relay tak pohanch gaya ho: result
                # poll karke dekho, foran fail mat karo.
                status, response = 202, {"commandId": command_id}
                break
            if status != 409:
                break
            code = ((response or {}).get("error") or {}).get("code")
            if code == "duplicate_command":
                # Pehle wala POST pohanch chuka tha: result poll karo.
                status, response = 202, {"commandId": command_id}
                break
            if code != "device_offline":
                break
            # Purana relay offline par 409 deta hai: online honay ka
            # intezar karke phir bhejo (kul ~25s tak).
            now = time.monotonic()
            offline_since = offline_since or now
            if now - offline_since > 25 or now + 1 >= deadline:
                raise ControllerError(
                    "device_offline: the PC Agent is not connected. "
                    "Check the PC is on, online, and the app is running.",
                    report=stop_report(
                        "device_offline", command_type,
                        "25s intezar ke baad bhi agent online "
                        "nahi hua; command PC tak nahi pohancha"))
            time.sleep(1.0)
            _wait_device_online(relay, device_id, deadline,
                                max_wait=5.0)
        if isinstance(response, dict) and isinstance(response.get("envelope"), dict):
            result_envelope = response["envelope"]
        elif status in (200, 201, 202) and isinstance(response, dict):
            relay_command_id = response.get("commandId") or command_id
            # v0.9.6 speed: pehle 1s so kar phir result poochte
            # thay — har queued command par kam az kam 1s dair.
            # Ab pehla check foran, phir 0.1/0.2/0.4... poll
            # interval tak barhta hai.
            poll_wait = 0.0
            saw_pending = False
            last_poll: dict = {}
            extended = False
            while True:
                if time.monotonic() >= deadline:
                    # v0.9.7: khamosh timeout nahi. Agent online
                    # aur command pohanch chuka ho to ek dafa
                    # intezar barha kar resume (kaam chal raha
                    # hai, dobara bhejna ghalat hoga); offline
                    # ho to wajah ke saath report.
                    if (not extended and last_poll.get("online")
                            and last_poll.get("delivered")):
                        extended = True
                        deadline = time.monotonic() + min(
                            max(10.0, args.timeout), 60.0)
                    else:
                        break
                if poll_wait > 0:
                    time.sleep(poll_wait)
                # v0.9.7 speed: poll zyada se zyada 0.3s —
                # jawab aa chuka ho to dair na lage.
                poll_wait = min(
                    max(0.05, poll_wait * 2) if poll_wait else 0.05,
                    0.3)
                remaining = max(1.0, deadline - time.monotonic())
                try:
                    status, poll = http_json(
                        "GET", f"{relay}/devices/{device_id}/results/{relay_command_id}",
                        use_token=True, timeout=remaining + 5)
                except ControllerError:
                    continue
                if status == 200 and isinstance(poll, dict):
                    last_poll = poll
                    if isinstance(poll.get("envelope"), dict):
                        result_envelope = poll["envelope"]
                        break
                    if poll.get("status") == "pending":
                        saw_pending = True
                    if poll.get("status") == "done":
                        raise ControllerError("relay marked result done without an envelope")
                elif status == 404 and saw_pending:
                    # Command queue mein muddat khatam: deadline
                    # tak khamosh intezar bekaar, foran report.
                    raise ControllerError(
                        "command_expired: command PC tak nahi "
                        "pohancha",
                        report=stop_report(
                            "command_expired", command_type,
                            "agent offline raha, queue ki muddat "
                            "khatam ho gayi"))
                elif status not in (200, 404):
                    raise ControllerError(f"relay result poll failed (HTTP {status})")
            if result_envelope is None:
                online = last_poll.get("online")
                code = ("device_offline" if online is False
                        else "timeout")
                detail = (
                    f"{args.timeout}s intezar ke baad jawab nahi "
                    f"aaya; agent online={online}, command "
                    f"pohancha={last_poll.get('delivered')}, "
                    f"queue mein {last_poll.get('queuedMs')}ms")
                raise ControllerError(
                    f"timed out after {args.timeout}s waiting "
                    "for the PC Agent result",
                    report=stop_report(code, command_type, detail))
        else:
            raise ControllerError(f"relay refused command (HTTP {status})")

    try:
        result = crypto.verify_and_decrypt_envelope(
            result_envelope, shared_secret, expected_kind="result",
            expected_device_id=device_id)
    except crypto.EnvelopeError as exc:
        raise ControllerError(f"result envelope verification failed: {exc}")
    if result.get("id") != command_id:
        raise ControllerError("result id does not match command id")
    return result


def _send_and_wait(args, config: dict, command_type: str,
                   params: dict,
                   direct: tuple[str, int] | None) -> dict:
    """v0.9.7: sirf parhne wala kaam timeout/offline par ek
    dafa khud dobara (mehfooz hai, PC par kuch badalta nahi);
    badalne wala kaam andha dobara kabhi nahi — report milegi.
    Login khatam niklay to cache saaf."""
    try:
        result = _send_once(args, config, command_type,
                            params, direct)
    except ControllerError as exc:
        code = (exc.report or {}).get("reasonCode")
        if (command_type in READ_ONLY_COMMANDS
                and code in ("timeout", "device_offline",
                             "command_expired")):
            _LOGIN_CACHE.clear()
            return _send_once(args, config, command_type,
                              params, direct)
        raise
    if (not result.get("ok")
            and (result.get("error") or {}).get("code")
            in ("login_required", "login_fresh_required",
                "stopped")):
        _LOGIN_CACHE.clear()
    if (not result.get("ok")
            and command_type in READ_ONLY_COMMANDS
            and (result.get("error") or {}).get("code")
            in ("timeout", "rate_limited")):
        return _send_once(args, config, command_type,
                          params, direct)
    return result


_EVIDENCE_B64_KEYS = ("contentBase64", "evidenceBase64", "archiveBase64",
                      "zipBase64", "fileBase64")


def _save_evidence(result: dict, save_path: str) -> dict:
    """Write evidence export to save_path; printed JSON gets the path.

    Accepts an archive as base64 under any of _EVIDENCE_B64_KEYS (agent
    returns e.g. {format: "zip", fileName, contentBase64}); if the result
    carries no base64 archive, the result data itself is saved as JSON so
    the evidence is still preserved exactly as received.
    """
    data = result.get("data")
    directory = os.path.dirname(os.path.abspath(save_path))
    os.makedirs(directory, exist_ok=True)
    if isinstance(data, dict):
        for key in _EVIDENCE_B64_KEYS:
            if data.get(key):
                try:
                    raw = base64.b64decode(data[key], validate=True)
                except Exception:
                    raise ControllerError(f"evidence {key} in result is invalid base64")
                with open(save_path, "wb") as handle:
                    handle.write(raw)
                new_data = dict(data)
                del new_data[key]
                new_data["evidencePath"] = save_path
                new_data["evidenceBytes"] = len(raw)
                return dict(result, data=new_data)
    with open(save_path, "w", encoding="utf-8") as handle:
        json.dump(data, handle, indent=2, ensure_ascii=False)
        handle.write("\n")
    if isinstance(data, dict):
        return dict(result, data=dict(data, evidencePath=save_path))
    return dict(result, data={"evidencePath": save_path, "originalData": data})


def _emit_result(args, result: dict, command_type: str | None = None) -> int:
    data = result.get("data")
    if command_type == "security.ipLookup" and isinstance(data, dict):
        # Approximate + VPN/proxy-aware labelling, exact identity only via
        # police/court through the ISP (see security_alerts.py).
        data = security_alerts.annotate_ip_lookup(data)
        result = dict(result, data=data)
    evidence_path = getattr(args, "save_evidence", None)
    if evidence_path and result.get("ok"):
        result = _save_evidence(result, evidence_path)
        data = result.get("data")
    save_path = getattr(args, "save_screenshot", None)
    if (save_path and isinstance(data, dict)
            and not data.get("imageBase64")
            and isinstance(data.get("results"), list)):
        # gui.batch: aakhri screenshot action ki tasveer save karo,
        # baqi results mein imageBase64 hata kar path likh do.
        for entry in reversed(data["results"]):
            inner = entry.get("data") if isinstance(entry, dict) else None
            if isinstance(inner, dict) and inner.get("imageBase64"):
                data = dict(data, imageBase64=inner["imageBase64"],
                            format=inner.get("format"))
                result = dict(result, data=data)
                break
    if save_path and isinstance(data, dict) and data.get("imageBase64"):
        try:
            image_bytes = base64.b64decode(data["imageBase64"], validate=True)
        except Exception:
            raise ControllerError("screenshot imageBase64 in result is invalid")
        # Size/format verify: adhoori tasveer file mein na jaye.
        fmt = str(data.get("format") or "").lower()
        magic_ok = (
            (fmt in ("jpeg", "jpg") and image_bytes[:3] == b"\xff\xd8\xff")
            or (fmt == "png" and image_bytes[:8] == b"\x89PNG\r\n\x1a\n")
            or (not fmt and len(image_bytes) > 0))
        if not image_bytes or not magic_ok:
            raise ControllerError(
                "screenshot result adhoora hai (size/format match nahi); "
                "dobara koshish karein")
        directory = os.path.dirname(os.path.abspath(save_path))
        os.makedirs(directory, exist_ok=True)
        with open(save_path, "wb") as handle:
            handle.write(image_bytes)
        if os.path.getsize(save_path) != len(image_bytes):
            raise ControllerError("screenshot file size verify nahi hua")
        data = dict(data)
        del data["imageBase64"]
        # Nested results ki imageBase64 bhi hatao warna printed
        # JSON phir bhi bara hoga (v0.11.0 fix).
        if isinstance(data.get("results"), list):
            cleaned = []
            for entry in data["results"]:
                if isinstance(entry, dict) and isinstance(
                        entry.get("data"), dict) and \
                        entry["data"].get("imageBase64"):
                    inner = dict(entry["data"])
                    del inner["imageBase64"]
                    inner["screenshotPath"] = save_path
                    entry = dict(entry, data=inner)
                cleaned.append(entry)
            data["results"] = cleaned
        if isinstance(data.get("screenshotOnFail"), dict) and \
                data["screenshotOnFail"].get("imageBase64"):
            fail_shot = dict(data["screenshotOnFail"])
            del fail_shot["imageBase64"]
            fail_shot["screenshotPath"] = save_path
            data["screenshotOnFail"] = fail_shot
        data["screenshotPath"] = save_path
        data["screenshotBytes"] = len(image_bytes)
        result = dict(result)
        result["data"] = data
    if not result.get("ok") and not result.get("report"):
        err = result.get("error") or {}
        data = result.get("data") if isinstance(
            result.get("data"), dict) else {}
        done = (f"{data['completed']}/{data['total']} ho gaya"
                if "completed" in data and "total" in data
                else "yeh step mukammal nahi hua")
        result = dict(result, report=stop_report(
            err.get("code") or "internal",
            command_type or "kaam", err.get("message") or "",
            done=done))
    _print_json(result)
    return EXIT_OK if result.get("ok") else EXIT_COMMAND_ERROR


# --- v0.6.4 speed: gui.batch helpers ---
# Ek command mein kai GUI actions, ek hi reply. mouse.click x/y ke
# saath pehle se move+click ek hi command hai; batch us se aage hai:
# click/type/hotkey/wait/screenshot sab ek round-trip mein.

def gui_click(x: int, y: int, button: str = "left",
              count: int = 1) -> dict:
    return {"action": "click", "x": x, "y": y,
            "button": button, "count": count}


def gui_click_image(image_x: int, image_y: int,
                    screenshot: dict, button: str = "left",
                    count: int = 1) -> dict:
    """Screenshot tasveer mein naapa point click karo: image
    dims + region dims/origin screenshot result se jate hain,
    asal physical point agent app khud hisaab karti hai
    (150% scaling par andaza nahi)."""
    action = {"action": "click", "imageX": image_x,
              "imageY": image_y,
              "imageWidth": screenshot["width"],
              "imageHeight": screenshot["height"],
              "button": button, "count": count}
    for key in ("regionWidth", "regionHeight",
                "originX", "originY"):
        if screenshot.get(key):
            action[key] = screenshot[key]
    return action


def gui_type(text: str) -> dict:
    return {"action": "type", "text": text}


def gui_key(key: str) -> dict:
    return {"action": "key", "key": key}


def gui_hotkey(*keys: str) -> dict:
    return {"action": "hotkey", "keys": list(keys)}


def gui_wait(ms: int) -> dict:
    return {"action": "wait", "ms": ms}


def gui_screenshot(fast: bool = True, **region) -> dict:
    """fast=True: 960/q55 chhoti tez tasveer. region: x/y/width/
    height de kar sirf woh hissa."""
    action = {"action": "screenshot", "fast": fast}
    action.update(region)
    return action


def _apply_work_params(params: dict, args) -> dict:
    """v0.10.7 poora task: status patti commands ke darmiyan
    bhi lagatar. --work-name poore task ka naam, --work-step
    abhi ka step, --work-final aakhri command (mukammal
    report phir patti chhup). Bina final ke agli command
    wahi task jaari karegi; khamoshi par app khud report
    de kar chhupayegi."""
    work_name = getattr(args, "work_name", None)
    work_step = getattr(args, "work_step", None)
    if work_name:
        params["workName"] = work_name
    if work_step:
        params["workStep"] = work_step
    if getattr(args, "work_final", False):
        params["workFinal"] = True
    return params


def build_gui_batch(actions: list[dict],
                    task: str | None = None) -> dict:
    if not actions or len(actions) > 50:
        raise ControllerError("gui.batch actions 1-50 honay chahiyein")
    params: dict = {"actions": actions}
    if task:
        params["task"] = task
    return params


def cmd_gui_batch(args) -> int:
    try:
        actions = json.loads(args.actions)
    except json.JSONDecodeError as exc:
        raise ControllerError(f"--actions is not valid JSON: {exc}")
    if not isinstance(actions, list):
        raise ControllerError("--actions must be a JSON array")
    params = _apply_work_params(
        build_gui_batch(actions, task=args.task), args)
    refusal = _policy_gate(args.task, "gui.batch", params,
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, "gui.batch", params,
                            _resolve_direct(args, config))
    return _emit_result(args, result, command_type="gui.batch")


# --- v0.11.0 element-first operator helpers ---
# Andaza bilkul mana: element naam/role/id se mile tab hi action.
# Coordinate sirf purana fallback hai, woh bhi expectName ke saath.

def ui_query_params(args) -> dict:
    params: dict = {}
    for flag, key in (("name", "name"),
                      ("name_contains", "nameContains"),
                      ("automation_id", "automationId"),
                      ("role", "controlType"),
                      ("class_name", "className")):
        value = getattr(args, flag, None)
        if value:
            params[key] = value
    if getattr(args, "index", 0):
        params["index"] = args.index
    return params


def build_ui_batch(steps: list[dict],
                   task: str | None = None) -> dict:
    if not steps or len(steps) > 50:
        raise ControllerError("ui.batch steps 1-50 honay chahiyein")
    params: dict = {"steps": steps}
    if task:
        params["task"] = task
    return params


def cmd_ui_batch(args) -> int:
    if getattr(args, "steps_file", None):
        with open(args.steps_file, encoding="utf-8") as handle:
            raw = handle.read()
    else:
        raw = args.steps
    try:
        steps = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise ControllerError(f"--steps is not valid JSON: {exc}")
    if not isinstance(steps, list):
        raise ControllerError("--steps must be a JSON array")
    params = _apply_work_params(
        build_ui_batch(steps, task=args.task), args)
    if getattr(args, "resume_from", 0):
        params["resumeFrom"] = args.resume_from
    refusal = _policy_gate(args.task, "ui.batch", params,
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, "ui.batch", params,
                            _resolve_direct(args, config))
    return _emit_result(args, result, command_type="ui.batch")



def cmd_send(args, direct: tuple[str, int] | None = None) -> int:
    params = _apply_work_params(_parse_params(args.params), args)
    # v0.9.7 speed: screenshot default fast (chhoti tez
    # tasveer); full/maxWidth khud dein to wahi chalega.
    if (args.type == "screen.screenshot"
            and not any(k in params for k in
                        ("fast", "full", "maxWidth", "quality"))):
        params["fast"] = True
    refusal = _policy_gate(args.task, args.type, params,
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, args.type, params, direct)
    return _emit_result(args, result, command_type=args.type)


def cmd_devices(args) -> int:
    config = None
    try:
        config = load_config(config_path(args))
    except ControllerError:
        if not args.relay:
            raise
    relay = _relay_base(config, args.relay)
    status, response = http_json("GET", f"{relay}/devices", use_token=True,
                                 timeout=args.timeout)
    if status != 200:
        raise ControllerError(f"relay devices request failed (HTTP {status})")
    _print_json(response)
    return EXIT_OK


def _resolve_direct(args, config: dict):
    if getattr(args, "direct", False):
        return (args.host, args.port)
    if not config.get("relayUrl") and config.get("direct"):
        return (config["direct"]["host"], int(config["direct"]["port"]))
    return None


def cmd_status(args) -> int:
    refusal = _policy_gate(args.task, "status.ping", {},
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, "status.ping", {},
                            _resolve_direct(args, config))
    return _emit_result(args, result, command_type="status.ping")


# ---------------------------------------------------------------------------
# Security monitoring / incident response (defensive only, NO hack-back)
#
# Sends security.* commands to the agent.  Retaliation against an attacker
# is refused by policy.py (hack_back_retaliation) and is never implemented
# here: the lawful route is block the IP locally, preserve evidence, and
# report to the FIA Cyber Crime Wing / platform abuse.  IP location is
# approximate and VPN/proxy-aware; exact identity behind an IP can only be
# obtained by police/court through the ISP.
# ---------------------------------------------------------------------------

def cmd_security(args, command_type: str, params: dict) -> int:
    refusal = _policy_gate(getattr(args, "task", None), command_type, params,
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, command_type, params,
                            _resolve_direct(args, config))
    return _emit_result(args, result, command_type=command_type)


def cmd_typed(args, command_type: str, params: dict) -> int:
    """Task/workspace/connector/pipeline commands (agent enforces gates)."""
    params = _apply_work_params(dict(params), args)
    if getattr(args, "task", None):
        params.setdefault("task", args.task)
    refusal = _policy_gate(getattr(args, "task", None), command_type, params,
                           origin=getattr(args, "origin", "chat"))
    if refusal is not None:
        return refusal
    config = load_config(config_path(args))
    result = _send_and_wait(args, config, command_type, params,
                            _resolve_direct(args, config))
    return _emit_result(args, result, command_type=command_type)


def _json_arg(text: str | None, flag: str):
    if not text:
        return None
    try:
        return json.loads(text)
    except json.JSONDecodeError as exc:
        raise ControllerError(f"{flag} is not valid JSON: {exc}")


def _validate_ip(text: str) -> str:
    import ipaddress
    try:
        return str(ipaddress.ip_address(text.strip()))
    except ValueError:
        raise ControllerError(f"not a valid IP address: {text!r}")


def cmd_security_alert(args) -> int:
    """Format one security event JSON as a Roman Urdu chat alert."""
    if args.event:
        raw = args.event
    elif args.event_file:
        with open(args.event_file, encoding="utf-8") as handle:
            raw = handle.read()
    else:
        raw = sys.stdin.read()
    try:
        event = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise ControllerError(f"security event is not valid JSON: {exc}")
    if isinstance(event, dict) and isinstance(event.get("data"), dict):
        event = event["data"]  # accept a full result object too
    try:
        print(security_alerts.format_security_alert(event))
    except ValueError as exc:
        raise ControllerError(str(exc))
    return EXIT_OK


# ---------------------------------------------------------------------------
# App login status (chat/voice work gate). Gmail + password login happens
# ONLY inside the PC app; the password never reaches chat, this controller
# or the relay. The device reports {loggedIn, fresh, maskedEmail,
# expiresAt, freshUntil} to the relay; this CLI only reads that snapshot.
# ---------------------------------------------------------------------------

LOGIN_GUIDANCE_ROMAN_URDU = (
    "PC par PC Agent app mein Gmail + password se login karein, phir "
    "dobara kahein. Password chat mein kabhi nahi bhejna — password sirf "
    "app ke andar likhna hai.")


def _normalize_login(response) -> dict | None:
    """Accept {login: {...}} (relay/direct) or a flat login object."""
    if not isinstance(response, dict):
        return None
    login = response.get("login") if isinstance(response.get("login"), dict) else response
    if not isinstance(login, dict) or "loggedIn" not in login:
        return None
    return {
        "loggedIn": login.get("loggedIn") is True,
        "fresh": login.get("fresh") is True,
        "maskedEmail": login.get("maskedEmail") or "",
        "expiresAt": login.get("expiresAt"),
        # Fresh (sensitive) ki expiry session expiry se alag hai.
        "freshUntil": login.get("freshUntil"),
    }


def _fetch_login(args, config: dict,
                 direct: tuple[str, int] | None) -> tuple[dict, dict]:
    """Returns (login, raw_response). Raises ControllerError if the login
    state cannot be read at all (fail closed for the gate)."""
    if direct is not None:
        host, port = direct
        status, response = http_json("GET", f"http://{host}:{port}/login-status",
                                     timeout=args.timeout)
    else:
        relay = _relay_base(config, getattr(args, "relay", None))
        status, response = http_json(
            "GET", f"{relay}/devices/{config['deviceId']}/login-status",
            use_token=True, timeout=args.timeout)
    login = _normalize_login(response) if status == 200 else None
    if login is None:
        raise ControllerError(
            f"login halat check nahi ho saki (HTTP {status}). PC aur app "
            "on hain? " + LOGIN_GUIDANCE_ROMAN_URDU)
    return login, response


_LOGIN_CACHE: dict = {}


def _require_login(args, config: dict,
                   direct: tuple[str, int] | None) -> bool:
    """Login lazmi; jawab mein online halat ho to woh bhi
    wapas karo taake alag online check na karna pare.
    v0.9.7 speed: 15s ke andar dobara command ho to login
    round-trip nahi (agent khud login gate enforce karta hai,
    yah sirf controller ki pehle-check hai)."""
    key = (config.get("deviceId"),
           config.get("relayUrl"), direct)
    cached = _LOGIN_CACHE.get(key)
    if cached and time.monotonic() - cached[0] < 15.0:
        return cached[1]
    login, response = _fetch_login(args, config, direct)
    if not login["loggedIn"]:
        _LOGIN_CACHE.pop(key, None)
        raise LoginRequiredError(login)
    online = isinstance(response, dict) and \
        response.get("online") is True
    _LOGIN_CACHE[key] = (time.monotonic(), online)
    return online


def cmd_login_status(args) -> int:
    config = load_config(config_path(args))
    direct = _resolve_direct(args, config)
    login, response = _fetch_login(args, config, direct)
    out = {"ok": True, "deviceId": config["deviceId"], "login": login}
    if isinstance(response, dict) and "online" in response:
        out["online"] = response["online"]
    if login["loggedIn"]:
        out["message"] = (
            "Login hai" + (f" ({login['maskedEmail']})" if login["maskedEmail"] else "")
            + ("; fresh bhi hai." if login["fresh"] else
               "; fresh nahi hai — sensitive kaam ke liye app mein dobara "
               "password likhna par sakta hai."))
    else:
        out["message"] = "Login nahi hai. " + LOGIN_GUIDANCE_ROMAN_URDU
    _print_json(out)
    return EXIT_OK


# ---------------------------------------------------------------------------
# CLI wiring
# ---------------------------------------------------------------------------

# ---------------------------------------------------------------------------
# Remote Help (team member ke laptop ki madad, host ki ijazat se)
#
# Host app mein code banata hai aur Aamir ko deta hai. Join karne se
# control NAHI milta: host ki screen par consent screen ati hai,
# host "Ijazat do" dabaye tab hi command chalti hai. Session ke
# doran host ke laptop par banner + "Band karo" hamesha nazar ata
# hai, har action host ke log mein likha jata hai, password/OTP
# host khud likhta hai, admin/UAC ijazat host apne laptop par deta
# hai. Session file chmod 600 hai aur session band honay par
# secret bekaar ho jata hai (host taraf secret memory se mit jata
# hai); naya session = naya code + nayi ijazat.
# ---------------------------------------------------------------------------

REMOTE_HELP_SESSION_PATH = os.path.expanduser(
    "~/.pc-agent-remote-help.json")


def _remote_help_session_path(args) -> str:
    return getattr(args, "session_file", None) or REMOTE_HELP_SESSION_PATH


def _load_remote_help_session(args) -> dict:
    path = _remote_help_session_path(args)
    try:
        with open(path, encoding="utf-8") as handle:
            session = json.load(handle)
    except (OSError, json.JSONDecodeError):
        raise ControllerError(
            "Remote Help session nahi hai. Pehle remote-help-join "
            "chalayein (host se code le kar).")
    for key in ("relayUrl", "sessionId", "controllerToken",
                "hostDeviceId", "sharedSecret"):
        if not session.get(key):
            raise ControllerError(
                "Remote Help session file adhoori hai. Dobara "
                "remote-help-join karein.")
    return session


def _remote_help_state(session: dict) -> dict:
    status, body = http_json(
        "GET", f"{session['relayUrl']}/help/{session['sessionId']}",
        bearer=session["controllerToken"], timeout=15)
    if status != 200 or not isinstance(body, dict):
        raise ControllerError(
            f"Remote Help halat nahi mili (HTTP {status}): "
            f"{(body or {}).get('error', body)}")
    return body


def cmd_remote_help_join(args) -> int:
    relay = _relay_base(None, args.relay)
    name = (args.name or "Aamir").strip()[:60] or "Aamir"
    device_name = (args.device_name or "").strip()[:60]
    status, body = http_json(
        "POST", f"{relay}/help/join",
        {"code": args.code, "controllerName": name,
         "controllerDeviceName": device_name},
        timeout=20)
    if status != 200 or not isinstance(body, dict):
        _print_json({
            "ok": False,
            "error": (body or {}).get("error") or
                     {"code": "help_join_failed",
                      "message": f"HTTP {status}"},
            "message": "Join nahi hua. Code host se dobara check "
                       "karein (code 10 minute valid, ek dafa ka hai).",
        })
        return EXIT_USAGE
    session_id = body["sessionId"]
    secret = os.urandom(32)
    payload = crypto.make_remote_help_payload(
        args.code, name, device_name, session_id, secret)
    status, payload_body = http_json(
        "POST", f"{relay}/help/{session_id}/payload",
        {"payload": payload}, bearer=body["controllerToken"],
        timeout=20)
    if status != 200:
        _print_json({
            "ok": False,
            "error": (payload_body or {}).get("error") or
                     {"code": "help_payload_failed",
                      "message": f"HTTP {status}"},
            "message": "Host laptop tak payload nahi gaya. Host ko "
                       "app khula rakhne ko kahein; naya code le kar "
                       "dobara join karein.",
        })
        return EXIT_USAGE
    session = {
        "relayUrl": relay,
        "sessionId": session_id,
        "controllerToken": body["controllerToken"],
        "hostDeviceId": body["hostDeviceId"],
        "hostName": body.get("hostName") or "",
        "controllerName": name,
        "sharedSecret": crypto.b64e(secret),
        "fingerprint": crypto.remote_help_fingerprint(
            secret, session_id),
    }
    save_config(_remote_help_session_path(args), session)
    # Host ki ijazat ka intezar: consent screen host ke laptop par
    # hai, yahan se koi zor nahi chal sakta.
    deadline = time.monotonic() + max(0, args.wait)
    state = body.get("state") or "consent_pending"
    while state == "consent_pending" and time.monotonic() < deadline:
        time.sleep(1.0)
        state = _remote_help_state(session).get("state") or state
    _print_json({
        "ok": state == "active",
        "state": state,
        "sessionId": session_id,
        "hostName": session["hostName"],
        "fingerprint": session["fingerprint"],
        "message": (
            "Host ne ijazat de di hai. Ab remote-help-send se kaam "
            "karein; host ke laptop par banner nazar aa raha hoga."
            if state == "active" else
            "Host ne abhi ijazat nahi di (halat: " + state + "). "
            "Host ko apni screen par 'Ijazat do' dabane ko kahein; "
            "tasdeeqi nishan dono taraf mila lein: " +
            session["fingerprint"]),
    })
    return EXIT_OK if state == "active" else EXIT_USAGE


def cmd_remote_help_status(args) -> int:
    session = _load_remote_help_session(args)
    state = _remote_help_state(session)
    _print_json({"ok": True, "fingerprint": session.get("fingerprint"),
                 **state})
    return EXIT_OK


def cmd_remote_help_end(args) -> int:
    session = _load_remote_help_session(args)
    status, body = http_json(
        "POST",
        f"{session['relayUrl']}/help/{session['sessionId']}/end",
        {"reason": args.reason or "controller_end"},
        bearer=session["controllerToken"], timeout=15)
    if status != 200:
        raise ControllerError(
            f"Session band nahi hua (HTTP {status}): {body}")
    _print_json({"ok": True, **body,
                 "message": "Remote Help session band kar diya gaya. "
                            "Host ke laptop par banner bhi band ho "
                            "jayega."})
    return EXIT_OK


def cmd_remote_help_send(args) -> int:
    session = _load_remote_help_session(args)
    params = _parse_params(args.params)
    params["helpSessionId"] = session["sessionId"]
    refused = _policy_gate(args.task, args.type, params,
                           origin="remote-help")
    if refused is not None:
        return refused
    state = _remote_help_state(session)
    if state.get("state") != "active":
        _print_json({
            "ok": False,
            "error": {"code": "remote_help_not_active",
                      "message": "Session active nahi hai (halat: " +
                                 str(state.get("state")) + ")."},
            "message": "Host ki ijazat ke baghair command nahi bheja "
                       "gaya. Host ko consent screen par 'Ijazat do' "
                       "dabane ko kahein, ya naya code le kar dobara "
                       "join karein.",
        })
        return EXIT_USAGE
    secret = crypto.b64d(session["sharedSecret"])
    command_id = str(uuid.uuid4())
    command = {
        "id": command_id, "type": args.type, "params": params,
        # Sensitive/admin par asal ijazat host apne laptop par dega;
        # yah flag wahan kafi nahi hai.
        "approved": bool(getattr(args, "approved", False)),
        "origin": "remote-help",
        "timeoutMs": int(getattr(args, "timeout", 60) or 60) * 1000,
    }
    envelope = crypto.build_envelope(
        "command", session["hostDeviceId"], secret, command,
        env_id=command_id, origin="remote-help")
    relay = session["relayUrl"]
    session_id = session["sessionId"]
    status, body = http_json(
        "POST", f"{relay}/help/{session_id}/commands",
        {"envelope": envelope}, bearer=session["controllerToken"],
        timeout=35)
    result_envelope = None
    if status == 200 and isinstance(body, dict):
        result_envelope = body.get("envelope")
    elif status == 202:
        deadline = time.monotonic() + max(
            10, int(getattr(args, "timeout", 60) or 60) + 30)
        while time.monotonic() < deadline and result_envelope is None:
            time.sleep(0.5)
            r_status, r_body = http_json(
                "GET",
                f"{relay}/help/{session_id}/results/{command_id}",
                bearer=session["controllerToken"], timeout=35)
            if r_status == 200 and isinstance(r_body, dict) \
                    and r_body.get("status") == "done":
                result_envelope = r_body.get("envelope")
            elif r_status == 404:
                break
    if result_envelope is None:
        _print_json({
            "ok": False,
            "error": (body or {}).get("error") or
                     {"code": "help_result_timeout",
                      "message": f"HTTP {status}"},
            "message": "Command ka jawab nahi aya. Host ne session "
                       "band kar diya ho sakta hai ya laptop offline "
                       "hai; remote-help-status se halat dekhein. "
                       "Badalne wala kaam andha dobara na bhejein.",
        })
        return EXIT_USAGE
    result = crypto.verify_and_decrypt_envelope(
        result_envelope, secret, expected_kind="result")
    return _emit_result(args, result, args.type)


def _add_work_options(parser: argparse.ArgumentParser) -> None:
    parser.add_argument(
        "--work-name", default=None,
        help="poore task ka naam status patti ke liye "
             "(har command par wahi naam = wahi task jaari)")
    parser.add_argument(
        "--work-step", default=None,
        help="abhi ka step status patti ke liye")
    parser.add_argument(
        "--work-final", action="store_true",
        help="yah task ki aakhri command hai: mukammal "
             "report dikha kar patti chhup jayegi")


def _add_send_options(parser: argparse.ArgumentParser) -> None:
    parser.add_argument("--type", required=True, help="command type, e.g. mouse.click")
    parser.add_argument("--params", default=None, help="command params as a JSON object")
    parser.add_argument("--approved", action="store_true",
                        help="user approved this sensitive action in chat")
    parser.add_argument("--origin", choices=("chat", "voice"), default="chat",
                        help="chat or voice; both need the Gmail login in "
                             "the PC app (voice = normal work only)")
    parser.add_argument("--task", default=None,
                        help="user's task description, for the policy pre-check")
    _add_work_options(parser)
    parser.add_argument("--save-screenshot", default=None, metavar="PATH",
                        help="write screenshot image (JPEG by default) here; printed JSON gets the path")
    parser.add_argument("--save-evidence", default=None, metavar="PATH",
                        help="write evidence export here; printed JSON gets the path")
    parser.add_argument("--timeout", type=float, default=60.0,
                        help="overall wait timeout in seconds (default 60)")
    parser.add_argument("--poll-interval", type=float, default=1.0)
    parser.add_argument("--config", default=None, help="config path override")


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="pc_agent.py",
        description="PC Agent controller (see controller/README.md). "
                    "Token comes only from env PC_AGENT_CONTROLLER_TOKEN.")
    sub = parser.add_subparsers(dest="command", required=True)

    p = sub.add_parser("pair", help="pair via relay; prints code for the user")
    p.add_argument("--relay", required=True, help="relay base URL, e.g. https://…workers.dev")
    p.add_argument("--controller-name", default="Muse")
    p.add_argument("--timeout", type=float, default=360.0,
                   help="seconds to wait for claim+hello (default 360)")
    p.add_argument("--poll-interval", type=float, default=2.0)
    p.add_argument("--config", default=None)
    p.set_defaults(func=cmd_pair)

    p = sub.add_parser("pair-direct", help="pair over loopback HTTP")
    p.add_argument("--code", required=True, help="code shown in the agent app, XXXX-XXXX")
    p.add_argument("--host", default=DEFAULT_DIRECT_HOST)
    p.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
    p.add_argument("--controller-name", default="Muse")
    p.add_argument("--timeout", type=float, default=30.0)
    p.add_argument("--config", default=None)
    p.set_defaults(func=cmd_pair_direct)

    p = sub.add_parser("send", help="send a command via the relay")
    _add_send_options(p)
    p.add_argument("--relay", default=None, help="relay URL override")
    p.set_defaults(func=lambda a: cmd_send(a, direct=None))

    p = sub.add_parser(
        "gui-batch",
        help="gui.batch: kai GUI actions ek command mein "
             "(click/type/hotkey/wait/screenshot), ek reply")
    p.add_argument("--actions", required=True,
                   help='JSON array, masalan '
                        '[{"action":"click","x":100,"y":200},'
                        '{"action":"wait","ms":500},'
                        '{"action":"screenshot","fast":true}]')
    p.add_argument("--approved", action="store_true")
    p.add_argument("--origin", choices=("chat", "voice"),
                   default="chat")
    p.add_argument("--task", default=None,
                   help="user's task description, policy pre-check")
    _add_work_options(p)
    p.add_argument("--save-screenshot", default=None, metavar="PATH",
                   help="batch ke aakhri screenshot ko yahan save karo")
    p.add_argument("--save-evidence", default=None, metavar="PATH")
    p.add_argument("--timeout", type=float, default=60.0)
    p.add_argument("--poll-interval", type=float, default=1.0)
    p.add_argument("--config", default=None)
    p.add_argument("--relay", default=None, help="relay URL override")
    p.add_argument("--direct", action="store_true",
                   help="use loopback HTTP")
    p.add_argument("--host", default=DEFAULT_DIRECT_HOST)
    p.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
    p.set_defaults(func=cmd_gui_batch)


    # v0.11.0 element-first: naam se kaam, andaza mana.
    def _add_ui_options(parser, query=True):
        parser.add_argument("--direct", action="store_true",
                            help="use loopback HTTP")
        parser.add_argument("--host", default=DEFAULT_DIRECT_HOST)
        parser.add_argument("--port", type=int,
                            default=DEFAULT_DIRECT_PORT)
        parser.add_argument("--relay", default=None)
        parser.add_argument("--task", default=None,
                            help="Aamir ka kaam, policy pre-check")
        parser.add_argument("--approved", action="store_true")
        parser.add_argument("--origin",
                            choices=("chat", "voice"),
                            default="chat")
        _add_work_options(parser)
        parser.add_argument("--save-screenshot", default=None,
                            metavar="PATH")
        parser.add_argument("--save-evidence", default=None,
                            metavar="PATH")
        parser.add_argument("--timeout", type=float, default=60.0)
        parser.add_argument("--poll-interval", type=float,
                            default=1.0)
        parser.add_argument("--config", default=None)
        if query:
            parser.add_argument("--name", default=None,
                                help="element ka naam (exact)")
            parser.add_argument("--name-contains", default=None,
                                help="naam mein yah hissa ho")
            parser.add_argument("--automation-id", default=None)
            parser.add_argument("--role", default=None,
                                help="Button/Edit/TabItem waghera")
            parser.add_argument("--class-name", default=None)
            parser.add_argument("--index", type=int, default=0,
                                help="ek jaisay kai hon to konsa")

    p = sub.add_parser(
        "ui-digest",
        help="ui.digest: screen ke elements ki list naam/role/"
             "jagah ke saath, tasveer ke baghair — click se "
             "pehle dekho, andaza kabhi nahi")
    _add_ui_options(p, query=False)
    p.add_argument("--max-elements", type=int, default=200)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.digest", {"maxElements": a.max_elements}))

    p = sub.add_parser(
        "ui-find",
        help="ui.find: naam/role/id se element dhoondo, asal "
             "jagah saboot ke saath wapas")
    _add_ui_options(p)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.find", ui_query_params(a)))

    p = sub.add_parser(
        "ui-click",
        help="ui.click: naam se button dabao (Invoke pattern "
             "pehle, coordinate aakhri fallback)")
    _add_ui_options(p)
    p.add_argument("--button", choices=("left", "right", "middle"),
                   default="left")
    p.add_argument("--count", type=int, default=1)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.click", dict(ui_query_params(a),
                            button=a.button, count=a.count)))

    p = sub.add_parser(
        "ui-type",
        help="ui.type: naam walay textbox mein likho, readback "
             "exact saboot; password field mein kabhi nahi")
    _add_ui_options(p)
    p.add_argument("--text", required=True)
    p.add_argument("--clear", action="store_true",
                   help="pehle field saaf karo")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.type", dict(ui_query_params(a), text=a.text,
                           clear=a.clear)))

    p = sub.add_parser(
        "ui-select",
        help="ui.select: naam se item/tab select karo")
    _add_ui_options(p)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.select", ui_query_params(a)))

    p = sub.add_parser(
        "ui-toggle",
        help="ui.toggle: naam se switch/checkbox on-off karo")
    _add_ui_options(p)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.toggle", ui_query_params(a)))

    p = sub.add_parser(
        "ui-wait",
        help="ui.wait: element/text anay (ya gayab honay) ka "
             "PC par hi intezar, ek roundtrip")
    _add_ui_options(p)
    p.add_argument("--text", default=None)
    p.add_argument("--window-title", default=None)
    p.add_argument("--gone", action="store_true")
    p.add_argument("--wait-ms", type=int, default=10000)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "ui.wait", dict(ui_query_params(a), text=a.text,
                           windowTitle=a.window_title,
                           gone=a.gone, timeoutMs=a.wait_ms)))

    p = sub.add_parser(
        "ui-batch",
        help="ui.batch: kai steps ek command mein PC par hi "
             "(find/click/type/waitFor/assertText/search), "
             "har step verify, ek reply, waqt naapa hua")
    _add_ui_options(p, query=False)
    p.add_argument("--steps", default=None,
                   help='JSON array, masalan '
                        '[{"action":"click","name":"Settings"},'
                        '{"action":"assertText","text":"Updates"}]')
    p.add_argument("--steps-file", default=None,
                   help="steps JSON file ka rasta")
    p.add_argument("--resume-from", type=int, default=0,
                   help="fail walay step se jaari (mukammal "
                        "steps dobara nahi)")
    p.set_defaults(func=cmd_ui_batch)

    p = sub.add_parser(
        "pc-search",
        help="pc.search: foran search — apps/files/settings/"
             "processes/windows/elements parallel, pehla "
             "natija jaldi, gintee + waqt saath")
    _add_ui_options(p, query=False)
    p.add_argument("--query", required=True)
    p.add_argument("--kinds", default=None,
                   help="comma list: app,file,setting,process,"
                        "window,element")
    p.add_argument("--max-results", type=int, default=30)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "pc.search",
        {"query": a.query, "maxResults": a.max_results,
         **({"kinds": [k.strip() for k in a.kinds.split(",")
                       if k.strip()]} if a.kinds else {})}))

    p = sub.add_parser(
        "plan",
        help="agent.plan: Roman Urdu/English hukum se chhota "
             "plan, pehla step saboot wala, action nahi")
    _add_ui_options(p, query=False)
    p.add_argument("--instruction", required=True)
    p.set_defaults(func=lambda a: cmd_typed(
        a, "agent.plan", {"instruction": a.instruction}))

    p = sub.add_parser(
        "gpu-status",
        help="gpu.status: asal GPU naam/VRAM/driver, CPU/GPU/"
             "Auto pasand, faisla, CapCut preference halat")
    _add_ui_options(p, query=False)
    p.set_defaults(func=lambda a: cmd_typed(a, "gpu.status", {}))

    p = sub.add_parser("direct", help="send a command over loopback HTTP")
    p.add_argument("--host", default=DEFAULT_DIRECT_HOST)
    p.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
    _add_send_options(p)
    p.set_defaults(func=lambda a: cmd_send(a, direct=(a.host, a.port)))

    p = sub.add_parser("devices", help="list devices known to the relay")
    p.add_argument("--relay", default=None)
    p.add_argument("--timeout", type=float, default=30.0)
    p.add_argument("--config", default=None)
    p.set_defaults(func=cmd_devices)

    p = sub.add_parser("status", help="status.ping the paired device")
    p.add_argument("--direct", action="store_true", help="use loopback HTTP")
    p.add_argument("--host", default=DEFAULT_DIRECT_HOST)
    p.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
    p.add_argument("--relay", default=None)
    p.add_argument("--task", default=None)
    p.add_argument("--origin", choices=("chat", "voice"), default="chat")
    p.add_argument("--save-screenshot", default=None)
    p.add_argument("--approved", action="store_true")
    p.add_argument("--timeout", type=float, default=60.0)
    p.add_argument("--poll-interval", type=float, default=1.0)
    p.add_argument("--config", default=None)
    p.set_defaults(func=cmd_status)

    # Security monitoring / incident response (defensive only).
    def _add_security_options(parser):
        parser.add_argument("--direct", action="store_true", help="use loopback HTTP")
        parser.add_argument("--host", default=DEFAULT_DIRECT_HOST)
        parser.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
        parser.add_argument("--relay", default=None)
        parser.add_argument("--task", default=None,
                            help="user's task description, for the policy pre-check")
        parser.add_argument("--approved", action="store_true",
                            help="user approved this sensitive action in chat")
        parser.add_argument("--origin", choices=("chat", "voice"), default="chat")
        parser.add_argument("--timeout", type=float, default=60.0)
        parser.add_argument("--poll-interval", type=float, default=1.0)
        parser.add_argument("--config", default=None)
        parser.add_argument("--save-screenshot", default=None)
        parser.add_argument("--save-evidence", default=None, metavar="PATH")

    p = sub.add_parser("security-status",
                       help="security.status: Defender/firewall/monitoring state")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_security(a, "security.status", {}))

    p = sub.add_parser("security-events",
                       help="security.events: recent security events")
    _add_security_options(p)
    p.add_argument("--limit", type=int, default=50)
    p.set_defaults(func=lambda a: cmd_security(
        a, "security.events", {"limit": max(1, min(a.limit, 1000))}))

    p = sub.add_parser("evidence",
                       help="security.evidenceExport: export evidence for reporting")
    _add_security_options(p)
    p.add_argument("--save", dest="save_evidence", default=None, metavar="PATH",
                   help="write evidence archive/JSON here; printed JSON gets the path")
    p.set_defaults(func=lambda a: cmd_security(a, "security.evidenceExport", {}))

    p = sub.add_parser("security-ip-lookup",
                       help="security.ipLookup: approximate IP location/ISP")
    _add_security_options(p)
    p.add_argument("--ip", required=True)
    p.set_defaults(func=lambda a: cmd_security(
        a, "security.ipLookup", {"ip": _validate_ip(a.ip)}))

    p = sub.add_parser("security-block-ip",
                       help="security.blockIp: block an IP locally in the firewall")
    _add_security_options(p)
    p.add_argument("--ip", required=True)
    p.set_defaults(func=lambda a: cmd_security(
        a, "security.blockIp", {"ip": _validate_ip(a.ip)}))

    def _add_login_options(parser):
        parser.add_argument("--direct", action="store_true", help="use loopback HTTP")
        parser.add_argument("--host", default=DEFAULT_DIRECT_HOST)
        parser.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
        parser.add_argument("--relay", default=None)
        parser.add_argument("--timeout", type=float, default=30.0)
        parser.add_argument("--config", default=None)

    # Health: solve problems; 3-alert shutdown only extreme danger. Voice status only;
    # alert-ack (cancel/confirm shutdown) is chat + app login.
    p = sub.add_parser("health-status",
                       help="health.status: PC health, pending alerts/countdown")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "health.status", {}))

    p = sub.add_parser("alert-ack",
                       help="health.alertAck: jawab dein — watching "
                            "(Mein dekh raha hoon), dont-shutdown "
                            "(Band mat karo), shutdown-now (Abhi band karo)")
    _add_security_options(p)
    p.add_argument("--response", required=True,
                   choices=("watching", "dont-shutdown", "shutdown-now"))
    p.set_defaults(func=lambda a: cmd_typed(
        a, "health.alertAck",
        {"response": a.response.replace("-", "_")}))

    p = sub.add_parser("health-repair-approve",
                       help="health.repairApprove: destructive repair ki "
                            "approval (fresh login + --approved lazmi)")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "health.repairApprove", {}))

    # Care guardian ("har cheez ka khyal"): halat/check/report/backup.
    # Backup SET karna (care.backupConfigure) LOCAL-ONLY hai — folder aur
    # jagah user khud PC par app ke Khyal page mein chunta hai; controller
    # se yah command kabhi nahi bheja jata (koi subcommand hi nahi hai,
    # generic send bhi policy local_only se refuse hota hai).
    p = sub.add_parser(
        "care-status",
        help="care.status: khyal dashboard ki halat (score + tiles); "
             "login ke baghair bhi chalti hai, STOP par bhi halat dikhti "
             "hai. Note: backup set karna (care.backupConfigure) "
             "LOCAL-ONLY hai, sirf app ke Khyal page se hota hai, "
             "controller se kabhi nahi bheja jata")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "care.status", {}))

    p = sub.add_parser(
        "care-check",
        help="care.check: abhi khyal-check karo (login lazmi; safe masla "
             "khud solve, approval wala kaam queue mein). --deep = gehra "
             "check (Windows Update/drivers/disk safai bhi)")
    _add_security_options(p)
    p.add_argument("--deep", action="store_true",
                   help="gehra check (roz wala), warna halka check")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "care.check", {"deep": a.deep}))

    p = sub.add_parser(
        "care-report",
        help="care.report: rozana subah wali 'PC ka khyal' report "
             "(login lazmi)")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "care.report", {}))

    p = sub.add_parser(
        "care-folders",
        help="care.folderReport: Documents/Desktop ka size report "
             "(sirf report, copy shuru nahi hoti; login lazmi)")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "care.folderReport", {}))

    p = sub.add_parser(
        "care-backup-run",
        help="care.backupRun: set shuda backup abhi chalao (SENSITIVE: "
             "fresh login + --approved lazmi, voice par mana hai). "
             "Backup set karna sirf app ke Khyal page se hota hai "
             "(care.backupConfigure LOCAL-ONLY, controller se kabhi "
             "nahi). Bari backup ho to --timeout barha lein")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "care.backupRun", {}))

    # Permission center (Ijazat): halat dekhna remote ho sakta hai,
    # badalna sirf app ke Ijazat page se (permission.set LOCAL-ONLY,
    # controller se kabhi nahi bheja jata).
    p = sub.add_parser(
        "permissions",
        help="permission.status: kaun si ijazat ON/OFF hai (login ke "
             "baghair bhi chalti hai). Ijazat badalna sirf PC par app "
             "ke Ijazat page se hota hai, controller/chat se nahi")
    _add_security_options(p)
    p.set_defaults(func=lambda a: cmd_typed(a, "permission.status", {}))

    p = sub.add_parser("login-status",
                       help="show app login state (loggedIn/fresh/masked "
                            "email/expiry); login itself is in the PC app "
                            "only, password never in chat")
    _add_login_options(p)
    p.set_defaults(func=cmd_login_status)


    # Task checkpoints / resume, workspaces, connectors, video pipeline.
    def _add_typed_options(parser):
        parser.add_argument("--direct", action="store_true", help="use loopback HTTP")
        parser.add_argument("--host", default=DEFAULT_DIRECT_HOST)
        parser.add_argument("--port", type=int, default=DEFAULT_DIRECT_PORT)
        parser.add_argument("--relay", default=None)
        parser.add_argument("--task", default=None,
                            help="user's task description, for the policy pre-check")
        parser.add_argument("--approved", action="store_true",
                            help="user approved sensitive/cost scope in chat")
        parser.add_argument("--origin", choices=("chat", "voice"), default="chat")
        parser.add_argument("--timeout", type=float, default=60.0)
        parser.add_argument("--poll-interval", type=float, default=1.0)
        parser.add_argument("--config", default=None)
        parser.add_argument("--save-screenshot", default=None)
        parser.add_argument("--save-evidence", default=None)

    p = sub.add_parser("task-create", help="task.create: start a checkpointed task")
    _add_typed_options(p)
    p.add_argument("--title", required=True)
    p.add_argument("--goal", default=None)
    p.add_argument("--workspace-id", default=None)
    p.add_argument("--steps-json", default=None,
                   help='JSON array of step titles or objects')
    p.add_argument("--paths-json", default=None,
                   help='JSON array of {"kind":"source|output","path":...}')
    p.add_argument("--approved-cost-credits", type=float, default=0.0)
    p.add_argument("--scope-note", default=None)
    p.set_defaults(func=lambda a: cmd_typed(a, "task.create", {
        "title": a.title, "goalSummary": a.goal or "",
        "workspaceId": a.workspace_id,
        "steps": _json_arg(a.steps_json, "--steps-json") or [],
        "paths": _json_arg(a.paths_json, "--paths-json") or [],
        "approvedCostCredits": a.approved_cost_credits,
        "scopeNote": a.scope_note or ""}))

    p = sub.add_parser("task-checkpoint",
                       help="task.checkpoint: record step progress")
    _add_typed_options(p)
    p.add_argument("--task-id", required=True)
    p.add_argument("--step-index", type=int, default=None)
    p.add_argument("--step-action", choices=("begin", "complete", "fail",
                                             "uncertain"), default=None)
    p.add_argument("--detail", default=None)
    p.add_argument("--pending-approval", default=None)
    p.add_argument("--state-summary", default=None)
    p.add_argument("--source", default=None)
    p.add_argument("--cost-credits", type=float, default=None)
    p.add_argument("--output-path", default=None)
    p.add_argument("--policy-checklist-json", default=None)
    p.add_argument("--note", default=None)
    p.add_argument("--gate-approved", action="store_true",
                   help="approval gate (title-ok/script-ok/paid/"
                        "destination) approve karke step complete; "
                        "voice par agent refuse karta hai")
    p.set_defaults(func=lambda a: cmd_typed(a, "task.checkpoint", {
        k: v for k, v in {
            "taskId": a.task_id, "stepIndex": a.step_index,
            "stepAction": a.step_action, "detail": a.detail,
            "pendingApproval": a.pending_approval,
            "stateSummary": a.state_summary, "source": a.source,
            "costCredits": a.cost_credits, "outputPath": a.output_path,
            "policyChecklist": _json_arg(a.policy_checklist_json,
                                         "--policy-checklist-json"),
            "note": a.note,
            "gateApproved": True if a.gate_approved else None,
            }.items() if v is not None}))

    p = sub.add_parser("task-list", help="task.list: list checkpoints")
    _add_typed_options(p)
    p.add_argument("--workspace-id", default=None)
    p.add_argument("--status", default=None)
    p.set_defaults(func=lambda a: cmd_typed(a, "task.list", {
        k: v for k, v in {"workspaceId": a.workspace_id,
                          "status": a.status}.items() if v is not None}))

    p = sub.add_parser("task-resume",
                       help="task.resume: resume after FRESH login (crash/"
                            "restart/decision pause); never repeats done steps")
    _add_typed_options(p)
    p.add_argument("--task-id", required=True)
    p.set_defaults(func=lambda a: cmd_typed(a, "task.resume",
                                            {"taskId": a.task_id}))

    p = sub.add_parser("task-complete", help="task.complete: finish + report")
    _add_typed_options(p)
    p.add_argument("--task-id", required=True)
    p.add_argument("--report", default=None,
                   help="completion report (queued if user away)")
    p.set_defaults(func=lambda a: cmd_typed(a, "task.complete", {
        "taskId": a.task_id, "completionReport": a.report or ""}))

    p = sub.add_parser("task-pause", help="task.pause: pause at current step")
    _add_typed_options(p)
    p.add_argument("--task-id", required=True)
    p.add_argument("--reason", default=None)
    p.set_defaults(func=lambda a: cmd_typed(a, "task.pause", {
        "taskId": a.task_id, "reason": a.reason or "user_pause"}))

    p = sub.add_parser("task-cancel", help="task.cancel (app login lazmi)")
    _add_typed_options(p)
    p.add_argument("--task-id", required=True)
    p.set_defaults(func=lambda a: cmd_typed(a, "task.cancel",
                                            {"taskId": a.task_id}))

    p = sub.add_parser("workspace-create", help="workspace.create")
    _add_typed_options(p)
    p.add_argument("--name", required=True)
    p.add_argument("--context", default=None)
    p.set_defaults(func=lambda a: cmd_typed(a, "workspace.create", {
        "name": a.name, "contextSummary": a.context or ""}))

    p = sub.add_parser("workspace-list", help="workspace.list")
    _add_typed_options(p)
    p.add_argument("--include-archived", action="store_true")
    p.set_defaults(func=lambda a: cmd_typed(a, "workspace.list", {
        "includeArchived": a.include_archived}))

    p = sub.add_parser("workspace-switch", help="workspace.switch")
    _add_typed_options(p)
    p.add_argument("--workspace-id", required=True)
    p.set_defaults(func=lambda a: cmd_typed(a, "workspace.switch",
                                            {"workspaceId": a.workspace_id}))

    p = sub.add_parser("workspace-archive", help="workspace.archive")
    _add_typed_options(p)
    p.add_argument("--workspace-id", required=True)
    p.add_argument("--unarchive", action="store_true")
    p.set_defaults(func=lambda a: cmd_typed(a, "workspace.archive", {
        "workspaceId": a.workspace_id, "archived": not a.unarchive}))

    p = sub.add_parser("connector-add",
                       help="connector.register (never password/API key)")
    _add_typed_options(p)
    p.add_argument("--label", required=True)
    p.add_argument("--platform", required=True,
                   help="claude|chatgpt|canva|gemini|google-drive|ideogram|"
                        "leonardo|pexels|pixabay|suno|udio|elevenlabs|"
                        "capcut|youtube|facebook|"
                        "clip-generator|website|api")
    p.add_argument("--account-label", default=None,
                   help="account label; stored masked only")
    p.add_argument("--login-route", required=True,
                   help="browser-profile|api-key-secure-entry|oauth|desktop-app")
    p.add_argument("--allowed-tasks-json", default=None)
    p.add_argument("--credit-notes", default=None)
    p.add_argument("--policy-flags-json", default=None)
    p.add_argument("--policy-attestation", action="store_true",
                   help="legitimately-owned account within platform policy")
    p.add_argument("--workspace-id", default=None,
                   help="also allow this connector in that workspace")
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.set_defaults(func=lambda a: cmd_typed(a, "connector.register", {
        "label": a.label, "platform": a.platform,
        "accountLabel": a.account_label or "",
        "loginRoute": a.login_route,
        "allowedTasks": _json_arg(a.allowed_tasks_json,
                                  "--allowed-tasks-json") or [],
        "creditCostNotes": a.credit_notes or "",
        "policyFlags": _json_arg(a.policy_flags_json,
                                 "--policy-flags-json") or [],
        "policyAttestation": a.policy_attestation,
        "channel": a.channel,
        "workspaceId": a.workspace_id}))

    p = sub.add_parser("connector-list", help="connector.list")
    _add_typed_options(p)
    p.add_argument("--platform", default=None)
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.set_defaults(func=lambda a: cmd_typed(a, "connector.list", {
        k: v for k, v in {"platform": a.platform,
                          "channel": a.channel}.items()
        if v is not None}))

    p = sub.add_parser("channel-list",
                       help="channel.list: sab channels + chuna hua "
                            "channel (add/edit/delete sirf app se)")
    _add_typed_options(p)
    p.add_argument("--search", default=None,
                   help="channel naam ka hissa (search filter)")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "channel.list",
        {k: v for k, v in {"search": a.search}.items()
         if v is not None}))

    p = sub.add_parser("channel-calendar",
                       help="channel.calendar: kis channel ki kis "
                            "tarikh ko konsi video upload, kitni "
                            "tayyar/baqi + production din plan")
    _add_typed_options(p)
    p.add_argument("--from", dest="from_date", default=None,
                   help="upload tarikh se (2027-01-10)")
    p.add_argument("--to", dest="to_date", default=None,
                   help="upload tarikh tak (2027-01-10)")
    p.add_argument("--production-date", default=None,
                   help="production din (upload se 10 din pehle)")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "channel.calendar",
        {k: v for k, v in {"from": a.from_date,
                            "to": a.to_date,
                            "productionDate":
                                a.production_date}.items()
         if v is not None}))

    p = sub.add_parser("connector-use",
                       help="connector.use: gate/record use; credits need "
                            "--approved (or approved task budget)")
    _add_typed_options(p)
    p.add_argument("--connector-id", required=True)
    p.add_argument("--workspace-id", default=None)
    p.add_argument("--task-id", default=None)
    p.add_argument("--step-index", type=int, default=None)
    p.add_argument("--task-kind", default=None)
    p.add_argument("--estimated-credits", type=float, default=0.0)
    p.add_argument("--purpose", default=None)
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.set_defaults(func=lambda a: cmd_typed(a, "connector.use", {
        k: v for k, v in {
            "connectorId": a.connector_id, "workspaceId": a.workspace_id,
            "taskId": a.task_id, "stepIndex": a.step_index,
            "taskKind": a.task_kind or "",
            "estimatedCredits": a.estimated_credits,
            "purpose": a.purpose or "",
            "channel": a.channel}.items() if v is not None}))

    p = sub.add_parser("connector-catalog",
                       help="connector.catalog: is channel ke "
                            "connectors + halat")
    _add_typed_options(p)
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "connector.catalog",
        {k: v for k, v in {"channel": a.channel}.items()
          if v is not None}))

    p = sub.add_parser("connector-choose",
                       help="connector.choose: maqsad ke liye connector "
                            "(script=claude, thumbnail=chatgpt, "
                            "voice=elevenlabs, music=suno/udio, "
                            "stock=pexels/pixabay, upload=youtube)")
    _add_typed_options(p)
    p.add_argument("--purpose", required=True,
                   help="script|title|description|thumbnail|design|"
                        "voice|music|stock|edit|upload|storage|research")
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.add_argument("--task-id", default=None,
                   help="pipeline task id (usi task ka channel lazmi)")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "connector.choose",
        {k: v for k, v in {"purpose": a.purpose,
                            "channel": a.channel,
                            "taskId": a.task_id}.items()
          if v is not None}))

    p = sub.add_parser("connector-test",
                       help="connector.test: connect halat check")
    _add_typed_options(p)
    p.add_argument("--platform", required=True)
    p.add_argument("--channel", default=None, help="channel ka naam/id (lazmi: kaam sirf isi channel ke connectors se; na dein to app mein chuna channel)")
    p.set_defaults(func=lambda a: cmd_typed(
        a, "connector.test",
        {k: v for k, v in {"platform": a.platform,
                            "channel": a.channel}.items()
          if v is not None}))

    p = sub.add_parser("voice-plan",
                       help="voice.directPlan: AnyVoiceLab direct "
                            "page plan is channel ke liye (script "
                            "50,000 ke hisso mein, voice.mp3 "
                            "jagah, CapCut tartib)")
    _add_typed_options(p)
    p.add_argument("--channel", default=None,
                   help="channel ka naam/id LAZMI")
    p.add_argument("--script", default=None,
                   help="script text (characters/hisse ginne ke liye)")
    p.add_argument("--script-file", default=None,
                   help="script file ka rasta (PC par nahi, yahin se parha jayega)")
    p.add_argument("--upload-date", default=None,
                   help="upload tarikh 2027-01-10")
    p.add_argument("--include-chunks", action="store_true",
                   help="script ke hisse bhi wapas lo (clipboard paste ke liye)")
    def _voice_plan(a):
        script = a.script
        if script is None and a.script_file:
            with open(a.script_file, encoding="utf-8") as fh:
                script = fh.read()
        return cmd_typed(a, "voice.directPlan", {
            k: v for k, v in {"channel": a.channel,
                              "script": script,
                              "uploadDate": a.upload_date,
                              "includeChunks": a.include_chunks or None,
                              }.items() if v is not None})
    p.set_defaults(func=_voice_plan)

    p = sub.add_parser("voice-save",
                       help="voice.save: download ki hui voice "
                            "channel/tarikh folder mein voice.mp3 "
                            "save + verify")
    _add_typed_options(p)
    p.add_argument("--channel", default=None,
                   help="channel ka naam/id LAZMI")
    p.add_argument("--source-path", required=True,
                   help="download ki hui voice file (PC par)")
    p.add_argument("--destination-root", required=True,
                   help="save ki bunyadi jagah (PC par); andar "
                        "Channel/tarikh/voice.mp3 banega")
    p.add_argument("--upload-date", default=None,
                   help="upload tarikh 2027-01-10")
    p.add_argument("--overwrite", action="store_true",
                   help="purani voice.mp3 badalne ki tasdeeq")
    p.set_defaults(func=lambda a: cmd_typed(a, "voice.save", {
        k: v for k, v in {"channel": a.channel,
                          "sourcePath": a.source_path,
                          "destinationRoot": a.destination_root,
                          "uploadDate": a.upload_date,
                          "overwrite": a.overwrite or None,
                          }.items() if v is not None}))

    p = sub.add_parser("pipeline-create",
                       help="pipeline.create: checkpointed video pipeline")
    _add_typed_options(p)
    p.add_argument("--workspace-id", default=None)
    p.add_argument("--channel", default=None,
                   help="channel ka naam/id LAZMI: pipeline sirf "
                        "isi channel ke connectors se; Drive/PC "
                        "save isi channel naam ke folder mein")
    p.add_argument("--title", default=None)
    p.add_argument("--material-source", default=None,
                   help="where material comes from (user states this)")
    p.add_argument("--competitor-or-niche", default=None)
    p.add_argument("--clip-source", default=None,
                   help="claude or the chosen clip generator")
    p.add_argument("--approved-cost-credits", type=float, default=0.0)
    p.add_argument("--upload-date", default=None,
                   help="upload tarikh 2027-01-10 (na dein to "
                        "channel ki agli khali tarikh auto; "
                        "pehli upload aaj se 15 din baad, "
                        "production 10 din pehle)")
    p.add_argument("--confirm-channel", action="store_true",
                   help="tasdeeq: kaam isi channel par hai chahe "
                        "app mein doosra channel chuna ho "
                        "(warning ke baad)")
    p.add_argument("--save-destination", default=None,
                   choices=("muse", "google-drive", "pc-folder",
                            "youtube", "facebook"),
                   help="video kahan jaye (Aamir select kare); "
                        "na dein to destination gate par poochha jayega")
    p.set_defaults(func=lambda a: cmd_typed(a, "pipeline.create", {
        k: v for k, v in {
            "workspaceId": a.workspace_id,
            "channel": a.channel,
            "title": a.title or "Video pipeline",
            "materialSource": a.material_source or "",
            "competitorOrNiche": a.competitor_or_niche or "",
            "clipSource": a.clip_source or "",
            "saveDestination": a.save_destination,
            "confirmChannel": True if a.confirm_channel else None,
            "uploadDate": a.upload_date,
            "approvedCostCredits": a.approved_cost_credits,
        }.items() if v is not None}))

    # Muse-like shell: chats/memory/goals/schedules/proactive/approvals.
    def _shell(name, help_text, command_type, params_fn, extra=None):
        parser = sub.add_parser(name, help=help_text)
        _add_typed_options(parser)
        if extra:
            extra(parser)
        parser.set_defaults(
            func=lambda a, ct=command_type, fn=params_fn:
                cmd_typed(a, ct, fn(a)))
        return parser

    _shell("shell-chats", "shell.chatList: named chats list",
           "shell.chatList", lambda a: {})
    _shell("shell-chat-create", "shell.chatCreate: nayi named chat",
           "shell.chatCreate",
           lambda a: {"name": a.name, "workspaceId": a.workspace_id or ""},
           lambda p: (p.add_argument("--name", required=True),
                      p.add_argument("--workspace-id", default=None)))
    _shell("shell-chat-history", "shell.chatHistory: ek chat ki history",
           "shell.chatHistory", lambda a: {"chatId": a.chat_id},
           lambda p: p.add_argument("--chat-id", required=True))
    _shell("shell-memory", "shell.memoryList: user rules/preferences",
           "shell.memoryList", lambda a: {})
    _shell("shell-goals", "shell.goalList: goals + progress counts",
           "shell.goalList", lambda a: {})
    _shell("shell-goal-create", "shell.goalCreate: naya goal",
           "shell.goalCreate",
           lambda a: {"title": a.title, "totalCount": a.total,
                      "nextStep": a.next_step or ""},
           lambda p: (p.add_argument("--title", required=True),
                      p.add_argument("--total", type=int, default=0),
                      p.add_argument("--next-step", default=None)))
    _shell("shell-goal-update", "shell.goalUpdate: progress update",
           "shell.goalUpdate",
           lambda a: {k: v for k, v in {
               "goalId": a.goal_id, "completedCount": a.completed,
               "totalCount": a.total, "nextStep": a.next_step,
               "blockedOn": a.blocked_on, "state": a.state}.items()
               if v is not None},
           lambda p: (p.add_argument("--goal-id", required=True),
                      p.add_argument("--completed", type=int, default=None),
                      p.add_argument("--total", type=int, default=None),
                      p.add_argument("--next-step", default=None),
                      p.add_argument("--blocked-on", default=None),
                      p.add_argument("--state", default=None)))
    _shell("shell-schedules", "shell.scheduleList: schedules list",
           "shell.scheduleList", lambda a: {})
    _shell("shell-schedule-create", "shell.scheduleCreate: naya schedule (PKT)",
           "shell.scheduleCreate",
           lambda a: {"title": a.title, "kind": a.kind,
                      "timePkt": a.time_pkt, "dayOfWeek": a.day_of_week,
                      "intervalMinutes": a.interval_minutes,
                      "commandType": a.command_type or "",
                      "approvedScope": a.approved_scope,
                      "sensitive": a.sensitive},
           lambda p: (p.add_argument("--title", required=True),
                      p.add_argument("--kind", default="once",
                                     choices=("once", "daily", "weekly",
                                              "interval")),
                      p.add_argument("--time-pkt", default="09:00"),
                      p.add_argument("--day-of-week", type=int, default=1),
                      p.add_argument("--interval-minutes", type=int,
                                     default=60),
                      p.add_argument("--command-type", default=None),
                      p.add_argument("--approved-scope",
                                     action="store_true"),
                      p.add_argument("--sensitive", action="store_true")))
    _shell("shell-schedule-cancel", "shell.scheduleCancel: schedule band",
           "shell.scheduleCancel", lambda a: {"scheduleId": a.schedule_id},
           lambda p: p.add_argument("--schedule-id", required=True))
    _shell("shell-proactive", "shell.proactiveStatus: check-in summary",
           "shell.proactiveStatus", lambda a: {})
    _shell("shell-approvals", "shell.approvalList: pending approvals",
           "shell.approvalList", lambda a: {})
    _shell("shell-approve", "shell.approvalApprove: approval approve",
           "shell.approvalApprove", lambda a: {"approvalId": a.approval_id},
           lambda p: p.add_argument("--approval-id", required=True))
    _shell("shell-deny", "shell.approvalDeny: approval deny",
           "shell.approvalDeny", lambda a: {"approvalId": a.approval_id},
           lambda p: p.add_argument("--approval-id", required=True))
    _shell("shell-progress", "shell.progress: task/goal progress + reports",
           "shell.progress", lambda a: {})

    # Remote Help: host ke code se join, host ki consent ke baad
    # full control. Password/OTP host khud likhega, admin/UAC
    # ijazat host apne laptop par dega.
    p = sub.add_parser(
        "remote-help-join",
        help="host ke code se Remote Help session join karo "
             "(control host ki ijazat ke baad milega)")
    p.add_argument("--relay", default=DEFAULT_RELAY_URL,
                   help="relay base URL (default app wala relay)")
    p.add_argument("--code", required=True,
                   help="host ne diya hua code, masalan ABCD-EFGH")
    p.add_argument("--name", default="Aamir",
                   help="consent screen par dikhne wala naam")
    p.add_argument("--device-name", default="",
                   help="consent screen par dikhne wala apna PC naam")
    p.add_argument("--wait", type=int, default=180,
                   help="host ki ijazat ka intezar (seconds)")
    p.add_argument("--session-file", default=None)
    p.set_defaults(func=cmd_remote_help_join)

    p = sub.add_parser(
        "remote-help-send",
        help="ijazat shuda Remote Help session mein command bhejo")
    p.add_argument("--type", required=True, help="command type")
    p.add_argument("--params", default=None, help="params JSON object")
    p.add_argument("--task", default=None,
                   help="kaam ki tafseel (policy check ke liye)")
    p.add_argument("--approved", action="store_true",
                   help="sensitive kaam: asal ijazat host apne "
                        "laptop par dega, yah flag wahan kafi nahi")
    p.add_argument("--timeout", type=int, default=60)
    p.add_argument("--save-screenshot", default=None)
    p.add_argument("--session-file", default=None)
    p.set_defaults(func=cmd_remote_help_send)

    p = sub.add_parser("remote-help-status",
                       help="Remote Help session ki halat dekho")
    p.add_argument("--session-file", default=None)
    p.set_defaults(func=cmd_remote_help_status)

    p = sub.add_parser("remote-help-end",
                       help="Remote Help session band karo")
    p.add_argument("--reason", default="controller_end")
    p.add_argument("--session-file", default=None)
    p.set_defaults(func=cmd_remote_help_end)

    p = sub.add_parser("security-alert",
                       help="format one security event JSON as a Roman Urdu alert")
    p.add_argument("--event", default=None, help="event JSON (or read from stdin)")
    p.add_argument("--event-file", default=None, help="file containing event JSON")
    p.set_defaults(func=cmd_security_alert)
    return parser


def main(argv: list[str] | None = None) -> int:
    argv = list(sys.argv[1:] if argv is None else argv)
    # A password/OTP must never be passed to this CLI / typed in chat.
    # There is no such option by design; refuse loudly, never ignore.
    if any(a in ("--otp", "--otp-code", "--password", "--passwd")
           or a.startswith(("--otp=", "--otp-code=", "--password=",
                            "--passwd=")) for a in argv):
        _print_json({
            "ok": False,
            "error": {"code": "password_otp_entry"},
            "message": "Password/OTP chat/command mein kabhi nahi likhna. "
                       + LOGIN_GUIDANCE_ROMAN_URDU,
        })
        return EXIT_POLICY
    # Removed email-OTP commands: clear tombstone instead of argparse noise.
    if argv and argv[0] in ("otp-request", "session-status", "session-revoke"):
        _print_json({
            "ok": False,
            "error": {"code": "otp_removed"},
            "message": "OTP system khatam ho gaya hai. " +
                       LOGIN_GUIDANCE_ROMAN_URDU +
                       " Halat dekhne ke liye: login-status",
        })
        return EXIT_POLICY
    # Accept `direct send ...` as a synonym for `direct ...`.
    if len(argv) >= 2 and argv[0] == "direct" and argv[1] == "send":
        argv = ["direct"] + argv[2:]
    parser = build_parser()
    args = parser.parse_args(argv)
    try:
        return args.func(args)
    except LoginRequiredError as exc:
        _print_json({
            "ok": False,
            "error": {"code": "login_required"},
            "login": exc.login,
            "message": "Login nahi hai, is liye kaam nahi bheja. " +
                       LOGIN_GUIDANCE_ROMAN_URDU,
            "report": stop_report(
                "login_required", "kaam shuru honay se pehle",
                "command PC tak bheja hi nahi gaya",
                done="kuch nahi hua",
                remaining="poora kaam baqi hai"),
        })
        return EXIT_POLICY
    except ControllerError as exc:
        _print_json({"ok": False, "error": {"code": "controller_error",
                                            "message": str(exc)},
                     "report": exc.report or stop_report(
                         "internal", "kaam ke darmiyan", str(exc))})
        return EXIT_USAGE
    except crypto.EnvelopeError as exc:
        _print_json({"ok": False, "error": {"code": "crypto_error",
                                            "message": str(exc)}})
        return EXIT_USAGE


if __name__ == "__main__":
    sys.exit(main())
