"""Two reason vocabularies, and the deliberate lossy mapping between them.

§C13 requires every rejection to carry a machine-readable reason. §C8 requires a
compatibility mismatch to be "an explicit rejection instead of mysterious correction spam."
Those two requirements pull in opposite directions the moment identity enters the picture:

  * A **compatibility** rejection should be precise, and telling an unauthenticated peer
    "your content hash differs" reveals nothing it did not already know — it computed the
    hash itself.
  * An **identity** rejection should not be precise. "That account is banned", "that token
    was revoked" and "that signature is forged" are three different pieces of intelligence,
    and handing them to whoever asks turns connection approval into an oracle: a probe that
    answers "is this account banned" for any account, or "is this token still live" for a
    stolen one.

So there are two vocabularies. `AUDIT_REASONS` is what the server logs and what telemetry
counts — precise, one code per distinguishable cause. `CLIENT_REASONS` is what crosses the
socket — coarse, and collapsing on purpose. `CLIENT_REASON_BY_AUDIT` is the mapping, and
`test_approval.py` asserts that the collapse actually collapses: banned, revoked, forged
and wrong-audience must all arrive at the client as the same four characters.

The one identity reason kept distinct is `REJECT_REAUTHENTICATE`. An expired token is the
only identity failure a well-behaved client can fix by itself, telling it so is worth real
usability, and "this token is past its expiry" is something the holder can read off the
token anyway.

These tables are the identity lane's contribution to the §C13 registry
(`Tools/boundary/a2/reason-codes.tsv`), which is bundle E3's to create and does not exist
yet. They are kept importable so E3 generates rows from code rather than transcribing them.
"""

from __future__ import annotations


# ---------------------------------------------------------------------------------
# Audit vocabulary — server-side, precise, never sent to an unauthenticated peer.
# ---------------------------------------------------------------------------------

AUDIT_REASONS: dict[str, str] = {
    # -- §C8 compatibility, evaluated before anything identity-shaped --------------
    "COMPAT_REQUEST_MALFORMED": "Approval request was not a well-formed, bounded object.",
    "COMPAT_SCHEMA_UNSUPPORTED": "Approval request `schema` is not a version this server speaks.",
    "COMPAT_PROTOCOL_MISMATCH": "Client protocol version differs from the server's.",
    "COMPAT_CONTENT_HASH_MISMATCH": "Client SimulationContentHash differs from the server's.",
    # -- token structure and bounds ------------------------------------------------
    "IDENTITY_TOKEN_MISSING": "Approval request carried no token.",
    "IDENTITY_TOKEN_TOO_LARGE": "Token exceeded MAX_TOKEN_BYTES.",
    "IDENTITY_TOKEN_MALFORMED": "Token was not `tv<n>.<claims>.<tag>` with base64url claims.",
    "IDENTITY_TOKEN_SCHEMA_UNSUPPORTED": "Token schema is not a version this validator speaks.",
    "IDENTITY_TOKEN_CLAIM_MISSING": "A required claim was absent.",
    "IDENTITY_TOKEN_CLAIM_UNKNOWN": "Token carried a claim this schema does not define.",
    "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS": "A claim was well typed and outside its declared bound.",
    # -- token authenticity and applicability --------------------------------------
    "IDENTITY_TOKEN_ISSUER_UNKNOWN": "Token names an issuer this validator does not trust.",
    "IDENTITY_TOKEN_TAG_INVALID": "Token integrity tag did not verify against its claims.",
    "IDENTITY_TOKEN_AUDIENCE_MISMATCH": "Token was minted for a different audience.",
    "IDENTITY_TOKEN_NOT_YET_VALID": "Now is before the token's not-before, beyond allowed skew.",
    "IDENTITY_TOKEN_EXPIRED": "Now is past the token's expiry, beyond allowed skew.",
    "IDENTITY_TOKEN_LIFETIME_EXCESSIVE": "Token lifetime exceeds MAX_TOKEN_LIFETIME_MS.",
    "IDENTITY_TOKEN_SCOPE_MISSING": "Token does not carry the scope this action requires.",
    "IDENTITY_TOKEN_REVOKED": "Token id appears in the revocation snapshot.",
    # -- authority-side faults, which are the server's problem, not the player's ----
    "IDENTITY_REVOCATION_STALE": "Revocation snapshot is older than the declared propagation bound.",
    "IDENTITY_ADAPTER_NOT_PRODUCTION": "A production validation was attempted with a non-production adapter.",
    "IDENTITY_SLOT_TABLE_CLOSED": "The match's slot table has been closed.",
    # -- capacity -------------------------------------------------------------------
    "IDENTITY_SLOTS_EXHAUSTED": "The match has no free player slot.",
    # -- account standing ------------------------------------------------------------
    "IDENTITY_ACCOUNT_BANNED": "An active ban covers this account in this scope.",
    # -- ban administration (never reaches a game client) ----------------------------
    "AUTHZ_PRINCIPAL_UNKNOWN": "Acting principal is not registered with this authority.",
    "AUTHZ_ROLE_INSUFFICIENT": "Principal's role does not permit this action.",
    "AUTHZ_SCOPE_NOT_OWNED": "Principal does not own the scope it tried to act in.",
    "AUTHZ_SELF_ACTION_FORBIDDEN": "A principal may not issue or lift a ban on its own account.",
    "AUTHZ_BAN_NOT_FOUND": "No ban with that id.",
    "AUTHZ_BAN_ALREADY_LIFTED": "That ban has already been lifted.",
    "AUTHZ_FIELD_OUT_OF_BOUNDS": "A ban field was well typed and outside its declared bound.",
    "IDENTITY_ENDPOINT_UNKNOWN": "No such method/path pair on the identity service.",
}


