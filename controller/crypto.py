"""Cryptography for PC Agent controller (PROTOCOL.md sections 1-2, 6).

Python 3.12 standard library only.  No third-party packages.

Contents:
  * Pure-Python ChaCha20-Poly1305 AEAD (RFC 8439).  Wire convention used
    everywhere in PC Agent: the 16-byte Poly1305 tag is *appended* to the
    ciphertext.
  * PBKDF2-HMAC-SHA256 pairing payload (section 1).
  * Encrypted envelope build / verify (section 2): HMAC-SHA256 verified
    (constant time) before decryption, AAD per spec, replay window.
  * RSA PKCS#1 v1.5 + SHA-256 verification of the device hello signature,
    parsing the SubjectPublicKeyInfo DER with a minimal ASN.1 reader and
    using built-in pow() for the RSA public operation.

Note on performance / side channels: the pure-Python ChaCha20-Poly1305 here
is not constant-time.  That is acceptable for this controller (it runs on
the controller side, keys never leave it, and the alternative would be a
third-party dependency, which the spec forbids), but it should not be
reused as a general-purpose crypto library in hostile environments.
"""

from __future__ import annotations

import base64
import hashlib
import hmac
import json
import os
import struct
import time
import uuid

__all__ = [
    "EnvelopeError",
    "chacha20_poly1305_encrypt",
    "chacha20_poly1305_decrypt",
    "normalize_pairing_code",
    "derive_pairing_key",
    "make_pairing_payload",
    "decrypt_pairing_payload",
    "build_envelope",
    "verify_and_decrypt_envelope",
    "parse_rsa_spki_der",
    "verify_rsa_pkcs1_sha256",
    "verify_device_hello",
    "b64e",
    "b64d",
]

PAIRING_AAD = b"pc-agent-pairing-v1"
REMOTE_HELP_AAD = b"pc-agent-remote-help-v1"
PAIRING_ITERATIONS = 310000
HELLO_PREFIX = "pc-agent-hello-v1|"
ENVELOPE_MAX_BYTES = 12 * 1024 * 1024
REPLAY_WINDOW_SECONDS = 120


class EnvelopeError(ValueError):
    """Raised when an envelope / payload fails verification or decryption."""


def b64e(data: bytes) -> str:
    return base64.b64encode(data).decode("ascii")


def b64d(text: str) -> bytes:
    if not isinstance(text, str):
        raise EnvelopeError("expected base64 string")
    try:
        return base64.b64decode(text.encode("ascii"), validate=True)
    except Exception as exc:  # binascii.Error / UnicodeEncodeError
        raise EnvelopeError("invalid base64") from exc


# ---------------------------------------------------------------------------
# ChaCha20 (RFC 8439 section 2.3/2.4)
# ---------------------------------------------------------------------------

def _rotl32(v: int, c: int) -> int:
    return ((v << c) | (v >> (32 - c))) & 0xFFFFFFFF


def _quarter_round(x: list[int], a: int, b: int, c: int, d: int) -> None:
    x[a] = (x[a] + x[b]) & 0xFFFFFFFF
    x[d] = _rotl32(x[d] ^ x[a], 16)
    x[c] = (x[c] + x[d]) & 0xFFFFFFFF
    x[b] = _rotl32(x[b] ^ x[c], 12)
    x[a] = (x[a] + x[b]) & 0xFFFFFFFF
    x[d] = _rotl32(x[d] ^ x[a], 8)
    x[c] = (x[c] + x[d]) & 0xFFFFFFFF
    x[b] = _rotl32(x[b] ^ x[c], 7)


