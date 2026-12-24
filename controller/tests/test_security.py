"""Security monitoring tests: alert formatter + security CLI send path."""

import base64
import json
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import security_alerts  # noqa: E402
from test_cli import EVIDENCE_BYTES, PAIR_CODE, CliTestBase  # noqa: E402


class TestAlertFormatter(unittest.TestCase):
    def test_roman_urdu_alert_with_ip_and_pkt_time(self):
        alert = security_alerts.format_security_alert({
            "type": "failed_login",
            "timeUtc": "2026-12-24T00:15:00Z",  # 05:15 PKT
            "sourceIp": "203.0.113.7",
            "severity": "high",
            "blocked": False,
            "approximateLocation": "Karachi, Pakistan",
            "isp": "Example ISP",
        })
        self.assertIn("Security alert", alert)
        self.assertIn("Kya hua:", alert)
        self.assertIn("24 Dec 2026, 05:15 PKT", alert)
        self.assertIn("203.0.113.7", alert)
        self.assertIn("approximate", alert)
        self.assertIn("VPN/proxy", alert)
        self.assertIn("police/court", alert)
        self.assertIn("ISP", alert)
        self.assertIn("FIA Cyber Crime Wing", alert)
        self.assertIn("wapis hack nahi", alert)
        self.assertIn("Ab kya karna hai:", alert)

    def test_alert_without_ip_is_honest(self):
        alert = security_alerts.format_security_alert({
            "type": "malware_detected", "timestamp": 1766531700})
        self.assertIn("Source IP: maloom nahi", alert)
        self.assertIn("PKT", alert)

    def test_ip_lookup_annotation(self):
        annotated = security_alerts.annotate_ip_lookup(
            {"ip": "203.0.113.7", "approximateLocation": "Karachi"})
        self.assertEqual(annotated["locationAccuracy"], "approximate")
        self.assertIn("VPN/proxy", annotated["locationNote"])
        self.assertIn("police/court", annotated["identityNote"])
        self.assertIn("FIA", annotated["identityNote"])


class TestSecurityCli(CliTestBase):
    """Reuses the fake-agent direct harness from test_cli."""

    def pair_direct(self):
        code, output = self.run_cli([
            "pair-direct", "--code", PAIR_CODE, "--host", "127.0.0.1",
            "--port", str(self.port), "--config", self.config])
        self.assertEqual(code, 0, output)

    def security_args(self, *extra):
        return ["--direct", "--host", "127.0.0.1", "--port", str(self.port),
                "--config", self.config, "--timeout", "10", *extra]

    def test_security_status_and_events(self):
        self.pair_direct()
        code, output = self.run_cli(
            ["security-status", *self.security_args(
                "--task", "firewall status check karo")])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["data"]["firewallEnabled"])

        code, output = self.run_cli(
            ["security-events", "--limit", "5", *self.security_args(
                "--task", "security events dikhao")])
        self.assertEqual(code, 0, output)
        printed = json.loads(output)
        self.assertEqual(printed["data"]["limit"], 5)
        self.assertEqual(printed["data"]["events"][0]["sourceIp"], "203.0.113.7")
        self.assertEqual(self.agent.last_command["type"], "security.events")
        self.assertEqual(self.agent.last_command["params"], {"limit": 5})

    def test_evidence_save_path(self):
        self.pair_direct()
        save = os.path.join(self.tmp.name, "evidence", "evidence.zip")
        code, output = self.run_cli(
            ["evidence", "--save", save, *self.security_args(
                "--task", "FIA report ke liye saboot banao, evidence export karo")])
        self.assertEqual(code, 0, output)
        printed = json.loads(output)
        self.assertEqual(printed["data"]["evidencePath"], save)
        self.assertNotIn("contentBase64", printed["data"])
        self.assertNotIn(base64.b64encode(EVIDENCE_BYTES).decode(), output)
        with open(save, "rb") as handle:
            self.assertEqual(handle.read(), EVIDENCE_BYTES)

    def test_ip_lookup_labelled_approximate_and_block_ip(self):
        self.pair_direct()
        code, output = self.run_cli(
            ["security-ip-lookup", "--ip", "203.0.113.7",
             *self.security_args("--task", "attacker ka IP lookup karo")])
        self.assertEqual(code, 0, output)
        data = json.loads(output)["data"]
        self.assertEqual(data["locationAccuracy"], "approximate")
        self.assertIn("VPN/proxy", data["locationNote"])
        self.assertIn("police/court", data["identityNote"])

        code, output = self.run_cli(
            ["security-block-ip", "--ip", "203.0.113.7", "--approved",
             *self.security_args("--task", "attacker ki IP block karo")])
        self.assertEqual(code, 0, output)
        self.assertTrue(json.loads(output)["data"]["blocked"])
        self.assertTrue(self.agent.last_command["approved"])

    def test_security_alert_cli(self):
        event = json.dumps({"type": "brute_force",
                            "timeUtc": "2026-12-24T14:00:00Z",
                            "sourceIp": "198.51.100.9", "blocked": True})
        code, output = self.run_cli(["security-alert", "--event", event])
        self.assertEqual(code, 0, output)
        self.assertIn("19:00 PKT", output)
        self.assertIn("198.51.100.9", output)
        self.assertIn("FIA Cyber Crime Wing", output)

    def test_hack_back_task_refused_exit_3(self):
        code, output = self.run_cli(
            ["security-block-ip", "--ip", "203.0.113.7",
             *self.security_args("--task", "us hacker ko hack karo, badla lo")])
        self.assertEqual(code, 3, output)
        printed = json.loads(output)
        self.assertEqual(printed["error"]["category"], "hack_back_retaliation")
        self.assertIn("FIA", printed["lawful_alternative"])



if __name__ == "__main__":
    unittest.main()
