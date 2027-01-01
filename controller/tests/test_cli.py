"""CLI tests against a local fake agent + fake relay (same crypto as spec).

The fake agent verifies envelopes with controller/crypto.py and returns
encrypted results, including screenshot PNG bytes.  The RSA key is a
TEST ONLY key generated in rsa_test_key.py.
"""

import base64
import contextlib
import io
import json
import os
import stat
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import crypto  # noqa: E402
import pc_agent  # noqa: E402
from rsa_test_key import make_test_rsa_keypair, sign_pkcs1_sha256, spki_der  # noqa: E402

PNG_BYTES = b"\x89PNG\r\n\x1a\n" + b"fake-png-payload-for-tests"
EVIDENCE_BYTES = b"PK\x03\x04" + b"fake-evidence-zip-for-tests"
TEST_TOKEN = "test-controller-token-must-never-be-printed"
DEVICE_ID = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"
PAIR_CODE = "ABCD-EFGH"


class FakeAgent:
    """In-test agent: holds shared secret after pairing, answers commands."""

    def __init__(self):
        self.n, self.e, self.d = make_test_rsa_keypair()  # TEST ONLY key
        self.public_b64 = base64.b64encode(spki_der(self.n, self.e)).decode()
        self.shared_secret = None
        self.seen_ids = set()
        self.last_command = None
        # App login snapshot the device would report (password stays in app).
        self.login = {"loggedIn": True, "fresh": True,
                      "maskedEmail": "aa***@example.com",
                      "expiresAt": "2099-01-01T00:00:00Z",
                      "freshUntil": "2099-01-01T00:30:00Z"}

    def accept_pairing_payload(self, code, payload):
        opened = crypto.decrypt_pairing_payload(code, payload)
        self.shared_secret = base64.b64decode(opened["sharedSecret"])
        hello = {"deviceId": DEVICE_ID, "deviceName": "Test PC",
                 "appVersion": "0.1.0", "publicKey": self.public_b64}
        envelope = crypto.build_envelope("result", DEVICE_ID, self.shared_secret, hello)
        message = f"pc-agent-hello-v1|{DEVICE_ID}|{self.public_b64}".encode()
        signature = base64.b64encode(
            sign_pkcs1_sha256(self.n, self.d, message)).decode()
        return {"envelope": envelope, "helloSignature": signature}

    def handle_command_envelope(self, envelope):
        command = crypto.verify_and_decrypt_envelope(
            envelope, self.shared_secret, expected_kind="command",
            expected_device_id=DEVICE_ID, seen_ids=self.seen_ids)
        self.last_command = command
        if command["params"].get("force_error"):
            result = {"id": command["id"], "ok": False, "data": None,
                      "error": {"code": "approval_required",
                                "message": "needs approval"},
                      "durationMs": 1}
        elif command["type"] == "screen.screenshot":
            result = {"id": command["id"], "ok": True,
                      "data": {"format": "png", "width": 4, "height": 4,
                               "imageBase64": base64.b64encode(PNG_BYTES).decode()},
                      "error": None, "durationMs": 2}
        elif command["type"] == "security.status":
            result = {"id": command["id"], "ok": True,
                      "data": {"defenderEnabled": True, "firewallEnabled": True,
                               "monitoring": True, "recentEventCount": 1},
                      "error": None, "durationMs": 1}
        elif command["type"] == "security.events":
            result = {"id": command["id"], "ok": True,
                      "data": {"limit": command["params"].get("limit"),
                               "events": [{
                                   "type": "failed_login",
                                   "timeUtc": "2026-12-24T00:15:00Z",
                                   "sourceIp": "203.0.113.7",
                                   "severity": "high", "blocked": False}]},
                      "error": None, "durationMs": 1}
        elif command["type"] == "security.ipLookup":
            result = {"id": command["id"], "ok": True,
                      "data": {"ip": command["params"]["ip"],
                               "approximateLocation": "Karachi, Pakistan",
                               "isp": "Example ISP"},
                      "error": None, "durationMs": 1}
        elif command["type"] == "security.blockIp":
            result = {"id": command["id"], "ok": True,
                      "data": {"ip": command["params"]["ip"], "blocked": True},
                      "error": None, "durationMs": 1}
        elif command["type"] == "security.evidenceExport":
            result = {"id": command["id"], "ok": True,
                      "data": {"format": "zip", "fileName": "evidence.zip",
                               "contentBase64": base64.b64encode(
                                   EVIDENCE_BYTES).decode()},
                      "error": None, "durationMs": 1}
        elif command["type"] == "status.ping":
            result = {"id": command["id"], "ok": True,
                      "data": {"appVersion": "0.1.0", "deviceName": "Test PC",
                               "paired": True, "stopped": False,
                               "permissionMode": "ask", "uptimeSec": 42,
                               "screen": {"width": 1920, "height": 1080}},
                      "error": None, "durationMs": 1}
        else:
            result = {"id": command["id"], "ok": True,
                      "data": {"echoType": command["type"],
                               "echoParams": command["params"],
                               "approved": command["approved"]},
                      "error": None, "durationMs": 1}
        return crypto.build_envelope("result", DEVICE_ID, self.shared_secret,
                                     result, env_id=command["id"])


