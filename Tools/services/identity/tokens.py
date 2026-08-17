"""Token format, the fake local issuer, and the validator.

Wire form: `tv1.<base64url(canonical claims JSON)>.<tag>`

Three decisions worth defending, because each is a footgun in the format this one
resembles:

  * **The claims segment must be canonically encoded, and a non-canonical one is rejected.**
    The tag covers bytes; the claims are an object. If two byte spellings of one object are
    both accepted, "verify the tag then parse" and "parse then re-serialize and verify"
    disagree, and every ambiguity in that gap has been a real vulnerability somewhere. Here
    there is exactly one legal encoding of a given claim set, checked by re-encoding.
  * **The algorithm is not in the token.** JWT's `alg` header is chosen by the sender, which
    is how `alg: none` happened. Here the schema prefix pins the format and the *validator*
    picks the adapter from its own trusted-issuer table. A token cannot nominate how it
    would like to be verified.
  * **`iss` is read before the tag is verified, and that is unavoidable.** You cannot select
    a key without knowing who claims to have signed. It is why the trusted-issuer set is a
    closed allowlist rather than a lookup: an unknown issuer is rejected before any of its
    other claims are believed, and nothing but adapter selection depends on `iss`.

**The only implemented signature adapter is deliberately forgeable.** See `adapters.py`.
"""

from __future__ import annotations

import base64
import json
import re
import secrets
from dataclasses import dataclass
from typing import Any, Mapping

from .adapters import (
    SignatureAdapter,
    SignatureVerificationKeyUnknown,
    UnsafeLocalTagAdapter,
    require_production,
    require_production_signing,
)
from .authority import RevocationSnapshot
from .clock import Clock, SystemClock
from .reason_codes import IdentityError


TOKEN_SCHEMA_VERSION = 1
TOKEN_PREFIX = f"tv{TOKEN_SCHEMA_VERSION}"

MAX_TOKEN_BYTES = 1024
MAX_ISSUER_LEN = 32
MAX_SUBJECT_LEN = 72
MAX_AUDIENCE_LEN = 64
MAX_TOKEN_ID_LEN = 32
MAX_PROVIDER_LEN = 16
MAX_SCOPES = 4
MAX_SCOPE_LEN = 16
MAX_TAG_LEN = 128
MAX_TOKEN_LIFETIME_MS = 86_400_000  # 24 h
MAX_CLOCK_SKEW_MS = 5_000
MAX_TIMESTAMP_MS = 4_102_444_800_000  # 2100-01-01; a bound, not a prophecy

SCOPE_PLAY = "play"

CLAIM_FIELDS = frozenset({"iss", "sub", "aud", "jti", "iat", "nbf", "exp", "provider", "scopes"})

_ID_RE = re.compile(r"\A[A-Za-z0-9._:-]+\Z")
_SCOPE_RE = re.compile(r"\A[a-z0-9._-]+\Z")
# `~` is the key-id separator (`adapters.KID_TAG_SEPARATOR`). It is outside the base64url
# alphabet, so `<kid>~<signature>` splits unambiguously and no signature can contain one.
# The key id rides in the tag rather than in a claim because a key *hint* belongs outside
# what it selects — the role `iss` already plays — and naming the wrong key simply fails
# verification. It also keeps the token schema version, which the doc contract freezes.
_TAG_RE = re.compile(r"\A[A-Za-z0-9_~-]+\Z")
_B64URL_RE = re.compile(r"\A[A-Za-z0-9_-]+\Z")


@dataclass(frozen=True)
class TokenClaims:
    """The claim set. `sub` is an account subject and stops at the slot boundary."""

    iss: str
    sub: str
    aud: str
    jti: str
    iat: int
    nbf: int
    exp: int
    provider: str
    scopes: tuple[str, ...]

    def to_mapping(self) -> dict[str, Any]:
        return {
            "iss": self.iss,
            "sub": self.sub,
            "aud": self.aud,
            "jti": self.jti,
            "iat": self.iat,
            "nbf": self.nbf,
            "exp": self.exp,
            "provider": self.provider,
            "scopes": list(self.scopes),
        }

    def canonical_bytes(self) -> bytes:
        return json.dumps(
            self.to_mapping(), sort_keys=True, separators=(",", ":"),
            ensure_ascii=True, allow_nan=False,
        ).encode("utf-8")


