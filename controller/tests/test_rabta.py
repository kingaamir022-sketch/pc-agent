"""Rabta stability v0.6.2: online intezar, duplicate par result poll."""
import time
import unittest
from unittest import mock

import os
import sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent


class TestWaitDeviceOnline(unittest.TestCase):
    def test_online_foran_true(self):
        with mock.patch.object(
                pc_agent, "http_json",
                return_value=(200, [{"deviceId": "d1", "online": True}])):
            self.assertTrue(pc_agent._wait_device_online(
                "http://relay", "d1", time.monotonic() + 30))

    def test_offline_phir_online(self):
        jawab = iter([
            (200, [{"deviceId": "d1", "online": False}]),
            (200, [{"deviceId": "d1", "online": False}]),
            (200, [{"deviceId": "d1", "online": True}]),
        ])
        with mock.patch.object(pc_agent, "http_json",
                               side_effect=lambda *a, **k: next(jawab)), \
                mock.patch.object(pc_agent.time, "sleep", lambda s: None):
            self.assertTrue(pc_agent._wait_device_online(
                "http://relay", "d1", time.monotonic() + 30))

    def test_device_hi_nahi_to_intezar_nahi(self):
        with mock.patch.object(
                pc_agent, "http_json",
                return_value=(200, [{"deviceId": "doosra",
                                      "online": True}])):
            self.assertFalse(pc_agent._wait_device_online(
                "http://relay", "d1", time.monotonic() + 30))

    def test_relay_jawab_na_de_to_false(self):
        with mock.patch.object(
                pc_agent, "http_json",
                side_effect=pc_agent.ControllerError("band hai")):
            self.assertFalse(pc_agent._wait_device_online(
                "http://relay", "d1", time.monotonic() + 30))


if __name__ == "__main__":
    unittest.main()
