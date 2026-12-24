import base64
import hashlib
import os
import sys
import time
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

import crypto  # noqa: E402
from rsa_test_key import make_test_rsa_keypair, sign_pkcs1_sha256, spki_der  # noqa: E402


class TestChaCha20Poly1305(unittest.TestCase):
    def test_rfc8439_a5_vector(self):
        key = bytes.fromhex(
            "808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f")
        nonce = bytes.fromhex("070000004041424344454647")
        aad = bytes.fromhex("50515253c0c1c2c3c4c5c6c7")
        plaintext = (
            b"Ladies and Gentlemen of the class of '99: If I could offer you "
            b"only one tip for the future, sunscreen would be it.")
        self.assertEqual(len(plaintext), 114)
        sealed = crypto.chacha20_poly1305_encrypt(key, nonce, plaintext, aad)
        ciphertext, tag = sealed[:-16], sealed[-16:]
        # NOTE: PROTOCOL.md section 2 prints the prefix as
        # d31a8d34648d60db... -- that is a one-byte typo in the spec
        # (648d instead of 648e).  The correct RFC 8439 A.5 ciphertext,
        # verified against an independent implementation (Node/OpenSSL
        # chacha20-poly1305), starts d31a8d34648e60db..., and its tag
        # matches the tag printed in the spec exactly.
        self.assertTrue(ciphertext.hex().startswith("d31a8d34648e60db7b86afbc53ef7ec2"))
        self.assertEqual(tag.hex(), "1ae10b594f09e26a7e902ecbd0600691")
        self.assertEqual(
            crypto.chacha20_poly1305_decrypt(key, nonce, sealed, aad), plaintext)

    def test_round_trip_empty_and_large(self):
        key, nonce = os.urandom(32), os.urandom(12)
        for plaintext in (b"", b"x", os.urandom(100000)):
            sealed = crypto.chacha20_poly1305_encrypt(key, nonce, plaintext, b"aad")
            self.assertEqual(
                crypto.chacha20_poly1305_decrypt(key, nonce, sealed, b"aad"), plaintext)

    def test_tamper_and_wrong_aad_rejected(self):
        key, nonce = os.urandom(32), os.urandom(12)
        sealed = bytearray(crypto.chacha20_poly1305_encrypt(key, nonce, b"hello", b"aad"))
        sealed[0] ^= 1
        with self.assertRaises(crypto.EnvelopeError):
            crypto.chacha20_poly1305_decrypt(key, nonce, bytes(sealed), b"aad")
        sealed2 = crypto.chacha20_poly1305_encrypt(key, nonce, b"hello", b"aad")
        with self.assertRaises(crypto.EnvelopeError):
            crypto.chacha20_poly1305_decrypt(key, nonce, sealed2, b"other")


class TestPairingPayload(unittest.TestCase):
    def test_round_trip(self):
        secret = os.urandom(32)
        payload = crypto.make_pairing_payload("ABCD-EFGH", "Muse", secret)
        self.assertEqual(set(payload), {"salt", "nonce", "ciphertext"})
        self.assertEqual(len(base64.b64decode(payload["salt"])), 16)
        self.assertEqual(len(base64.b64decode(payload["nonce"])), 12)
        opened = crypto.decrypt_pairing_payload("abcdefgh", payload)
        self.assertEqual(opened["controllerName"], "Muse")
        self.assertEqual(base64.b64decode(opened["sharedSecret"]), secret)

    def test_wrong_code_rejected(self):
        payload = crypto.make_pairing_payload("ABCD-EFGH", "Muse", os.urandom(32))
        with self.assertRaises(crypto.EnvelopeError):
            crypto.decrypt_pairing_payload("WXYZ-2345", payload)


