#!/usr/bin/env python3
"""Fail-closed parsers for the three evidence registries under `Tools/boundary/a2/`.

    reason-codes.tsv      §C13's machine-readable reasons — the registry that does not
                          exist today, and whose absence is why "netcode feels bad" is
                          the only symptom a future feature can present.
    trace-events.tsv      every event a trace may contain, versioned PER EVENT.
    bandwidth-budget.tsv  §C11's per-type ledger, so nine Phase F waves cannot consume
                          one unattributed pool.

**TSV dialect.** Byte-identical to `Tools/check-simulation-boundary.sh`: lines starting
with `#` and blank lines are ignored, the first surviving line is the header and must
match exactly, and every data row must have exactly the header's column count. The shell
gate and this library therefore never disagree about what a file says — which matters,
because A2-010 through A2-012 will read these files from shell while `scale_report.py`
reads them from Python.

**Fail-closed means fail-closed.** A missing file, a header that drifted, a short row, an
unknown enum value, a dangling cross-reference: `RegistryError`, exit 2. There is no
"skip the rule when the table looks odd" path, because that is how a gate becomes a
formality. The one deliberate exception is the *sentinel*: a cell may say `not-allocated`
or `not-measured`, and that is a valid, loud, non-numeric answer — never a zero.

CLI:  python3 Tools/evidence/registry.py [--root DIR] [--format text|json]
      exit 0 = every registry is well-formed and mutually closed
      exit 2 = at least one is not
"""

from __future__ import annotations

import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable, Mapping, Sequence

from envelope import EvidenceError


# ------------------------------------------------------------------ where they live

A2_DIR = Path("Tools/boundary/a2")
REASON_CODES_TSV = A2_DIR / "reason-codes.tsv"
TRACE_EVENTS_TSV = A2_DIR / "trace-events.tsv"
BANDWIDTH_BUDGET_TSV = A2_DIR / "bandwidth-budget.tsv"
NETWORK_PREFABS_TSV = A2_DIR / "network-prefabs.tsv"
PROTOCOL_MESSAGES_TSV = A2_DIR / "protocol-messages.tsv"


# ------------------------------------------------------------------------ vocabulary

#: §C13 names nine kinds of machine-readable reason. Every one of them must have at
#: least one registered code — that assertion is the point of the registry, and it is
#: tested rather than trusted.
C13_CATEGORIES = (
    "state_hash",           # "state-hash mismatch by component"
    "correction",           # "position/velocity/attachment threshold"
    "command",              # "command missing / duplicate / stale / future / rate-excessive"
    "compatibility",        # "content or protocol mismatch"
    "predicted_artifact",   # "predicted-artifact merge or cancel timeout"
    "event_dedup",          # "event duplicate suppression"
    "relevance",            # "relevance transition"
    "overrun",              # "server overrun"
    "bandwidth",            # "bytes and serialization time by message and entity type"
)

#: Categories outside §C13's enumeration that the harness legitimately emits. They are
#: allowed and registered; they are not *required* to be populated, and they never
#: satisfy the "every §C13 category has a code" check.
EXTRA_CATEGORIES = ("session", "harness")
ALL_CATEGORIES = C13_CATEGORIES + EXTRA_CATEGORIES

#: `emitted` — some code in the tree emits this today, so the A2 rule must find it.
#: `planned` — registered ahead of the diagnostic, which is the cheap half of E3.
#: `retired` — was emitted, must no longer be; emitting it again is a failure.
STATUSES = ("emitted", "planned", "retired")
SEVERITIES = ("info", "warning", "failure")
EMITTERS = ("server", "client", "both")
BUDGET_SCOPES = ("total", "entity_type", "message_type")

#: A cell that has no number yet says which kind of nothing it is, out loud.
NOT_ALLOCATED = "not-allocated"
NOT_MEASURED = "not-measured"
SENTINELS = (NOT_ALLOCATED, NOT_MEASURED)

_IDENT = re.compile(r"\A[a-z][a-z0-9_]*\Z")


class RegistryError(EvidenceError):
    """A registry is missing, malformed, or contradicts another registry."""

    def __init__(self, path: Path | str, message: str) -> None:
        super().__init__(f"{path}: {message}")
        self.path = str(path)
        self.message = message


# -------------------------------------------------------------------- TSV mechanics

