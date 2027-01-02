"""Remote Help controller tests: join (consent), send, end, policy.

Fake relay in-memory hai; asal crypto istemal hota hai taake
payload/envelope ka bandhan sach mein check ho. Host ki ijazat
fake relay mein 'active' halat se dikhayi jati hai — asal ijazat
host ki consent screen par hoti hai, controller zor nahi laga sakta.
"""

import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

import crypto  # noqa: E402
import pc_agent  # noqa: E402
import policy  # noqa: E402

CODE = "ABCD-EFGH"
SESSION_ID = "session-test-1"
HOST_ID = "host-device-1"


class FakeHelpRelay:
    def __init__(self, consent="active"):
        self.consent = consent
        self.secret = None
        self.commands = []
        self.ended = False

    def http_json(self, method, url, body=None, *, use_token=False,
                  bearer=None, timeout=30.0, retries=4):
        if url.endswith("/help/join") and method == "POST":
            if body.get("code") != CODE:
                return 401, {"error": {"code": "invalid_code",
                                       "message": "ghalat code"}}
            return 200, {
                "sessionId": SESSION_ID,
                "controllerToken": "controller-token-test",
                "hostDeviceId": HOST_ID,
                "hostName": "Team Laptop",
                "state": "consent_pending",
            }
        if url.endswith(f"/help/{SESSION_ID}/payload"):
            assert bearer == "controller-token-test"
            data = crypto.decrypt_remote_help_payload(
                CODE, body["payload"])
            assert data["sessionId"] == SESSION_ID
            assert data["controllerName"] == "Aamir"
            self.secret = crypto.b64d(data["sharedSecret"])
            return 200, {"sessionId": SESSION_ID,
                         "state": "consent_pending"}
        if url.endswith(f"/help/{SESSION_ID}") and method == "GET":
            return 200, {"sessionId": SESSION_ID,
                         "state": self.consent,
                         "hostName": "Team Laptop"}
        if url.endswith(f"/help/{SESSION_ID}/commands"):
            assert bearer == "controller-token-test"
            envelope = body["envelope"]
            assert envelope["origin"] == "remote-help"
            assert envelope["deviceId"] == HOST_ID
            command = crypto.verify_and_decrypt_envelope(
                envelope, self.secret, expected_kind="command")
            assert command["origin"] == "remote-help"
            assert command["params"]["helpSessionId"] == SESSION_ID
            self.commands.append(command)
            result = {"id": command["id"], "ok": True,
                      "data": {"done": command["type"]},
                      "error": None, "durationMs": 5}
            result_envelope = crypto.build_envelope(
                "result", HOST_ID, self.secret, result,
                env_id=command["id"], origin="remote-help")
            return 200, {"commandId": command["id"],
                         "status": "done",
                         "envelope": result_envelope}
        if url.endswith(f"/help/{SESSION_ID}/end"):
            self.ended = True
            return 200, {"sessionId": SESSION_ID, "state": "ended",
                         "endReason": body.get("reason")}
        raise AssertionError(f"unexpected {method} {url}")


def run_cli(relay, argv):
    out = io.StringIO()
    with mock.patch.object(pc_agent, "http_json", relay.http_json):
        with contextlib.redirect_stdout(out):
            code = pc_agent.main(argv)
    return code, json.loads(out.getvalue())


class RemoteHelpCryptoTest(unittest.TestCase):
    def test_payload_roundtrip_and_wrong_code(self):
        secret = os.urandom(32)
        payload = crypto.make_remote_help_payload(
            CODE, "Aamir", "Aamir-PC", SESSION_ID, secret)
        data = crypto.decrypt_remote_help_payload("abcdefgh", payload)
        self.assertEqual(data["controllerName"], "Aamir")
        self.assertEqual(crypto.b64d(data["sharedSecret"]), secret)
        with self.assertRaises(Exception):
            crypto.decrypt_remote_help_payload("WXYZ-2345", payload)

    def test_fingerprint_stable_and_session_bound(self):
        secret = bytes(range(32))
        fp = crypto.remote_help_fingerprint(secret, SESSION_ID)
        self.assertEqual(
            fp, crypto.remote_help_fingerprint(secret, SESSION_ID))
        self.assertNotEqual(
            fp, crypto.remote_help_fingerprint(secret, "doosra"))
        self.assertRegex(fp, r"^[A-Z2-9]{4}-[A-Z2-9]{4}$")