@dataclass(frozen=True)
class ValidatedToken:
    """A token that passed every check, and the claims it carried.

    Handed to `approval.py`, which reads `subject` once to admit a slot and then never
    passes it on. Nothing downstream of approval receives this object.
    """

    claims: TokenClaims
    issuer: str
    subject: str
    token_id: str
    expires_at_ms: int
    scopes: frozenset[str]


# ---------------------------------------------------------------------------------
# Encoding.
# ---------------------------------------------------------------------------------


def _b64url_encode(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode("ascii")


def _b64url_decode(text: str) -> bytes:
    if not _B64URL_RE.match(text):
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", "claims segment is not unpadded base64url")
    padded = text + "=" * (-len(text) % 4)
    try:
        return base64.urlsafe_b64decode(padded.encode("ascii"))
    except (ValueError, TypeError):
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", "claims segment did not decode") from None


def encode_token(claims: TokenClaims, adapter: SignatureAdapter) -> str:
    canonical = claims.canonical_bytes()
    token = f"{TOKEN_PREFIX}.{_b64url_encode(canonical)}.{adapter.sign(canonical)}"
    if len(token.encode("utf-8")) > MAX_TOKEN_BYTES:
        raise IdentityError("IDENTITY_TOKEN_TOO_LARGE", f"token exceeds {MAX_TOKEN_BYTES} bytes")
    return token


def decode_token(text: object) -> tuple[TokenClaims, str, bytes]:
    """Structure, bounds and canonicity only. Nothing here trusts a value."""
    if not isinstance(text, str) or not text:
        raise IdentityError("IDENTITY_TOKEN_MISSING", "token must be a non-empty string")
    if len(text.encode("utf-8")) > MAX_TOKEN_BYTES:
        raise IdentityError("IDENTITY_TOKEN_TOO_LARGE", f"token exceeds {MAX_TOKEN_BYTES} bytes")

    parts = text.split(".")
    if len(parts) != 3:
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", "expected `tv<n>.<claims>.<tag>`")
    prefix, claims_segment, tag = parts
    if not prefix.startswith("tv") or not prefix[2:].isdigit():
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", f"`{prefix}` is not a token schema prefix")
    if int(prefix[2:]) != TOKEN_SCHEMA_VERSION:
        raise IdentityError(
            "IDENTITY_TOKEN_SCHEMA_UNSUPPORTED",
            f"this validator speaks token schema {TOKEN_SCHEMA_VERSION}, got {prefix[2:]}",
        )
    if not tag or len(tag) > MAX_TAG_LEN or not _TAG_RE.match(tag):
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", "tag is empty, overlong or not base64url-safe")

    raw = _b64url_decode(claims_segment)
    try:
        payload = json.loads(raw.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", f"claims are not UTF-8 JSON: {exc}") from None

    claims = _parse_claims(payload)
    canonical = claims.canonical_bytes()
    if canonical != raw:
        # One object, one legal encoding. Rejecting the rest closes the gap between "verify
        # the bytes" and "parse the object", which is where this format family goes wrong.
        raise IdentityError(
            "IDENTITY_TOKEN_MALFORMED",
            "claims segment is not canonically encoded (sorted keys, no spaces, ASCII)",
        )
    return claims, tag, canonical


def _parse_claims(payload: Any) -> TokenClaims:
    if not isinstance(payload, dict) or any(not isinstance(k, str) for k in payload):
        raise IdentityError("IDENTITY_TOKEN_MALFORMED", "claims must be a JSON object")
    unknown = sorted(set(payload) - CLAIM_FIELDS)
    if unknown:
        raise IdentityError(
            "IDENTITY_TOKEN_CLAIM_UNKNOWN", f"undefined claim(s): {', '.join(unknown)}"
        )
    missing = sorted(CLAIM_FIELDS - set(payload))
    if missing:
        raise IdentityError("IDENTITY_TOKEN_CLAIM_MISSING", f"missing claim(s): {', '.join(missing)}")

    scopes = payload["scopes"]
    if not isinstance(scopes, list) or len(scopes) > MAX_SCOPES:
        raise IdentityError(
            "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`scopes` must be a list of at most {MAX_SCOPES}"
        )
    for scope in scopes:
        if not isinstance(scope, str) or len(scope) > MAX_SCOPE_LEN or not _SCOPE_RE.match(scope):
            raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"bad scope {scope!r}")
    if len(set(scopes)) != len(scopes):
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "`scopes` contains a duplicate")
    if list(scopes) != sorted(scopes):
        # Part of canonicity: an unsorted list is a second spelling of the same claim.
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "`scopes` must be sorted")

    return TokenClaims(
        iss=_claim_id(payload, "iss", MAX_ISSUER_LEN),
        sub=_claim_id(payload, "sub", MAX_SUBJECT_LEN),
        aud=_claim_id(payload, "aud", MAX_AUDIENCE_LEN),
        jti=_claim_id(payload, "jti", MAX_TOKEN_ID_LEN),
        iat=_claim_timestamp(payload, "iat"),
        nbf=_claim_timestamp(payload, "nbf"),
        exp=_claim_timestamp(payload, "exp"),
        provider=_claim_id(payload, "provider", MAX_PROVIDER_LEN),
        scopes=tuple(scopes),
    )


