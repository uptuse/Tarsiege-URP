"""Which code actually performs a signature, and which half of it may be trusted.

`ed25519.py` explains the split; this module enforces it. Two capabilities, judged
separately, because they have genuinely different threat models:

  * **Verify** reads only public data — public key, message, signature. There is no secret
    for a timing channel to leak, so the pure-Python implementation is production-grade
    here, and that matters: verification runs on every community server, and a community
    server cannot be required to have a C extension installed.
  * **Sign** touches the secret scalar. Pure Python cannot promise constant time, so
    signing wants vetted C. `OpenSslCliBackend` is that: OpenSSL's own Ed25519, driven
    through `pkeyutl`, checked against the RFC 8032 vectors like everything else here.

**Why a subprocess rather than a library.** Neither `cryptography` nor `PyNaCl` is
installed and this package may not add a dependency. `openssl(1)` is present on every
machine this project targets, and shelling out to it costs a fork per signature — which is
irrelevant, because tokens are minted at sign-in, not per tick. Verification, the hot path,
never forks.

**The private key never touches the filesystem.** The PEM is written to an anonymous pipe
and OpenSSL reads it as `/dev/fd/N`. A temp file would be the obvious implementation and
would leave a private key on disk for a window, recoverable afterwards on any filesystem
that does not overwrite in place. That window is avoidable, so it is avoided.

A backend that claims production readiness must have been *probed*, not assumed: an
`openssl` on `PATH` that turns out not to speak Ed25519 is a deployment that would fail at
the first token, so `OpenSslCliBackend.available()` signs a known vector and checks it.
"""

from __future__ import annotations

import base64
import os
import shutil
import subprocess
from abc import ABC, abstractmethod

from . import ed25519


# PKCS#8 / SPKI prefixes for Ed25519 (RFC 8410). Ed25519 keys are fixed-length, so the DER
# around them is a constant and needs no encoder.
_PKCS8_PREFIX = bytes.fromhex("302e020100300506032b657004220420")
_SPKI_PREFIX = bytes.fromhex("302a300506032b6570032100")

OPENSSL_TIMEOUT_S = 10

# RFC 8032 §7.1 test 2. Used as the availability probe: a backend that cannot reproduce a
# published vector is not a working Ed25519, whatever its version string says.
_PROBE_SEED = bytes.fromhex("4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb")
_PROBE_MESSAGE = bytes.fromhex("72")
_PROBE_SIGNATURE = bytes.fromhex(
    "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da"
    "085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00"
)


class BackendUnavailableError(RuntimeError):
    """Raised when a demanded backend is not usable on this host, saying why."""


def private_key_pem(seed: bytes) -> bytes:
    """A 32-byte Ed25519 seed as a PKCS#8 PEM. **Secret — do not log or persist unmoded.**"""
    if len(seed) != ed25519.SECRET_KEY_BYTES:
        raise ValueError(f"an Ed25519 seed is {ed25519.SECRET_KEY_BYTES} bytes")
    body = base64.encodebytes(_PKCS8_PREFIX + seed)
    return b"-----BEGIN PRIVATE KEY-----\n" + body + b"-----END PRIVATE KEY-----\n"


def public_key_pem(encoded_public: bytes) -> bytes:
    """A 32-byte Ed25519 public key as an SPKI PEM, for anything that wants a standard file."""
    if len(encoded_public) != ed25519.PUBLIC_KEY_BYTES:
        raise ValueError(f"an Ed25519 public key is {ed25519.PUBLIC_KEY_BYTES} bytes")
    body = base64.encodebytes(_SPKI_PREFIX + encoded_public)
    return b"-----BEGIN PUBLIC KEY-----\n" + body + b"-----END PUBLIC KEY-----\n"


class Ed25519Backend(ABC):
    """One implementation of the primitive, with its two trust claims stated separately."""

    name: str = "undefined"
    production_sign: bool = False
    production_verify: bool = False

    @classmethod
    @abstractmethod
    def available(cls) -> bool:
        """True only if this host can actually run it, proved against a known vector."""

    @abstractmethod
    def sign(self, seed: bytes, message: bytes) -> bytes: ...

    @abstractmethod
    def verify(self, encoded_public: bytes, message: bytes, signature: bytes) -> bool: ...

    def public_key(self, seed: bytes) -> bytes:
        # Deriving a public key is a scalar multiplication of a *secret*, so in principle
        # it belongs with signing. In practice it happens once per key at generation time,
        # never in response to attacker-chosen input, so there is no channel to exploit.
        return ed25519.public_key(seed)


