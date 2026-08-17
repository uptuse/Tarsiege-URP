"""Signing keys: identity, rotation with an overlap window, revocation, and distribution.

`adapters.py` used to say what was missing before a real signature could exist: "a signing
key, key storage with an access model, a rotation policy with an overlap window, a
public-key distribution path, a revocation story for the signing key itself." This module
is that list, built. Each item below is one of them, with the failure it prevents.

**A key has an id, and the id is derived from the key.** `kid` is the first 8 bytes of
SHA-256 over the public key. Derived rather than assigned, so two keys cannot collide by
administrative accident and a key cannot be renamed into impersonating another. The id is
public and carries no secret — it is a hash of a public value.

**Rotation needs an overlap window, and the window has a floor.** A token already in a
player's hands stays valid until its own expiry. If rotation retired the old key
immediately, every live token minted a moment earlier would fail verification, and 64
players would be kicked simultaneously by a routine maintenance action. So a retired key
keeps verifying for `MIN_ROTATION_OVERLAP_MS` — which is exactly the maximum token
lifetime, because that is the longest a token signed by it can still be live. Passing a
shorter overlap is refused rather than accepted-with-a-warning: the damage happens later,
on a different day, and nobody would connect it to the flag they set.

**Revocation of a signing key is not rotation, and must not be gentle.** Rotation says
"stop using this"; revocation says "this key is in someone else's hands." A revoked key
stops verifying *immediately*, killing every token it ever signed, because the alternative
is honouring an attacker's forgeries for the rest of the overlap window. Kicking everyone
holding an affected token is the correct outcome of a key compromise.

**Distribution is a signed document, and the trust anchor is out of band.** Game servers
must verify without phoning home on every join, so they hold a key document. A document
fetched over the network is only as trustworthy as the thing that vouches for it, so it is
signed by a designated key whose public half ships with the build — see
`verify_key_document`. Serving this document over plain HTTP to a server that pins nothing
is the whole attack: substitute the document, substitute the keys, mint whatever you like.

**Storage has an access model that is checked, not assumed.** A private key readable by
every account on the host is not a private key. `KeyStore` refuses to write a
world-readable file and refuses to *load* one, because the interesting case is the file
whose mode was loosened after it was written.
"""

from __future__ import annotations

import base64
import hashlib
import json
import os
import secrets
import stat
from dataclasses import dataclass
from pathlib import Path

from . import ed25519
from .clock import Clock, SystemClock


KID_BYTES = 8
"""Bytes of SHA-256 over the public key that form the key id. 64 bits of collision space
against an *accidental* collision; there is nothing to gain from forcing one, since the id
only selects a key and a wrong selection fails verification."""

MIN_ROTATION_OVERLAP_MS = 86_400_000
"""The floor on how long a retired key keeps verifying: one maximum token lifetime.

Asserted equal to `tokens.MAX_TOKEN_LIFETIME_MS` by `test_keys.py` rather than imported,
because `tokens` imports `adapters` imports this module. Same duplication-with-an-assertion
the package already uses for `MAX_TOKEN_ID_LEN`. If they drifted, a rotation would silently
invalidate tokens that had not expired."""

DEFAULT_KEY_LIFETIME_MS = 7 * 86_400_000
"""How long a key stays active before it *should* be rotated. Advisory: this module reports
an overdue key, and refuses nothing. A key store that hard-stops signing on a schedule is an
outage scheduled in advance."""

MAX_KEYS_IN_RING = 16
"""Bound on the ring so a rotation loop cannot grow the distribution document forever."""

KEY_STATE_ACTIVE = "active"
KEY_STATE_RETIRED = "retired"
KEY_STATE_REVOKED = "revoked"

KEY_DOCUMENT_SCHEMA = 1

_PRIVATE_FILE_MODE = 0o600
_PRIVATE_DIR_MODE = 0o700


