"""Health monitor + Muse-like shell: controller policy mirror + CLI."""
import unittest

import os
import sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import policy
from test_tasks import CliCapture


class TestHealthShellPolicy(unittest.TestCase):
    def test_voice_health_status_ok_ack_refused(self):
        self.assertTrue(policy.check_command(
            "pc health batao", "health.status", {}, origin="voice").allowed)
        for ctype in ("health.alertAck", "health.repairApprove",
                      "shell.approvalApprove", "shell.approvalDeny"):
            decision = policy.check_command(
                "band mat karo", ctype, {}, origin="voice")
            self.assertFalse(decision.allowed, ctype)
            self.assertEqual(decision.category, "voice_security_refused")

    def test_health_and_shell_settings_local_only(self):
        for ctype in ("health.settings", "shell.memorySet",
                      "shell.proactiveConfigure"):
            decision = policy.check_command("badlo", ctype, {}, origin="chat")
            self.assertFalse(decision.allowed, ctype)
            self.assertEqual(decision.category, "local_only", ctype)

    def test_voice_sensitive_schedule_refused_normal_ok(self):
        decision = policy.check_command(
            "schedule banao", "shell.scheduleCreate",
            {"title": "scan", "sensitive": True}, origin="voice")
        self.assertFalse(decision.allowed)
        decision = policy.check_command(
            "schedule banao", "shell.scheduleCreate",
            {"title": "subah report", "sensitive": False}, origin="voice")
        self.assertTrue(decision.allowed)


class TestHealthShellCli(unittest.TestCase):
    def test_health_status_and_alert_ack(self):
        cli = CliCapture()
        code, _ = cli.run(["health-status"])
        self.assertEqual(code, 0)
        self.assertEqual(cli.sent[-1][0], "health.status")
        code, _ = cli.run(["alert-ack", "--response", "dont-shutdown"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "health.alertAck")
        self.assertEqual(params["response"], "dont_shutdown")

    def test_voice_alert_ack_refused_before_send(self):
        cli = CliCapture()
        code, output = cli.run([
            "alert-ack", "--response", "watching", "--origin", "voice"])
        self.assertEqual(code, 3)
        self.assertEqual(cli.sent, [])

    def test_shell_commands(self):
        cli = CliCapture()
        for argv, expected in [
            (["shell-chats"], "shell.chatList"),
            (["shell-chat-create", "--name", "Videos"], "shell.chatCreate"),
            (["shell-memory"], "shell.memoryList"),
            (["shell-goals"], "shell.goalList"),
            (["shell-goal-create", "--title", "Videos", "--total", "2000"],
             "shell.goalCreate"),
            (["shell-schedules"], "shell.scheduleList"),
            (["shell-schedule-create", "--title", "Report",
              "--kind", "daily", "--time-pkt", "06:00"],
             "shell.scheduleCreate"),
            (["shell-proactive"], "shell.proactiveStatus"),
            (["shell-approvals"], "shell.approvalList"),
            (["shell-progress"], "shell.progress"),
        ]:
            code, _ = cli.run(argv)
            self.assertEqual(code, 0, argv)
            self.assertEqual(cli.sent[-1][0], expected, argv)


if __name__ == "__main__":
    unittest.main()


class TestZeroCost(unittest.TestCase):
    def test_purchase_refused(self):
        decision = policy.check_command(
            "ElevenLabs ka pro plan buy kar do", "connector.use",
            {"purpose": "buy pro plan"}, origin="chat")
        self.assertFalse(decision.allowed)
        self.assertEqual(decision.category, "zero_cost_purchase_refused")