def _chacha20_block(key: bytes, counter: int, nonce: bytes) -> bytes:
    constants = b"expand 32-byte k"
    state = list(struct.unpack("<4I", constants))
    state += list(struct.unpack("<8I", key))
    state.append(counter & 0xFFFFFFFF)
    state += list(struct.unpack("<3I", nonce))
    working = state[:]
    for _ in range(10):  # 20 rounds = 10 double rounds
        _quarter_round(working, 0, 4, 8, 12)
        _quarter_round(working, 1, 5, 9, 13)
        _quarter_round(working, 2, 6, 10, 14)
        _quarter_round(working, 3, 7, 11, 15)
        _quarter_round(working, 0, 5, 10, 15)
        _quarter_round(working, 1, 6, 11, 12)
        _quarter_round(working, 2, 7, 8, 13)
        _quarter_round(working, 3, 4, 9, 14)
    out = [(working[i] + state[i]) & 0xFFFFFFFF for i in range(16)]
    return struct.pack("<16I", *out)


def _chacha20_xor(key: bytes, nonce: bytes, initial_counter: int, data: bytes) -> bytes:
    result = bytearray(len(data))
    counter = initial_counter
    for offset in range(0, len(data), 64):
        block = _chacha20_block(key, counter, nonce)
        counter += 1
        chunk = data[offset:offset + 64]
        for i, byte in enumerate(chunk):
            result[offset + i] = byte ^ block[i]
    return bytes(result)


# ---------------------------------------------------------------------------
# Poly1305 (RFC 8439 section 2.5)
# ---------------------------------------------------------------------------

def _poly1305_mac(msg: bytes, key: bytes) -> bytes:
    r = int.from_bytes(key[:16], "little") & 0x0FFFFFFC0FFFFFFC0FFFFFFC0FFFFFFF
    s = int.from_bytes(key[16:], "little")
    p = (1 << 130) - 5
    acc = 0
    for offset in range(0, len(msg), 16):
        chunk = msg[offset:offset + 16]
        n = int.from_bytes(chunk, "little") + (1 << (8 * len(chunk)))
        acc = ((acc + n) * r) % p
    tag = (acc + s) & ((1 << 128) - 1)
    return tag.to_bytes(16, "little")


def _pad16(data: bytes) -> bytes:
    remainder = len(data) % 16
    return b"" if remainder == 0 else b"\x00" * (16 - remainder)


def _poly1305_aead_tag(key: bytes, nonce: bytes, aad: bytes, ciphertext: bytes) -> bytes:
    one_time_key = _chacha20_block(key, 0, nonce)[:32]
    mac_data = (
        aad + _pad16(aad)
        + ciphertext + _pad16(ciphertext)
        + struct.pack("<Q", len(aad))
        + struct.pack("<Q", len(ciphertext))
    )
    return _poly1305_mac(mac_data, one_time_key)


def _check_key_nonce(key: bytes, nonce: bytes) -> None:
    if len(key) != 32:
        raise EnvelopeError("ChaCha20-Poly1305 key must be 32 bytes")
    if len(nonce) != 12:
        raise EnvelopeError("ChaCha20-Poly1305 nonce must be 12 bytes")


def chacha20_poly1305_encrypt(key: bytes, nonce: bytes, plaintext: bytes,
                              aad: bytes = b"") -> bytes:
    """Encrypt; returns ciphertext with the 16-byte Poly1305 tag appended."""
    _check_key_nonce(key, nonce)
    ciphertext = _chacha20_xor(key, nonce, 1, plaintext)
    tag = _poly1305_aead_tag(key, nonce, aad, ciphertext)
    return ciphertext + tag


def chacha20_poly1305_decrypt(key: bytes, nonce: bytes, ciphertext_and_tag: bytes,
                              aad: bytes = b"") -> bytes:
    """Decrypt ciphertext+tag; raises EnvelopeError on tag mismatch."""
    _check_key_nonce(key, nonce)
    if len(ciphertext_and_tag) < 16:
        raise EnvelopeError("ciphertext too short")
    ciphertext, tag = ciphertext_and_tag[:-16], ciphertext_and_tag[-16:]
    expected = _poly1305_aead_tag(key, nonce, aad, ciphertext)
    if not hmac.compare_digest(expected, tag):
        raise EnvelopeError("Poly1305 tag verification failed")
    return _chacha20_xor(key, nonce, 1, ciphertext)


