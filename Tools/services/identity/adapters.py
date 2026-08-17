"""Signature and provider adapters — now with a real one of each.

This file used to open by saying that nothing in it was production-ready. That is no longer
true, and the change is the point of this module's existence, so here is exactly what
moved and what did not.

**Real now.** `Ed25519SignatureAdapter` is a genuine asymmetric signature over the
canonical claims, keyed from `keys.py`, performed by `crypto_backends.py` — OpenSSL's
vetted constant-time C where available, and a pure-Python RFC 8032 implementation pinned to
the official test vectors where not. Asymmetric rather than an HMAC because Tarsiege ships
**community servers**: a symmetric scheme would have to hand the minting key to every
operator, and an operator holding the minting key can forge a token for any account. The
old objection to an HMAC — "a key needs key management, and key management built as
scaffolding is the kind of scaffolding that ships" — was correct, and the answer was to
build the key management rather than to keep avoiding the key. It is in `keys.py`.

**Still fake, still labelled.** `UnsafeLocalTagAdapter` remains, unchanged and still
keyless, because a great deal of this package's test suite is *about* the boundary rather
than about cryptography, and those tests are better served by a signature that is fast and
obviously fake than by a real one that makes every test a key-management exercise.

**The production gate is now two questions, not one.** Verifying and signing have different
threat models, so collapsing them into a single `production_ready` bool would have to
answer the stricter one for both, and would then declare the pure-Python verifier
unsuitable for the community servers it was written for.

  * `production_ready` — **verification**. Reads only public data: public key, message,
    signature. Nothing for a timing channel to leak.
  * `production_ready_signing` — **signing**. Touches the secret scalar, so it wants vetted
    constant-time code, and is False when only the pure-Python fallback is present.

`PRODUCTION_READY` is now `True` and `PRODUCTION_READY_ADAPTERS` names `ed25519`. That edit
was the deliberate act the old comment demanded. The adapters that are still stubs still say
so individually, and `test_identity.py` still asserts the whole table rather than trusting
this docstring.
"""

from __future__ import annotations

import base64
import hashlib
import hmac
from abc import ABC, abstractmethod

from . import ed25519
from .crypto_backends import Ed25519Backend, select_backend
from .keys import Keyring, VerificationKey
from .steam import (
    OWNER_POLICY_PLAYER,
    OWNER_POLICIES,
    SteamTicketError,
    SteamTicketVerifier,
    UnconfiguredSteamTicketVerifier,
)


PRODUCTION_READY = True
"""Module-level statement of fact: this module now contains production-grade code.

It does **not** mean every adapter here is safe — `UnsafeLocalTagAdapter` is still keyless
and still forgeable, and it still says so. It means the blanket claim that nothing here can
be deployed is no longer accurate, and per-adapter flags are now the thing to read."""

KID_TAG_SEPARATOR = "~"
"""Splits `<kid>~<signature>` inside the token's tag segment.

The key id lives in the tag rather than in a signed claim for two reasons. The dull one is
that adding a claim would change the token schema, and the schema version is frozen. The
real one is that a key hint belongs *outside* what it selects the key for: it is the same
role `iss` already plays, it is unauthenticated by construction, and naming the wrong key
simply fails verification. `~` is outside the base64url alphabet, so the split is
unambiguous."""


class UnsafeAdapterError(RuntimeError):
    """Raised when production behaviour is demanded from a non-production adapter."""


class AdapterNotImplementedError(NotImplementedError):
    """Raised by the labelled-but-unbuilt adapters, naming what is actually missing."""


class SignatureVerificationKeyUnknown(LookupError):
    """The tag named a key id this validator has no usable key for.

    Its own exception rather than a False return, because the two are operationally
    different: a bad signature is a forgery attempt, an unknown key id usually means this
    server's key document is stale and the authority has rotated. The validator maps it to
    a rejection either way, but the detail string is what an operator debugs from.
    """


# ---------------------------------------------------------------------------------
# Signature adapters — "was this token minted by someone entitled to mint it?"
# ---------------------------------------------------------------------------------


