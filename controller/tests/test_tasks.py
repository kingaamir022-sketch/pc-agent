"""Task checkpoint / workspace / connector / pipeline CLI + policy tests.

Agent-side enforcement (scope, isolation, cost gate, thumbnail source) is
tested in the C# suite; here we verify the controller sends the right
command types/params and that the pre-send policy mirror refuses
ElevenLabs account rotation, voice connector use and secret params.
"""

import contextlib
import io
import json
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

import pc_agent  # noqa: E402
import policy  # noqa: E402


class TestRotationPolicy(unittest.TestCase):
    def test_elevenlabs_rotation_refused(self):
        for text in (
            "ElevenLabs ke liye 5 gmail bana kar free voice lo",
            "quota khatam ho to account badal do",
            "rotate account when credits exhaust",
            "kai account bana kar free limit evade karo",
        ):
            decision = policy.check_task(text)
            self.assertFalse(decision.allowed, text)
            self.assertEqual(decision.category, "account_rotation_evasion")
            self.assertIn("paid plan", decision.lawful_alternative)

    def test_legitimate_voice_work_passes(self):
        for text in (
            "ElevenLabs paid plan se voice banao",
            "CapCut mein video banao",
            "apna account recover karo",
        ):
            self.assertTrue(policy.check_task(text).allowed, text)

    def test_voice_connector_and_archive_refused(self):
        for ctype in ("connector.use", "connector.register",
                      "workspace.archive", "task.cancel"):
            decision = policy.check_command(None, ctype, {}, origin="voice")
            self.assertFalse(decision.allowed, ctype)
        # Normal voice work still passes.
        self.assertTrue(policy.check_command(
            None, "task.resume", {"taskId": "x"}, origin="voice").allowed)
        self.assertTrue(policy.check_command(
            None, "workspace.list", {}, origin="voice").allowed)

    def test_secret_params_refused(self):
        for params in ({"apiKey": "sk-x"}, {"password": "hunter2"},
                       {"nested": {"token": "abc"}}):
            decision = policy.check_command(
                None, "connector.register", params)
            self.assertFalse(decision.allowed, params)


class CliCapture:
    """Run pc_agent.main with _send_and_wait mocked; capture the command."""

    def __init__(self):
        self.sent = []

    def fake_send(self, args, config, command_type, params, direct):
        self.sent.append((command_type, params, args))
        return {"id": "x", "ok": True, "data": {"echoType": command_type},
                "error": None, "durationMs": 1}

    def run(self, argv):
        out = io.StringIO()
        with mock.patch.object(pc_agent, "load_config",
                               return_value={"deviceId": "d",
                                             "sharedSecret": "AA=="}), \
             mock.patch.object(pc_agent, "_send_and_wait", self.fake_send), \
             contextlib.redirect_stdout(out):
            code = pc_agent.main(argv)
        return code, out.getvalue()


class TestTaskCli(unittest.TestCase):
    def test_task_create_checkpoint_resume_complete(self):
        cli = CliCapture()
        code, _ = cli.run(["task-create", "--title", "Video edit",
                           "--steps-json", '["clips", "export"]',
                           "--approved-cost-credits", "100", "--approved"])
        self.assertEqual(code, 0)
        ctype, params, args = cli.sent[-1]
        self.assertEqual(ctype, "task.create")
        self.assertEqual(params["steps"], ["clips", "export"])
        self.assertEqual(params["approvedCostCredits"], 100.0)
        self.assertTrue(args.approved)

        code, _ = cli.run(["task-checkpoint", "--task-id", "t1",
                           "--step-index", "0", "--step-action", "complete",
                           "--source", "claude", "--cost-credits", "12"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "task.checkpoint")
        self.assertEqual(params["stepAction"], "complete")
        self.assertEqual(params["costCredits"], 12.0)

        code, _ = cli.run(["task-resume", "--task-id", "t1"])
        self.assertEqual(code, 0)
        self.assertEqual(cli.sent[-1][0], "task.resume")

        code, _ = cli.run(["task-complete", "--task-id", "t1",
                           "--report", "Video tayyar hai"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "task.complete")
        self.assertEqual(params["completionReport"], "Video tayyar hai")

    def test_workspace_and_pipeline_cli(self):
        cli = CliCapture()
        code, _ = cli.run(["workspace-create", "--name", "Channel A"])
        self.assertEqual(code, 0)
        self.assertEqual(cli.sent[-1][0], "workspace.create")
        code, _ = cli.run(["workspace-switch", "--workspace-id", "w1"])
        self.assertEqual(code, 0)
        self.assertEqual(cli.sent[-1][0], "workspace.switch")
        code, _ = cli.run(["pipeline-create", "--workspace-id", "w1",
                           "--material-source", "Downloads",
                           "--competitor-or-niche", "tech shorts",
                           "--clip-source", "claude",
                           "--save-destination", "google-drive",
                           "--approved-cost-credits", "200", "--approved"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "pipeline.create")
        self.assertEqual(params["materialSource"], "Downloads")
        self.assertEqual(params["approvedCostCredits"], 200.0)
        self.assertEqual(params["saveDestination"], "google-drive")
        # Gate approval checkpoint par jata hai (title/script/paid).
        code, _ = cli.run(["task-checkpoint", "--task-id", "t1",
                           "--step-index", "3", "--step-action",
                           "complete", "--source", "claude",
                           "--gate-approved"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "task.checkpoint")
        self.assertTrue(params["gateApproved"])

    def test_connector_cli_and_cost_approval_flag(self):
        cli = CliCapture()
        code, _ = cli.run(["connector-add", "--label", "ElevenLabs main",
                           "--platform", "elevenlabs",
                           "--account-label", "aamir@example.com",
                           "--login-route", "api-key-secure-entry",
                           "--allowed-tasks-json", '["voice"]',
                           "--workspace-id", "w1"])
        self.assertEqual(code, 0)
        ctype, params, _ = cli.sent[-1]
        self.assertEqual(ctype, "connector.register")
        self.assertNotIn("apiKey", json.dumps(params))
        code, _ = cli.run(["connector-use", "--connector-id", "c1",
                           "--workspace-id", "w1", "--task-kind", "voice",
                           "--estimated-credits", "50", "--approved"])
        self.assertEqual(code, 0)
        ctype, params, args = cli.sent[-1]
        self.assertEqual(ctype, "connector.use")
        self.assertEqual(params["estimatedCredits"], 50.0)
        self.assertTrue(args.approved)

    def test_rotation_task_refused_before_send(self):
        cli = CliCapture()
        code, output = cli.run([
            "connector-use", "--connector-id", "c1", "--workspace-id", "w1",
            "--task-kind", "voice", "--estimated-credits", "0",
            "--task", "quota khatam ho to account badal do"])
        self.assertEqual(code, pc_agent.EXIT_POLICY)
        self.assertEqual(cli.sent, [])
        self.assertIn("account_rotation_evasion", output)


if __name__ == "__main__":
    unittest.main()
