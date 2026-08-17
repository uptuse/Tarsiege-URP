"""Ed25519 (RFC 8032) in pure Python, for **verification**.

Why this file exists at all: this package is stdlib-only by constraint, `hashlib` has no
asymmetric primitive, and neither `cryptography` nor `PyNaCl` is installed. Without an
asymmetric signature the identity boundary is stuck with a symmetric tag — and a symmetric
tag is fatal for Tarsiege specifically, because the deployment model is **community
servers**. A symmetric scheme hands every server operator the minting key, so every
operator can forge a token for any account. Asymmetric is not a nicety here; it is the
difference between a token authority and a shared password.

**The split that makes this honest.**

  * **Verification touches no secret.** The public key, the message and the signature are
    all public. There is nothing for a timing side channel to leak, so a variable-time
    implementation is not a weakness — it is just slower. Verification is also the half
    that has to be distributed to every community server, which is exactly the half that
    must not depend on an unavailable C library. So verification here is production-grade.
  * **Signing touches the secret scalar**, and the double-and-add ladder below branches on
    its bits. Over a network, against a service that signs on demand, that is a real
    (if difficult) remote timing channel. Python cannot fix it: `int` arithmetic is
    variable-time, and garbage collection is invisible from here. So **this module's
    `sign` is for tests and offline key generation only**, and `crypto_backends.py`
    refuses to use it for production signing — OpenSSL's vetted constant-time C does that.

That asymmetry is deliberate and is the whole design: the untrusted, widely-distributed
side runs code we can ship anywhere, and the secret-holding side runs code somebody else
audited.

Correctness is pinned to the RFC 8032 §7.1 vectors in `test_crypto.py`. A hand-written
curve implementation that is not checked against the official vectors is a guess.
"""

from __future__ import annotations

import hashlib


# Curve parameters, RFC 8032 §5.1. Named as the RFC names them so the code can be read
# against the specification rather than against itself.
P = 2**255 - 19
"""Field prime."""

L = 2**252 + 27742317777372353535851937790883648493
"""Order of the base point's prime-order subgroup."""