class PurePythonBackend(Ed25519Backend):
    """Always available. Verification is trusted; signing is not. See `ed25519.py`."""

    name = "pure-python-ed25519"
    production_sign = False
    production_verify = True

    @classmethod
    def available(cls) -> bool:
        return ed25519.sign(_PROBE_SEED, _PROBE_MESSAGE) == _PROBE_SIGNATURE

    def sign(self, seed: bytes, message: bytes) -> bytes:
        return ed25519.sign(seed, message)

    def verify(self, encoded_public: bytes, message: bytes, signature: bytes) -> bool:
        return ed25519.verify(encoded_public, message, signature)


class OpenSslCliBackend(Ed25519Backend):
    """OpenSSL's Ed25519 via `pkeyutl`. Vetted C, constant-time, one fork per signature."""

    name = "openssl-cli-ed25519"
    production_sign = True
    production_verify = True

    _probe_result: bool | None = None

    @classmethod
    def available(cls) -> bool:
        """Probed once per process, and probed by *signing a published vector*.

        Cached because the probe forks, and a per-call fork to decide whether to fork is
        a silly way to spend a millisecond. Cached on the class rather than per instance
        so a service that builds adapters per request does not re-probe per request.
        """
        if cls._probe_result is None:
            cls._probe_result = cls._probe()
        return cls._probe_result

    @classmethod
    def _probe(cls) -> bool:
        if shutil.which("openssl") is None:
            return False
        try:
            return cls().sign(_PROBE_SEED, _PROBE_MESSAGE) == _PROBE_SIGNATURE
        except (BackendUnavailableError, OSError, subprocess.SubprocessError):
            return False

    def sign(self, seed: bytes, message: bytes) -> bytes:
        if not message:
            # `openssl pkeyutl -rawin` cannot sign a zero-length input ("could not allocate
            # 0 bytes"). Every message this package signs is canonical claims JSON, which is
            # never empty — so this is an assertion about the caller, not a supported case.
            raise BackendUnavailableError("openssl cannot sign an empty message")

        read_fd, write_fd = os.pipe()
        try:
            os.set_inheritable(read_fd, True)
            os.write(write_fd, private_key_pem(seed))
        finally:
            # Closed before the child runs: OpenSSL reads to EOF, and an open write end
            # would hang it forever. A signer that hangs under load looks like an outage.
            os.close(write_fd)
        try:
            completed = subprocess.run(
                ["openssl", "pkeyutl", "-sign", "-inkey", f"/dev/fd/{read_fd}",
                 "-keyform", "PEM", "-rawin", "-in", "/dev/stdin"],
                input=message, capture_output=True, close_fds=False, timeout=OPENSSL_TIMEOUT_S,
            )
        finally:
            os.close(read_fd)

        if completed.returncode != 0 or len(completed.stdout) != ed25519.SIGNATURE_BYTES:
            raise BackendUnavailableError(
                f"openssl pkeyutl failed (rc={completed.returncode}): "
                f"{completed.stderr.decode('utf-8', 'replace').strip()}"
            )
        return completed.stdout

    def verify(self, encoded_public: bytes, message: bytes, signature: bytes) -> bool:
        # Deliberately the pure-Python path even when OpenSSL is present. Verification
        # involves no secret, so the C implementation buys no safety here — only a fork
        # per connection approval, on the one path that happens per joining player.
        return ed25519.verify(encoded_public, message, signature)


ALL_BACKENDS: tuple[type[Ed25519Backend], ...] = (OpenSslCliBackend, PurePythonBackend)


def select_backend(require_production_signing: bool = False) -> Ed25519Backend:
    """The best backend this host can offer, or a refusal that names what is missing.

    Order is fixed rather than scored: OpenSSL first because it is the only one whose
    signing may be trusted, pure Python second because it is the only one that is always
    there. `require_production_signing` turns "we quietly fell back" — the failure mode
    that would ship a non-constant-time signer into production without anyone noticing —
    into a refusal at startup.
    """
    for backend_type in ALL_BACKENDS:
        if require_production_signing and not backend_type.production_sign:
            continue
        if backend_type.available():
            return backend_type()
    if require_production_signing:
        raise BackendUnavailableError(
            "no production-grade Ed25519 signing backend on this host. `openssl` is absent, "
            "not on PATH, or does not speak Ed25519, and the pure-Python implementation is "
            "verification-only (it cannot promise constant-time signing). Install OpenSSL 1.1.1+ "
            "or run without --require-production-signing to sign with the labelled fallback."
        )
    raise BackendUnavailableError("no Ed25519 backend is available, including the pure-Python one")