class SignatureAdapter(ABC):
    algorithm: str = "undefined"
    production_ready: bool = False
    production_ready_signing: bool = False

    @abstractmethod
    def sign(self, canonical_claims: bytes) -> str:
        """Return the tag for these exact canonical claim bytes."""

    @abstractmethod
    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        """Constant-time where a secret is involved; see each implementation."""


class UnsafeLocalTagAdapter(SignatureAdapter):
    """SHA-256 over the canonical claims, with **no key**. Forgeable by anyone. By design.

    Kept deliberately after the real adapter landed. Most of this package's tests are about
    the identity *boundary* — slots, bans, revocation, approval ordering — and want a
    signature that is instant and unmistakably fake. Anything that needs a real signature
    uses `Ed25519SignatureAdapter`, and `require_production` refuses this one.
    """

    algorithm = "unsafe-sha256-tag-v1"
    production_ready = False
    production_ready_signing = False

    def sign(self, canonical_claims: bytes) -> str:
        return hashlib.sha256(canonical_claims).hexdigest()[:32]

    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        # compare_digest despite there being no secret: it costs nothing and stops this
        # from becoming the copy-paste source for a comparison that does have one.
        return hmac.compare_digest(self.sign(canonical_claims), tag)


class Ed25519SignatureAdapter(SignatureAdapter):
    """Real Ed25519 over the canonical claims, with key rotation carried in the tag.

    Two ways to construct one, matching the two sides of the boundary:

      * the **authority** passes a `Keyring` holding secrets, and can sign;
      * a **game server** passes `verification_keys` — the public halves it got from the
        authority's key document — and can only verify. It is not merely that it *should*
        not sign; with no secret in hand it cannot, and `sign` says so.

    That asymmetry is the reason this is asymmetric crypto at all. A community server
    verifies every joining player without ever being able to mint a token.
    """

    algorithm = "ed25519"
    production_ready = True

    def __init__(
        self,
        keyring: Keyring | None = None,
        verification_keys: dict[str, VerificationKey] | None = None,
        backend: Ed25519Backend | None = None,
        now_ms: int | None = None,
    ) -> None:
        if keyring is None and not verification_keys:
            raise ValueError(
                "an Ed25519 adapter needs either a Keyring (to sign and verify) or a set of "
                "verification keys (to verify). One with neither accepts nothing and would fail "
                "every join with a confusing reason."
            )
        self.keyring = keyring
        self._verification_keys = dict(verification_keys or {})
        self.backend = backend or select_backend()
        self._now_ms = now_ms

    @property
    def production_ready_signing(self) -> bool:
        """True only when a vetted constant-time backend is doing the signing."""
        return self.keyring is not None and self.backend.production_sign

    def _clock_now(self) -> int:
        if self._now_ms is not None:
            return self._now_ms
        if self.keyring is not None:
            return self.keyring.clock.now_ms()
        # A verify-only adapter with no injected clock cannot judge key expiry, so it
        # refuses rather than guessing — see `_lookup`.
        return -1

    def sign(self, canonical_claims: bytes) -> str:
        if self.keyring is None:
            raise UnsafeAdapterError(
                "this adapter holds only public keys and cannot sign. That is the intended shape "
                "on a game server: it verifies tokens, it does not mint them."
            )
        key = self.keyring.active()
        signature = self.backend.sign(key.seed, canonical_claims)
        encoded = base64.urlsafe_b64encode(signature).rstrip(b"=").decode("ascii")
        return f"{key.kid}{KID_TAG_SEPARATOR}{encoded}"

    def _lookup(self, kid: str) -> VerificationKey:
        if self.keyring is not None:
            key = self.keyring.verification_key(kid)
            if key is not None:
                return key
            raise SignatureVerificationKeyUnknown(
                f"no usable key `{kid}` in the ring (unknown, revoked, or past its overlap window)"
            )
        key = self._verification_keys.get(kid)
        if key is None:
            raise SignatureVerificationKeyUnknown(
                f"no key `{kid}` in this server's key document — it is probably stale; the "
                "authority may have rotated. Refresh from /v1/keys."
            )
        now = self._clock_now()
        if now < 0:
            raise SignatureVerificationKeyUnknown(
                "a verify-only adapter was built without a clock, so key expiry and revocation "
                "cannot be judged. Refusing rather than accepting a possibly-revoked key."
            )
        if not key.usable_for_verification(now):
            raise SignatureVerificationKeyUnknown(f"key `{kid}` is revoked or past its overlap window")
        return key

    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        kid, separator, encoded = tag.partition(KID_TAG_SEPARATOR)
        if not separator or not kid or not encoded:
            return False
        key = self._lookup(kid)  # raises; an unknown key is not the same as a bad signature
        try:
            signature = base64.urlsafe_b64decode(encoded.encode("ascii") + b"=" * (-len(encoded) % 4))
        except (ValueError, TypeError):
            return False
        return self.backend.verify(key.public_key, canonical_claims, signature)


