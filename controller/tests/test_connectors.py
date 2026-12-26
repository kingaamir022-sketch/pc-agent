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


class TestChannelsV072(unittest.TestCase):
    def test_channel_badlao_local_only_list_remote(self):
        for ctype in ("channel.create", "channel.rename",
                      "channel.delete", "channel.select"):
            decision = policy.check_secret_in_chat(
                "channel banao", ctype, {"name": "History Channel"})
            self.assertFalse(decision.allowed, ctype)
        self.assertTrue(policy.check_secret_in_chat(
            "channels dekho", "channel.list", {}).allowed)

    def test_voice_channel_mana(self):
        for ctype in ("channel.list", "channel.create"):
            self.assertFalse(policy.check_voice(ctype, {}).allowed)

    def test_cli_channel_options(self):
        parser = pc_agent.build_parser()
        args = parser.parse_args(
            ["pipeline-create", "--channel", "History Channel"])
        self.assertEqual("History Channel", args.channel)
        args = parser.parse_args(
            ["connector-choose", "--purpose", "script",
             "--channel", "Quiz Channel"])
        self.assertEqual("Quiz Channel", args.channel)
        args = parser.parse_args(["channel-list"])
        self.assertTrue(callable(args.func))


class TestChannelsV073(unittest.TestCase):
    def test_calendar_remote_voice_mana(self):
        self.assertTrue(policy.check_secret_in_chat(
            "calendar dekho", "channel.calendar", {}).allowed)
        self.assertFalse(
            policy.check_voice("channel.calendar", {}).allowed)
        self.assertIsNone(
            policy.classify_permission("channel.calendar", {}, None))

    def test_cli_search_calendar_schedule_options(self):
        parser = pc_agent.build_parser()
        args = parser.parse_args(["channel-list", "--search", "hist"])
        self.assertEqual("hist", args.search)
        args = parser.parse_args(
            ["channel-calendar", "--production-date", "2026-12-31"])
        self.assertEqual("2026-12-31", args.production_date)
        args = parser.parse_args(
            ["pipeline-create", "--channel", "Quiz Channel",
             "--upload-date", "2027-01-10", "--confirm-channel"])
        self.assertEqual("2027-01-10", args.upload_date)
        self.assertTrue(args.confirm_channel)


class TestDirectVoiceV074(unittest.TestCase):
    def test_voice_commands_remote_ok_voice_origin_mana(self):
        for ctype in ("voice.directPlan", "voice.save"):
            self.assertTrue(policy.check_secret_in_chat(
                "voice banao", ctype, {}).allowed, ctype)
            self.assertFalse(
                policy.check_voice(ctype, {}).allowed, ctype)
        self.assertIsNone(policy.classify_permission(
            "voice.directPlan", {}, None))

    def test_cli_voice_options(self):
        parser = pc_agent.build_parser()
        args = parser.parse_args(
            ["voice-plan", "--channel", "Quiz Channel",
             "--upload-date", "2027-01-10", "--include-chunks"])
        self.assertEqual("Quiz Channel", args.channel)
        self.assertTrue(args.include_chunks)
        args = parser.parse_args(
            ["voice-save", "--channel", "Quiz Channel",
             "--source-path", "C:/Downloads/voice.mp3",
             "--destination-root", "C:/Videos",
             "--upload-date", "2027-01-10"])
        self.assertEqual("C:/Videos", args.destination_root)