# ---------------------------------------------------------------------------
# Pairing payload (section 1)
# ---------------------------------------------------------------------------

def normalize_pairing_code(code: str) -> str:
    """'xxxx-xxxx' -> 'XXXXXXXX' (dash removed, uppercase)."""
    return "".join(ch for ch in str(code).strip().upper() if ch not in "- \t")


def derive_pairing_key(code: str, salt: bytes,
                       iterations: int = PAIRING_ITERATIONS) -> bytes:
    return hashlib.pbkdf2_hmac(
        "sha256", normalize_pairing_code(code).encode("ascii"),
        salt, iterations, dklen=32,
    )


def make_pairing_payload(code: str, controller_name: str, shared_secret: bytes,
                         *, salt: bytes | None = None,
                         nonce: bytes | None = None) -> dict:
    """Build the wire-form pairing payload dict {salt, nonce, ciphertext}."""
    if len(shared_secret) != 32:
        raise EnvelopeError("sharedSecret must be 32 bytes")
    salt = os.urandom(16) if salt is None else salt
    nonce = os.urandom(12) if nonce is None else nonce
    key = derive_pairing_key(code, salt)
    plaintext = json.dumps(
        {"controllerName": controller_name, "sharedSecret": b64e(shared_secret)},
        separators=(",", ":"),
    ).encode("utf-8")
    ciphertext = chacha20_poly1305_encrypt(key, nonce, plaintext, PAIRING_AAD)
    return {"salt": b64e(salt), "nonce": b64e(nonce), "ciphertext": b64e(ciphertext)}


