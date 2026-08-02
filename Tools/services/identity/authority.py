"""Revocation and bans: the two things an authority says about an account after issuance.

They are separate concepts and the code keeps them separate, because conflating them is a
real bug rather than a tidiness complaint:

  * **Revocation is about a credential.** "This token is no longer good." It expires on its
    own schedule — the revoked token's own expiry — so the list stays bounded.
  * **A ban is about an account.** "This player may not play here." It outlives every token
    that account will ever hold, so it cannot be stored as a revocation and must be checked
    separately at every approval.

Revoke a token to log somebody out. Ban an account to keep them out. A system that only has
the first lets a banned player rejoin with their next token.

Both stores take an injected clock and hold no secrets.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Iterable

from .clock import Clock, SystemClock
from .reason_codes import IdentityError


MAX_TOKEN_ID_LEN = 32
MAX_SUBJECT_LEN = 72
MAX_PRINCIPAL_ID_LEN = 64
MAX_BAN_SCOPE_LEN = 80
MAX_BAN_NOTE_LEN = 200
MAX_BANS_PER_SUBJECT = 64

GLOBAL_SCOPE = "global"
ROLE_SERVICE_AUTHORITY = "service-authority"
ROLE_SERVER_OPERATOR = "server-operator"
ROLE_READ_ONLY = "read-only"
ROLES = frozenset({ROLE_SERVICE_AUTHORITY, ROLE_SERVER_OPERATOR, ROLE_READ_ONLY})

_SCOPE_RE = re.compile(r"\A(global|server:[A-Za-z0-9._-]{1,64})\Z")
_ID_RE = re.compile(r"\A[A-Za-z0-9._:-]+\Z")
_PRINTABLE_ASCII_RE = re.compile(r"\A[ -~]*\Z")


def server_scope(server_id: str) -> str:
    """The scope a single server's operator may act in."""
    scope = f"server:{server_id}"
    if not _SCOPE_RE.match(scope):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"`{server_id}` is not a valid server id")
    return scope


# ---------------------------------------------------------------------------------
# Revocation.
# ---------------------------------------------------------------------------------


@dataclass(frozen=True)
class RevocationEntry:
    token_id: str
    revoked_at_ms: int
    not_after_ms: int
    epoch: int


@dataclass(frozen=True)
class RevocationSnapshot:
    """What a game server holds between refreshes.

    `as_of_ms` is the whole point. A snapshot with no age is a snapshot a server will keep
    using forever after its refresh loop dies, and a revocation that never arrives is a
    revocation that did not happen.
    """

    as_of_ms: int
    epoch: int
    token_ids: frozenset[str]

    def contains(self, token_id: str) -> bool:
        return token_id in self.token_ids

    def is_stale(self, now_ms: int, max_staleness_ms: int) -> bool:
        return (now_ms - self.as_of_ms) > max_staleness_ms


class RevocationList:
    """Append-mostly revocation set with a monotonic epoch for delta sync."""

    def __init__(self, clock: Clock | None = None) -> None:
        self.clock = clock or SystemClock()
        self._entries: dict[str, RevocationEntry] = {}
        self._epoch = 0

    @property
    def epoch(self) -> int:
        return self._epoch

    def revoke(self, token_id: str, not_after_ms: int) -> RevocationEntry:
        """`not_after_ms` is the revoked token's own expiry — the entry's garbage date.

        Requiring it is what keeps the list bounded. A revocation store with no expiry
        grows forever, and "forever" for a service that issues per-session tokens is a
        capacity bug with a multi-year fuse.
        """
        token_id = _check_id(token_id, MAX_TOKEN_ID_LEN, "token_id")
        if not isinstance(not_after_ms, int) or isinstance(not_after_ms, bool):
            raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "not_after_ms must be an integer")

        now = self.clock.now_ms()
        existing = self._entries.get(token_id)
        if existing is not None:
            # Idempotent, but keep the later garbage date: re-revoking must never shorten
            # the window in which the revocation is still being served.
            if not_after_ms <= existing.not_after_ms:
                return existing
        self._epoch += 1
        entry = RevocationEntry(
            token_id=token_id, revoked_at_ms=now, not_after_ms=not_after_ms, epoch=self._epoch
        )
        self._entries[token_id] = entry
        return entry

    def snapshot(self) -> RevocationSnapshot:
        return RevocationSnapshot(
            as_of_ms=self.clock.now_ms(),
            epoch=self._epoch,
            token_ids=frozenset(self._entries),
        )

    def delta(self, since_epoch: int) -> tuple[RevocationEntry, ...]:
        """Entries newer than `since_epoch`, in epoch order. What a poller asks for."""
        if not isinstance(since_epoch, int) or isinstance(since_epoch, bool) or since_epoch < 0:
            raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "since_epoch must be a non-negative integer")
        return tuple(
            sorted(
                (e for e in self._entries.values() if e.epoch > since_epoch),
                key=lambda e: e.epoch,
            )
        )

    def collect_garbage(self, skew_margin_ms: int) -> int:
        """Drop entries whose token has expired anyway. Returns how many were dropped.

        `skew_margin_ms` is required rather than defaulted: dropping a revocation exactly
        at the token's expiry is only safe if no validator's clock is behind. The margin
        must be at least the validator's accepted clock skew, and making the caller name
        it stops that from being an assumption nobody wrote down.
        """
        if not isinstance(skew_margin_ms, int) or isinstance(skew_margin_ms, bool) or skew_margin_ms < 0:
            raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "skew_margin_ms must be a non-negative integer")
        now = self.clock.now_ms()
        dead = [k for k, e in self._entries.items() if now >= e.not_after_ms + skew_margin_ms]
        for key in dead:
            del self._entries[key]
        # The epoch deliberately does not move: garbage collection is not news. A poller
        # that missed the revocation entirely also missed the token's whole lifetime.
        return len(dead)

    def __len__(self) -> int:
        return len(self._entries)


