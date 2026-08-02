"""The account-to-slot boundary. **This module is the reason the lane exists.**

The invariant, stated in `MULTIPLAYER_E_G_EXECUTION_MAP.md` §6/G2 and §14/N3:

> *The simulation never sees an account.* Identity resolves to an opaque per-match player
> slot before `SimContext` exists. If identity arrives after the aggregate is built, account
> data leaks into `SimState`, into `SimulationContentHash` and into replays, and §C14's
> "what state is captured, restored, hashed, replicated" stops having an answer.

Three things make that structural here rather than aspirational:

1.  **A slot carries no account information, by construction rather than by obfuscation.**
    It is `match_id` plus an index allocated from arrival order. There is no derivation from
    the subject, so there is nothing to reverse — which is a stronger claim than hashing the
    subject would give, since a hash of a low-entropy identifier is brute-forceable by
    anyone holding the account list.
2.  **The account-to-slot map lives here and dies with the match.** `close()` scrubs it.
    The map has to exist at all because §C16 and G3 require a reconnecting player to resume
    *their* slot; the requirement is not that no such map exists, it is that it lives on the
    session-authority side of the boundary and never enters simulation state.
3.  **`assert_no_account_identity` is the executable form of the rule.** Anything crossing
    into simulation goes through it, and it fails on account-shaped keys and on any live
    subject appearing anywhere in the payload — at any nesting depth, in a key or a value.

What this module cannot do: enforce the rule inside Unity. `docs/IDENTITY_BOUNDARY.md` §8
names the exact C# seams that have to honour it, and the scrub is written so it ports
directly.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, fields
from typing import Any, Iterable

from .clock import Clock, SystemClock
from .reason_codes import IdentityError


MAX_SLOT_CAPACITY = 255
MAX_MATCH_ID_LEN = 64
DEFAULT_RESERVATION_GRACE_MS = 60_000
MAX_SCRUB_DEPTH = 8
MIN_SCANNABLE_SUBJECT_LEN = 4
_MATCH_ID_RE = re.compile(r"\A[A-Za-z0-9._-]+\Z")


class IdentityBoundaryViolation(AssertionError):
    """Account identity reached, or was about to reach, the simulation boundary.

    An `AssertionError` rather than a rejection: this is never a bad request from a peer,
    it is always a defect on our side of the wire. It should crash a test, not become a
    reason code a client sees.
    """


@dataclass(frozen=True)
class SlotId:
    """An opaque per-match player slot. The only identity the simulation is given."""

    match_id: str
    index: int

    def __post_init__(self) -> None:
        _validate_match_id(self.match_id)
        if (isinstance(self.index, bool) or not isinstance(self.index, int)
                or not 0 <= self.index < MAX_SLOT_CAPACITY):
            raise ValueError(f"slot index must be in [0, {MAX_SLOT_CAPACITY - 1}]")

    @property
    def wire(self) -> str:
        return f"slot.{self.match_id}.{self.index}"

    def __str__(self) -> str:
        return self.wire


@dataclass(frozen=True)
class SimulationJoinTicket:
    """Everything the simulation learns about a joining player. Deliberately three fields.

    Note what is absent: no subject, no token, no issuer, no provider, no display name, no
    address. `test_slots.py` asserts the field set structurally, so adding one is a
    deliberate act with a failing test attached.
    """

    slot: str
    match_id: str
    admitted_at_ms: int

    def __post_init__(self) -> None:
        _validate_match_id(self.match_id)
        if (isinstance(self.admitted_at_ms, bool)
                or not isinstance(self.admitted_at_ms, int)
                or self.admitted_at_ms < 0):
            raise ValueError("admitted_at_ms must be a non-negative integer")
        prefix = f"slot.{self.match_id}."
        if not isinstance(self.slot, str) or not self.slot.startswith(prefix):
            raise ValueError("ticket slot must be a SlotId wire value for ticket.match_id")
        index_text = self.slot[len(prefix):]
        if not index_text.isdigit() or str(int(index_text)) != index_text:
            raise ValueError("ticket slot index must be a canonical non-negative integer")
        SlotId(self.match_id, int(index_text))

    def to_sim_payload(self) -> dict[str, Any]:
        return {"slot": self.slot, "match_id": self.match_id, "admitted_at_ms": self.admitted_at_ms}


@dataclass
class _Reservation:
    index: int
    active: bool
    released_at_ms: int | None


class MatchSlotTable:
    """The account-to-slot map for one match. Authority-side only; never in `SimState`.

    Slot stickiness within a match is required, not incidental: §C16's late-join and
    reconnect rules and bundle G3's session resumption both assume a reconnecting player
    resumes their own slot. That requirement is exactly why the map must be held somewhere,
    and exactly why *here* is the right somewhere.
    """

    def __init__(
        self,
        match_id: str,
        capacity: int,
        clock: Clock | None = None,
        reservation_grace_ms: int = DEFAULT_RESERVATION_GRACE_MS,
    ) -> None:
        if not isinstance(capacity, int) or isinstance(capacity, bool):
            raise ValueError("capacity must be an integer")
        if capacity < 1 or capacity > MAX_SLOT_CAPACITY:
            raise ValueError(f"capacity must be in [1, {MAX_SLOT_CAPACITY}]")
        _validate_match_id(match_id)
        if (isinstance(reservation_grace_ms, bool)
                or not isinstance(reservation_grace_ms, int)):
            raise ValueError("reservation_grace_ms must be an integer")
        if reservation_grace_ms < 0:
            raise ValueError("reservation_grace_ms must not be negative")
        self.match_id = match_id
        self.capacity = capacity
        self.clock = clock or SystemClock()
        self.reservation_grace_ms = reservation_grace_ms
        self._by_subject: dict[str, _Reservation] = {}
        self._closed = False

    # -- admission --------------------------------------------------------------------

    def admit(self, account_subject: str) -> SlotId:
        """Resolve an account to its slot, allocating one on first sight.

        This is the single crossing point. Above it, code may hold an account subject;
        below it, code holds a `SlotId` and nothing else.
        """
        self._require_open()
        if not isinstance(account_subject, str) or not account_subject:
            raise IdentityError("IDENTITY_TOKEN_CLAIM_OUT_OF_BOUNDS", "account subject must be a non-empty string")

        existing = self._by_subject.get(account_subject)
        if existing is not None:
            existing.active = True
            existing.released_at_ms = None
            return SlotId(self.match_id, existing.index)

        taken = {r.index for r in self._by_subject.values()}
        free = sorted(set(range(self.capacity)) - taken)
        if not free:
            raise IdentityError(
                "IDENTITY_SLOTS_EXHAUSTED", f"match holds {len(taken)} of {self.capacity} slots"
            )
        # Lowest free index, so allocation is a function of arrival order and capacity —
        # never of who is arriving. `test_slots.py` proves it by permuting the subjects.
        reservation = _Reservation(index=free[0], active=True, released_at_ms=None)
        self._by_subject[account_subject] = reservation
        return SlotId(self.match_id, reservation.index)

    def release(self, slot: SlotId) -> None:
        """Mark a slot inactive but keep the reservation, so a reconnect resumes it."""
        self._require_open()
        self._validate_slot(slot)
        for reservation in self._by_subject.values():
            if reservation.index == slot.index:
                if reservation.active:
                    reservation.active = False
                    reservation.released_at_ms = self.clock.now_ms()
                return
        raise IdentityBoundaryViolation(
            f"slot {slot.wire} is not allocated by match {self.match_id}")

    def expire_reservations(self) -> int:
        """Free slots whose player did not come back inside the grace window."""
        self._require_open()
        now = self.clock.now_ms()
        dead = [
            subject
            for subject, reservation in self._by_subject.items()
            if not reservation.active
            and reservation.released_at_ms is not None
            and now - reservation.released_at_ms >= self.reservation_grace_ms
        ]
        for subject in dead:
            del self._by_subject[subject]
        return len(dead)

    # -- authority-side lookups --------------------------------------------------------

    def resolve_account(self, slot: SlotId) -> str | None:
        """Authority-side reverse lookup — for bans, audit and moderation. Never for the sim.

        The one place the mapping is readable, and it stops existing at `close()`.
        """
        self._require_open()
        self._validate_slot(slot)
        for subject, reservation in self._by_subject.items():
            if reservation.index == slot.index:
                return subject
        return None

    def active_slots(self) -> tuple[SlotId, ...]:
        self._require_open()
        return tuple(
            SlotId(self.match_id, r.index)
            for r in sorted(self._by_subject.values(), key=lambda r: r.index)
            if r.active
        )

    def live_subjects(self) -> frozenset[str]:
        """The subjects the scrub should be looking for. Authority-side only."""
        return frozenset(self._by_subject)

    def close(self) -> None:
        """End of match: the account-to-slot map stops existing.

        This is what keeps the mapping out of anything durable. A replay, a state hash or a
        post-match report written after `close()` has nothing to leak, because the table
        that could have answered the question is gone.
        """
        self._by_subject.clear()
        self._closed = True

    @property
    def closed(self) -> bool:
        return self._closed

    def __len__(self) -> int:
        return len(self._by_subject)

    def _require_open(self) -> None:
        if self._closed:
            raise IdentityError("IDENTITY_SLOT_TABLE_CLOSED", f"match `{self.match_id}` is closed")

    def _validate_slot(self, slot: SlotId) -> None:
        if not isinstance(slot, SlotId):
            raise IdentityBoundaryViolation("slot operation requires a SlotId")
        if slot.match_id != self.match_id:
            raise IdentityBoundaryViolation(
                f"slot {slot.wire} belongs to match {slot.match_id}, not {self.match_id}")


def _validate_match_id(value: object) -> str:
    if not isinstance(value, str) or not value:
        raise ValueError("match_id must be a non-empty string")
    if len(value) > MAX_MATCH_ID_LEN or not _MATCH_ID_RE.match(value):
        raise ValueError(
            f"match_id must be at most {MAX_MATCH_ID_LEN} characters from "
            "[A-Za-z0-9._-]")
    return value


# ---------------------------------------------------------------------------------
# The scrub.
# ---------------------------------------------------------------------------------

FORBIDDEN_KEYS = frozenset(
    {
        "sub", "subject", "account", "account_id", "accountid", "aud", "iss", "jti",
        "token", "auth", "authorization", "credential", "identity", "email", "username",
        "user_name", "player_name", "persona", "steam_id", "steamid", "epic_id", "eos_id",
        "ugs_id", "provider", "ticket", "session_ticket", "licence", "license",
    }
)

FORBIDDEN_KEY_SUBSTRINGS = (
    "account", "steam", "persona", "email", "token", "credential", "password", "secret",
)


def assert_no_account_identity(payload: Any, subjects: Iterable[str] = ()) -> None:
    """Fail if `payload` carries account identity, by name or by value.

    Two independent checks, because either alone is bypassable:

      * **By name** — a key called `account_id` fails whatever it holds. This catches the
        field somebody adds next year without knowing this rule existed.
      * **By value** — any live account subject appearing anywhere fails, whatever the key
        is called. This catches the same data smuggled under an innocent name, which is the
        realistic way it happens: `player_tag`, `owner`, `handle`.

    Raises `IdentityBoundaryViolation`, which is an `AssertionError`: this is a defect on
    our side, never a bad request from a peer, and it must crash rather than become a
    reason code.
    """
    scannable = _scannable_subjects(subjects)
    _walk(payload, scannable, depth=0, path="$")


def _scannable_subjects(subjects: Iterable[str]) -> tuple[str, ...]:
    scannable: list[str] = []
    for subject in subjects:
        if not isinstance(subject, str):
            raise IdentityBoundaryViolation(f"subject {subject!r} is not a string")
        if len(subject) < MIN_SCANNABLE_SUBJECT_LEN:
            # A two-character subject would match half the strings in any payload, and a
            # scrub that cries wolf gets switched off. Refuse rather than degrade.
            raise IdentityBoundaryViolation(
                f"subject {subject!r} is shorter than {MIN_SCANNABLE_SUBJECT_LEN} characters; "
                "value scanning cannot distinguish it from ordinary text"
            )
        scannable.append(subject)
    return tuple(scannable)


def _walk(node: Any, subjects: tuple[str, ...], depth: int, path: str) -> None:
    if depth > MAX_SCRUB_DEPTH:
        # Fail closed. An unbounded walk over a hostile structure is its own problem, and
        # "too deep to check" must never read as "checked".
        raise IdentityBoundaryViolation(f"{path}: payload nests deeper than {MAX_SCRUB_DEPTH}")

    if isinstance(node, dict):
        for key, value in node.items():
            if not isinstance(key, str):
                raise IdentityBoundaryViolation(f"{path}: non-string key {key!r}")
            _check_key(key, path)
            _check_text(key, subjects, f"{path}.{key} (key)")
            _walk(value, subjects, depth + 1, f"{path}.{key}")
        return

    if isinstance(node, (list, tuple)):
        for index, value in enumerate(node):
            _walk(value, subjects, depth + 1, f"{path}[{index}]")
        return

    if isinstance(node, str):
        _check_text(node, subjects, path)
        return

    if isinstance(node, bool) or node is None:
        return

    if isinstance(node, (int, float)):
        # Exact match only. Containment on numbers would flag every integer sharing a digit
        # run with a numeric account id, which is most of them.
        rendered = str(node)
        for subject in subjects:
            if rendered == subject:
                raise IdentityBoundaryViolation(f"{path}: value is the account subject")
        return

    raise IdentityBoundaryViolation(f"{path}: unsupported type {type(node).__name__} in a sim payload")


def _check_key(key: str, path: str) -> None:
    lowered = key.lower()
    if lowered in FORBIDDEN_KEYS:
        raise IdentityBoundaryViolation(f"{path}.{key}: `{key}` is an account-identity field name")
    for fragment in FORBIDDEN_KEY_SUBSTRINGS:
        if fragment in lowered:
            raise IdentityBoundaryViolation(
                f"{path}.{key}: field name contains `{fragment}`, which reads as account identity"
            )


def _check_text(text: str, subjects: tuple[str, ...], path: str) -> None:
    for subject in subjects:
        if subject in text:
            raise IdentityBoundaryViolation(f"{path}: contains a live account subject")


def assert_type_carries_no_identity(dataclass_type: type) -> None:
    """Structural check on a type that crosses into simulation.

    Complements the value scrub: the scrub sees one payload, this sees the shape every
    payload of that type will ever have.
    """
    for declared in fields(dataclass_type):
        _check_key(declared.name, f"{dataclass_type.__name__}")