class KeyManagementError(RuntimeError):
    """Key-management failure. Not an `IdentityError`: these are operational faults.

    Deliberately not mapped into the `AUDIT_REASONS` vocabulary. Those codes describe why
    a *player* was rejected; "the key file is world-readable" is a message for whoever runs
    the service, and collapsing it into a player-facing rejection would hide it.
    """


def _b64(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode("ascii")


def _unb64(text: str) -> bytes:
    return base64.urlsafe_b64decode(text.encode("ascii") + b"=" * (-len(text) % 4))


def derive_kid(encoded_public: bytes) -> str:
    """The key's id: `SHA-256(public key)[:KID_BYTES]`, hex. Public, stable, unassignable."""
    if len(encoded_public) != ed25519.PUBLIC_KEY_BYTES:
        raise KeyManagementError(f"an Ed25519 public key is {ed25519.PUBLIC_KEY_BYTES} bytes")
    return hashlib.sha256(encoded_public).hexdigest()[: KID_BYTES * 2]


@dataclass(frozen=True)
class SigningKey:
    """A key the authority can sign with. **`seed` is secret.**"""

    kid: str
    seed: bytes
    public_key: bytes
    created_at_ms: int

    def __repr__(self) -> str:
        # Overridden so the secret cannot reach a log, a traceback or a debugger transcript
        # by way of the default dataclass repr. This has happened to better projects.
        return f"SigningKey(kid={self.kid!r}, public_key=<32 bytes>, seed=<redacted>)"


@dataclass(frozen=True)
class VerificationKey:
    """The public half plus its standing. What a game server needs and all it needs."""

    kid: str
    public_key: bytes
    state: str
    created_at_ms: int
    not_after_ms: int | None
    revoked_at_ms: int | None

    def usable_for_verification(self, now_ms: int) -> bool:
        if self.state == KEY_STATE_REVOKED:
            return False
        if self.not_after_ms is not None and now_ms >= self.not_after_ms:
            return False
        return True

    def to_json(self) -> dict[str, object]:
        return {
            "kid": self.kid,
            "public_key": _b64(self.public_key),
            "state": self.state,
            "created_at_ms": self.created_at_ms,
            "not_after_ms": self.not_after_ms,
            "revoked_at_ms": self.revoked_at_ms,
        }

    @staticmethod
    def from_json(value: object) -> "VerificationKey":
        if not isinstance(value, dict):
            raise KeyManagementError("a key entry must be a JSON object")
        try:
            public = _unb64(str(value["public_key"]))
            kid = str(value["kid"])
            state = str(value["state"])
        except (KeyError, ValueError, TypeError) as exc:
            raise KeyManagementError(f"malformed key entry: {exc}") from None
        if state not in (KEY_STATE_ACTIVE, KEY_STATE_RETIRED, KEY_STATE_REVOKED):
            raise KeyManagementError(f"unknown key state {state!r}")
        if derive_kid(public) != kid:
            # The id is derived, so a document claiming a different one has been edited.
            # Checking it here makes a tampered document fail at parse rather than at use.
            raise KeyManagementError(f"key id {kid!r} does not match its public key")
        return VerificationKey(
            kid=kid,
            public_key=public,
            state=state,
            created_at_ms=int(value["created_at_ms"]),
            not_after_ms=None if value.get("not_after_ms") is None else int(value["not_after_ms"]),
            revoked_at_ms=None if value.get("revoked_at_ms") is None else int(value["revoked_at_ms"]),
        )


def canonical_document_bytes(document: dict[str, object]) -> bytes:
    """The exact bytes a key document's signature covers: canonical JSON minus signatures."""
    body = {k: v for k, v in document.items() if k != "signatures"}
    return json.dumps(body, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode("utf-8")


class Keyring:
    """The authority's keys: one active signer, retired keys still verifying, revoked keys.

    Holds secrets. Lives on the identity service, never on a game server — a game server
    receives only the document from `public_document()`.
    """

    def __init__(self, clock: Clock | None = None) -> None:
        self.clock = clock or SystemClock()
        self._signing: dict[str, SigningKey] = {}
        self._public: dict[str, VerificationKey] = {}
        self._active_kid: str | None = None

    # -- creation and rotation ---------------------------------------------------------

    def generate(self) -> SigningKey:
        """Mint the first active key, or replace one that was revoked with no successor."""
        if self._active_kid is not None:
            raise KeyManagementError(
                f"`{self._active_kid}` is already active; use rotate() so the outgoing key keeps "
                "verifying through its overlap window"
            )
        return self._install(secrets.token_bytes(ed25519.SECRET_KEY_BYTES))

    def rotate(self, overlap_ms: int = MIN_ROTATION_OVERLAP_MS) -> SigningKey:
        """Promote a fresh key, and keep the outgoing one verifying for `overlap_ms`.

        The outgoing key stops *signing* immediately and stops *verifying* later. Those
        are different dates for a reason: nothing new should carry the old key, but
        everything already carrying it must keep working until it expires on its own.
        """
        if not isinstance(overlap_ms, int) or isinstance(overlap_ms, bool):
            raise KeyManagementError("overlap_ms must be an integer")
        if overlap_ms < MIN_ROTATION_OVERLAP_MS:
            raise KeyManagementError(
                f"overlap {overlap_ms} ms is shorter than the longest a token can live "
                f"({MIN_ROTATION_OVERLAP_MS} ms). Rotating on it would invalidate tokens that have "
                "not expired, kicking everyone holding one. Raise the overlap or shorten "
                "MAX_TOKEN_LIFETIME_MS."
            )
        outgoing = self._active_kid
        if outgoing is None:
            raise KeyManagementError("nothing to rotate: no active key. Call generate() first.")

        now = self.clock.now_ms()
        previous = self._public[outgoing]
        self._public[outgoing] = VerificationKey(
            kid=previous.kid,
            public_key=previous.public_key,
            state=KEY_STATE_RETIRED,
            created_at_ms=previous.created_at_ms,
            not_after_ms=now + overlap_ms,
            revoked_at_ms=None,
        )
        # The outgoing key's *secret* is dropped here: once it may not sign, keeping the
        # seed is pure liability. Verification needs only the public half.
        self._signing.pop(outgoing, None)
        self._active_kid = None
        return self._install(secrets.token_bytes(ed25519.SECRET_KEY_BYTES))

    def _install(self, seed: bytes) -> SigningKey:
        now = self.clock.now_ms()
        public = ed25519.public_key(seed)
        kid = derive_kid(public)
        if kid in self._public:
            raise KeyManagementError(f"key id {kid} already in the ring")
        self._prune(now)
        if len(self._public) >= MAX_KEYS_IN_RING:
            raise KeyManagementError(
                f"the ring already holds {MAX_KEYS_IN_RING} keys. Something is rotating in a loop; "
                "an unbounded ring grows the distribution document every server must fetch."
            )
        key = SigningKey(kid=kid, seed=seed, public_key=public, created_at_ms=now)
        self._signing[kid] = key
        self._public[kid] = VerificationKey(
            kid=kid, public_key=public, state=KEY_STATE_ACTIVE,
            created_at_ms=now, not_after_ms=None, revoked_at_ms=None,
        )
        self._active_kid = kid
        return key

    def _prune(self, now_ms: int) -> None:
        """Drop retired keys past their overlap. Revoked keys stay: their absence is not news.

        A revoked key that vanished from the document would be indistinguishable from a key
        the reader had simply never heard of, and "never heard of" is the same answer a
        stale document gives. Keeping the tombstone makes the compromise legible.
        """
        for kid, key in list(self._public.items()):
            if (key.state == KEY_STATE_RETIRED and key.not_after_ms is not None
                    and now_ms >= key.not_after_ms):
                del self._public[kid]
                self._signing.pop(kid, None)

    def revoke(self, kid: str) -> VerificationKey:
        """Kill a key **now**, because it is in someone else's hands.

        Every token it signed dies with it. That is the intended, unavoidable cost of a
        compromise: the alternative is continuing to honour an attacker's forgeries.
        """
        key = self._public.get(kid)
        if key is None:
            raise KeyManagementError(f"no key {kid!r} in the ring")
        if key.state == KEY_STATE_REVOKED:
            return key
        now = self.clock.now_ms()
        revoked = VerificationKey(
            kid=key.kid, public_key=key.public_key, state=KEY_STATE_REVOKED,
            created_at_ms=key.created_at_ms, not_after_ms=now, revoked_at_ms=now,
        )
        self._public[kid] = revoked
        self._signing.pop(kid, None)
        if self._active_kid == kid:
            # Left with no signer on purpose. Silently promoting a retired key would mean a
            # compromise quietly resolved itself, and an operator must choose the successor.
            self._active_kid = None
        return revoked

    # -- use ----------------------------------------------------------------------------

    def active(self) -> SigningKey:
        if self._active_kid is None:
            raise KeyManagementError(
                "no active signing key. Either none was generated, or the active key was revoked "
                "and no successor was chosen — call generate()."
            )
        return self._signing[self._active_kid]

    def verification_key(self, kid: str) -> VerificationKey | None:
        key = self._public.get(kid)
        if key is None:
            return None
        return key if key.usable_for_verification(self.clock.now_ms()) else None

    def is_rotation_overdue(self, lifetime_ms: int = DEFAULT_KEY_LIFETIME_MS) -> bool:
        if self._active_kid is None:
            return True
        return self.clock.now_ms() - self._public[self._active_kid].created_at_ms >= lifetime_ms

    def keys(self) -> tuple[VerificationKey, ...]:
        self._prune(self.clock.now_ms())
        return tuple(sorted(self._public.values(), key=lambda k: (k.created_at_ms, k.kid)))

    # -- distribution --------------------------------------------------------------------

    def public_document(self, sign_with: str | None = None) -> dict[str, object]:
        """The document a game server fetches. Contains no secret; signed so it can be trusted.

        `sign_with` names the key that vouches for the document. In a real deployment that
        is an **offline root key** whose public half ships inside the client and server
        build, not the current signing key: a document signed only by the key it distributes
        vouches for nothing an attacker who replaced both could not also produce.
        """
        now = self.clock.now_ms()
        document: dict[str, object] = {
            "schema": KEY_DOCUMENT_SCHEMA,
            "as_of_ms": now,
            "keys": [key.to_json() for key in self.keys()],
            "signatures": [],
        }
        if sign_with is not None:
            signer = self._signing.get(sign_with)
            if signer is None:
                raise KeyManagementError(f"cannot sign the key document with {sign_with!r}: no such secret held")
            payload = canonical_document_bytes(document)
            document["signatures"] = [
                {"kid": signer.kid, "signature": _b64(ed25519.sign(signer.seed, payload))}
            ]
        return document


def verify_key_document(
    document: object, trusted_public_keys: dict[str, bytes], now_ms: int, max_age_ms: int
) -> tuple[VerificationKey, ...]:
    """Parse a fetched key document, or refuse it. **This is the trust anchor.**

    `trusted_public_keys` is pinned out of band — shipped in the build, not learned from
    the document. A verifier that trusted whatever kid the document named would accept any
    document any attacker produced, which is the entire attack this signature exists to
    stop.

    `max_age_ms` fails closed the same way the revocation snapshot does: a server whose
    key-document refresh has died keeps honouring keys that were revoked hours ago, and
    cannot tell, because a document that stops being refreshed looks exactly like a
    document that has not changed.
    """
    if not isinstance(document, dict):
        raise KeyManagementError("key document must be a JSON object")
    if document.get("schema") != KEY_DOCUMENT_SCHEMA:
        raise KeyManagementError(f"key document schema {document.get('schema')!r} is not supported")
    if not trusted_public_keys:
        raise KeyManagementError("no pinned key: a document verified against nothing is not verified")

    as_of = document.get("as_of_ms")
    if not isinstance(as_of, int) or isinstance(as_of, bool):
        raise KeyManagementError("key document has no integer `as_of_ms`")
    if now_ms - as_of > max_age_ms:
        raise KeyManagementError(
            f"key document is {now_ms - as_of} ms old, bound is {max_age_ms} ms. Refusing it: a "
            "stale document cannot be distinguished from one that stopped being published, and it "
            "would keep honouring revoked keys."
        )

    signatures = document.get("signatures")
    if not isinstance(signatures, list) or not signatures:
        raise KeyManagementError("key document carries no signature")
    payload = canonical_document_bytes(document)
    if not any(
        isinstance(entry, dict)
        and entry.get("kid") in trusted_public_keys
        and ed25519.verify(
            trusted_public_keys[str(entry["kid"])], payload, _unb64(str(entry.get("signature", "")))
        )
        for entry in signatures
    ):
        raise KeyManagementError("no signature on the key document verifies against a pinned key")

    entries = document.get("keys")
    if not isinstance(entries, list):
        raise KeyManagementError("key document has no `keys` list")
    return tuple(VerificationKey.from_json(entry) for entry in entries)


class KeyStore:
    """Keys on disk, with the permission model checked in both directions.

    Refusing to *load* a loose-permissioned key matters more than refusing to write one:
    the file this catches is the one whose mode was widened after it was created, by a
    backup, a container copy, or somebody debugging.
    """

    def __init__(self, directory: Path | str) -> None:
        self.directory = Path(directory)

    def save(self, keyring: Keyring) -> Path:
        self.directory.mkdir(parents=True, exist_ok=True)
        os.chmod(self.directory, _PRIVATE_DIR_MODE)
        path = self.directory / "keyring.json"
        payload = {
            "schema": KEY_DOCUMENT_SCHEMA,
            "keys": [key.to_json() for key in keyring.keys()],
            "secrets": {
                kid: _b64(key.seed)
                for kid, key in keyring._signing.items()  # noqa: SLF001 - the store is the owner
            },
        }
        # Written to a private temp name and moved into place: a reader that opened the
        # file mid-write would otherwise see a truncated keyring and conclude there are no
        # keys, which for a fail-closed verifier is an outage.
        temp = path.with_suffix(".json.tmp")
        descriptor = os.open(temp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, _PRIVATE_FILE_MODE)
        with os.fdopen(descriptor, "w", encoding="utf-8") as handle:
            json.dump(payload, handle, sort_keys=True, separators=(",", ":"))
        os.replace(temp, path)
        os.chmod(path, _PRIVATE_FILE_MODE)
        return path

    def load(self, clock: Clock | None = None) -> Keyring:
        path = self.directory / "keyring.json"
        if not path.exists():
            raise KeyManagementError(f"no keyring at {path}")
        mode = stat.S_IMODE(path.stat().st_mode)
        if mode & 0o077:
            raise KeyManagementError(
                f"refusing to load {path}: mode {mode:04o} is readable beyond its owner, so the "
                f"signing key is not private. `chmod {_PRIVATE_FILE_MODE:04o}` it, and treat every "
                "key in it as compromised — anything with an account on this host could have read it."
            )
        payload = json.loads(path.read_text(encoding="utf-8"))
        if payload.get("schema") != KEY_DOCUMENT_SCHEMA:
            raise KeyManagementError(f"keyring schema {payload.get('schema')!r} is not supported")

        keyring = Keyring(clock)
        secrets_by_kid = payload.get("secrets") or {}
        for entry in payload.get("keys") or []:
            key = VerificationKey.from_json(entry)
            keyring._public[key.kid] = key  # noqa: SLF001
            seed = secrets_by_kid.get(key.kid)
            if seed is not None:
                raw = _unb64(str(seed))
                if ed25519.public_key(raw) != key.public_key:
                    raise KeyManagementError(f"stored secret for {key.kid} does not match its public key")
                keyring._signing[key.kid] = SigningKey(  # noqa: SLF001
                    kid=key.kid, seed=raw, public_key=key.public_key,
                    created_at_ms=key.created_at_ms,
                )
            if key.state == KEY_STATE_ACTIVE:
                keyring._active_kid = key.kid  # noqa: SLF001
        return keyring