# ---------------------------------------------------------------------------------
# Bans and the authorization model that governs them.
# ---------------------------------------------------------------------------------


@dataclass(frozen=True)
class Principal:
    """Whoever is asking to change ban state. Not a player; an operator or a service."""

    principal_id: str
    role: str
    owned_scopes: frozenset[str] = field(default_factory=frozenset)
    account_subject: str | None = None

    def __post_init__(self) -> None:
        _check_id(self.principal_id, MAX_PRINCIPAL_ID_LEN, "principal_id")
        if self.role not in ROLES:
            raise IdentityError("AUTHZ_ROLE_INSUFFICIENT", f"`{self.role}` is not a defined role")
        for scope in self.owned_scopes:
            _check_scope(scope)


@dataclass(frozen=True)
class BanRecord:
    ban_id: str
    subject: str
    scope: str
    issued_by: str
    issued_at_ms: int
    expires_at_ms: int | None
    note: str

    def is_active(self, now_ms: int) -> bool:
        return self.expires_at_ms is None or now_ms < self.expires_at_ms


@dataclass(frozen=True)
class BanLift:
    ban_id: str
    lifted_by: str
    lifted_at_ms: int
    note: str


class BanStore:
    """Append-only ban ledger with role-based authorization.

    **Append-only on purpose.** A lift appends a `BanLift`; it does not delete the
    `BanRecord`. A ban store that forgets cannot answer "who banned this account, when, and
    who let them back in" — which is the first question asked when a ban is disputed, and
    the only defence against a compromised operator quietly unbanning their friends.
    """

    def __init__(self, clock: Clock | None = None) -> None:
        self.clock = clock or SystemClock()
        self._principals: dict[str, Principal] = {}
        self._bans: dict[str, BanRecord] = {}
        self._lifts: dict[str, BanLift] = {}
        self._log: list[tuple[str, object]] = []
        self._next_ban = 0

    def register_principal(self, principal: Principal) -> Principal:
        self._principals[principal.principal_id] = principal
        return principal

    # -- authorization ---------------------------------------------------------------

    def authorize(self, principal_id: str, scope: str, subject: str) -> Principal:
        """The whole authorization model, in one place, raising rather than returning.

        Rules, and why each exists:
          * an unregistered principal is not a principal;
          * `read-only` may look and not touch;
          * a **server operator may not issue or lift a global ban** — a global ban is a
            statement on behalf of every server, and one operator does not get to make it;
          * a server operator may act only in scopes it owns, so running a server does not
            confer authority over someone else's;
          * **nobody may act on a ban whose subject is their own account**, which stops the
            obvious self-unban and is why `Principal` carries `account_subject` at all.
        """
        _check_scope(scope)
        _check_id(subject, MAX_SUBJECT_LEN, "subject")

        principal = self._principals.get(principal_id)
        if principal is None:
            raise IdentityError("AUTHZ_PRINCIPAL_UNKNOWN", f"`{principal_id}` is not registered")
        if principal.account_subject is not None and principal.account_subject == subject:
            raise IdentityError(
                "AUTHZ_SELF_ACTION_FORBIDDEN", "a principal may not act on a ban against itself"
            )
        if principal.role == ROLE_READ_ONLY:
            raise IdentityError("AUTHZ_ROLE_INSUFFICIENT", "read-only principals may not change bans")
        if principal.role == ROLE_SERVICE_AUTHORITY:
            return principal
        # ROLE_SERVER_OPERATOR from here.
        if scope == GLOBAL_SCOPE:
            raise IdentityError(
                "AUTHZ_ROLE_INSUFFICIENT", "a server operator may not act on a global ban"
            )
        if scope not in principal.owned_scopes:
            raise IdentityError("AUTHZ_SCOPE_NOT_OWNED", f"`{principal_id}` does not own `{scope}`")
        return principal

    # -- mutation ---------------------------------------------------------------------

    def issue(
        self,
        principal_id: str,
        subject: str,
        scope: str = GLOBAL_SCOPE,
        expires_at_ms: int | None = None,
        note: str = "",
    ) -> BanRecord:
        principal = self.authorize(principal_id, scope, subject)
        note = _check_note(note)
        now = self.clock.now_ms()
        if expires_at_ms is not None:
            if not isinstance(expires_at_ms, int) or isinstance(expires_at_ms, bool):
                raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "expires_at_ms must be an integer or null")
            if expires_at_ms <= now:
                raise IdentityError(
                    "AUTHZ_FIELD_OUT_OF_BOUNDS", "a ban that has already expired is not a ban"
                )
        if sum(1 for b in self._bans.values() if b.subject == subject) >= MAX_BANS_PER_SUBJECT:
            raise IdentityError(
                "AUTHZ_FIELD_OUT_OF_BOUNDS",
                f"subject already carries {MAX_BANS_PER_SUBJECT} ban records",
            )

        self._next_ban += 1
        record = BanRecord(
            ban_id=f"ban.{self._next_ban}",
            subject=subject,
            scope=scope,
            issued_by=principal.principal_id,
            issued_at_ms=now,
            expires_at_ms=expires_at_ms,
            note=note,
        )
        self._bans[record.ban_id] = record
        self._log.append(("issue", record))
        return record

    def lift(self, principal_id: str, ban_id: str, note: str = "") -> BanLift:
        record = self._bans.get(ban_id)
        if record is None:
            raise IdentityError("AUTHZ_BAN_NOT_FOUND", f"no ban `{ban_id}`")
        if ban_id in self._lifts:
            raise IdentityError("AUTHZ_BAN_ALREADY_LIFTED", f"`{ban_id}` was already lifted")
        # Lifting takes exactly the authority that issuing takes: a server operator cannot
        # lift a global ban it could not have issued.
        principal = self.authorize(principal_id, record.scope, record.subject)
        lift = BanLift(
            ban_id=ban_id,
            lifted_by=principal.principal_id,
            lifted_at_ms=self.clock.now_ms(),
            note=_check_note(note),
        )
        self._lifts[ban_id] = lift
        self._log.append(("lift", lift))
        return lift

    # -- query --------------------------------------------------------------------------

    def active_bans(
        self, subject: str, scopes: Iterable[str], now_ms: int | None = None
    ) -> tuple[BanRecord, ...]:
        now = self.clock.now_ms() if now_ms is None else now_ms
        wanted = {_check_scope(scope) for scope in scopes}
        return tuple(
            sorted(
                (
                    record
                    for record in self._bans.values()
                    if record.subject == subject
                    and record.scope in wanted
                    and record.ban_id not in self._lifts
                    and record.is_active(now)
                ),
                key=lambda r: r.ban_id,
            )
        )

    def find_blocking_ban(
        self, subject: str, server_id: str, now_ms: int | None = None
    ) -> BanRecord | None:
        """What connection approval asks: may this account join *this* server?

        Global bans apply everywhere; a server ban applies to one server. Nothing else.
        """
        found = self.active_bans(subject, (GLOBAL_SCOPE, server_scope(server_id)), now_ms)
        return found[0] if found else None

    def get(self, ban_id: str) -> BanRecord | None:
        return self._bans.get(ban_id)

    def lift_of(self, ban_id: str) -> BanLift | None:
        return self._lifts.get(ban_id)

    def audit_log(self) -> tuple[tuple[str, object], ...]:
        """Every issue and every lift, in order. Nothing is ever removed from it."""
        return tuple(self._log)


