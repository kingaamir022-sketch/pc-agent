"""TEST ONLY RSA key generation/signing helpers for controller tests.

Generates a small (512-bit) RSA keypair in pure Python so tests can sign a
device hello and verify it with crypto.verify_rsa_pkcs1_sha256.  This key
material is generated fresh in tests, is far too small for real use, and
must never be used anywhere outside these tests.
"""

import hashlib
import random

# TEST ONLY: deterministic seed so tests are reproducible.
_RNG = random.Random(20261224)


def _is_probable_prime(n: int) -> bool:
    if n < 2:
        return False
    small_primes = [2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37]
    for p in small_primes:
        if n % p == 0:
            return n == p
    d, r = n - 1, 0
    while d % 2 == 0:
        d //= 2
        r += 1
    for a in small_primes:
        x = pow(a, d, n)
        if x in (1, n - 1):
            continue
        for _ in range(r - 1):
            x = pow(x, 2, n)
            if x == n - 1:
                break
        else:
            return False
    return True


def _gen_prime(bits: int) -> int:
    while True:
        candidate = _RNG.getrandbits(bits) | (1 << (bits - 1)) | 1
        if _is_probable_prime(candidate):
            return candidate


def make_test_rsa_keypair(bits: int = 512):
    """TEST ONLY. Returns (n, e, d)."""
    e = 65537
    while True:
        p = _gen_prime(bits // 2)
        q = _gen_prime(bits // 2)
        if p == q:
            continue
        phi = (p - 1) * (q - 1)
        try:
            d = pow(e, -1, phi)
        except ValueError:
            continue
        return p * q, e, d


def _der_length(length: int) -> bytes:
    if length < 0x80:
        return bytes([length])
    raw = length.to_bytes((length.bit_length() + 7) // 8, "big")
    return bytes([0x80 | len(raw)]) + raw


def _der_tlv(tag: int, value: bytes) -> bytes:
    return bytes([tag]) + _der_length(len(value)) + value


def _der_integer(value: int) -> bytes:
    raw = value.to_bytes(max(1, (value.bit_length() + 7) // 8), "big")
    if raw[0] & 0x80:
        raw = b"\x00" + raw
    return _der_tlv(0x02, raw)


def spki_der(n: int, e: int) -> bytes:
    """Encode an RSA public key as SubjectPublicKeyInfo DER (test helper)."""
    rsa_public_key = _der_tlv(0x30, _der_integer(n) + _der_integer(e))
    algorithm = _der_tlv(
        0x30,
        _der_tlv(0x06, bytes.fromhex("2a864886f70d010101")) + _der_tlv(0x05, b""),
    )
    return _der_tlv(0x30, algorithm + _der_tlv(0x03, b"\x00" + rsa_public_key))


_SHA256_DIGEST_INFO_PREFIX = bytes.fromhex("3031300d060960864801650304020105000420")


def sign_pkcs1_sha256(n: int, d: int, message: bytes) -> bytes:
    """TEST ONLY signing with the generated test private exponent."""
    k = (n.bit_length() + 7) // 8
    digest_info = _SHA256_DIGEST_INFO_PREFIX + hashlib.sha256(message).digest()
    encoded = (b"\x00\x01" + b"\xff" * (k - len(digest_info) - 3)
               + b"\x00" + digest_info)
    return pow(int.from_bytes(encoded, "big"), d, n).to_bytes(k, "big")