# ---------------------------------------------------------------------------------
# Provider adapters — "which account is this?"
# ---------------------------------------------------------------------------------


class ProviderIdentityAdapter(ABC):
    provider: str = "undefined"
    production_ready: bool = False

    @abstractmethod
    def resolve(self, provider_credential: str) -> str:
        """Map a provider credential to an opaque account subject.

        The returned subject is the **only** thing the rest of this package ever sees of an
        account, and even it stops at the slot boundary (`slots.py`).
        """


class FakeLocalProviderAdapter(ProviderIdentityAdapter):
    """Invents accounts from local names. No verification of any kind.

    `resolve("ada")` returns a stable subject for "ada" and always will. Anyone can claim
    to be anyone. It stays because local development, the two-process smoke and most of the
    boundary tests need an account without needing a provider.
    """

    provider = "fake-local"
    production_ready = False

    def resolve(self, provider_credential: str) -> str:
        if not isinstance(provider_credential, str) or not provider_credential.strip():
            raise ValueError("provider credential must be a non-empty string")
        digest = hashlib.sha256(provider_credential.strip().encode("utf-8")).hexdigest()
        return f"fake-local:{digest[:16]}"


class SteamworksProviderAdapter(ProviderIdentityAdapter):
    """Real Steam account resolution. Production-ready exactly when it has a credential.

    The verifier is injected (`steam.py` explains why), so this class is complete code
    whose readiness is a deployment fact: given a publisher Web API key it authenticates
    tickets against Valve, and given nothing it refuses loudly. It never falls back to
    trusting a client-asserted id — the failure that would make Steam integration look
    finished while authenticating nobody.
    """

    provider = "steam"

    def __init__(
        self,
        verifier: SteamTicketVerifier | None = None,
        identity: str | None = "tarsiege",
        owner_subject_policy: str = OWNER_POLICY_PLAYER,
    ) -> None:
        if owner_subject_policy not in OWNER_POLICIES:
            raise ValueError(f"unknown owner policy {owner_subject_policy!r}")
        self.verifier = verifier or UnconfiguredSteamTicketVerifier()
        self.identity = identity
        self.owner_subject_policy = owner_subject_policy

    @property
    def production_ready(self) -> bool:
        return bool(getattr(self.verifier, "production_ready", False))

    def resolve(self, provider_credential: str) -> str:
        """`provider_credential` is the hex auth session ticket from the Steam client."""
        result = self.verifier.verify_ticket(provider_credential, identity=self.identity)
        return result.subject(self.owner_subject_policy)


class _UnimplementedProviderAdapter(ProviderIdentityAdapter):
    production_ready = False
    blocker: str = "undefined"

    def resolve(self, provider_credential: str) -> str:
        raise AdapterNotImplementedError(
            f"{type(self).__name__} is a label, not an implementation. Blocker: {self.blocker} "
            "See docs/IDENTITY_BOUNDARY.md and MULTIPLAYER_E_G_EXECUTION_MAP.md §10 row 5."
        )


class EpicOnlineServicesProviderAdapter(_UnimplementedProviderAdapter):
    """UNIMPLEMENTED. Left as a label on purpose: nothing in the launch plan needs EOS."""

    provider = "eos"
    blocker = (
        "an Epic Online Services developer account and product, then EOS Connect ID token "
        "issuance and server-side JWT verification against Epic's JWKS. Days — but note that "
        "the launch decision is community servers first, Steam later, and EOS is neither."
    )