def tsv_lines(path: Path) -> list[str]:
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise RegistryError(path, f"cannot read: {exc}") from exc
    return [line for line in text.splitlines()
            if not line.startswith("#") and line.strip() != ""]


def read_tsv(path: Path, expected_header: Sequence[str]) -> list[dict[str, str]]:
    """Rows as dicts, or `RegistryError`. Same dialect as check-simulation-boundary.sh."""
    lines = tsv_lines(path)
    if not lines:
        raise RegistryError(path, "no header row (the file is entirely comments or blank)")
    header = lines[0].split("\t")
    if header != list(expected_header):
        raise RegistryError(
            path, "header mismatch; expected [{}] got [{}]".format(
                "|".join(expected_header), "|".join(header)))
    rows: list[dict[str, str]] = []
    for offset, line in enumerate(lines[1:], 1):
        cells = line.split("\t")
        if len(cells) != len(header):
            raise RegistryError(
                path, f"row {offset} has {len(cells)} columns, expected {len(header)}")
        rows.append(dict(zip(header, cells)))
    if not rows:
        raise RegistryError(path, "no data rows; an empty registry is not a passing registry")
    return rows


def _one_of(path: Path, row_label: str, column: str, value: str,
            allowed: Iterable[str]) -> str:
    permitted = tuple(allowed)
    if value not in permitted:
        raise RegistryError(
            path, f"{row_label}: {column} {value!r} is not one of {list(permitted)}")
    return value


def _required(path: Path, row_label: str, column: str, value: str) -> str:
    if not value.strip():
        raise RegistryError(path, f"{row_label}: {column} must not be empty")
    return value.strip()


def _identifier(path: Path, row_label: str, column: str, value: str) -> str:
    text = _required(path, row_label, column, value)
    if not _IDENT.match(text):
        raise RegistryError(
            path, f"{row_label}: {column} {text!r} must match [a-z][a-z0-9_]*")
    return text


def _positive_int(path: Path, row_label: str, column: str, value: str) -> int:
    text = _required(path, row_label, column, value)
    if not text.isdigit() or int(text) < 1:
        raise RegistryError(path, f"{row_label}: {column} {text!r} must be a positive integer")
    return int(text)


def _number_or_sentinel(path: Path, row_label: str, column: str, value: str,
                        sentinel: str) -> float | None:
    text = _required(path, row_label, column, value)
    if text == sentinel:
        return None
    if text in SENTINELS:
        raise RegistryError(
            path, f"{row_label}: {column} may be a number or {sentinel!r}, not {text!r}")
    try:
        number = float(text)
    except ValueError:
        raise RegistryError(
            path, f"{row_label}: {column} {text!r} is neither a number nor {sentinel!r}") from None
    if number < 0:
        raise RegistryError(path, f"{row_label}: {column} must not be negative")
    return number


# ------------------------------------------------------------------- reason-codes

REASON_CODES_HEADER = ("code", "category", "emitted_by", "severity", "status",
                       "trace_event", "note")


@dataclass(frozen=True)
class ReasonCode:
    code: str
    category: str
    emitted_by: str
    severity: str
    status: str
    trace_event: str
    note: str


def load_reason_codes(path: Path) -> dict[str, ReasonCode]:
    rows = read_tsv(path, REASON_CODES_HEADER)
    codes: dict[str, ReasonCode] = {}
    for row in rows:
        code = _identifier(path, row["code"] or "<blank>", "code", row["code"])
        if code in codes:
            raise RegistryError(path, f"duplicate reason code {code!r}")
        codes[code] = ReasonCode(
            code=code,
            category=_one_of(path, code, "category", row["category"], ALL_CATEGORIES),
            emitted_by=_required(path, code, "emitted_by", row["emitted_by"]),
            severity=_one_of(path, code, "severity", row["severity"], SEVERITIES),
            status=_one_of(path, code, "status", row["status"], STATUSES),
            trace_event=_identifier(path, code, "trace_event", row["trace_event"]),
            note=_required(path, code, "note", row["note"]),
        )
    populated = {code.category for code in codes.values()}
    unpopulated = [name for name in C13_CATEGORIES if name not in populated]
    if unpopulated:
        raise RegistryError(
            path, "§C13 categories with no registered reason code: "
                  f"{', '.join(unpopulated)}")
    return codes