# ---------------------------------------------------------------------------------
# Field readers, shared by both stores.
# ---------------------------------------------------------------------------------


def _check_id(value: object, max_len: int, label: str) -> str:
    if not isinstance(value, str) or not value:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"{label} must be a non-empty string")
    if len(value) > max_len:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"{label} must be <= {max_len} characters")
    if not _ID_RE.match(value):
        raise IdentityError(
            "AUTHZ_FIELD_OUT_OF_BOUNDS", f"{label} may only contain [A-Za-z0-9._:-]"
        )
    return value


def _check_scope(value: object) -> str:
    if not isinstance(value, str) or len(value) > MAX_BAN_SCOPE_LEN or not _SCOPE_RE.match(value):
        raise IdentityError(
            "AUTHZ_FIELD_OUT_OF_BOUNDS", f"scope must be `global` or `server:<id>`, got {value!r}"
        )
    return value


def _check_note(value: object) -> str:
    if not isinstance(value, str):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "note must be a string")
    if len(value) > MAX_BAN_NOTE_LEN:
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", f"note must be <= {MAX_BAN_NOTE_LEN} characters")
    if not _PRINTABLE_ASCII_RE.match(value):
        raise IdentityError("AUTHZ_FIELD_OUT_OF_BOUNDS", "note must be printable ASCII")
    return value
