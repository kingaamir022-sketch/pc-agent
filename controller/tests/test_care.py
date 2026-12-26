"""Care guardian ("har cheez ka khyal"): controller CLI + policy mirror.

Agent-side gates (fresh login + approval for care.backupRun, remote
care.backupConfigure always refused, STOP par auto care band) are
enforced/tested in the C# suite; here we verify the controller sends
the right command types/params, mirrors the voice backup refusal and
the local-only backupConfigure rule before sending, and that
care.status is login-exempt like status.ping.
"""

import argparse
import base64
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent  # noqa: E402
import policy  # noqa: E402
from test_tasks import CliCapture  # noqa: E402


class TestCareCli(unittest.TestCase):
    def test_care_commands_send_right_type_and_params(self):
        cli = CliCapture()
        for argv, expected_type, expected_params in [
            (["care-status"], "care.status", {}),
            (["care-check"], "care.check",
             {"deep": False, "permissionCategory": "system_repair"}),
            (["care-check", "--deep"], "care.check",
             {"deep": True, "permissionCategory": "system_repair"}),
            (["care-report"], "care.report",
             {"permissionCategory": "system_repair"}),
            (["care-folders"], "care.folderReport",
             {"permissionCategory": "system_repair"}),
            (["care-backup-run", "--approved"], "care.backupRun",
             {"permissionCategory": "files_folders"}),
        ]:
            code, _ = cli.run(argv)
            self.assertEqual(code, 0, argv)
            ctype, params, _args = cli.sent[-1]
            self.assertEqual(ctype, expected_type, argv)
            self.assertEqual(params, expected_params, argv)

    def test_care_backup_run_carries_approval_flag(self):
        cli = CliCapture()
        code, _ = cli.run(["care-backup-run", "--approved"])
        self.assertEqual(code, 0)
        ctype, _params, args = cli.sent[-1]
        self.assertEqual(ctype, "care.backupRun")
        self.assertTrue(args.approved)
        # Without --approved the flag stays False; the agent then
        # refuses with approval_required (sensitive gate, C# side).
        code, _ = cli.run(["care-backup-run"])
        self.assertEqual(code, 0)
        self.assertFalse(cli.sent[-1][2].approved)

    def test_voice_backup_run_refused_before_send(self):
        cli = CliCapture()
        code, output = cli.run(
            ["care-backup-run", "--approved", "--origin", "voice"])
        self.assertEqual(code, pc_agent.EXIT_POLICY)
        self.assertEqual(cli.sent, [])
        self.assertIn("voice_security_refused", output)

    def test_voice_care_reads_pass(self):
        # Voice halat/report pooch sakti hai; sirf backup mana hai.
        cli = CliCapture()
        for argv, expected in [
            (["care-status", "--origin", "voice"], "care.status"),
            (["care-check", "--origin", "voice"], "care.check"),
            (["care-report", "--origin", "voice"], "care.report"),
            (["care-folders", "--origin", "voice"], "care.folderReport"),
        ]:
            code, _ = cli.run(argv)
            self.assertEqual(code, 0, argv)
            self.assertEqual(cli.sent[-1][0], expected, argv)

    def test_no_backup_configure_subcommand(self):
        # care.backupConfigure bhejne ka koi rasta nahi: na subcommand,
        # na generic send (policy local_only refuse karti hai).
        parser = pc_agent.build_parser()
        subparsers = [
            action for action in parser._actions
            if isinstance(action, argparse._SubParsersAction)]
        choices = set()
        for action in subparsers:
            choices.update(action.choices)
        self.assertNotIn("care-backup-configure", choices)
        self.assertNotIn("care-backup-set", choices)
        for name in ("care-status", "care-check", "care-report",
                     "care-folders", "care-backup-run"):
            self.assertIn(name, choices)

        cli = CliCapture()
        for origin in ("chat", "voice"):
            code, output = cli.run([
                "send", "--type", "care.backupConfigure",
                "--params", '{"folders": ["C:/Docs"], '
                            '"destination": "D:/Backup", '
                            '"schedule": "rozana"}',
                "--approved", "--origin", origin])
            self.assertEqual(code, pc_agent.EXIT_POLICY, origin)
            self.assertIn("local_only", output, origin)
        self.assertEqual(cli.sent, [])

    def test_help_notes_backup_configure_local_only(self):
        help_text = pc_agent.build_parser().format_help()
        self.assertIn("care.backupConfigure", help_text)
        self.assertIn("LOCAL-ONLY", help_text)
        self.assertIn("care-backup-run", help_text)