# ------------------------------------------------------------------- trace-events

TRACE_EVENTS_HEADER = ("event", "schema_version", "emitter", "carries_reason",
                       "required_fields", "status", "note")


#: `carries_reason` has exactly three legal shapes, and the third one matters. An event
#: may have no reason field (`-`), a field holding a REGISTERED code (`<field>`), or a
#: field that is reason-shaped but deliberately opaque (`opaque:<field>` — Netcode's
#: transport disconnect string, for one). Without the third, a future A2 rule scanning
#: for fields named `reason` either fails on a string nobody controls or hard-codes an
#: exception in shell. Here the exception is a reviewed table cell.
OPAQUE_PREFIX = "opaque:"
NO_REASON = "-"


@dataclass(frozen=True)
class TraceEvent:
    event: str
    schema_version: int
    emitter: str
    carries_reason: str          # "-" | "<field>" | "opaque:<field>"
    required_fields: tuple[str, ...]
    status: str
    note: str

    @property
    def reason_field(self) -> str | None:
        """The field holding a registered reason code, if there is one."""
        if self.carries_reason in (NO_REASON,) or self.carries_reason.startswith(OPAQUE_PREFIX):
            return None
        return self.carries_reason

    @property
    def opaque_reason_field(self) -> str | None:
        """A reason-shaped field that is declared not to hold a registered code."""
        if self.carries_reason.startswith(OPAQUE_PREFIX):
            return self.carries_reason[len(OPAQUE_PREFIX):]
        return None


def load_trace_events(path: Path) -> dict[str, TraceEvent]:
    """Every event, versioned per event.

    Durability risk 8 in the E→G map: `TraceSchemaVersion = 1` covers every event, so
    every additive event either invalidates prior traces or silently does not. The
    `schema_version` column here is the per-event authority; the C# constant stays as a
    compatibility marker for schema-1 traces and is not the versioning mechanism.
    """
    rows = read_tsv(path, TRACE_EVENTS_HEADER)
    events: dict[str, TraceEvent] = {}
    for row in rows:
        event = _identifier(path, row["event"] or "<blank>", "event", row["event"])
        if event in events:
            raise RegistryError(path, f"duplicate trace event {event!r}")
        carries = _required(path, event, "carries_reason", row["carries_reason"])
        if carries != NO_REASON:
            bare = carries[len(OPAQUE_PREFIX):] if carries.startswith(OPAQUE_PREFIX) else carries
            _identifier(path, event, "carries_reason", bare)
        raw_fields = _required(path, event, "required_fields", row["required_fields"])
        fields = tuple(part.strip() for part in raw_fields.split(",") if part.strip())
        if not fields:
            raise RegistryError(path, f"{event}: required_fields must name at least one field")
        for name in fields:
            _identifier(path, event, "required_fields", name)
        if len(set(fields)) != len(fields):
            raise RegistryError(path, f"{event}: required_fields repeats a field name")
        events[event] = TraceEvent(
            event=event,
            schema_version=_positive_int(path, event, "schema_version", row["schema_version"]),
            emitter=_one_of(path, event, "emitter", row["emitter"], EMITTERS),
            carries_reason=carries, required_fields=fields,
            status=_one_of(path, event, "status", row["status"], STATUSES),
            note=_required(path, event, "note", row["note"]),
        )
    return events


# --------------------------------------------------------------- bandwidth-budget

BANDWIDTH_BUDGET_HEADER = ("scope", "key", "name", "counts_against",
                           "allocation_bytes_per_s", "allocation_events_per_s",
                           "measured_bytes_per_s", "capture", "note")

#: The two rows every ledger must carry. §C11: an entity's aggregate budget "counts
#: against the per-client total, so later content cannot silently consume an
#: unattributed shared budget." Without the totals there is nothing to count against.
REQUIRED_TOTAL_KEYS = ("per_client_downstream", "server_egress")

#: A total counts against nothing; it IS the thing counted against.
NO_PARENT = "-"