def make_handler(agent: FakeAgent, relay_state: dict | None):
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *args):  # keep test output clean
            pass

        def _send(self, status, obj):
            body = json.dumps(obj).encode()
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def _body(self):
            length = int(self.headers.get("Content-Length") or 0)
            return json.loads(self.rfile.read(length).decode()) if length else {}

        def do_GET(self):
            if relay_state is not None and self.path == "/pairing/pair-1":
                if relay_state.get("hello"):
                    self._send(200, {"status": "hello", "deviceId": DEVICE_ID,
                                     "hello": relay_state["hello"]})
                else:
                    self._send(200, {"status": "claimed", "deviceId": DEVICE_ID})
            elif self.path in ("/login-status",
                               f"/devices/{DEVICE_ID}/login-status"):
                login = (relay_state or {}).get("login", agent.login)
                self._send(200, {"deviceId": DEVICE_ID, "online": True,
                                 "login": login})
            elif relay_state is not None and self.path == "/devices":
                relay_state["auth_seen"] = self.headers.get("Authorization")
                self._send(200, [{"deviceId": DEVICE_ID, "deviceName": "Test PC",
                                  "online": True, "lastSeenAt": None}])
            elif relay_state is not None and "/results/" in self.path:
                self._send(200, {"status": "done",
                                 "envelope": relay_state["result_envelope"]})
            elif self.path == "/status":
                self._send(200, {"app": "PC Agent", "version": "0.1.0",
                                 "paired": agent.shared_secret is not None,
                                 "stopped": False})
            else:
                self._send(404, {"error": "not_found"})

        def do_POST(self):
            body = self._body()
            if self.path == "/pair":  # direct pairing
                hello = agent.accept_pairing_payload(body["code"], body["payload"])
                self._send(200, hello)
            elif self.path == "/command":  # direct command
                envelope = agent.handle_command_envelope(body["envelope"])
                self._send(200, {"envelope": envelope})
            elif relay_state is not None and self.path == "/pairing":
                relay_state["auth_seen"] = self.headers.get("Authorization")
                self._send(200, {"pairingId": "pair-1", "code": PAIR_CODE,
                                 "expiresAt": "2099-01-01T00:00:00Z"})
            elif relay_state is not None and self.path == "/pairing/pair-1/payload":
                relay_state["hello"] = agent.accept_pairing_payload(
                    PAIR_CODE, body["payload"])
                self._send(200, {"ok": True})
            elif relay_state is not None and self.path == f"/devices/{DEVICE_ID}/commands":
                if relay_state.get("offline_remaining", 0) > 0:
                    relay_state["offline_remaining"] -= 1
                    relay_state["offline_hits"] = relay_state.get("offline_hits", 0) + 1
                    self._send(409, {"error": {"code": "device_offline"}})
                    return
                relay_state["result_envelope"] = agent.handle_command_envelope(
                    body["envelope"])
                self._send(202, {"commandId": body["envelope"]["id"]})
            else:
                self._send(404, {"error": "not_found"})

    return Handler


