"""Rukna-report v0.9.7: wajah/kahan/ho gaya/baqi/agla step,
read-only mehfooz dobara koshish, badalne wala andha dobara nahi."""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent


class TestStopReport(unittest.TestCase):
    def test_report_poori(self):
        r = pc_agent.stop_report("device_offline", "mouse.click",
                                 "25s intezar")
        self.assertTrue(r["stopped"])
        self.assertIn("offline", r["reason"])
        self.assertIn("Kaam ruk gaya", r["report"])
        self.assertIn("Agla step", r["report"])
        self.assertTrue(r["retrySafe"])
        self.assertTrue(r["resumeSafe"])

    def test_login_report_password_chat_nahi(self):
        r = pc_agent.stop_report("login_required", "kaam")
        self.assertIn("password chat mein kabhi nahi",
                      r["nextStep"])
        self.assertFalse(r["retrySafe"])

    def test_read_only_timeout_dobara(self):
        calls = []

        def fake_once(args, config, command_type, params, direct):
            calls.append(command_type)
            if len(calls) == 1:
                raise pc_agent.ControllerError(
                    "timeout", report=pc_agent.stop_report(
                        "timeout", command_type))
            return {"ok": True, "data": {}}

        with mock.patch.object(pc_agent, "_send_once", fake_once):
            out = pc_agent._send_and_wait(
                None, {}, "screen.screenshot", {}, None)
        self.assertTrue(out["ok"])
        self.assertEqual(len(calls), 2)

    def test_badalne_wala_andha_dobara_nahi(self):
        calls = []

        def fake_once(args, config, command_type, params, direct):
            calls.append(command_type)
            raise pc_agent.ControllerError(
                "timeout", report=pc_agent.stop_report(
                    "timeout", command_type))

        with mock.patch.object(pc_agent, "_send_once", fake_once):
            with self.assertRaises(pc_agent.ControllerError) as cm:
                pc_agent._send_and_wait(
                    None, {}, "mouse.click", {}, None)
        self.assertEqual(len(calls), 1)
        self.assertTrue(cm.exception.report["stopped"])

    def test_emit_result_report_jodta_hai(self):
        import io
        import json
        from contextlib import redirect_stdout

        class Args:
            save_evidence = None
            save_screenshot = None

        buf = io.StringIO()
        with redirect_stdout(buf):
            code = pc_agent._emit_result(Args(), {
                "ok": False,
                "error": {"code": "timeout",
                          "message": "atak gaya"},
                "data": {"completed": 2, "total": 5},
            }, command_type="gui.batch")
        self.assertEqual(code, pc_agent.EXIT_COMMAND_ERROR)
        out = json.loads(buf.getvalue())
        self.assertIn("2/5 ho gaya", out["report"]["done"])


if __name__ == "__main__":
    unittest.main()
