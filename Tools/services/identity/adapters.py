"""Signature and provider adapters. **NOTHING IN THIS MODULE IS PRODUCTION-READY.**

Read this before using anything here.

The provider-independent half of the identity boundary — token shape, validation order,
revocation, bans, the account-to-slot boundary, the approval reason codes — is real code
with real tests. The two things that are *not* provider-independent are the signature and
the account source, and both are here, and both are stubs.

Two kinds of adapter, for two different jobs:

  * `SignatureAdapter` answers "was this token minted by someone entitled to mint it".
    The only implemented one, `UnsafeLocalTagAdapter`, **answers that question wrongly on
    purpose**: it is a bare SHA-256 over the claims with no key, so anyone can compute a
    valid tag for any claims they like. It detects corruption. It does not detect forgery,
    and it is not trying to.
  * `ProviderIdentityAdapter` answers "which account is this". The only implemented one,
    `FakeLocalProviderAdapter`, invents accounts from local names.

**Why a deliberately forgeable tag rather than an HMAC.** An HMAC needs a key, a key needs
key management, and key management built as scaffolding is the kind of scaffolding that
ships. A fake authority that *looks* cryptographic is worse than one that visibly is not:
it invites exactly one mistake — deploying it — and gives no signal at the moment the
mistake is made. This one cannot be mistaken for real, and `require_production` makes the
mistake loud rather than silent.

Every adapter declares `production_ready`, every declaration in this file is `False`, and
`test_identity.py` asserts that no adapter anywhere claims otherwise. When a real one
lands, that test is the thing that has to be edited on purpose.
"""

from __future__ import annotations

import hashlib
from abc import ABC, abstractmethod


PRODUCTION_READY = False
"""Module-level statement of fact. Nothing here is safe to deploy."""


class UnsafeAdapterError(RuntimeError):
    """Raised when production behaviour is demanded from a non-production adapter."""


class AdapterNotImplementedError(NotImplementedError):
    """Raised by the labelled-but-unbuilt adapters, naming what is actually missing."""


# ---------------------------------------------------------------------------------
# Signature adapters — "was this token minted by someone entitled to mint it?"
# ---------------------------------------------------------------------------------


class SignatureAdapter(ABC):
    algorithm: str = "undefined"
    production_ready: bool = False

    @abstractmethod
    def sign(self, canonical_claims: bytes) -> str:
        """Return the tag for these exact canonical claim bytes."""

    @abstractmethod
    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        """Constant-time where it matters; here it does not, because there is no secret."""


class UnsafeLocalTagAdapter(SignatureAdapter):
    """SHA-256 over the canonical claims, with **no key**. Forgeable by anyone. By design.

    What it is good for: catching a truncated, re-encoded or hand-edited token in a local
    test, so that a test failure says "the tag did not verify" instead of "the claims
    parsed into something surprising".

    What it is not good for: anything. There is no secret. `sign` is a pure function of
    public data, so an attacker computes it as easily as the issuer does.
    """

    algorithm = "unsafe-sha256-tag-v1"
    production_ready = False

    def sign(self, canonical_claims: bytes) -> str:
        return hashlib.sha256(canonical_claims).hexdigest()[:32]

    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        return self.sign(canonical_claims) == tag


class Ed25519SignatureAdapter(SignatureAdapter):
    """UNIMPLEMENTED. The shape a real signature adapter would take.

    Missing, and none of it is a small job:
      * a signing key, generated somewhere that is not a developer's laptop;
      * key storage with an access model, and a rotation policy with an overlap window;
      * a public-key distribution path so a game server can verify without phoning home,
        and a revocation story for the signing key itself;
      * a constant-time verify, which Python's stdlib does not provide for Ed25519 —
        `hashlib` has no asymmetric primitives, so this needs `cryptography` or `PyNaCl`,
        and this package is stdlib-only by constraint.
    """

    algorithm = "ed25519"
    production_ready = False

    def sign(self, canonical_claims: bytes) -> str:
        raise AdapterNotImplementedError(
            "Ed25519SignatureAdapter is a label, not an implementation: no signing key, no "
            "key storage, no rotation policy, no distribution path, and no asymmetric "
            "primitive in the standard library. See docs/IDENTITY_BOUNDARY.md."
        )

    def verify(self, canonical_claims: bytes, tag: str) -> bool:
        raise AdapterNotImplementedError(
            "Ed25519SignatureAdapter is a label, not an implementation. See "
            "docs/IDENTITY_BOUNDARY.md."
        )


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
    to be anyone. This exists so the *boundary* can be tested end to end without a
    provider account, which execution map §10.5 puts at weeks-to-months of lead time for
    Steamworks and days for EOS/UGS.
    """

    provider = "fake-local"
    production_ready = False

    def resolve(self, provider_credential: str) -> str:
        if not isinstance(provider_credential, str) or not provider_credential.strip():
            raise ValueError("provider credential must be a non-empty string")
        digest = hashlib.sha256(provider_credential.strip().encode("utf-8")).hexdigest()
        return f"fake-local:{digest[:16]}"


class _UnimplementedProviderAdapter(ProviderIdentityAdapter):
    production_ready = False
    blocker: str = "undefined"

    def resolve(self, provider_credential: str) -> str:
        raise AdapterNotImplementedError(
            f"{type(self).__name__} is a label, not an implementation. Blocker: {self.blocker} "
            "See docs/IDENTITY_BOUNDARY.md and MULTIPLAYER_E_G_EXECUTION_MAP.md §10 row 5."
        )


class SteamworksProviderAdapter(_UnimplementedProviderAdapter):
    """UNIMPLEMENTED. The longest-lead item in the whole project."""

    provider = "steam"
    blocker = (
        "a Steamworks partner account — company entity, US $100 app fee, bank and tax "
        "details — then AuthSessionTicket issuance in-client and BeginAuthSession "
        "validation server-side, neither of which exists here. Weeks to months."
    )


class EpicOnlineServicesProviderAdapter(_UnimplementedProviderAdapter):
    """UNIMPLEMENTED."""

    provider = "eos"
    blocker = (
        "an Epic Online Services developer account and product, then EOS Connect ID token "
        "issuance and server-side JWT verification against Epic's JWKS. Days."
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

PRODUCTION_READY_ADAPTERS: frozenset[str] = frozenset()
"""Algorithms/providers cleared for production. Empty, and an edit to it is a decision."""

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


def require_production(adapter: SignatureAdapter | ProviderIdentityAdapter) -> None:
    """Fail loudly rather than quietly accept a fake authority in a real deployment.

    Called by the validator when `require_production=True`. The point is that the moment
    somebody points a real server at this code, they get an exception with the reason in
    it — instead of a service that works perfectly and authenticates nobody.
    """
    name = getattr(adapter, "algorithm", None) or getattr(adapter, "provider", "unknown")
    if adapter.production_ready and name in PRODUCTION_READY_ADAPTERS:
        return
    raise UnsafeAdapterError(
        f"`{name}` is not production-ready: {type(adapter).__name__} is local scaffolding with "
        "no cryptographic guarantee. Refusing to run a production validation against it. See "
        "docs/IDENTITY_BOUNDARY.md §'Not implemented'."
    )
