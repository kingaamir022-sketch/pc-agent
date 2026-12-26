"""Connectors v0.6.7: catalog CLI + policy mirror pins."""
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent
import policy


class TestConnectorPolicyMirror(unittest.TestCase):
    def test_connect_disconnect_local_only(self):
        # Connect tasdeeq sirf app se; remote/chat se mana.
        for ctype in ("connector.connect", "connector.disconnect"):
            decision = policy.check_secret_in_chat(
                "Claude connect karo", ctype, {"platform": "claude"})
            self.assertFalse(decision.allowed, ctype)

    def test_catalog_choose_test_remote_ok(self):
        for ctype, params in (
                ("connector.catalog", {}),
                ("connector.choose", {"purpose": "script"}),
                ("connector.test", {"platform": "claude"})):
            decision = policy.check_secret_in_chat(
                "halat dekho", ctype, params)
            self.assertTrue(decision.allowed, ctype)

    def test_voice_connector_mana(self):
        # Voice par connector kaam mana (agent bhi yahi enforce karta).
        for ctype in ("connector.catalog", "connector.choose",
                      "connector.test", "connector.connect"):
            decision = policy.check_voice(ctype, {})
            self.assertFalse(decision.allowed, ctype)

    def test_permission_category_none(self):
        for ctype in ("connector.catalog", "connector.connect",
                      "connector.disconnect", "connector.test",
                      "connector.choose"):
            self.assertIsNone(
                policy.classify_permission(ctype, {}, None), ctype)

    def test_cli_commands_maujood(self):
        parser = pc_agent.build_parser()
        for argv in (["connector-catalog"],
                     ["connector-choose", "--purpose", "script"],
                     ["connector-test", "--platform", "claude"]):
            args = parser.parse_args(argv)
            self.assertTrue(callable(args.func), argv)


if __name__ == "__main__":
    unittest.main()