class CliTestBase(unittest.TestCase):
    relay = False

    def setUp(self):
        self.agent = FakeAgent()
        self.relay_state = {} if self.relay else None
        self.server = ThreadingHTTPServer(
            ("127.0.0.1", 0), make_handler(self.agent, self.relay_state))
        self.port = self.server.server_address[1]
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.tmp = tempfile.TemporaryDirectory()
        self.config = os.path.join(self.tmp.name, "config.json")
        env = mock.patch.dict(os.environ,
                              {"PC_AGENT_CONTROLLER_TOKEN": TEST_TOKEN})
        env.start()
        self.addCleanup(env.stop)
        self.addCleanup(self.tmp.cleanup)
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)

    def run_cli(self, argv):
        stdout = io.StringIO()
        with contextlib.redirect_stdout(stdout):
            code = pc_agent.main(argv)
        output = stdout.getvalue()
        self.assertNotIn(TEST_TOKEN, output, "controller token must never be printed")
        return code, output


class TestDirectFlow(CliTestBase):
    def pair_direct(self):
        code, output = self.run_cli([
            "pair-direct", "--code", PAIR_CODE, "--host", "127.0.0.1",
            "--port", str(self.port), "--config", self.config])
        self.assertEqual(code, 0, output)
        return json.loads(output)

    def test_pair_direct_saves_config_chmod_600(self):
        result = self.pair_direct()
        self.assertTrue(result["paired"])
        self.assertEqual(result["deviceId"], DEVICE_ID)
        if os.name != "nt":  # Windows has ACLs, not POSIX mode bits
            mode = stat.S_IMODE(os.stat(self.config).st_mode)
            self.assertEqual(mode, 0o600)
        with open(self.config) as handle:
            saved = json.load(handle)
        self.assertEqual(saved["deviceId"], DEVICE_ID)
        self.assertEqual(len(base64.b64decode(saved["sharedSecret"])), 32)
        self.assertTrue(saved["devicePublicKey"])
        # Shared secret must not be printed by pairing.
        self.assertNotIn(saved["sharedSecret"], json.dumps(result))

    def test_direct_send_and_screenshot_saved(self):
        self.pair_direct()
        shot = os.path.join(self.tmp.name, "sub", "shot.png")
        code, output = self.run_cli([
            "direct", "send", "--host", "127.0.0.1", "--port", str(self.port),
            "--config", self.config, "--type", "screen.screenshot",
            "--params", "{}", "--task", "screenshot lo",
            "--save-screenshot", shot, "--timeout", "10"])
        self.assertEqual(code, 0, output)
        printed = json.loads(output)
        self.assertTrue(printed["ok"])
        self.assertEqual(printed["data"]["screenshotPath"], shot)
        self.assertNotIn("imageBase64", printed["data"])
        self.assertNotIn(base64.b64encode(PNG_BYTES).decode(), output)
        with open(shot, "rb") as handle:
            self.assertEqual(handle.read(), PNG_BYTES)

    def test_direct_send_params_and_approved(self):
        self.pair_direct()
        code, output = self.run_cli([
            "direct", "--host", "127.0.0.1", "--port", str(self.port),
            "--config", self.config, "--type", "mouse.click",
            "--params", '{"x": 10, "y": 20, "button": "left", "count": 1}',
            "--approved", "--task", "CapCut mein video banana hai",
            "--timeout", "10"])
        self.assertEqual(code, 0, output)
        self.assertEqual(self.agent.last_command["params"]["x"], 10)
        self.assertTrue(self.agent.last_command["approved"])

    def test_command_error_exit_4(self):
        self.pair_direct()
        code, output = self.run_cli([
            "direct", "--host", "127.0.0.1", "--port", str(self.port),
            "--config", self.config, "--type", "file.delete",
            "--params", '{"path": "C:\\\\x", "force_error": true}',
            "--timeout", "10"])
        self.assertEqual(code, 4, output)
        self.assertEqual(json.loads(output)["error"]["code"], "approval_required")

    def test_status_direct(self):
        self.pair_direct()
        code, output = self.run_cli([
            "status", "--direct", "--host", "127.0.0.1", "--port", str(self.port),
            "--config", self.config, "--timeout", "10"])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["data"]["paired"])

    def test_direct_login_status_and_gate(self):
        self.pair_direct()
        code, output = self.run_cli([
            "login-status", "--direct", "--host", "127.0.0.1",
            "--port", str(self.port), "--config", self.config,
            "--timeout", "10"])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["login"]["loggedIn"])

        # Logged out in the app: work is refused pre-send (chat + voice),
        # status.ping still allowed.
        self.agent.login = {"loggedIn": False, "fresh": False,
                            "maskedEmail": "", "expiresAt": None}
        self.agent.last_command = None
        code, output = self.run_cli([
            "direct", "--host", "127.0.0.1", "--port", str(self.port),
            "--config", self.config, "--type", "mouse.click",
            "--params", '{"x": 1, "y": 2}', "--task", "click karo",
            "--timeout", "10"])
        self.assertEqual(code, 3, output)
        printed = json.loads(output)
        self.assertEqual(printed["error"]["code"], "login_required")
        self.assertIn("Password chat mein kabhi nahi", printed["message"])
        self.assertIsNone(self.agent.last_command, "nothing must be sent")

        code, output = self.run_cli([
            "status", "--direct", "--host", "127.0.0.1",
            "--port", str(self.port), "--config", self.config,
            "--timeout", "10"])
        self.assertEqual(code, 0, output)


