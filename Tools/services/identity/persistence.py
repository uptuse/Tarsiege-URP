"""Making revocations and bans survive a restart, which is what makes them real.

`docs/IDENTITY_BOUNDARY.md` §10 lists this as an open gap: *"No persistence. Bans and
revocations are in memory. A restart forgets every ban."* A ban a restart forgets is not a
ban — it is a temporary inconvenience whose duration is set by the deploy schedule, and the
banned account discovers that before the operators do. The same is true of revocation: the
credential you revoked comes back the next time the service is deployed.

**Append-only, because the ban ledger already is.** `BanStore` never deletes a ban; a lift
appends a lift record, so that "who banned this account, when, and who let them back in"
stays answerable. A snapshot-style store would quietly discard exactly the history that
property exists to keep. A JSONL journal has the same shape as the thing it persists, so
replaying it reconstructs the store rather than approximating it.

**The journal is fsynced per append.** That costs a millisecond on an operation that
happens when a moderator acts — never in the join path — and buys the property that a ban
acknowledged to a moderator is a ban that survives the power going out. An unsynced journal
loses its most recent records, which are precisely the ones somebody is watching.

**The journal holds account subjects, so it is mode 0600.** It is the one file in this
package that maps credentials to accounts over time; §7 already forbids that data from
reaching a client, a `SimState` or a replay, and a world-readable file on the host is the
same leak by a duller route.

**Replay is strict.** A journal line that does not parse aborts the load rather than being
skipped. Skipping is the tempting choice and the wrong one: the line most likely to be
corrupt is the last one written, a truncated tail is indistinguishable from an entry that
never happened, and silently starting with *some* of the bans is worse than refusing to
start — the operator would have no signal that anything was missing.
"""

from __future__ import annotations

import json
import os
from pathlib import Path
from typing import Any, Callable, Iterator

from .authority import BanLift, BanRecord, BanStore, Principal, RevocationList
from .clock import Clock
from .reason_codes import IdentityError


JOURNAL_SCHEMA = 1
MAX_JOURNAL_LINE_BYTES = 8192

RECORD_REVOKE = "revoke"
RECORD_BAN_ISSUE = "ban.issue"
RECORD_BAN_LIFT = "ban.lift"
RECORD_PRINCIPAL = "principal"

_PRIVATE_FILE_MODE = 0o600


class JournalError(RuntimeError):
    """The journal could not be read or written. Operational, not a player-facing rejection."""


class Journal:
    """An append-only JSONL file, fsynced, mode 0600."""

    def __init__(self, path: Path | str) -> None:
        self.path = Path(path)
        self._handle = None

    def open(self) -> "Journal":
        self.path.parent.mkdir(parents=True, exist_ok=True)
        descriptor = os.open(self.path, os.O_WRONLY | os.O_CREAT | os.O_APPEND, _PRIVATE_FILE_MODE)
        # Re-applied on every open: a file created before this rule existed, or copied by a
        # backup that widened the mode, is exactly the case worth catching.
        os.chmod(self.path, _PRIVATE_FILE_MODE)
        self._handle = os.fdopen(descriptor, "a", encoding="utf-8")
        return self

    def close(self) -> None:
        if self._handle is not None:
            self._handle.close()
            self._handle = None

    def append(self, kind: str, payload: dict[str, Any]) -> None:
        if self._handle is None:
            raise JournalError("journal is not open")
        line = json.dumps(
            {"schema": JOURNAL_SCHEMA, "kind": kind, **payload},
            sort_keys=True, separators=(",", ":"), ensure_ascii=True, allow_nan=False,
        )
        if len(line.encode("utf-8")) > MAX_JOURNAL_LINE_BYTES:
            raise JournalError(f"journal record exceeds {MAX_JOURNAL_LINE_BYTES} bytes")
        self._handle.write(line + "\n")
        self._handle.flush()
        os.fsync(self._handle.fileno())

    def replay(self) -> Iterator[tuple[str, dict[str, Any]]]:
        if not self.path.exists():
            return
        with self.path.open("r", encoding="utf-8") as handle:
            for number, line in enumerate(handle, start=1):
                line = line.strip()
                if not line:
                    continue
                try:
                    record = json.loads(line)
                except json.JSONDecodeError as exc:
                    raise JournalError(
                        f"{self.path}:{number} is not JSON ({exc}). Refusing to start: a truncated "
                        "or corrupt line is indistinguishable from a ban that never happened, and "
                        "starting with only some of the bans gives nobody a signal that any are "
                        "missing. Repair or truncate the journal deliberately."
                    ) from None
                if not isinstance(record, dict) or record.get("schema") != JOURNAL_SCHEMA:
                    raise JournalError(f"{self.path}:{number} is not a schema {JOURNAL_SCHEMA} record")
                kind = record.pop("kind", None)
                record.pop("schema", None)
                if not isinstance(kind, str):
                    raise JournalError(f"{self.path}:{number} has no record kind")
                yield kind, record