class TestCarePolicy(unittest.TestCase):
    def test_voice_backup_refused_chat_backup_run_ok(self):
        decision = policy.check_command(
            "backup chalao", "care.backupRun", {}, origin="voice")
        self.assertFalse(decision.allowed)
        self.assertEqual(decision.category, "voice_security_refused")
        # backupConfigure voice par bhi local_only se refuse hota hai
        # (local-only check voice check se pehle chalta hai).
        decision = policy.check_command(
            "backup set karo", "care.backupConfigure", {}, origin="voice")
        self.assertFalse(decision.allowed)
        self.assertEqual(decision.category, "local_only")
        # Chat par backupRun ja sakta hai (fresh login + approval agent
        # enforce karta hai); backupConfigure chat par bhi local_only.
        self.assertTrue(policy.check_command(
            "backup chalao", "care.backupRun", {}, origin="chat").allowed)
        decision = policy.check_command(
            "backup set karo", "care.backupConfigure",
            {"folders": ["C:/Docs"]}, origin="chat")
        self.assertFalse(decision.allowed)
        self.assertEqual(decision.category, "local_only")

    def test_care_reads_allowed_both_origins(self):
        for ctype in ("care.status", "care.check", "care.report",
                      "care.folderReport"):
            for origin in ("chat", "voice"):
                self.assertTrue(policy.check_command(
                    "pc ka khyal batao", ctype, {}, origin=origin).allowed,
                    (ctype, origin))


class TestCareLoginGate(unittest.TestCase):
    """care.status login-exempt hai (status.ping ki tarah); baaki care
    commands par controller login check karta hai, kuch nahi bhejta."""

    def _args(self):
        return argparse.Namespace(
            timeout=10.0, poll_interval=0.01, approved=False,
            origin="chat", relay="https://relay.example")

    def _config(self):
        return {"deviceId": "dev-1",
                "sharedSecret": base64.b64encode(b"\x01" * 32).decode(),
                "relayUrl": "https://relay.example"}

    def test_care_status_skips_login_check(self):
        captured = {}

        def fake_http(method, url, body=None, use_token=False,
                      timeout=30.0, retries=4):
            if method == "GET":  # online check (v0.6.2)
                return 200, [{"deviceId": "dev-1", "online": True}]
            captured["envelope_id"] = body["envelope"]["id"]
            return 200, {"envelope": {"id": captured["envelope_id"]}}

        def fake_verify(envelope, secret, expected_kind=None,
                        expected_device_id=None):
            return {"id": captured["envelope_id"], "ok": True,
                    "data": {"score": 90}}

        with mock.patch.object(pc_agent, "_require_login") as require, \
             mock.patch.object(pc_agent, "http_json", fake_http), \
             mock.patch.object(pc_agent.crypto,
                               "verify_and_decrypt_envelope", fake_verify):
            result = pc_agent._send_and_wait(
                self._args(), self._config(), "care.status", {}, None)
        require.assert_not_called()
        self.assertTrue(result["ok"])

    def test_care_check_and_backup_run_require_login(self):
        for ctype in ("care.check", "care.report", "care.folderReport",
                      "care.backupRun"):
            with mock.patch.object(
                    pc_agent, "_require_login",
                    side_effect=pc_agent.LoginRequiredError(
                        {"loggedIn": False})) as require, \
                 mock.patch.object(pc_agent, "http_json") as http:
                with self.assertRaises(pc_agent.LoginRequiredError):
                    pc_agent._send_and_wait(
                        self._args(), self._config(), ctype, {}, None)
            require.assert_called_once()
            http.assert_not_called()


if __name__ == "__main__":
    unittest.main()