class UnityGamingServicesProviderAdapter(_UnimplementedProviderAdapter):
    """UNIMPLEMENTED."""

    provider = "ugs"
    blocker = (
        "a Unity Gaming Services project and an Authentication service configuration, then "
        "token verification against UGS's JWKS. Days."
    )


# ---------------------------------------------------------------------------------
# The production gate.
# ---------------------------------------------------------------------------------

PRODUCTION_READY_ADAPTERS: frozenset[str] = frozenset({"ed25519", "steam"})
"""Algorithms/providers cleared for production, by name.

`ed25519` is cleared unconditionally for verification; whether its *signing* is cleared is
a per-instance question about the backend, which is why `require_production_signing` exists
separately. `steam` is cleared as code, and each instance still reports False until it
holds a real publisher credential.

Membership here is necessary and not sufficient: `require_production` checks the instance's
own flag as well, so listing an algorithm cannot promote a stub that happens to share its
name."""

ALL_SIGNATURE_ADAPTERS: tuple[type[SignatureAdapter], ...] = (
    UnsafeLocalTagAdapter,
    Ed25519SignatureAdapter,
)

ALL_PROVIDER_ADAPTERS: tuple[type[ProviderIdentityAdapter], ...] = (
    FakeLocalProviderAdapter,
    SteamworksProviderAdapter,
    EpicOnlineServicesProviderAdapter,
    UnityGamingServicesProviderAdapter,
)


def _adapter_name(adapter: object) -> str:
    return getattr(adapter, "algorithm", None) or getattr(adapter, "provider", "unknown")


def require_production(adapter: SignatureAdapter | ProviderIdentityAdapter) -> None:
    """Refuse a fake authority in a real deployment. **Verification readiness.**

    Called by the validator when `require_production=True`. The point is unchanged from
    when nothing here was real: the moment somebody points a production server at
    scaffolding, they get an exception naming it — instead of a service that works
    perfectly and authenticates nobody.
    """
    name = _adapter_name(adapter)
    if adapter.production_ready and name in PRODUCTION_READY_ADAPTERS:
        return
    raise UnsafeAdapterError(
        f"`{name}` is not production-ready for verification: {type(adapter).__name__} is local "
        "scaffolding with no cryptographic guarantee. Refusing to run a production validation "
        "against it. See docs/IDENTITY_BOUNDARY.md §'Not implemented'."
    )


def require_production_signing(adapter: SignatureAdapter) -> None:
    """Refuse to *mint* tokens with a signer that cannot promise constant time.

    Separate from `require_production` because the answers genuinely differ: the
    pure-Python Ed25519 verifier is fine on every community server, and the same code
    signing on the authority is a remote timing channel against the one secret that
    matters. An authority that quietly fell back to it would look identical from outside.
    """
    name = _adapter_name(adapter)
    if getattr(adapter, "production_ready_signing", False) and name in PRODUCTION_READY_ADAPTERS:
        return
    raise UnsafeAdapterError(
        f"`{name}` may not sign in production: {type(adapter).__name__} has no vetted "
        "constant-time signing backend (install OpenSSL 1.1.1+, or accept the labelled "
        "pure-Python signer explicitly). See docs/IDENTITY_BOUNDARY.md."
    )


__all__ = [
    "PRODUCTION_READY",
    "PRODUCTION_READY_ADAPTERS",
    "ALL_SIGNATURE_ADAPTERS",
    "ALL_PROVIDER_ADAPTERS",
    "AdapterNotImplementedError",
    "Ed25519SignatureAdapter",
    "EpicOnlineServicesProviderAdapter",
    "FakeLocalProviderAdapter",
    "ProviderIdentityAdapter",
    "SignatureAdapter",
    "SignatureVerificationKeyUnknown",
    "SteamTicketError",
    "SteamworksProviderAdapter",
    "UnityGamingServicesProviderAdapter",
    "UnsafeAdapterError",
    "UnsafeLocalTagAdapter",
    "ed25519",
    "require_production",
    "require_production_signing",
]