class DurableRevocationList(RevocationList):
    """`RevocationList` that writes every revocation down before returning.

    Journaled *before* the caller is told it succeeded. The other order — answer, then
    write — reports a revocation that a crash a moment later would erase, and the operator
    who saw "revoked" has no reason to check.
    """

    def __init__(self, journal: Journal, clock: Clock | None = None) -> None:
        super().__init__(clock)
        self._journal = journal
        self._replaying = False

    def revoke(self, token_id: str, not_after_ms: int):
        entry = super().revoke(token_id, not_after_ms)
        if not self._replaying:
            self._journal.append(
                RECORD_REVOKE, {"token_id": entry.token_id, "not_after_ms": entry.not_after_ms}
            )
        return entry

    def _restore(self, token_id: str, not_after_ms: int) -> None:
        self._replaying = True
        try:
            self.revoke(token_id, not_after_ms)
        finally:
            self._replaying = False


class DurableBanStore(BanStore):
    """`BanStore` whose issues, lifts and principals survive a restart.

    Ban ids must survive too. They are `ban.<n>` from a counter, and a counter that resets
    on restart re-issues an id that already names a different ban — so a lift aimed at the
    new one would lift the old. Replay restores the counter past every id it has seen.
    """

    def __init__(self, journal: Journal, clock: Clock | None = None) -> None:
        super().__init__(clock)
        self._journal = journal
        self._replaying = False

    def register_principal(self, principal: Principal) -> Principal:
        result = super().register_principal(principal)
        if not self._replaying:
            self._journal.append(RECORD_PRINCIPAL, {
                "principal_id": principal.principal_id,
                "role": principal.role,
                "owned_scopes": sorted(principal.owned_scopes),
                "account_subject": principal.account_subject,
            })
        return result

    def issue(self, principal_id: str, subject: str, scope: str = "global",
              expires_at_ms: int | None = None, note: str = ""):
        record = super().issue(principal_id, subject, scope, expires_at_ms, note)
        if not self._replaying:
            self._journal.append(RECORD_BAN_ISSUE, {
                "ban_id": record.ban_id, "subject": record.subject, "scope": record.scope,
                "issued_by": record.issued_by, "issued_at_ms": record.issued_at_ms,
                "expires_at_ms": record.expires_at_ms, "note": record.note,
            })
        return record

    def lift(self, principal_id: str, ban_id: str, note: str = ""):
        lift = super().lift(principal_id, ban_id, note)
        if not self._replaying:
            self._journal.append(RECORD_BAN_LIFT, {
                "ban_id": lift.ban_id, "lifted_by": lift.lifted_by,
                "lifted_at_ms": lift.lifted_at_ms, "note": lift.note,
            })
        return lift

    # -- replay ------------------------------------------------------------------------
    #
    # Restoring history is not the same operation as accepting a new request, and pretending
    # otherwise breaks in two specific ways:
    #
    #   * `issue()` refuses a ban whose expiry has already passed — correct for a live
    #     request, fatal on replay, because an old journal is *full* of expired temporary
    #     bans and the service would refuse to start rather than restore them.
    #   * `issue()` derives the ban id from a counter. Re-deriving on replay would renumber
    #     the ledger, so a lift recorded against `ban.7` could land on a different ban.
    #
    # So replay writes the recorded id and the recorded timestamps, and re-runs the one
    # check that actually defends the file: `authorize`. A journal edited to insert a ban no
    # principal was entitled to issue, or to lift one an operator could not have lifted, is
    # still refused at load.

    def _restore_issue(self, record: dict[str, Any]) -> None:
        principal = self.authorize(record["issued_by"], record["scope"], record["subject"])
        ban = BanRecord(
            ban_id=str(record["ban_id"]),
            subject=str(record["subject"]),
            scope=str(record["scope"]),
            issued_by=principal.principal_id,
            issued_at_ms=int(record["issued_at_ms"]),
            expires_at_ms=None if record.get("expires_at_ms") is None else int(record["expires_at_ms"]),
            note=str(record.get("note", "")),
        )
        if ban.ban_id in self._bans:
            raise JournalError(f"journal issues {ban.ban_id} twice")
        self._bans[ban.ban_id] = ban
        self._log.append(("issue", ban))

    def _restore_lift(self, record: dict[str, Any]) -> None:
        ban_id = str(record["ban_id"])
        ban = self._bans.get(ban_id)
        if ban is None:
            raise JournalError(f"journal lifts {ban_id}, which it never issued")
        if ban_id in self._lifts:
            raise JournalError(f"journal lifts {ban_id} twice")
        self.authorize(str(record["lifted_by"]), ban.scope, ban.subject)
        lift = BanLift(
            ban_id=ban_id,
            lifted_by=str(record["lifted_by"]),
            lifted_at_ms=int(record["lifted_at_ms"]),
            note=str(record.get("note", "")),
        )
        self._lifts[ban_id] = lift
        self._log.append(("lift", lift))