class TestEnvelope(unittest.TestCase):
    def setUp(self):
        self.secret = os.urandom(32)
        self.device_id = "11111111-2222-3333-4444-555555555555"

    def test_round_trip(self):
        env = crypto.build_envelope(
            "command", self.device_id, self.secret,
            {"id": "x", "type": "mouse.click", "params": {"x": 10, "y": 20}},
            env_id="x")
        opened = crypto.verify_and_decrypt_envelope(
            env, self.secret, expected_kind="command",
            expected_device_id=self.device_id)
        self.assertEqual(opened["type"], "mouse.click")
        self.assertEqual(env["v"], 1)

    def test_tampered_ciphertext_fails_mac(self):
        env = crypto.build_envelope("command", self.device_id, self.secret, {"id": "x"})
        raw = bytearray(base64.b64decode(env["ciphertext"]))
        raw[0] ^= 1
        env["ciphertext"] = base64.b64encode(bytes(raw)).decode()
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(env, self.secret)

    def test_tampered_mac_and_wrong_secret(self):
        env = crypto.build_envelope("result", self.device_id, self.secret, {"id": "x"})
        bad = dict(env, mac=base64.b64encode(b"\x00" * 32).decode())
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(bad, self.secret)
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(env, os.urandom(32))

    def test_replay_timestamp_window(self):
        old = crypto.build_envelope(
            "command", self.device_id, self.secret, {"id": "x"},
            ts=int(time.time()) - 121)
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(old, self.secret)
        future = crypto.build_envelope(
            "command", self.device_id, self.secret, {"id": "x"},
            ts=int(time.time()) + 121)
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(future, self.secret)

    def test_replay_duplicate_id(self):
        env = crypto.build_envelope("command", self.device_id, self.secret, {"id": "x"})
        seen = set()
        crypto.verify_and_decrypt_envelope(env, self.secret, seen_ids=seen)
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(env, self.secret, seen_ids=seen)

    def test_origin_authenticated_tamper_fails(self):
        env = crypto.build_envelope(
            "command", self.device_id, self.secret,
            {"id": "x", "type": "file.delete", "origin": "voice"},
            origin="voice")
        self.assertEqual(env["origin"], "voice")
        opened = crypto.verify_and_decrypt_envelope(env, self.secret)
        self.assertEqual(opened["origin"], "voice")
        # Flipping voice -> chat in transit breaks MAC/AAD.
        flipped = dict(env, origin="chat")
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(flipped, self.secret)

    def test_kind_and_device_mismatch(self):
        env = crypto.build_envelope("command", self.device_id, self.secret, {"id": "x"})
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(env, self.secret, expected_kind="result")
        with self.assertRaises(crypto.EnvelopeError):
            crypto.verify_and_decrypt_envelope(
                env, self.secret, expected_device_id="some-other-device")


class TestRsaHelloVerify(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # TEST ONLY keypair, generated in-test; never used anywhere else.
        cls.n, cls.e, cls.d = make_test_rsa_keypair()
        cls.der = spki_der(cls.n, cls.e)

    def test_parse_spki(self):
        n, e = crypto.parse_rsa_spki_der(self.der)
        self.assertEqual((n, e), (self.n, self.e))

    def test_verify_good_and_bad_signature(self):
        message = b"pc-agent-hello-v1|device-1|AAAA"
        signature = sign_pkcs1_sha256(self.n, self.d, message)
        self.assertTrue(crypto.verify_rsa_pkcs1_sha256(self.der, message, signature))
        self.assertFalse(crypto.verify_rsa_pkcs1_sha256(self.der, b"other", signature))
        bad = bytearray(signature)
        bad[-1] ^= 1
        self.assertFalse(crypto.verify_rsa_pkcs1_sha256(self.der, message, bytes(bad)))

    def test_verify_device_hello(self):
        public_b64 = base64.b64encode(self.der).decode()
        hello = {"deviceId": "device-1", "deviceName": "Test PC",
                 "appVersion": "0.1.0", "publicKey": public_b64}
        message = f"pc-agent-hello-v1|device-1|{public_b64}".encode()
        signature_b64 = base64.b64encode(
            sign_pkcs1_sha256(self.n, self.d, message)).decode()
        self.assertTrue(crypto.verify_device_hello(hello, signature_b64))
        # Signature for a different deviceId must not verify.
        other = dict(hello, deviceId="device-2")
        self.assertFalse(crypto.verify_device_hello(other, signature_b64))
        self.assertFalse(crypto.verify_device_hello(hello, "not-base64!!"))

    def test_reject_non_rsa_and_garbage_der(self):
        with self.assertRaises(crypto.EnvelopeError):
            crypto.parse_rsa_spki_der(b"\x30\x03\x02\x01\x05")
        self.assertFalse(crypto.verify_rsa_pkcs1_sha256(b"garbage", b"m", b"s" * 64))


if __name__ == "__main__":
    unittest.main()
