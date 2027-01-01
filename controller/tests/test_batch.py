"""Speed v0.6.4: gui.batch helpers, policy mirror, screenshot save."""
import base64
import json
import os
import tempfile
import unittest
from types import SimpleNamespace
from unittest import mock

import sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent
import policy


class TestGuiBatchHelpers(unittest.TestCase):
    def test_builders_tartib(self):
        actions = [
            pc_agent.gui_click(100, 200),
            pc_agent.gui_type("Journey"),
            pc_agent.gui_hotkey("ctrl", "s"),
            pc_agent.gui_wait(500),
            pc_agent.gui_screenshot(),
        ]
        params = pc_agent.build_gui_batch(actions, task="video banao")
        self.assertEqual(
            ["click", "type", "hotkey", "wait", "screenshot"],
            [a["action"] for a in params["actions"]])
        self.assertEqual("video banao", params["task"])
        # Screenshot default fast.
        self.assertTrue(params["actions"][-1]["fast"])

    def test_gui_click_image(self):
        # Screenshot result se image/region dims jate hain,
        # physical hisaab agent app karti hai.
        shot = {"width": 400, "height": 300,
                "regionWidth": 800, "regionHeight": 600,
                "originX": 100, "originY": 200}
        action = pc_agent.gui_click_image(100, 50, shot)
        self.assertEqual(
            {"action": "click", "imageX": 100, "imageY": 50,
             "imageWidth": 400, "imageHeight": 300,
             "regionWidth": 800, "regionHeight": 600,
             "originX": 100, "originY": 200,
             "button": "left", "count": 1}, action)

    def test_region_screenshot(self):
        action = pc_agent.gui_screenshot(x=10, y=20, width=400,
                                         height=300)
        self.assertEqual(
            {"action": "screenshot", "fast": True, "x": 10, "y": 20,
             "width": 400, "height": 300}, action)

    def test_hadd(self):
        with self.assertRaises(pc_agent.ControllerError):
            pc_agent.build_gui_batch([])
        with self.assertRaises(pc_agent.ControllerError):
            pc_agent.build_gui_batch(
                [pc_agent.gui_wait(0)] * 51)

    def test_policy_category_mirror(self):
        params = pc_agent.build_gui_batch(
            [pc_agent.gui_click(1, 2)], task="CapCut video banao")
        self.assertEqual(
            "video_editing",
            policy.classify_permission("gui.batch", params,
                                       "CapCut video banao"))
        reply = {"actions": [pc_agent.gui_type("shukriya")],
                 "replyText": "shukriya"}
        self.assertEqual(
            "comment_reply",
            policy.classify_permission("gui.batch", reply, None))

    def test_cli_parser(self):
        args = pc_agent.build_parser().parse_args([
            "gui-batch", "--actions",
            '[{"action":"click","x":1,"y":2}]',
            "--task", "test", "--save-screenshot", "/tmp/x.jpg"])
        self.assertIs(args.func, pc_agent.cmd_gui_batch)
        self.assertEqual("/tmp/x.jpg", args.save_screenshot)

    def test_work_params_poora_task(self):
        # v0.10.7: work-name/step/final patti ke liye params.
        args = pc_agent.build_parser().parse_args([
            "gui-batch", "--actions",
            '[{"action":"wait","ms":1}]',
            "--work-name", "Poora task",
            "--work-step", "Dashboard",
            "--work-final"])
        params = pc_agent._apply_work_params(
            pc_agent.build_gui_batch(
                [{"action": "wait", "ms": 1}]), args)
        self.assertEqual("Poora task", params["workName"])
        self.assertEqual("Dashboard", params["workStep"])
        self.assertTrue(params["workFinal"])
        send = pc_agent.build_parser().parse_args([
            "send", "--type", "mouse.click",
            "--params", '{"x":1,"y":2}',
            "--work-name", "Poora task"])
        self.assertEqual("Poora task", send.work_name)
        self.assertFalse(send.work_final)

    def test_batch_screenshot_save(self):
        jpeg = b"\xff\xd8\xff" + b"x" * 50
        result = {
            "id": "1", "ok": True,
            "data": {"ok": True, "completed": 2, "total": 2,
                     "results": [
                         {"index": 0, "action": "click", "ok": True,
                          "data": {"clicked": True}},
                         {"index": 1, "action": "screenshot",
                          "ok": True,
                          "data": {"format": "jpeg", "width": 960,
                                   "height": 540,
                                   "imageBase64": base64.b64encode(
                                       jpeg).decode()}},
                     ]},
            "error": None, "durationMs": 5,
        }
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "shot.jpg")
            args = SimpleNamespace(save_screenshot=path,
                                   save_evidence=None)
            with mock.patch.object(pc_agent, "_print_json") as printed:
                code = pc_agent._emit_result(args, result,
                                             command_type="gui.batch")
            self.assertEqual(pc_agent.EXIT_OK, code)
            with open(path, "rb") as handle:
                self.assertEqual(jpeg, handle.read())
            shown = printed.call_args[0][0]
            self.assertEqual(path, shown["data"]["screenshotPath"])
            self.assertNotIn("imageBase64", shown["data"])
            # Printed JSON chhota rehta hai (tasveer file mein hai).
            self.assertLess(len(json.dumps(shown)), 2000)


if __name__ == "__main__":
    unittest.main()