def decrypt_pairing_payload(code: str, payload: dict) -> dict:
    """Inverse of make_pairing_payload (used by tests / fake agent)."""
    try:
        salt = b64d(payload["salt"])
        nonce = b64d(payload["nonce"])
        ciphertext = b64d(payload["ciphertext"])
    except (KeyError, TypeError) as exc:
        raise EnvelopeError("malformed pairing payload") from exc
    key = derive_pairing_key(code, salt)
    plaintext = chacha20_poly1305_decrypt(key, nonce, ciphertext, PAIRING_AAD)
    try:
        obj = json.loads(plaintext.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise EnvelopeError("pairing payload plaintext is not JSON") from exc
    if not isinstance(obj, dict) or "sharedSecret" not in obj:
        raise EnvelopeError("pairing payload missing sharedSecret")
    return obj


def make_remote_help_payload(code: str, controller_name: str,
                             controller_device_name: str, session_id: str,
                             shared_secret: bytes,
                             *, salt: bytes | None = None,
                             nonce: bytes | None = None) -> dict:
    """Remote Help session secret, code-derived key mein lapeta hua.

    Pairing wala hi tareeqa, alag AAD. Relay sirf opaque payload
    dekhta hai; asal ijazat host ki consent screen hai, code nahi.
    """
    if len(shared_secret) != 32:
        raise EnvelopeError("sharedSecret must be 32 bytes")
    salt = os.urandom(16) if salt is None else salt
    nonce = os.urandom(12) if nonce is None else nonce
    key = derive_pairing_key(code, salt)
    plaintext = json.dumps(
        {"controllerName": controller_name,
         "controllerDeviceName": controller_device_name,
         "sessionId": session_id,
         "sharedSecret": b64e(shared_secret)},
        separators=(",", ":"),
    ).encode("utf-8")
    ciphertext = chacha20_poly1305_encrypt(
        key, nonce, plaintext, REMOTE_HELP_AAD)
    return {"salt": b64e(salt), "nonce": b64e(nonce),
            "ciphertext": b64e(ciphertext)}


def decrypt_remote_help_payload(code: str, payload: dict) -> dict:
    """Inverse of make_remote_help_payload (tests / fake host)."""
    try:
        salt = b64d(payload["salt"])
        nonce = b64d(payload["nonce"])
        ciphertext = b64d(payload["ciphertext"])
    except (KeyError, TypeError) as exc:
        raise EnvelopeError("malformed remote-help payload") from exc
    key = derive_pairing_key(code, salt)
    plaintext = chacha20_poly1305_decrypt(
        key, nonce, ciphertext, REMOTE_HELP_AAD)
    obj = json.loads(plaintext.decode("utf-8"))
    if not isinstance(obj, dict) or "sharedSecret" not in obj:
        raise EnvelopeError("remote-help payload missing sharedSecret")
    return obj


_CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"


def remote_help_fingerprint(shared_secret: bytes, session_id: str) -> str:
    """Dono taraf dikhne wala tasdeeqi nishan, masalan 'K7QX-3M9P'."""
    digest = hmac.new(
        shared_secret,
        f"pc-agent-remote-help-fingerprint-v1|{session_id}".encode("ascii"),
        hashlib.sha256).digest()
    chars = "".join(_CODE_ALPHABET[b % len(_CODE_ALPHABET)]
                    for b in digest[:8])
    return f"{chars[:4]}-{chars[4:]}"


# ---------------------------------------------------------------------------
# Encrypted envelope (section 2)
# ---------------------------------------------------------------------------

def _envelope_aad(version: int, kind: str, env_id: str, device_id: str,
                  origin: str, ts: int) -> bytes:
    # Origin (chat|voice) is inside AAD + MAC: flipping it in transit
    # (relay or device side) breaks authentication.
    return f"{version}|{kind}|{env_id}|{device_id}|{origin}|{ts}".encode("ascii")


def _envelope_mac(shared_secret: bytes, version: int, kind: str, env_id: str,
                  device_id: str, origin: str, ts: int, nonce_b64: str,
                  ciphertext_b64: str) -> bytes:
    msg = f"{version}|{kind}|{env_id}|{device_id}|{origin}|{ts}|{nonce_b64}|{ciphertext_b64}"
    return hmac.new(shared_secret, msg.encode("ascii"), hashlib.sha256).digest()


def build_envelope(kind: str, device_id: str, shared_secret: bytes, plaintext_obj,
                   *, env_id: str | None = None, ts: int | None = None,
                   nonce: bytes | None = None, origin: str = "chat") -> dict:
    if kind not in ("command", "result"):
        raise EnvelopeError(f"unknown envelope kind: {kind!r}")
    if len(shared_secret) != 32:
        raise EnvelopeError("sharedSecret must be 32 bytes")
    env_id = env_id or str(uuid.uuid4())
    ts = int(time.time()) if ts is None else int(ts)
    nonce = os.urandom(12) if nonce is None else nonce
    plaintext = json.dumps(plaintext_obj, separators=(",", ":"),
                           ensure_ascii=False).encode("utf-8")
    aad = _envelope_aad(1, kind, env_id, device_id, origin, ts)
    ciphertext = chacha20_poly1305_encrypt(shared_secret, nonce, plaintext, aad)
    nonce_b64, ciphertext_b64 = b64e(nonce), b64e(ciphertext)
    mac = _envelope_mac(shared_secret, 1, kind, env_id, device_id, origin, ts,
                        nonce_b64, ciphertext_b64)
    return {
        "v": 1,
        "kind": kind,
        "id": env_id,
        "deviceId": device_id,
        "origin": origin,
        "ts": ts,
        "nonce": nonce_b64,
        "ciphertext": ciphertext_b64,
        "mac": b64e(mac),
    }


def verify_and_decrypt_envelope(envelope: dict, shared_secret: bytes, *,
                                expected_kind: str | None = None,
                                expected_device_id: str | None = None,
                                now: int | None = None,
                                seen_ids: set | None = None,
                                check_timestamp: bool = True) -> dict:
    """Verify MAC (constant time) before decrypting; enforce replay rules.

    Returns the decrypted plaintext object (a dict).  Raises EnvelopeError
    on any failure.  If ``seen_ids`` is given, duplicate ids are rejected
    and the id is recorded on success (caller prunes after 10 minutes).
    """
    if not isinstance(envelope, dict):
        raise EnvelopeError("envelope is not a JSON object")
    if len(json.dumps(envelope)) > ENVELOPE_MAX_BYTES:
        raise EnvelopeError("envelope exceeds 12 MiB cap")
    try:
        version = envelope["v"]
        kind = envelope["kind"]
        env_id = envelope["id"]
        device_id = envelope["deviceId"]
        ts = envelope["ts"]
        nonce_b64 = envelope["nonce"]
        ciphertext_b64 = envelope["ciphertext"]
        mac_b64 = envelope["mac"]
    except KeyError as exc:
        raise EnvelopeError(f"envelope missing field {exc}") from exc
    if version != 1:
        raise EnvelopeError(f"unsupported envelope version: {version!r}")
    if kind not in ("command", "result"):
        raise EnvelopeError(f"unknown envelope kind: {kind!r}")
    if expected_kind is not None and kind != expected_kind:
        raise EnvelopeError(f"expected kind {expected_kind!r}, got {kind!r}")
    if expected_device_id is not None and device_id != expected_device_id:
        raise EnvelopeError("envelope deviceId does not match paired device")
    if not isinstance(ts, int) or isinstance(ts, bool):
        raise EnvelopeError("envelope ts must be an integer")
    if check_timestamp:
        now = int(time.time()) if now is None else int(now)
        if abs(now - ts) > REPLAY_WINDOW_SECONDS:
            raise EnvelopeError("envelope timestamp outside 120s replay window")
    if seen_ids is not None and env_id in seen_ids:
        raise EnvelopeError("duplicate envelope id (replay)")
    origin = envelope.get("origin") or ""
    # MAC first, constant-time, before any decryption attempt.
    expected_mac = _envelope_mac(shared_secret, version, kind, env_id, device_id,
                                 origin, ts, nonce_b64, ciphertext_b64)
    if not hmac.compare_digest(expected_mac, b64d(mac_b64)):
        raise EnvelopeError("envelope MAC verification failed")
    nonce = b64d(nonce_b64)
    ciphertext = b64d(ciphertext_b64)
    aad = _envelope_aad(version, kind, env_id, device_id, origin, ts)
    plaintext = chacha20_poly1305_decrypt(shared_secret, nonce, ciphertext, aad)
    try:
        obj = json.loads(plaintext.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise EnvelopeError("envelope plaintext is not JSON") from exc
    if not isinstance(obj, dict):
        raise EnvelopeError("envelope plaintext is not a JSON object")
    if seen_ids is not None:
        seen_ids.add(env_id)
    return obj


# ---------------------------------------------------------------------------
# RSA PKCS#1 v1.5 + SHA-256 verify, SPKI DER parsing (section 1 hello)
# ---------------------------------------------------------------------------

class _DerReader:
    """Minimal DER TLV reader: only what SPKI/RSA parsing needs."""

    def __init__(self, data: bytes):
        self.data = data
        self.pos = 0

    def read_tlv(self) -> tuple[int, bytes]:
        if self.pos >= len(self.data):
            raise EnvelopeError("truncated DER")
        tag = self.data[self.pos]
        self.pos += 1
        if tag & 0x1F == 0x1F:
            raise EnvelopeError("multi-byte DER tags not supported")
        if self.pos >= len(self.data):
            raise EnvelopeError("truncated DER length")
        first = self.data[self.pos]
        self.pos += 1
        if first & 0x80:
            num = first & 0x7F
            if num == 0 or num > 4 or self.pos + num > len(self.data):
                raise EnvelopeError("invalid DER length")
            length = int.from_bytes(self.data[self.pos:self.pos + num], "big")
            self.pos += num
        else:
            length = first
        if self.pos + length > len(self.data):
            raise EnvelopeError("truncated DER value")
        value = self.data[self.pos:self.pos + length]
        self.pos += length
        return tag, value

    def expect(self, tag: int) -> bytes:
        actual, value = self.read_tlv()
        if actual != tag:
            raise EnvelopeError(f"DER: expected tag 0x{tag:02x}, got 0x{actual:02x}")
        return value

    def at_end(self) -> bool:
        return self.pos == len(self.data)


# OID 1.2.840.113549.1.1.1 (rsaEncryption), DER value bytes.
_RSA_ENCRYPTION_OID = bytes.fromhex("2a864886f70d010101")
# DigestInfo prefix for SHA-256 (RFC 8017): SEQUENCE{SEQUENCE{OID sha256,NULL}, OCTET STRING}
_SHA256_DIGEST_INFO_PREFIX = bytes.fromhex("3031300d060960864801650304020105000420")


def parse_rsa_spki_der(der: bytes) -> tuple[int, int]:
    """Parse SubjectPublicKeyInfo DER for an RSA key -> (modulus, exponent)."""
    top = _DerReader(der)
    spki = _DerReader(top.expect(0x30))               # SEQUENCE
    if not top.at_end():
        raise EnvelopeError("trailing bytes after SPKI")
    alg = _DerReader(spki.expect(0x30))               # AlgorithmIdentifier
    oid = alg.expect(0x06)                            # OID
    if oid != _RSA_ENCRYPTION_OID:
        raise EnvelopeError("public key is not RSA (rsaEncryption OID expected)")
    # Parameters should be NULL; tolerate absence but nothing else.
    if not alg.at_end():
        tag, value = alg.read_tlv()
        if tag != 0x05 or value != b"":
            raise EnvelopeError("unexpected AlgorithmIdentifier parameters")
    bit_string = spki.expect(0x03)                    # BIT STRING
    if not bit_string or bit_string[0] != 0:
        raise EnvelopeError("SPKI BIT STRING must have 0 unused bits")
    rsa_seq = _DerReader(bit_string[1:])
    key = _DerReader(rsa_seq.expect(0x30))            # RSAPublicKey SEQUENCE
    if not rsa_seq.at_end():
        raise EnvelopeError("trailing bytes in RSAPublicKey")
    modulus_bytes = key.expect(0x02)                  # INTEGER n
    exponent_bytes = key.expect(0x02)                 # INTEGER e
    if not key.at_end():
        raise EnvelopeError("trailing fields in RSAPublicKey")
    modulus = int.from_bytes(modulus_bytes, "big")
    exponent = int.from_bytes(exponent_bytes, "big")
    if modulus <= 0 or exponent <= 1 or exponent % 2 == 0:
        raise EnvelopeError("invalid RSA modulus/exponent")
    return modulus, exponent


def verify_rsa_pkcs1_sha256(public_key_der: bytes, message: bytes,
                            signature: bytes) -> bool:
    """Verify an RSA PKCS#1 v1.5 signature over SHA-256(message)."""
    try:
        modulus, exponent = parse_rsa_spki_der(public_key_der)
    except EnvelopeError:
        return False
    k = (modulus.bit_length() + 7) // 8
    if len(signature) != k:
        return False
    sig_int = int.from_bytes(signature, "big")
    if sig_int >= modulus:
        return False
    encoded = pow(sig_int, exponent, modulus).to_bytes(k, "big")
    digest_info = _SHA256_DIGEST_INFO_PREFIX + hashlib.sha256(message).digest()
    if k < len(digest_info) + 11:
        return False
    expected = (b"\x00\x01" + b"\xff" * (k - len(digest_info) - 3)
                + b"\x00" + digest_info)
    return hmac.compare_digest(encoded, expected)


def verify_device_hello(hello: dict, hello_signature_b64: str) -> bool:
    """Verify helloSignature over 'pc-agent-hello-v1|<deviceId>|<publicKeyB64>'."""
    try:
        device_id = hello["deviceId"]
        public_key_b64 = hello["publicKey"]
        public_key_der = b64d(public_key_b64)
        signature = b64d(hello_signature_b64)
    except (KeyError, TypeError, EnvelopeError):
        return False
    message = f"{HELLO_PREFIX}{device_id}|{public_key_b64}".encode("ascii")
    return verify_rsa_pkcs1_sha256(public_key_der, message, signature)