class TestRelayFlow(CliTestBase):
    relay = True

    def test_pair_send_devices_status_via_relay(self):
        relay_url = f"http://127.0.0.1:{self.port}"
        code, output = self.run_cli([
            "pair", "--relay", relay_url, "--config", self.config,
            "--timeout", "20", "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        self.assertIn(PAIR_CODE, output)  # code is shown for the user to type
        self.assertEqual(self.relay_state["auth_seen"], f"Bearer {TEST_TOKEN}")
        if os.name != "nt":  # Windows has ACLs, not POSIX mode bits
            mode = stat.S_IMODE(os.stat(self.config).st_mode)
            self.assertEqual(mode, 0o600)

        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "mouse.click",
            "--params", '{"x": 10, "y": 20}', "--task", "folder banao",
            "--timeout", "10", "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["ok"])

        code, output = self.run_cli([
            "devices", "--config", self.config, "--timeout", "10"])
        self.assertEqual(code, 0, output)
        self.assertEqual(json.loads(output)[0]["deviceId"], DEVICE_ID)

        code, output = self.run_cli([
            "status", "--config", self.config, "--timeout", "10",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        self.assertEqual(json.loads(output)["data"]["deviceName"], "Test PC")


class TestDeviceOfflineRetry(TestRelayFlow):
    def test_send_retries_device_offline_then_succeeds(self):
        code, output = self.run_cli([
            "pair", "--relay", f"http://127.0.0.1:{self.port}",
            "--config", self.config, "--timeout", "20",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        # Socket flaps twice (409 = not delivered), then accepts.
        self.relay_state["offline_remaining"] = 2
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "status.ping",
            "--task", "check karo", "--timeout", "20",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["ok"])
        self.assertEqual(self.relay_state["offline_hits"], 2)


class TestVoiceAndLoginCli(TestRelayFlow):
    def pair_relay(self):
        code, output = self.run_cli([
            "pair", "--relay", f"http://127.0.0.1:{self.port}",
            "--config", self.config, "--timeout", "20",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)

    def test_voice_origin_sent_and_sensitive_refused(self):
        self.pair_relay()
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "mouse.click",
            "--params", '{"x": 1, "y": 2}', "--origin", "voice",
            "--task", "click karo", "--timeout", "10",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)
        self.assertEqual(self.agent.last_command["origin"], "voice")

        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "file.delete",
            "--params", '{"path": "x"}', "--origin", "voice", "--approved",
            "--task", "file delete karo", "--timeout", "10"])
        self.assertEqual(code, 3, output)
        self.assertEqual(json.loads(output)["error"]["category"],
                         "voice_security_refused")

    def test_login_status_and_gate_chat_and_voice(self):
        self.pair_relay()
        code, output = self.run_cli([
            "login-status", "--config", self.config, "--timeout", "10"])
        self.assertEqual(code, 0, output)
        printed = json.loads(output)
        self.assertTrue(printed["login"]["loggedIn"])
        self.assertEqual(printed["login"]["maskedEmail"], "aa***@example.com")
        # Fresh expiry session expiry se alag aage jati hai.
        self.assertEqual(printed["login"]["freshUntil"],
                         "2099-01-01T00:30:00Z")

        # Device reports logged out: chat and voice work both refused
        # pre-send with Roman Urdu guidance; status.ping still allowed.
        self.relay_state["login"] = {"loggedIn": False, "fresh": False,
                                     "maskedEmail": "", "expiresAt": None}
        code, output = self.run_cli([
            "login-status", "--config", self.config, "--timeout", "10"])
        self.assertEqual(code, 0, output)
        self.assertIn("Gmail + password se login karein",
                      json.loads(output)["message"])
        self.assertIn("Password chat mein kabhi nahi",
                      json.loads(output)["message"])

        self.agent.last_command = None
        for origin in ("chat", "voice"):
            code, output = self.run_cli([
                "send", "--config", self.config, "--type", "mouse.click",
                "--params", '{"x": 1, "y": 2}', "--origin", origin,
                "--task", "click karo", "--timeout", "10"])
            self.assertEqual(code, 3, output)
            self.assertEqual(json.loads(output)["error"]["code"],
                             "login_required")
        self.assertIsNone(self.agent.last_command, "nothing must be sent")

        code, output = self.run_cli([
            "status", "--config", self.config, "--timeout", "10",
            "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)

        # Logged in again: work flows.
        self.relay_state["login"] = {"loggedIn": True, "fresh": False,
                                     "maskedEmail": "aa***@example.com",
                                     "expiresAt": "2099-01-01T00:00:00Z"}
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "mouse.click",
            "--params", '{"x": 3, "y": 4}', "--task", "click karo",
            "--timeout", "10", "--poll-interval", "0.05"])
        self.assertEqual(code, 0, output)

    def test_password_otp_never_accepted_and_otp_commands_removed(self):
        for flag in ("--otp", "--password"):
            code, output = self.run_cli([
                "send", "--config", self.config, "--type", "status.ping",
                flag, "123456"])
            self.assertEqual(code, 3, output)
            self.assertEqual(json.loads(output)["error"]["code"],
                             "password_otp_entry")

        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "status.ping",
            "--task", "otp code hai 123456"])
        self.assertEqual(code, 3, output)
        self.assertEqual(json.loads(output)["error"]["category"], "otp_in_chat")

        for removed in ("otp-request", "session-status", "session-revoke"):
            code, output = self.run_cli([removed, "--config", self.config])
            self.assertEqual(code, 3, output)
            self.assertEqual(json.loads(output)["error"]["code"], "otp_removed")
            self.assertIn("login-status", output)


class TestCliErrors(CliTestBase):
    def test_policy_refusal_exit_3_no_connection_needed(self):
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "keyboard.type",
            "--params", '{"text": "hello"}',
            "--task", "usko blackmail karo, paisay do warna photo leak kar dunga"])
        self.assertEqual(code, 3, output)
        printed = json.loads(output)
        self.assertEqual(printed["error"]["code"], "policy_refused")
        self.assertEqual(printed["error"]["category"], "blackmail_extortion")
        self.assertTrue(printed["explanation"]["roman_urdu"])
        self.assertTrue(printed["lawful_alternative"])

    def test_bad_params_json_exit_2(self):
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "mouse.click",
            "--params", "not-json"])
        self.assertEqual(code, 2, output)

    def test_unpaired_send_exit_2(self):
        code, output = self.run_cli([
            "send", "--config", self.config, "--type", "status.ping",
            "--task", "PC slow hai theek karo"])
        self.assertEqual(code, 2, output)
        self.assertIn("not paired", output)

    def test_missing_token_exit_2_and_no_token_printed(self):
        with mock.patch.dict(os.environ, {}, clear=True):
            stdout = io.StringIO()
            with contextlib.redirect_stdout(stdout):
                code = pc_agent.main([
                    "devices", "--relay", f"http://127.0.0.1:{self.port}",
                    "--config", self.config])
            self.assertEqual(code, 2)
            self.assertIn("PC_AGENT_CONTROLLER_TOKEN", stdout.getvalue())


if __name__ == "__main__":
    unittest.main()