SERVICE_ONLY_REASONS: frozenset[str] = frozenset(
    {name for name in AUDIT_REASONS if name.startswith("AUTHZ_")} | {"IDENTITY_ENDPOINT_UNKNOWN"}
)
"""Reasons that can only arise administering the authority, never at connection approval.

They have no client mapping because no game client ever sees one. `test_approval.py`
asserts the partition — every audit reason is either mapped to a client reason or is in
here, and none is in both — so a new reason code cannot be added without deciding which it
is."""


# ---------------------------------------------------------------------------------
# Client vocabulary — what actually crosses the socket at connection approval.
# ---------------------------------------------------------------------------------

CLIENT_REASONS: dict[str, str] = {
    "REJECT_MALFORMED": "The approval request could not be read.",
    "REJECT_PROTOCOL_MISMATCH": "This server runs a different protocol version. Update the game.",
    "REJECT_CONTENT_MISMATCH": "This server runs different simulation content. Update the game.",
    "REJECT_REAUTHENTICATE": "Sign in again and retry.",
    "REJECT_UNAUTHORIZED": "This account may not join this server.",
    "REJECT_SERVER_FULL": "The server has no free player slot.",
    "REJECT_UNAVAILABLE": "The server cannot verify identities right now. Try again later.",
}


CLIENT_REASON_BY_AUDIT: dict[str, str] = {
    "COMPAT_REQUEST_MALFORMED": "REJECT_MALFORMED",
    "COMPAT_SCHEMA_UNSUPPORTED": "REJECT_PROTOCOL_MISMATCH",
    "COMPAT_PROTOCOL_MISMATCH": "REJECT_PROTOCOL_MISMATCH",
    "COMPAT_CONTENT_HASH_MISMATCH": "REJECT_CONTENT_MISMATCH",
    # Everything below is deliberately lossy. A probe learns "no", and nothing else.
    "IDENTITY_TOKEN_MISSING": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_TOO_LARGE": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_MALFORMED": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_SCHEMA_UNSUPPORTED": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_CLAIM_MISSING": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_CLAIM_UNKNOWN": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_ISSUER_UNKNOWN": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_TAG_INVALID": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_AUDIENCE_MISMATCH": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_SCOPE_MISSING": "REJECT_UNAUTHORIZED",
    "IDENTITY_TOKEN_REVOKED": "REJECT_UNAUTHORIZED",
    "IDENTITY_ACCOUNT_BANNED": "REJECT_UNAUTHORIZED",
    # The two a client can act on by itself.
    "IDENTITY_TOKEN_NOT_YET_VALID": "REJECT_REAUTHENTICATE",
    "IDENTITY_TOKEN_EXPIRED": "REJECT_REAUTHENTICATE",
    "IDENTITY_TOKEN_LIFETIME_EXCESSIVE": "REJECT_REAUTHENTICATE",
    # Server-side faults. Saying "unauthorized" here would blame the player for the
    # server's failure to refresh its revocation list, and would make a stale-list
    # outage look like a wave of bans in telemetry.
    "IDENTITY_REVOCATION_STALE": "REJECT_UNAVAILABLE",
    "IDENTITY_ADAPTER_NOT_PRODUCTION": "REJECT_UNAVAILABLE",
    "IDENTITY_SLOT_TABLE_CLOSED": "REJECT_UNAVAILABLE",
    "IDENTITY_SLOTS_EXHAUSTED": "REJECT_SERVER_FULL",
}


class IdentityError(ValueError):
    """A rejection carrying a registered audit reason code.

    Raised, never returned: a validation path must not be able to fall through to a
    success value by forgetting to check one.
    """

    def __init__(self, reason_code: str, detail: str) -> None:
        if reason_code not in AUDIT_REASONS:
            raise AssertionError(f"unregistered identity reason code: {reason_code}")
        super().__init__(f"{reason_code}: {detail}")
        self.reason_code = reason_code
        self.detail = detail

    @property
    def client_reason(self) -> str:
        """The coarse code for the socket. Ban administration never reaches a client."""
        return CLIENT_REASON_BY_AUDIT.get(self.reason_code, "REJECT_UNAUTHORIZED")