def load_stores(
    journal: Journal, clock: Clock
) -> tuple[DurableRevocationList, DurableBanStore]:
    """Replay a journal into a fresh pair of stores, then open it for appending.

    Replay re-runs the **authorization** rules rather than trusting the file: a journal
    edited to insert a ban no principal was entitled to issue, or a lift an operator could
    not have performed, is refused at load rather than restored as fact. It deliberately
    does *not* re-run the two checks that only make sense for a live request — see
    `DurableBanStore._restore_issue` for exactly which, and why re-running them would make
    an old journal unloadable.
    """
    revocations = DurableRevocationList(journal, clock)
    bans = DurableBanStore(journal, clock)

    handlers: dict[str, Callable[[dict[str, Any]], None]] = {
        RECORD_REVOKE: lambda r: revocations._restore(r["token_id"], r["not_after_ms"]),
        RECORD_PRINCIPAL: lambda r: bans.register_principal(Principal(
            principal_id=r["principal_id"], role=r["role"],
            owned_scopes=frozenset(r.get("owned_scopes") or ()),
            account_subject=r.get("account_subject"),
        )),
        RECORD_BAN_ISSUE: bans._restore_issue,
        RECORD_BAN_LIFT: bans._restore_lift,
    }

    bans._replaying = True
    try:
        for kind, record in journal.replay():
            handler = handlers.get(kind)
            if handler is None:
                raise JournalError(f"unknown journal record kind {kind!r}")
            try:
                handler(record)
            except (KeyError, TypeError) as exc:
                raise JournalError(f"malformed {kind} record: {exc}") from None
            except IdentityError as exc:
                raise JournalError(
                    f"replaying a {kind} record was refused by the store's own rules: {exc}. The "
                    "journal does not describe a state this authority could have reached."
                ) from None
    finally:
        bans._replaying = False

    # Ban ids come from a counter. Replay wrote the recorded ids straight in, so the counter
    # has to be advanced past the highest one seen — otherwise the next live ban reuses an
    # id that already names a different one, and a lift aimed at the new ban hits the old.
    _restore_ban_counter(bans)
    journal.open()
    return revocations, bans


def _restore_ban_counter(bans: DurableBanStore) -> None:
    highest = 0
    for ban_id in bans._bans:  # noqa: SLF001 - the loader is the store's owner
        _, _, suffix = ban_id.partition(".")
        if suffix.isdigit():
            highest = max(highest, int(suffix))
    bans._next_ban = highest  # noqa: SLF001
