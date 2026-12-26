"""Bari result reply kat jaye to Range resume + dobara poll (screenshot)."""
import base64
import http.client
import json
import os
import tempfile
import unittest
from unittest import mock

import sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
sys.path.insert(0, os.path.dirname(__file__))

import pc_agent


class FakeResponse:
    def __init__(self, status, body: bytes, headers=None, cut_at=None):
        self.status = status
        self._body = body
        self.headers = headers or {}
        self._cut_at = cut_at
        self._pos = 0

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        return False

    def read(self, amt=-1):
        if self._cut_at is not None and self._pos >= self._cut_at:
            raise http.client.IncompleteRead(b"", len(self._body) - self._pos)
        end = len(self._body) if amt < 0 else min(len(self._body), self._pos + amt)
        if self._cut_at is not None:
            end = min(end, self._cut_at)
        chunk = self._body[self._pos:end]
        self._pos = end
        if self._cut_at is not None and self._pos >= self._cut_at \
                and self._pos < len(self._body):
            # Agli read par IncompleteRead, is chunk ke saath nahi.
            pass
        return chunk


class TestRangeResume(unittest.TestCase):
    def setUp(self):
        self.payload = {"envelope": {"ciphertext": "x" * 200_000}}
        self.raw = json.dumps(self.payload).encode()

    def test_kati_reply_range_se_puri(self):
        cut = 137_429
        requests = []

        def fake_urlopen(request, timeout=None):
            requests.append(request)
            rng = request.headers.get("Range")
            if rng is None:
                return FakeResponse(
                    200, self.raw,
                    {"Content-Length": str(len(self.raw))}, cut_at=cut)
            start = int(rng.removeprefix("bytes=").removesuffix("-"))
            self.assertEqual(start, cut)
            return FakeResponse(
                206, self.raw[start:],
                {"Content-Range": f"bytes {start}-{len(self.raw)-1}/{len(self.raw)}",
                 "Content-Length": str(len(self.raw) - start)})

        with mock.patch.object(pc_agent.urllib.request, "urlopen", fake_urlopen), \
                mock.patch.object(pc_agent.time, "sleep", lambda s: None):
            status, parsed = pc_agent.http_json(
                "GET", "http://relay/devices/d/results/c")
        self.assertEqual(status, 200)
        self.assertEqual(parsed, self.payload)
        self.assertEqual(len(requests), 2)

    def test_range_na_mane_to_shuru_se(self):
        cut = 50_000
        calls = {"n": 0}

        def fake_urlopen(request, timeout=None):
            calls["n"] += 1
            if calls["n"] == 1:
                return FakeResponse(
                    200, self.raw,
                    {"Content-Length": str(len(self.raw))}, cut_at=cut)
            # Server Range ignore karke poori body 200 deta hai.
            return FakeResponse(
                200, self.raw, {"Content-Length": str(len(self.raw))})

        with mock.patch.object(pc_agent.urllib.request, "urlopen", fake_urlopen), \
                mock.patch.object(pc_agent.time, "sleep", lambda s: None):
            status, parsed = pc_agent.http_json(
                "GET", "http://relay/devices/d/results/c")
        self.assertEqual((status, parsed), (200, self.payload))

    def test_connection_error_par_dobara_koshish(self):
        calls = {"n": 0}

        def fake_urlopen(request, timeout=None):
            calls["n"] += 1
            if calls["n"] < 3:
                raise ConnectionResetError("reset")
            return FakeResponse(
                200, self.raw, {"Content-Length": str(len(self.raw))})

        with mock.patch.object(pc_agent.urllib.request, "urlopen", fake_urlopen), \
                mock.patch.object(pc_agent.time, "sleep", lambda s: None):
            status, parsed = pc_agent.http_json(
                "GET", "http://relay/devices/d/results/c")
        self.assertEqual((status, parsed), (200, self.payload))
        self.assertEqual(calls["n"], 3)


class TestScreenshotVerify(unittest.TestCase):
    def _args(self, path):
        args = mock.Mock()
        args.save_evidence = None
        args.save_screenshot = path
        return args

    def test_screenshot_size_verify_aur_bytes(self):
        image = b"\xff\xd8\xff" + b"j" * 1000
        result = {"ok": True, "data": {
            "format": "jpeg", "width": 1280, "height": 720,
            "imageBase64": base64.b64encode(image).decode()}}
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "shot.jpg")
            with mock.patch.object(pc_agent, "_print_json") as printed:
                code = pc_agent._emit_result(self._args(path), result)
            self.assertEqual(code, pc_agent.EXIT_OK)
            self.assertEqual(os.path.getsize(path), len(image))
            data = printed.call_args[0][0]["data"]
            self.assertEqual(data["screenshotBytes"], len(image))
            self.assertNotIn("imageBase64", data)

    def test_adhoori_screenshot_refuse(self):
        result = {"ok": True, "data": {
            "format": "jpeg",
            "imageBase64": base64.b64encode(b"not-a-jpeg").decode()}}
        with tempfile.TemporaryDirectory() as tmp:
            with self.assertRaises(pc_agent.ControllerError):
                pc_agent._emit_result(
                    self._args(os.path.join(tmp, "shot.jpg")), result)


if __name__ == "__main__":
    unittest.main()
