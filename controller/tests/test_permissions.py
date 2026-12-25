"""Permission center (Ijazat v0.5.0): controller mirror.

Agent asal gate hai (C# tests pin karte hain); yahan classify,
OFF mana, comment policy, custom mana aur permissions CLI pin hai.
Ijazat badalna (permission.set) controller se kabhi nahi jata.
"""

import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import policy  # noqa: E402
from test_tasks import CliCapture  # noqa: E402


class TestClassify(unittest.TestCase):
    def test_categories(self):
        cases = [
            ("app.open", {"target": "CapCut"}, None, "video_editing"),
            ("app.open", {"target": "Chrome"}, None, "chrome_web"),
            ("app.open", {"target": "Notepad"}, None, "apps"),
            ("mouse.click", {"x": 1, "y": 2}, "profile dekho",
             "profiles_pages_view"),
            ("keyboard.type", {"replyText": "Shukriya"}, None,
             "comment_reply"),
            ("power.shutdown", {}, None, "pc_power"),
            ("file.mkdir", {"path": "C:/x"}, None, "files_folders"),
            ("shell.run", {"script": "curl https://e.com/f.zip"}, None,
             "downloads_uploads"),
            ("shell.run", {"script": "Get-Date"}, None, "pc_settings"),
            ("system.info", {}, None, "system_repair"),
            ("task.create", {"title": "CapCut mein video edit karo"},
             None, "video_editing"),
            ("task.create",
             {"title": "Page par comments ka reply do"}, None,
             "comment_reply"),
            ("status.ping", {}, None, None),
            ("permission.status", {}, None, None),
        ]
        for ctype, params, task, expected in cases:
            self.assertEqual(
                expected,
                policy.classify_permission(ctype, params, task),
                ctype)

    def test_explicit_category_wins_unknown_ignored(self):
        self.assertEqual("apps", policy.classify_permission(
            "app.open",
            {"target": "CapCut", "permissionCategory": "apps"}))
        self.assertEqual("video_editing", policy.classify_permission(
            "app.open",
            {"target": "CapCut", "permissionCategory": "bogus"}))


class TestCheckPermission(unittest.TestCase):
    def test_off_refused_with_ijazat_hint(self):
        decision = policy.check_permission(
            "video_editing", {"video_editing": False})
        self.assertFalse(decision.allowed)
        self.assertEqual("permission_off:video_editing",
                         decision.category)
        self.assertIn("Ijazat", decision.explanation_roman_urdu)

    def test_on_and_unknown_state_allowed(self):
        self.assertTrue(policy.check_permission(
            "video_editing", {"video_editing": True}).allowed)
        self.assertTrue(policy.check_permission(
            "video_editing", None).allowed)

    def test_check_command_injects_category_and_refuses_off(self):
        params = {"target": "CapCut"}
        decision = policy.check_command(
            "video edit karo", "app.open", params,
            permissions={"video_editing": False})
        self.assertFalse(decision.allowed)
        self.assertEqual("video_editing",
                         params["permissionCategory"])

    def test_permission_set_local_only_status_ok(self):
        self.assertFalse(policy.check_command(
            "ijazat band karo", "permission.set", {}).allowed)
        self.assertTrue(policy.check_command(
            None, "permission.status", {}).allowed)
        self.assertFalse(policy.check_voice(
            "permission.set", {}).allowed)


class TestCommentPolicy(unittest.TestCase):
    def test_clean_allowed_spam_refused(self):
        self.assertTrue(policy.check_comment_reply(
            "Bohat shukriya, aap ka sawal acha hai!").allowed)
        for reply, category in [
                ("visit www.example.com", "comment_link_spam"),
                ("follow karo please", "comment_cta_spam"),
                ("whatsapp 03001234567", "comment_contact_spam"),
                ("100% guarantee result", "comment_false_claim"),
                ("tum bewakoof ho", "comment_abuse")]:
            decision = policy.check_comment_reply(reply)
            self.assertFalse(decision.allowed, reply)
            self.assertEqual(category, decision.category, reply)

    def test_duplicate_refused(self):
        decision = policy.check_comment_reply(
            "Shukriya! Agla hissa kal aayega.",
            recent=["Shukriya! Agla hissa kal aayega."])
        self.assertFalse(decision.allowed)
        self.assertEqual("comment_duplicate", decision.category)


class TestCustomForbidden(unittest.TestCase):
    def test_custom_mana_match(self):
        entries = [{"id": "custom_forbidden_1",
                    "label": "Game kholna",
                    "description": "PC par game nahi",
                    "matchText": "game kholo"}]
        decision = policy.check_custom_forbidden(
            "abhi game kholo", entries)
        self.assertFalse(decision.allowed)
        self.assertIn("Game kholna",
                      decision.explanation_roman_urdu)
        self.assertTrue(policy.check_custom_forbidden(
            "video edit karo", entries).allowed)


class TestPermissionsCli(unittest.TestCase):
    def test_permissions_sends_status(self):
        cli = CliCapture()
        code, _out = cli.run(["permissions"])
        self.assertEqual(0, code)
        self.assertEqual("permission.status", cli.sent[0][0])


if __name__ == "__main__":
    unittest.main()
