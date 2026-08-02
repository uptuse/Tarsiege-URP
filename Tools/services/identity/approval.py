"""Connection approval: §C8 compatibility, then identity, then a slot.

**This runs on the game server, not on the identity service.** The slot table, the content
hash and the protocol version all live on the server; shipping them to an identity service
so it could answer would move authority to the wrong process and add a network round trip
to the join path. The identity service issues, revokes, and serves the revocation delta and
the ban list. The server decides.

The order of checks is the contract, and each position is load-bearing:

1. **Compatibility first (§C8).** Cheapest, and it reveals nothing — the client computed
   its own content hash. It also means a client on the wrong build never causes a signature
   verification, and gets the precise, actionable rejection §C8 asks for rather than a
   generic one.
2. **Then the token.** Structure, issuer, tag, audience, time, scope, revocation.
3. **Then the ban.** Bans are about accounts, so this needs the verified subject. A ban
   check against an unverified token would answer "is this account banned" for any account
   anyone cares to name.
4. **Slot admission last, because it is the only step with a side effect.** A rejection
   after admission leaks a slot per rejected join, and at 64 players that is a server that
   fills up with nobody on it.

The returned decision has two faces on purpose: `to_client_payload()` is coarse (see
`reason_codes.py` for why), `to_audit_record()` is precise and authority-side.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from typing import Any

from .authority import BanStore, RevocationSnapshot
from .clock import Clock, SystemClock
from .reason_codes import CLIENT_REASON_BY_AUDIT, CLIENT_REASONS, IdentityError
from .slots import MatchSlotTable, SimulationJoinTicket, SlotId, assert_no_account_identity
from .tokens import SCOPE_PLAY, TokenValidator


APPROVAL_SCHEMA_VERSION = 1
MAX_APPROVAL_PAYLOAD_BYTES = 2048
MIN_PROTOCOL_VERSION = 1
MAX_PROTOCOL_VERSION = 65535
CONTENT_HASH_HEX_LEN = 64
DEFAULT_MAX_REVOCATION_STALENESS_MS = 300_000  # 5 min

APPROVAL_FIELDS = frozenset({"schema", "protocol_version", "content_hash", "token"})

_HEX64_RE = re.compile(r"\A[0-9a-f]{64}\Z")


@dataclass(frozen=True)
class ApprovalPolicy:
    """What this server requires of a joining client."""

    server_id: str
    audience: str
    protocol_version: int
    content_hash: str
    required_scope: str | None = SCOPE_PLAY
    max_revocation_staleness_ms: int | None = DEFAULT_MAX_REVOCATION_STALENESS_MS

    def __post_init__(self) -> None:
        if not isinstance(self.server_id, str) or not self.server_id:
            raise ValueError("server_id must be a non-empty string")
        if not isinstance(self.audience, str) or not self.audience:
            raise ValueError("audience must be a non-empty string")
        if not isinstance(self.content_hash, str) or not _HEX64_RE.match(self.content_hash):
            raise ValueError("content_hash must be 64 lowercase hex digits (ContentHash256.ToString())")
        if (isinstance(self.protocol_version, bool)
                or not isinstance(self.protocol_version, int)
                or not MIN_PROTOCOL_VERSION <= self.protocol_version <= MAX_PROTOCOL_VERSION):
            raise ValueError("protocol_version must fit a ushort")
        if self.required_scope is not None and (
                not isinstance(self.required_scope, str) or not self.required_scope):
            raise ValueError("required_scope must be a non-empty string or None")
        if self.max_revocation_staleness_ms is not None and (
                isinstance(self.max_revocation_staleness_ms, bool)
                or not isinstance(self.max_revocation_staleness_ms, int)
                or self.max_revocation_staleness_ms < 0):
            raise ValueError(
                "max_revocation_staleness_ms must be a non-negative integer or None")


@dataclass(frozen=True)
class ApprovalDecision:
    approved: bool
    audit_reason: str | None
    client_reason: str | None
    detail: str
    slot: SlotId | None = None
    ticket: SimulationJoinTicket | None = None
    subject: str | None = None

    def to_client_payload(self) -> dict[str, Any]:
        """What crosses the socket. Carries the coarse reason and never the subject."""
        if self.approved:
            return {
                "schema": APPROVAL_SCHEMA_VERSION,
                "approved": True,
                "slot": self.slot.wire if self.slot else None,
            }
        return {
            "schema": APPROVAL_SCHEMA_VERSION,
            "approved": False,
            "reason_code": self.client_reason,
            "message": CLIENT_REASONS.get(self.client_reason or "", ""),
        }

    def to_audit_record(self) -> dict[str, Any]:
        """What the server logs. Authority-side only — it names the account on purpose.

        Moderation needs to know who was rejected and why; that is the whole point of an
        audit record. It must never be forwarded to a client, written into `SimState`, or
        included in a replay. Everything that does cross those lines goes through
        `assert_no_account_identity` first.
        """
        return {
            "schema": APPROVAL_SCHEMA_VERSION,
            "approved": self.approved,
            "audit_reason": self.audit_reason,
            "client_reason": self.client_reason,
            "detail": self.detail,
            "subject": self.subject,
            "slot": self.slot.wire if self.slot else None,
        }


def parse_approval_payload(raw: object) -> dict[str, Any]:
    """Bytes off the wire to a bounded object. §C16: validate and parse, nothing else."""
    if isinstance(raw, (bytes, bytearray)):
        if len(raw) > MAX_APPROVAL_PAYLOAD_BYTES:
            raise IdentityError(
                "COMPAT_REQUEST_MALFORMED",
                f"payload is {len(raw)} bytes, limit is {MAX_APPROVAL_PAYLOAD_BYTES}",
            )
        try:
            raw = json.loads(bytes(raw).decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as exc:
            raise IdentityError("COMPAT_REQUEST_MALFORMED", f"payload is not UTF-8 JSON: {exc}") from None

    if not isinstance(raw, dict) or any(not isinstance(k, str) for k in raw):
        raise IdentityError("COMPAT_REQUEST_MALFORMED", "approval payload must be a JSON object")

    schema = raw.get("schema")
    if isinstance(schema, bool) or not isinstance(schema, int):
        raise IdentityError("COMPAT_REQUEST_MALFORMED", "`schema` must be an integer")
    if schema != APPROVAL_SCHEMA_VERSION:
        raise IdentityError(
            "COMPAT_SCHEMA_UNSUPPORTED",
            f"this server speaks approval schema {APPROVAL_SCHEMA_VERSION}, got {schema}",
        )

    unknown = sorted(set(raw) - APPROVAL_FIELDS)
    if unknown:
        raise IdentityError("COMPAT_REQUEST_MALFORMED", f"undefined field(s): {', '.join(unknown)}")
    missing = sorted(APPROVAL_FIELDS - set(raw))
    if missing:
        raise IdentityError("COMPAT_REQUEST_MALFORMED", f"missing field(s): {', '.join(missing)}")

    version = raw["protocol_version"]
    if isinstance(version, bool) or not isinstance(version, int):
        raise IdentityError("COMPAT_REQUEST_MALFORMED", "`protocol_version` must be an integer")
    if not MIN_PROTOCOL_VERSION <= version <= MAX_PROTOCOL_VERSION:
        raise IdentityError("COMPAT_REQUEST_MALFORMED", "`protocol_version` must fit a ushort")

    content_hash = raw["content_hash"]
    if not isinstance(content_hash, str) or not _HEX64_RE.match(content_hash):
        raise IdentityError(
            "COMPAT_REQUEST_MALFORMED", f"`content_hash` must be {CONTENT_HASH_HEX_LEN} lowercase hex digits"
        )

    return {"schema": schema, "protocol_version": version, "content_hash": content_hash, "token": raw["token"]}


def evaluate_approval(
    raw_payload: object,
    policy: ApprovalPolicy,
    validator: TokenValidator,
    slot_table: MatchSlotTable,
    ban_store: BanStore | None = None,
    revocations: RevocationSnapshot | None = None,
    clock: Clock | None = None,
) -> ApprovalDecision:
    """The whole decision. Never raises for a client-caused reason — it returns one."""
    the_clock = clock or SystemClock()
    subject: str | None = None
    try:
        request = parse_approval_payload(raw_payload)

        # 1. §C8 compatibility. Precise on purpose: a mismatch must be an explicit
        #    rejection, "instead of mysterious correction spam".
        if request["protocol_version"] != policy.protocol_version:
            raise IdentityError(
                "COMPAT_PROTOCOL_MISMATCH",
                f"server speaks protocol {policy.protocol_version}, client offered {request['protocol_version']}",
            )
        if request["content_hash"] != policy.content_hash:
            raise IdentityError(
                "COMPAT_CONTENT_HASH_MISMATCH", "simulation content hash differs from the server's"
            )

        # 2. Identity.
        validated = validator.validate(
            request["token"],
            required_scope=policy.required_scope,
            revocations=revocations,
            max_revocation_staleness_ms=policy.max_revocation_staleness_ms,
        )
        subject = validated.subject

        # 3. Standing. Needs a *verified* subject, which is why it cannot move earlier.
        if ban_store is not None:
            blocking = ban_store.find_blocking_ban(subject, policy.server_id, the_clock.now_ms())
            if blocking is not None:
                raise IdentityError(
                    "IDENTITY_ACCOUNT_BANNED",
                    f"ban `{blocking.ban_id}` in scope `{blocking.scope}`",
                )

        # 4. The slot. Last, because it is the only step that changes anything.
        slot = slot_table.admit(subject)

    except IdentityError as error:
        return ApprovalDecision(
            approved=False,
            audit_reason=error.reason_code,
            client_reason=CLIENT_REASON_BY_AUDIT.get(error.reason_code, "REJECT_UNAUTHORIZED"),
            detail=error.detail,
            subject=subject,
        )

    ticket = SimulationJoinTicket(
        slot=slot.wire, match_id=slot_table.match_id, admitted_at_ms=the_clock.now_ms()
    )
    # The invariant, executed rather than asserted in prose: whatever is about to cross into
    # the simulation is checked against every account subject this match knows about.
    assert_no_account_identity(ticket.to_sim_payload(), slot_table.live_subjects())

    return ApprovalDecision(
        approved=True,
        audit_reason=None,
        client_reason=None,
        detail="approved",
        slot=slot,
        ticket=ticket,
        subject=subject,
    )