@dataclass(frozen=True)
class BudgetRow:
    scope: str
    key: str
    name: str
    #: Which `total` row this allocation is charged to. Client commands are upstream and
    #: snapshots are downstream; adding them into one figure would report a budget no
    #: link ever carries, so direction is declared per row and the sum respects it.
    counts_against: str
    allocation_bytes_per_s: float | None
    allocation_events_per_s: float | None
    measured_bytes_per_s: float | None
    capture: str
    note: str

    @property
    def allocated(self) -> bool:
        return self.allocation_bytes_per_s is not None

    @property
    def measured(self) -> bool:
        return self.measured_bytes_per_s is not None


@dataclass(frozen=True)
class BudgetLedger:
    rows: tuple[BudgetRow, ...]
    path: str

    def by_scope(self, scope: str) -> tuple[BudgetRow, ...]:
        return tuple(row for row in self.rows if row.scope == scope)

    def total(self, key: str) -> BudgetRow | None:
        return next((row for row in self.by_scope("total") if row.key == key), None)

    def charged_to(self, total_key: str) -> tuple[BudgetRow, ...]:
        return tuple(row for row in self.rows
                     if row.scope != "total" and row.counts_against == total_key)

    def sum_check(self, total_key: str) -> "SumCheck":
        """`sum(allocations charged to this total) <= total`, or a stated inability.

        E9's gate is "the ledger sum exceeding the per-client total fails". Two things
        make that check honest. Only rows that declare `counts_against == total_key`
        are summed, because a client command is upstream and a snapshot is downstream
        and no link carries their sum. And a sum over a ledger where some of those rows
        are `not-allocated` is not a smaller sum — it is not a sum. Reporting it as one
        would be exactly the derived number this lane exists to refuse, so the verdict
        is UNABLE and it names the rows that are missing.
        """
        total_row = self.total(total_key)
        allocable = self.charged_to(total_key)
        undeclared = [row.key for row in allocable if not row.allocated]
        if total_row is None:
            return SumCheck("unable", None, None, (), f"no total row keyed {total_key!r}")
        if not total_row.allocated:
            return SumCheck("unable", None, None, tuple(undeclared),
                            f"total {total_key!r} is {NOT_ALLOCATED}; nothing to count against")
        if undeclared:
            return SumCheck("unable", None, total_row.allocation_bytes_per_s,
                            tuple(sorted(undeclared)),
                            f"{len(undeclared)} ledger rows are {NOT_ALLOCATED}")
        subtotal = sum(row.allocation_bytes_per_s or 0.0 for row in allocable)
        limit = total_row.allocation_bytes_per_s or 0.0
        verdict = "pass" if subtotal <= limit else "fail"
        detail = ("" if verdict == "pass"
                  else f"allocations sum to {subtotal} B/s against a {limit} B/s total")
        return SumCheck(verdict, subtotal, limit, (), detail)


@dataclass(frozen=True)
class SumCheck:
    verdict: str                       # pass | fail | unable
    subtotal: float | None
    limit: float | None
    undeclared: tuple[str, ...]
    detail: str

    def to_dict(self) -> dict[str, Any]:
        return {"verdict": self.verdict, "subtotal_bytes_per_s": self.subtotal,
                "limit_bytes_per_s": self.limit,
                "undeclared": list(self.undeclared), "detail": self.detail}