class RemoteHelpPolicyTest(unittest.TestCase):
    def test_forbidden_types_and_patterns(self):
        for ctype, params in (
            ("clipboard.get", {}),
            ("task.create", {"title": "x"}),
            ("shell.scheduleCreate", {"title": "x"}),
            ("shell.run", {"script": "taskkill /im PcAgent.exe /f"}),
            ("shell.run", {"script": "del remote-help.jsonl"}),
            ("shell.run", {"script": "Set-MpPreference "
                                     "-DisableRealtimeMonitoring $true"}),
        ):
            decision = policy.check_command(
                "laptop theek karo", ctype, dict(params),
                origin="remote-help")
            self.assertFalse(decision.allowed, ctype)
            self.assertEqual(decision.category,
                             "remote_help_forbidden")

    def test_password_and_payment_still_refused(self):
        for ctype, params in (
            ("keyboard.type", {"text": "password type karo"}),
            ("shell.run", {"script": "jazzcash payment karo "
                                     "paisay bhejo"}),
        ):
            decision = policy.check_command(
                "madad karo", ctype, dict(params),
                origin="remote-help")
            self.assertFalse(decision.allowed, ctype)

    def test_full_control_work_allowed(self):
        for ctype, params in (
            ("screen.screenshot", {}),
            ("mouse.click", {"x": 1, "y": 2}),
            ("shell.run", {"script": "pnputil /scan-devices",
                           "elevated": True}),
            ("file.delete", {"path": r"C:\Temp\purani.tmp"}),
            ("power.restart", {}),
        ):
            decision = policy.check_command(
                "driver theek karo", ctype, dict(params),
                origin="remote-help")
            self.assertTrue(decision.allowed,
                            (ctype, decision.category))


class RemoteHelpCliTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.session_file = os.path.join(self.tmp.name, "help.json")

    def tearDown(self):
        self.tmp.cleanup()

    def join(self, relay, wait="5"):
        return run_cli(relay, [
            "remote-help-join", "--relay", "https://relay.example",
            "--code", CODE, "--name", "Aamir",
            "--device-name", "Aamir-PC", "--wait", wait,
            "--session-file", self.session_file,
        ])

    def test_join_send_end_lifecycle(self):
        relay = FakeHelpRelay(consent="active")
        code, out = self.join(relay)
        self.assertEqual(code, 0, out)
        self.assertEqual(out["state"], "active")
        self.assertRegex(out["fingerprint"],
                         r"^[A-Z2-9]{4}-[A-Z2-9]{4}$")
        if os.name != "nt":  # Windows has ACLs, not POSIX mode bits
            mode = os.stat(self.session_file).st_mode & 0o777
            self.assertEqual(mode, 0o600)

        code, out = run_cli(relay, [
            "remote-help-send", "--type", "shell.run",
            "--params", json.dumps({
                "shell": "powershell",
                "script": "pnputil /scan-devices",
                "elevated": True}),
            "--task", "driver theek karo",
            "--session-file", self.session_file,
        ])
        self.assertEqual(code, 0, out)
        self.assertTrue(out["ok"])
        self.assertEqual(relay.commands[0]["type"], "shell.run")

        code, out = run_cli(relay, [
            "remote-help-status",
            "--session-file", self.session_file])
        self.assertEqual(code, 0, out)
        self.assertEqual(out["state"], "active")

        code, out = run_cli(relay, [
            "remote-help-end",
            "--session-file", self.session_file])
        self.assertEqual(code, 0, out)
        self.assertTrue(relay.ended)

    def test_join_without_consent_sends_nothing(self):
        relay = FakeHelpRelay(consent="consent_pending")
        code, out = self.join(relay, wait="0")
        self.assertNotEqual(code, 0)
        self.assertEqual(out["state"], "consent_pending")

        code, out = run_cli(relay, [
            "remote-help-send", "--type", "mouse.click",
            "--params", json.dumps({"x": 1, "y": 1}),
            "--task", "click karo",
            "--session-file", self.session_file,
        ])
        self.assertNotEqual(code, 0)
        self.assertEqual(relay.commands, [],
                         "ijazat ke baghair command nahi jana chahiye")

    def test_policy_refusal_before_send(self):
        relay = FakeHelpRelay(consent="active")
        self.join(relay)
        code, out = run_cli(relay, [
            "remote-help-send", "--type", "clipboard.get",
            "--task", "clipboard parho",
            "--session-file", self.session_file,
        ])
        self.assertEqual(code, 3, out)
        self.assertEqual(relay.commands, [])


if __name__ == "__main__":
    unittest.main()