def _claim_id(payload: dict[str, Any], key: str, max_len: int) -> str:
    value = payload[key]
    if not isinstance(value, str) or not value:
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`{key}` must be a non-empty string")
    if len(value) > max_len:
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`{key}` must be <= {max_len} chars")
    if not _ID_RE.match(value):
        raise IdentityError(
            "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`{key}` may only contain [A-Za-z0-9._:-]"
        )
    return value


def _claim_timestamp(payload: dict[str, Any], key: str) -> int:
    value = payload[key]
    if isinstance(value, bool) or not isinstance(value, int):
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`{key}` must be an integer (ms)")
    if value < 0 or value > MAX_TIMESTAMP_MS:
        raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", f"`{key}` is outside the allowed epoch range")
    return value


# ---------------------------------------------------------------------------------
# Issuers. The real one, and the fake one that most of the test suite runs on.
# ---------------------------------------------------------------------------------


class TokenIssuer:
    """Mints tokens. How trustworthy that is depends entirely on the adapter it is given.

    Handed an `Ed25519SignatureAdapter` over a real `Keyring`, this is the authority: the
    tokens it mints carry a real asymmetric signature and a key id, and every community
    server can verify them holding only public keys.

    What this class still does **not** do is authenticate the *caller*. Deciding that the
    entity asking for a token is who it says it is belongs to a provider adapter
    (`SteamworksProviderAdapter`) plus an authenticated admin path on the service. An
    issuer that signs beautifully for anyone who asks is not an authority, so
    `require_production_signer` is about the signature only, and says so.

    `jti` is random here rather than a counter. A counter is reproducible, which is why
    `FakeLocalIssuer` keeps one — but a counter that restarts at 1 when the service
    restarts will re-mint an id that is already in the revocation list, and revoking one
    player's token would silently revoke another's. Uniqueness has to survive a restart.
    """

    issuer_id = "tarsiege-identity"
    default_provider = "tarsiege"

    def __init__(
        self,
        clock: Clock | None = None,
        adapter: SignatureAdapter | None = None,
        issuer_id: str | None = None,
        require_production_signer: bool = False,
    ) -> None:
        self.clock = clock or SystemClock()
        self.adapter = adapter or UnsafeLocalTagAdapter()
        if issuer_id is not None:
            self.issuer_id = issuer_id
        self._next_token = 0
        self.require_production_signer = require_production_signer
        if require_production_signer:
            # Checked at construction, not at first issue. An authority that only discovers
            # it has no vetted signer when the first player signs in has already started.
            require_production_signing(self.adapter)

    def _mint_token_id(self) -> str:
        return "jti." + secrets.token_urlsafe(16)

    def _token_issued(self) -> None:
        """Hook for an issuer that keeps sequence state. The real one keeps none."""

    def issue(
        self,
        subject: str,
        audience: str,
        lifetime_ms: int = 3_600_000,
        scopes: tuple[str, ...] = (SCOPE_PLAY,),
        not_before_offset_ms: int = 0,
        provider: str | None = None,
    ) -> str:
        if not isinstance(lifetime_ms, int) or isinstance(lifetime_ms, bool) or lifetime_ms <= 0:
            raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "lifetime_ms must be a positive integer")
        if lifetime_ms > MAX_TOKEN_LIFETIME_MS:
            raise IdentityError(
                "IDENTITY_TOKEN_LIFETIME_EXCESSIVE",
                f"lifetime {lifetime_ms} exceeds {MAX_TOKEN_LIFETIME_MS}",
            )
        if (isinstance(not_before_offset_ms, bool)
                or not isinstance(not_before_offset_ms, int)
                or not_before_offset_ms < 0):
            raise IdentityError(
                "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS",
                "not_before_offset_ms must be a non-negative integer")

        now = self.clock.now_ms()
        claims = TokenClaims(
            iss=self.issuer_id,
            sub=subject,
            aud=audience,
            jti=self._mint_token_id(),
            iat=now,
            nbf=now + not_before_offset_ms,
            exp=now + not_before_offset_ms + lifetime_ms,
            provider=provider or self.default_provider,
            scopes=tuple(sorted(scopes)),
        )
        # Re-parse through the public path so the issuer cannot mint something the
        # validator would reject as malformed. An issuer that can produce a token its own
        # validator refuses is a bug that only shows up in production.
        _parse_claims(claims.to_mapping())
        if claims.nbf < claims.iat or claims.exp <= claims.nbf:
            raise IdentityError(
                "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "issuer produced an invalid window")
        token = encode_token(claims, self.adapter)
        self._token_issued()
        return token


class FakeLocalIssuer(TokenIssuer):
    """Mints tokens with **no secret and no verification of who is asking**.

    It exists so the boundary can be exercised end to end with no provider account, which
    execution map §10 row 5 puts at weeks-to-months of lead time for Steamworks. It is not
    an authority. It will issue a token for any subject anyone names.

    `jti` is a counter rather than a random value. Uniqueness is all a token id owes, and a
    deterministic issuer makes a whole test suite reproducible byte-for-byte. `TokenIssuer`
    uses randomness instead, and its docstring says why a counter is wrong for a real one.
    """

    issuer_id = "fake-local"
    default_provider = "fake-local"

    def _mint_token_id(self) -> str:
        return f"jti.{self._next_token + 1}"

    def _token_issued(self) -> None:
        # Advanced only after a successful mint, so a rejected issue does not burn an id.
        self._next_token += 1


# ---------------------------------------------------------------------------------
# The validator.
# ---------------------------------------------------------------------------------


class TokenValidator:
    """Order matters, and the order is the contract. See `docs/IDENTITY_BOUNDARY.md` §4."""

    def __init__(
        self,
        trusted_issuers: Mapping[str, SignatureAdapter],
        audience: str,
        clock: Clock | None = None,
        max_clock_skew_ms: int = MAX_CLOCK_SKEW_MS,
        require_production_adapters: bool = False,
    ) -> None:
        if not trusted_issuers:
            raise ValueError("a validator with no trusted issuer accepts nothing; say so explicitly")
        if (isinstance(max_clock_skew_ms, bool)
                or not isinstance(max_clock_skew_ms, int)
                or max_clock_skew_ms < 0 or max_clock_skew_ms > MAX_CLOCK_SKEW_MS):
            raise ValueError(f"max_clock_skew_ms must be in [0, {MAX_CLOCK_SKEW_MS}]")
        self.trusted_issuers = dict(trusted_issuers)
        self.audience = audience
        self.clock = clock or SystemClock()
        self.max_clock_skew_ms = max_clock_skew_ms
        self.require_production_adapters = require_production_adapters

    def validate(
        self,
        token: object,
        required_scope: str | None = SCOPE_PLAY,
        revocations: RevocationSnapshot | None = None,
        max_revocation_staleness_ms: int | None = None,
    ) -> ValidatedToken:
        claims, tag, canonical = decode_token(token)  # structure, bounds, canonicity
        now = self.clock.now_ms()

        # `iss` selects the adapter and nothing else. An unknown issuer dies here, before
        # any other claim it carries has been believed.
        adapter = self.trusted_issuers.get(claims.iss)
        if adapter is None:
            raise IdentityError("IDENTITY_TOKEN_ISSUER_UNKNOWN", f"`{claims.iss}` is not trusted")
        if self.require_production_adapters:
            try:
                require_production(adapter)
            except Exception as exc:
                raise IdentityError("IDENTITY_ADAPTER_NOT_PRODUCTION", str(exc)) from None

        try:
            verified = adapter.verify(canonical, tag)
        except SignatureVerificationKeyUnknown as exc:
            # A key id this validator cannot resolve is *usually* a stale key document after
            # the authority rotated, not a forgery — but from here the two are
            # indistinguishable, so it is rejected identically and the difference lives in
            # the audit detail, which is what an operator debugs from. Reusing the existing
            # issuer code rather than minting a new one: §8's client-facing collapse is the
            # same either way, and the reason vocabulary is locked by the doc contract.
            raise IdentityError("IDENTITY_TOKEN_ISSUER_UNKNOWN", str(exc)) from None
        if not verified:
            raise IdentityError("IDENTITY_TOKEN_TAG_INVALID", "tag did not verify")

        # Everything below reads a claim's *value*, so it runs after verification.
        if claims.aud != self.audience:
            raise IdentityError(
                "IDENTITY_TOKEN_AUDIENCE_MISMATCH", "token was minted for a different audience"
            )
        if claims.exp <= claims.nbf:
            raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "`exp` must be after `nbf`")
        if claims.nbf < claims.iat:
            raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "`nbf` must not precede `iat`")
        if claims.exp - claims.iat > MAX_TOKEN_LIFETIME_MS:
            raise IdentityError(
                "IDENTITY_TOKEN_LIFETIME_EXCESSIVE",
                f"lifetime {claims.exp - claims.iat} exceeds {MAX_TOKEN_LIFETIME_MS}",
            )
        if now + self.max_clock_skew_ms < claims.nbf:
            raise IdentityError("IDENTITY_TOKEN_NOT_YET_VALID", "now is before the token's not-before")
        if now - self.max_clock_skew_ms >= claims.exp:
            raise IdentityError("IDENTITY_TOKEN_EXPIRED", "now is past the token's expiry")
        if required_scope is not None and required_scope not in claims.scopes:
            raise IdentityError("IDENTITY_TOKEN_SCOPE_MISSING", f"token lacks scope `{required_scope}`")

        if revocations is not None:
            if max_revocation_staleness_ms is not None and revocations.is_stale(
                now, max_revocation_staleness_ms
            ):
                # Fail closed. A server whose revocation refresh has died is a server that
                # accepts revoked tokens indefinitely, and it cannot tell that it is doing
                # so — the list simply stops growing.
                raise IdentityError(
                    "IDENTITY_REVOCATION_STALE",
                    f"snapshot is {now - revocations.as_of_ms} ms old, bound is {max_revocation_staleness_ms} ms",
                )
            if revocations.contains(claims.jti):
                raise IdentityError("IDENTITY_TOKEN_REVOKED", "token id is revoked")
        elif max_revocation_staleness_ms is not None:
            raise IdentityError(
                "IDENTITY_REVOCATION_STALE", "a staleness bound was declared but no snapshot was supplied"
            )

        return ValidatedToken(
            claims=claims,
            issuer=claims.iss,
            subject=claims.sub,
            token_id=claims.jti,
            expires_at_ms=claims.exp,
            scopes=frozenset(claims.scopes),
        )