def load_bandwidth_budget(path: Path) -> BudgetLedger:
    rows_raw = read_tsv(path, BANDWIDTH_BUDGET_HEADER)
    seen: set[tuple[str, str]] = set()
    rows: list[BudgetRow] = []
    for raw in rows_raw:
        label = f"{raw['scope']}/{raw['key']}"
        scope = _one_of(path, label, "scope", raw["scope"], BUDGET_SCOPES)
        key = _required(path, label, "key", raw["key"])
        if scope in ("entity_type", "message_type") and not key.isdigit():
            raise RegistryError(
                path, f"{label}: key must be the stable_id / message_id integer, got {key!r}")
        if (scope, key) in seen:
            raise RegistryError(path, f"duplicate ledger row {label}")
        seen.add((scope, key))
        parent = _required(path, label, "counts_against", raw["counts_against"])
        if scope == "total" and parent != NO_PARENT:
            raise RegistryError(
                path, f"{label}: a total counts against nothing; counts_against must be "
                      f"{NO_PARENT!r}")
        if scope != "total" and parent == NO_PARENT:
            raise RegistryError(
                path, f"{label}: every allocation names the total it is charged to; "
                      "an uncharged row is the unattributed budget §C11 forbids")
        rows.append(BudgetRow(
            scope=scope, key=key, name=_required(path, label, "name", raw["name"]),
            counts_against=parent,
            allocation_bytes_per_s=_number_or_sentinel(
                path, label, "allocation_bytes_per_s",
                raw["allocation_bytes_per_s"], NOT_ALLOCATED),
            allocation_events_per_s=_number_or_sentinel(
                path, label, "allocation_events_per_s",
                raw["allocation_events_per_s"], NOT_ALLOCATED),
            measured_bytes_per_s=_number_or_sentinel(
                path, label, "measured_bytes_per_s",
                raw["measured_bytes_per_s"], NOT_MEASURED),
            capture=_required(path, label, "capture", raw["capture"]),
            note=_required(path, label, "note", raw["note"]),
        ))
    ledger = BudgetLedger(rows=tuple(rows), path=str(path))
    total_keys = {row.key for row in ledger.by_scope("total")}
    absent = [key for key in REQUIRED_TOTAL_KEYS if key not in total_keys]
    if absent:
        raise RegistryError(path, f"missing required total rows: {', '.join(absent)}")
    for row in rows:
        if row.scope != "total" and row.counts_against not in total_keys:
            raise RegistryError(
                path, f"{row.scope}/{row.key}: counts_against {row.counts_against!r} "
                      f"names no total row")
        if row.measured and row.capture in ("-", NOT_MEASURED):
            raise RegistryError(
                path, f"{row.scope}/{row.key}: a measured byte rate must name its capture")
    return ledger


# -------------------------------------------------------------- cross-registry closure

def check_closure(reason_codes: Mapping[str, ReasonCode],
                  trace_events: Mapping[str, TraceEvent]) -> list[str]:
    """Reason codes and trace events must close over each other, both directions.

    A reason code naming an unregistered event cannot be found in a trace. An event
    declaring that it carries a reason, with no code registered against it, is a field
    whose values nothing constrains — which is the "unregistered reason code" state
    A2-010 exists to fail on, arriving through the table instead of the code.
    """
    problems: list[str] = []
    for code in sorted(reason_codes):
        entry = reason_codes[code]
        event = trace_events.get(entry.trace_event)
        if event is None:
            problems.append(
                f"reason code {code!r} names unregistered trace event {entry.trace_event!r}")
            continue
        if event.reason_field is None:
            problems.append(
                f"reason code {code!r} names trace event {entry.trace_event!r}, which "
                f"declares carries_reason {event.carries_reason!r}")
        if entry.status == "emitted" and event.status == "planned":
            problems.append(
                f"reason code {code!r} is emitted but its trace event "
                f"{entry.trace_event!r} is only planned")

    carriers = {code.trace_event for code in reason_codes.values()}
    for name in sorted(trace_events):
        event = trace_events[name]
        field_name = event.reason_field or event.opaque_reason_field
        if field_name is not None and field_name not in event.required_fields:
            problems.append(
                f"trace event {name!r} declares carries_reason "
                f"{event.carries_reason!r}, which is not in its required_fields")
        if event.reason_field is not None and name not in carriers:
            problems.append(
                f"trace event {name!r} carries a reason in field "
                f"{event.reason_field!r} but no reason code is registered against it")
    return problems


def check_ledger_covers_policies(ledger: BudgetLedger,
                                 prefabs_path: Path) -> list[str]:
    """Every §C11 policy needs a ledger row (E9's rule), keyed by stable ID.

    Reads `network-prefabs.tsv` for its stable IDs only. It does not re-validate that
    file — A2-003 owns it — and it deliberately does not require the reverse direction,
    because the ledger legitimately carries message-type rows and future entity types
    that have no prefab yet.
    """
    lines = tsv_lines(prefabs_path)
    if not lines:
        raise RegistryError(prefabs_path, "no header row")
    header = lines[0].split("\t")
    for column in ("prefab_path", "stable_id"):
        if column not in header:
            raise RegistryError(prefabs_path, f"no {column!r} column to cross-reference")
    path_at, id_at = header.index("prefab_path"), header.index("stable_id")
    entity_keys = {row.key for row in ledger.by_scope("entity_type")}
    problems: list[str] = []
    for line in lines[1:]:
        cells = line.split("\t")
        if len(cells) != len(header):
            raise RegistryError(prefabs_path, "row column count does not match the header")
        stable_id = cells[id_at].strip()
        if stable_id not in entity_keys:
            problems.append(
                f"§C11 policy {cells[path_at].strip()} (stable_id {stable_id}) "
                "has no bandwidth-budget.tsv row")
    return problems