_D = -121665 * pow(121666, P - 2, P) % P
_SQRT_M1 = pow(2, (P - 1) // 4, P)

SIGNATURE_BYTES = 64
PUBLIC_KEY_BYTES = 32
SECRET_KEY_BYTES = 32

# Extended homogeneous coordinates (X, Y, Z, T), where x = X/Z, y = Y/Z and x*y = T/Z.
# The neutral element is (0, 1, 1, 0).
_Point = tuple[int, int, int, int]
_NEUTRAL: _Point = (0, 1, 1, 0)


def _recover_x(y: int, sign: int) -> int | None:
    """The x coordinate for a given y, or None if y is not on the curve."""
    if y >= P:
        return None
    x2 = (y * y - 1) * pow(_D * y * y + 1, P - 2, P) % P
    if x2 == 0:
        # x = 0 has only one square root, so a request for the odd one is unsatisfiable.
        return None if sign else 0
    x = pow(x2, (P + 3) // 8, P)
    if (x * x - x2) % P != 0:
        x = x * _SQRT_M1 % P
    if (x * x - x2) % P != 0:
        return None
    if (x & 1) != sign:
        x = P - x
    return x


_BASE_Y = 4 * pow(5, P - 2, P) % P
_BASE_X = _recover_x(_BASE_Y, 0)
assert _BASE_X is not None  # a failure here means the curve constants are wrong
G: _Point = (_BASE_X, _BASE_Y, 1, _BASE_X * _BASE_Y % P)


def _point_add(a: _Point, b: _Point) -> _Point:
    """Unified addition on the twisted Edwards curve — no special case for doubling.

    Unified means the same formula is correct for P+Q and P+P. On a curve with a special
    case, the *absence* of that special case is itself an observable, so unified addition
    removes one class of side channel for free.
    """
    x1, y1, z1, t1 = a
    x2, y2, z2, t2 = b
    m = (y1 - x1) * (y2 - x2) % P
    n = (y1 + x1) * (y2 + x2) % P
    r = 2 * t1 * t2 * _D % P
    s = 2 * z1 * z2 % P
    e, f, g, h = n - m, s - r, s + r, n + m
    return (e * f % P, g * h % P, f * g % P, e * h % P)


def _point_mul(scalar: int, point: _Point) -> _Point:
    """Double-and-add. **Branches on the scalar's bits — see the module docstring.**"""
    result = _NEUTRAL
    while scalar > 0:
        if scalar & 1:
            result = _point_add(result, point)
        point = _point_add(point, point)
        scalar >>= 1
    return result


def _point_equal(a: _Point, b: _Point) -> bool:
    x1, y1, z1, _ = a
    x2, y2, z2, _ = b
    return (x1 * z2 - x2 * z1) % P == 0 and (y1 * z2 - y2 * z1) % P == 0


def _compress(point: _Point) -> bytes:
    x, y, z, _ = point
    z_inv = pow(z, P - 2, P)
    x, y = x * z_inv % P, y * z_inv % P
    return (y | ((x & 1) << 255)).to_bytes(32, "little")


def _decompress(data: bytes) -> _Point | None:
    if len(data) != PUBLIC_KEY_BYTES:
        return None
    y = int.from_bytes(data, "little")
    sign = y >> 255
    y &= (1 << 255) - 1
    x = _recover_x(y, sign)
    if x is None:
        return None
    return (x, y, 1, x * y % P)


def _sha512_int(data: bytes) -> int:
    return int.from_bytes(hashlib.sha512(data).digest(), "little")


def _expand_secret(secret: bytes) -> tuple[int, bytes]:
    if len(secret) != SECRET_KEY_BYTES:
        raise ValueError(f"an Ed25519 secret key is {SECRET_KEY_BYTES} bytes")
    digest = hashlib.sha512(secret).digest()
    scalar = int.from_bytes(digest[:32], "little")
    # RFC 8032 §5.1.5 clamping: clear the low three bits (cofactor) and force bit 254
    # (fixed scalar length). Both defend against small-subgroup and ladder-length attacks.
    scalar &= (1 << 254) - 8
    scalar |= 1 << 254
    return scalar, digest[32:]


def public_key(secret: bytes) -> bytes:
    """Derive the 32-byte public key from a 32-byte secret seed."""
    scalar, _ = _expand_secret(secret)
    return _compress(_point_mul(scalar, G))


def sign(secret: bytes, message: bytes) -> bytes:
    """**Not for production signing.** See the module docstring; use `crypto_backends`.

    Deterministic per RFC 8032: the nonce comes from the secret's own hash prefix, not
    from a random source. That removes the single most common catastrophic failure in
    signature schemes — a repeated or predictable nonce leaking the private key — and it
    is why a whole test suite over this module is reproducible byte for byte.
    """
    scalar, prefix = _expand_secret(secret)
    encoded_public = _compress(_point_mul(scalar, G))
    nonce = _sha512_int(prefix + message) % L
    commitment = _compress(_point_mul(nonce, G))
    challenge = _sha512_int(commitment + encoded_public + message) % L
    return commitment + ((nonce + challenge * scalar) % L).to_bytes(32, "little")


def verify(encoded_public: bytes, message: bytes, signature: bytes) -> bool:
    """Return True only for a signature this public key really produced.

    Every rejection below is a `return False`, never an exception: a verifier that raises
    on a malformed signature makes "attacker sends garbage" and "attacker sends a forgery"
    two different code paths, and the caller then has to remember to handle both.
    """
    if len(signature) != SIGNATURE_BYTES or len(encoded_public) != PUBLIC_KEY_BYTES:
        return False
    point_a = _decompress(encoded_public)
    if point_a is None:
        return False
    commitment = signature[:32]
    point_r = _decompress(commitment)
    if point_r is None:
        return False
    scalar_s = int.from_bytes(signature[32:], "little")
    if scalar_s >= L:
        # Rejecting non-canonical S is what makes signatures non-malleable. Without it,
        # S + L is a second valid signature over the same message, and any system that
        # treats a signature as a unique identifier breaks.
        return False
    challenge = _sha512_int(commitment + encoded_public + message) % L
    return _point_equal(_point_mul(scalar_s, G), _point_add(point_r, _point_mul(challenge, point_a)))
