"""v0.11.0 element-first operator: ui.* + pc.search controller."""
import base64
import json
import os
import sys
import tempfile
import unittest
from types import SimpleNamespace
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent
import policy


class TestUiParser(unittest.TestCase):
    def parse(self, argv):
        return pc_agent.build_parser().parse_args(argv)

    def test_ui_commands_exist(self):
        for argv in (
            ["ui-digest"],
            ["ui-find", "--name", "Settings"],
            ["ui-click", "--name", "Settings", "--role", "Button"],
            ["ui-type", "--name", "Search", "--text", "hi",
             "--clear"],
            ["ui-select", "--name", "Updates"],
            ["ui-toggle", "--name", "Dark"],
            ["ui-wait", "--name", "Done", "--wait-ms", "5000"],
            ["ui-batch", "--steps",
             '[{"action":"click","name":"Settings"}]'],
            ["pc-search", "--query", "capcut"],
        ):
            args = self.parse(argv)
            self.assertTrue(callable(args.func), argv)

    def test_query_params(self):
        args = self.parse(
            ["ui-click", "--name-contains", "Set",
             "--role", "Button", "--index", "2"])
        self.assertEqual(
            {"nameContains": "Set", "controlType": "Button",
             "index": 2},
            pc_agent.ui_query_params(args))

    def test_ui_batch_hadd(self):
        with self.assertRaises(pc_agent.ControllerError):
            pc_agent.build_ui_batch([])
        with self.assertRaises(pc_agent.ControllerError):
            pc_agent.build_ui_batch(
                [{"action": "wait", "ms": 0}] * 51)
        params = pc_agent.build_ui_batch(
            [{"action": "click", "name": "Settings"}],
            task="settings kholo")
        self.assertEqual("settings kholo", params["task"])

    def test_read_only_retry_classification(self):
        self.assertIn("ui.digest", pc_agent.READ_ONLY_COMMANDS)
        self.assertIn("ui.find", pc_agent.READ_ONLY_COMMANDS)
        self.assertIn("pc.search", pc_agent.READ_ONLY_COMMANDS)
        for changing in ("ui.click", "ui.type", "ui.batch",
                         "ui.wait"):
            self.assertNotIn(changing,
                             pc_agent.READ_ONLY_COMMANDS)

    def test_policy_categories(self):
        self.assertIsNone(policy.classify_permission(
            "ui.digest", {}, None))
        self.assertIsNone(policy.classify_permission(
            "pc.search", {"query": "capcut"}, None))
        self.assertEqual("comment_reply",
                         policy.classify_permission(
                             "ui.type",
                             {"text": "shukriya",
                              "replyText": "shukriya"}, None))
        self.assertEqual("video_editing",
                         policy.classify_permission(
                             "ui.batch", {"steps": []},
                             "CapCut video banao"))


class TestNestedScreenshotStrip(unittest.TestCase):
    def test_batch_nested_imagebase64_hatti_hai(self):
        jpeg = b"\xff\xd8\xff" + b"x" * 100
        b64 = base64.b64encode(jpeg).decode()
        result = {
            "ok": False,
            "data": {
                "completed": 1, "total": 2,
                "results": [
                    {"index": 0, "ok": True,
                     "data": {"imageBase64": b64,
                              "format": "jpeg"}},
                ],
                "screenshotOnFail": {"imageBase64": b64,
                                     "format": "jpeg"},
            },
            "error": {"code": "not_found", "message": "nahi mila"},
        }
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "shot.jpg")
            args = SimpleNamespace(save_screenshot=path,
                                   save_evidence=None)
            with mock.patch.object(pc_agent, "_print_json") as pr:
                code = pc_agent._emit_result(
                    args, result, command_type="ui.batch")
            self.assertEqual(pc_agent.EXIT_COMMAND_ERROR, code)
            printed = pr.call_args[0][0]
            blob = json.dumps(printed)
            self.assertNotIn(b64, blob)
            self.assertIn("screenshotPath", blob)
            self.assertTrue(os.path.exists(path))


if __name__ == "__main__":
    unittest.main()