def check_ledger_covers_messages(ledger: BudgetLedger,
                                 messages_path: Path) -> list[str]:
    """Every declared network message needs a ledger row, keyed by message_id."""
    lines = tsv_lines(messages_path)
    if not lines:
        raise RegistryError(messages_path, "no header row")
    header = lines[0].split("\t")
    for column in ("message_id", "member"):
        if column not in header:
            raise RegistryError(messages_path, f"no {column!r} column to cross-reference")
    id_at, member_at = header.index("message_id"), header.index("member")
    message_keys = {row.key for row in ledger.by_scope("message_type")}
    problems: list[str] = []
    for line in lines[1:]:
        cells = line.split("\t")
        if len(cells) != len(header):
            raise RegistryError(messages_path, "row column count does not match the header")
        message_id = cells[id_at].strip()
        if message_id not in message_keys:
            problems.append(
                f"message {cells[member_at].strip()} (message_id {message_id}) "
                "has no bandwidth-budget.tsv row")
    return problems


# ------------------------------------------------------------------------ the check

@dataclass(frozen=True)
class RegistryReport:
    ok: bool
    reason_code_count: int
    trace_event_count: int
    ledger_row_count: int
    per_client_sum: SumCheck | None
    problems: tuple[str, ...]

    def to_dict(self) -> dict[str, Any]:
        return {
            "ok": self.ok, "reason_codes": self.reason_code_count,
            "trace_events": self.trace_event_count, "ledger_rows": self.ledger_row_count,
            "per_client_sum": self.per_client_sum.to_dict() if self.per_client_sum else None,
            "problems": list(self.problems),
        }


def check_registries(root: Path) -> RegistryReport:
    """Load all three registries and every cross-reference. Never partially succeeds."""
    problems: list[str] = []
    try:
        codes = load_reason_codes(root / REASON_CODES_TSV)
        events = load_trace_events(root / TRACE_EVENTS_TSV)
        ledger = load_bandwidth_budget(root / BANDWIDTH_BUDGET_TSV)
    except RegistryError as exc:
        return RegistryReport(False, 0, 0, 0, None, (str(exc),))

    problems.extend(check_closure(codes, events))
    try:
        problems.extend(check_ledger_covers_policies(ledger, root / NETWORK_PREFABS_TSV))
        problems.extend(check_ledger_covers_messages(ledger, root / PROTOCOL_MESSAGES_TSV))
    except RegistryError as exc:
        problems.append(str(exc))

    sums = ledger.sum_check("per_client_downstream")
    if sums.verdict == "fail":
        problems.append(f"per-client ledger: {sums.detail}")
    return RegistryReport(
        ok=not problems, reason_code_count=len(codes), trace_event_count=len(events),
        ledger_row_count=len(ledger.rows), per_client_sum=sums, problems=tuple(problems))


def main(argv: Sequence[str]) -> int:
    root = Path(".")
    fmt = "text"
    args = list(argv)
    while args:
        flag = args.pop(0)
        if flag == "--root" and args:
            root = Path(args.pop(0))
        elif flag == "--format" and args:
            fmt = args.pop(0)
        else:
            print("usage: registry.py [--root DIR] [--format text|json]", file=sys.stderr)
            return 64
    if fmt not in ("text", "json"):
        print(f"unknown format: {fmt}", file=sys.stderr)
        return 64

    report = check_registries(root)
    if fmt == "json":
        print(json.dumps(report.to_dict(), indent=2, sort_keys=True))
    else:
        print(f"reason codes: {report.reason_code_count}  "
              f"trace events: {report.trace_event_count}  "
              f"ledger rows: {report.ledger_row_count}")
        if report.per_client_sum is not None:
            summary = report.per_client_sum
            print(f"per-client allocation sum: {summary.verdict.upper()}"
                  + (f" — {summary.detail}" if summary.detail else ""))
        for problem in report.problems:
            print(f"FAIL {problem}", file=sys.stderr)
        print("registries OK" if report.ok else "registries FAILED", file=sys.stderr)
    return 0 if report.ok else 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
