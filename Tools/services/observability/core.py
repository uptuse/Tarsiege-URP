#!/usr/bin/env python3
"""Bounded local observability core for multiplayer diagnostics (G4).

This is intentionally a local building block, not a hosted observability product.  It
validates and stores bounded NDJSON, correlates records across processes, labels known
telemetry gaps, applies retention, and delegates percentile semantics to the project's
validated evidence envelope.
"""

from __future__ import annotations

import json
import importlib.util
import math
import os
import re
import sqlite3
import sys
import time
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Callable, Iterable, Mapping


# Tools/evidence is an executable-library directory rather than a Python package. Load
# its envelope under a private module name so importing observability cannot put that
# directory on sys.path and shadow the sibling services/registry package.
_EVIDENCE_DIR = Path(__file__).resolve().parents[2] / "evidence"
_EVIDENCE_MODULE_NAME = "_tarsiege_evidence_envelope"
if _EVIDENCE_MODULE_NAME in sys.modules:
    _envelope_module = sys.modules[_EVIDENCE_MODULE_NAME]
else:
    _evidence_spec = importlib.util.spec_from_file_location(
        _EVIDENCE_MODULE_NAME, _EVIDENCE_DIR / "envelope.py")
    if _evidence_spec is None or _evidence_spec.loader is None:
        raise ImportError(f"cannot load evidence envelope from {_EVIDENCE_DIR}")
    _envelope_module = importlib.util.module_from_spec(_evidence_spec)
    sys.modules[_EVIDENCE_MODULE_NAME] = _envelope_module
    try:
        _evidence_spec.loader.exec_module(_envelope_module)
    except BaseException:
        sys.modules.pop(_EVIDENCE_MODULE_NAME, None)
        raise
Envelope = _envelope_module.Envelope
EvidenceError = _envelope_module.EvidenceError
WINDOW_UNITS = _envelope_module.WINDOW_UNITS


EVENT_SCHEMA = 1
MAX_BATCH_BYTES = 4 * 1024 * 1024
MAX_LINE_BYTES = 64 * 1024
MAX_BATCH_EVENTS = 10_000
MAX_PATH_CHARS = 1024
MAX_LABELS = 16
MAX_SEQUENCE = (1 << 63) - 1
MAX_FUTURE_MS = 5 * 60 * 1000

STATUS_OBSERVED = "observed"
STATUS_GAP = "gap"
GAP_REASONS = frozenset({
    "terminal-overrun", "batch-shed", "process-restart", "source-truncated",
})

_ID = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}\Z")
_NAME = re.compile(r"\A[a-z][a-z0-9_.-]{0,63}\Z")
_LABEL = re.compile(r"\A[a-z][a-z0-9_.-]{0,31}\Z")

_TOP_KEYS = frozenset({
    "schema", "observed_at_ms", "process_id", "match_id", "event_type",
    "correlation_id", "sequence", "status", "labels", "metric", "gap",
})
_REQUIRED_KEYS = frozenset({
    "schema", "observed_at_ms", "process_id", "match_id", "event_type",
    "correlation_id", "sequence", "status", "labels",
})
_METRIC_KEYS = frozenset({
    "name", "value", "unit", "coordinate", "coordinate_unit", "kind",
})
_GAP_KEYS = frozenset({
    "reason", "start_coordinate", "end_coordinate", "coordinate_unit",
    "dropped_events",
})


class ObservabilityError(RuntimeError):
    """Input or state cannot be represented honestly by the local backend."""


def _text(value: Any, label: str, maximum: int, pattern: re.Pattern[str] | None = None) -> str:
    if not isinstance(value, str) or not value or len(value) > maximum:
        raise ObservabilityError(f"{label} must be a non-empty string of at most {maximum} chars")
    if pattern is not None and not pattern.match(value):
        raise ObservabilityError(f"{label} has invalid characters: {value!r}")
    return value


def _integer(value: Any, label: str, minimum: int, maximum: int) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise ObservabilityError(f"{label} must be an integer")
    if not minimum <= value <= maximum:
        raise ObservabilityError(f"{label} must be in [{minimum}, {maximum}]")
    return value


def _finite(value: Any, label: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ObservabilityError(f"{label} must be a number")
    result = float(value)
    if not math.isfinite(result):
        raise ObservabilityError(f"{label} must be finite")
    return result


def _exact_keys(raw: Mapping[str, Any], allowed: frozenset[str], required: frozenset[str],
                label: str) -> None:
    unknown = sorted(set(raw) - allowed)
    missing = sorted(required - set(raw))
    if unknown:
        raise ObservabilityError(f"{label} has unknown fields: {', '.join(unknown)}")
    if missing:
        raise ObservabilityError(f"{label} is missing: {', '.join(missing)}")


def _object_pairs(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    result: dict[str, Any] = {}
    for key, value in pairs:
        if key in result:
            raise ObservabilityError(f"JSON object has duplicate field {key!r}")
        result[key] = value
    return result


@dataclass(frozen=True)
class Metric:
    name: str
    value: float
    unit: str
    coordinate: float
    coordinate_unit: str
    kind: str

    @staticmethod
    def from_dict(raw: Any) -> "Metric":
        if not isinstance(raw, Mapping):
            raise ObservabilityError("event.metric must be an object")
        _exact_keys(raw, _METRIC_KEYS, _METRIC_KEYS, "event.metric")
        coordinate_unit = _text(raw["coordinate_unit"], "event.metric.coordinate_unit", 32)
        if coordinate_unit not in WINDOW_UNITS:
            raise ObservabilityError(
                f"event.metric.coordinate_unit must be one of {sorted(WINDOW_UNITS)}")
        return Metric(
            name=_text(raw["name"], "event.metric.name", 64, _NAME),
            value=_finite(raw["value"], "event.metric.value"),
            unit=_text(raw["unit"], "event.metric.unit", 32),
            coordinate=_finite(raw["coordinate"], "event.metric.coordinate"),
            coordinate_unit=coordinate_unit,
            kind=_text(raw["kind"], "event.metric.kind", 32, _NAME),
        )

    def to_dict(self) -> dict[str, Any]:
        return {
            "name": self.name, "value": self.value, "unit": self.unit,
            "coordinate": self.coordinate, "coordinate_unit": self.coordinate_unit,
            "kind": self.kind,
        }


@dataclass(frozen=True)
class TelemetryGap:
    reason: str
    start_coordinate: float
    end_coordinate: float
    coordinate_unit: str
    dropped_events: int | None

    @staticmethod
    def from_dict(raw: Any) -> "TelemetryGap":
        if not isinstance(raw, Mapping):
            raise ObservabilityError("event.gap must be an object")
        _exact_keys(raw, _GAP_KEYS, _GAP_KEYS, "event.gap")
        reason = _text(raw["reason"], "event.gap.reason", 32)
        if reason not in GAP_REASONS:
            raise ObservabilityError(f"event.gap.reason must be one of {sorted(GAP_REASONS)}")
        start = _finite(raw["start_coordinate"], "event.gap.start_coordinate")
        end = _finite(raw["end_coordinate"], "event.gap.end_coordinate")
        if end <= start:
            raise ObservabilityError("event.gap.end_coordinate must be greater than start")
        unit = _text(raw["coordinate_unit"], "event.gap.coordinate_unit", 32)
        if unit not in WINDOW_UNITS:
            raise ObservabilityError(
                f"event.gap.coordinate_unit must be one of {sorted(WINDOW_UNITS)}")
        dropped = raw["dropped_events"]
        if dropped is not None:
            dropped = _integer(dropped, "event.gap.dropped_events", 0, MAX_SEQUENCE)
        return TelemetryGap(reason, start, end, unit, dropped)

    def intersects(self, start: float, end: float) -> bool:
        return self.start_coordinate < end and self.end_coordinate > start

    def to_dict(self) -> dict[str, Any]:
        return {
            "reason": self.reason,
            "start_coordinate": self.start_coordinate,
            "end_coordinate": self.end_coordinate,
            "coordinate_unit": self.coordinate_unit,
            "dropped_events": self.dropped_events,
        }


@dataclass(frozen=True)
class Event:
    observed_at_ms: int
    process_id: str
    match_id: str
    event_type: str
    correlation_id: str
    sequence: int
    status: str
    labels: tuple[tuple[str, str], ...]
    metric: Metric | None = None
    gap: TelemetryGap | None = None

    def to_dict(self) -> dict[str, Any]:
        result: dict[str, Any] = {
            "schema": EVENT_SCHEMA, "observed_at_ms": self.observed_at_ms,
            "process_id": self.process_id, "match_id": self.match_id,
            "event_type": self.event_type, "correlation_id": self.correlation_id,
            "sequence": self.sequence, "status": self.status,
            "labels": dict(self.labels),
        }
        if self.metric is not None:
            result["metric"] = self.metric.to_dict()
        if self.gap is not None:
            result["gap"] = self.gap.to_dict()
        return result

    @property
    def canonical(self) -> str:
        return json.dumps(self.to_dict(), sort_keys=True, separators=(",", ":"),
                          ensure_ascii=True)


def parse_event(raw: Any) -> Event:
    if not isinstance(raw, Mapping):
        raise ObservabilityError("event must be a JSON object")
    _exact_keys(raw, _TOP_KEYS, _REQUIRED_KEYS, "event")
    schema = _integer(raw["schema"], "event.schema", 1, EVENT_SCHEMA)
    if schema != EVENT_SCHEMA:
        raise ObservabilityError(f"unsupported event schema {schema}")
    labels_raw = raw["labels"]
    if not isinstance(labels_raw, Mapping):
        raise ObservabilityError("event.labels must be an object")
    if len(labels_raw) > MAX_LABELS:
        raise ObservabilityError(f"event.labels exceeds {MAX_LABELS} entries")
    labels: list[tuple[str, str]] = []
    for key in sorted(labels_raw):
        labels.append((_text(key, "event.labels key", 32, _LABEL),
                       _text(labels_raw[key], f"event.labels.{key}", 128)))

    status = _text(raw["status"], "event.status", 16)
    metric = Metric.from_dict(raw["metric"]) if "metric" in raw else None
    gap = TelemetryGap.from_dict(raw["gap"]) if "gap" in raw else None
    event_type = _text(raw["event_type"], "event.event_type", 64, _NAME)
    if status == STATUS_OBSERVED:
        if gap is not None:
            raise ObservabilityError("an observed event may not contain event.gap")
    elif status == STATUS_GAP:
        if gap is None:
            raise ObservabilityError("a gap event must contain event.gap")
        if metric is not None:
            raise ObservabilityError("a gap event may not contain event.metric")
        if event_type != "telemetry.gap":
            raise ObservabilityError("a gap event_type must be 'telemetry.gap'")
    else:
        raise ObservabilityError("event.status must be 'observed' or 'gap'")

    return Event(
        observed_at_ms=_integer(raw["observed_at_ms"], "event.observed_at_ms", 0,
                                MAX_SEQUENCE),
        process_id=_text(raw["process_id"], "event.process_id", 64, _ID),
        match_id=_text(raw["match_id"], "event.match_id", 64, _ID),
        event_type=event_type,
        correlation_id=_text(raw["correlation_id"], "event.correlation_id", 64, _ID),
        sequence=_integer(raw["sequence"], "event.sequence", 0, MAX_SEQUENCE),
        status=status, labels=tuple(labels), metric=metric, gap=gap,
    )


@dataclass(frozen=True)
class RetentionPolicy:
    max_age_ms: int
    max_events: int
    max_disk_bytes: int

    def __post_init__(self) -> None:
        _integer(self.max_age_ms, "retention.max_age_ms", 1, MAX_SEQUENCE)
        _integer(self.max_events, "retention.max_events", 1, 10_000_000)
        _integer(self.max_disk_bytes, "retention.max_disk_bytes", 64 * 1024,
                 1024 * 1024 * 1024 * 1024)


@dataclass(frozen=True)
class IngestResult:
    accepted: int
    duplicates: int
    purged: int
    stored: int
    within_disk_budget: bool

    def to_dict(self) -> dict[str, Any]:
        return {
            "accepted": self.accepted, "duplicates": self.duplicates,
            "purged": self.purged, "stored": self.stored,
            "within_disk_budget": self.within_disk_budget,
        }


def _store_root(value: Path | str) -> Path:
    text = os.fspath(value)
    if not isinstance(text, str) or not text or "\x00" in text:
        raise ObservabilityError("store root must be a non-empty path")
    if len(text) > MAX_PATH_CHARS:
        raise ObservabilityError(f"store root exceeds {MAX_PATH_CHARS} characters")
    candidate = Path(text)
    if candidate.exists() and candidate.is_symlink():
        raise ObservabilityError("store root may not be a symlink")
    parent = candidate.parent.resolve()
    if not parent.is_dir():
        raise ObservabilityError(f"store parent does not exist: {candidate.parent}")
    if not candidate.exists():
        candidate.mkdir(mode=0o700)
    if not candidate.is_dir():
        raise ObservabilityError("store root is not a directory")
    return candidate.resolve()


class ObservabilityStore:
    def __init__(self, root: Path | str, *, retention: RetentionPolicy,
                 clock: Callable[[], int] | None = None,
                 max_future_ms: int = MAX_FUTURE_MS) -> None:
        if not isinstance(retention, RetentionPolicy):
            raise ObservabilityError("retention must be a RetentionPolicy")
        self.root = _store_root(root)
        self.path = self.root / "observability.sqlite3"
        if self.path.exists() and self.path.is_symlink():
            raise ObservabilityError("observability database may not be a symlink")
        self.retention = retention
        self.clock = clock or (lambda: int(time.time() * 1000))
        self.max_future_ms = _integer(max_future_ms, "max_future_ms", 0, 24 * 60 * 60 * 1000)
        self._initialize()

    def _now(self) -> int:
        return _integer(self.clock(), "clock result", 0, MAX_SEQUENCE)

    def _connect(self) -> sqlite3.Connection:
        connection = sqlite3.connect(str(self.path), timeout=5.0)
        connection.execute("PRAGMA journal_mode=DELETE")
        connection.execute("PRAGMA synchronous=FULL")
        connection.execute("PRAGMA foreign_keys=ON")
        return connection

    @contextmanager
    def _connection(self):
        """Commit/rollback like sqlite's context manager, and also close the handle."""
        connection = self._connect()
        try:
            with connection:
                yield connection
        finally:
            connection.close()

    def _initialize(self) -> None:
        with self._connection() as connection:
            connection.executescript("""
                CREATE TABLE IF NOT EXISTS events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    observed_at_ms INTEGER NOT NULL,
                    process_id TEXT NOT NULL,
                    match_id TEXT NOT NULL,
                    event_type TEXT NOT NULL,
                    correlation_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL,
                    status TEXT NOT NULL,
                    metric_name TEXT,
                    metric_unit TEXT,
                    metric_coordinate REAL,
                    metric_coordinate_unit TEXT,
                    metric_kind TEXT,
                    metric_value REAL,
                    canonical TEXT NOT NULL,
                    UNIQUE(process_id, sequence)
                );
                CREATE INDEX IF NOT EXISTS by_correlation
                    ON events(match_id, correlation_id, observed_at_ms, process_id, sequence);
                CREATE INDEX IF NOT EXISTS by_metric
                    ON events(match_id, metric_name, observed_at_ms);
                CREATE INDEX IF NOT EXISTS by_age ON events(observed_at_ms, id);
            """)

    @staticmethod
    def decode_ndjson(data: bytes | str) -> list[Event]:
        if isinstance(data, str):
            encoded = data.encode("utf-8")
        elif isinstance(data, bytes):
            encoded = data
        else:
            raise ObservabilityError("ingest body must be bytes or text")
        if len(encoded) > MAX_BATCH_BYTES:
            raise ObservabilityError(f"ingest body exceeds {MAX_BATCH_BYTES} bytes")
        try:
            text = encoded.decode("utf-8")
        except UnicodeDecodeError as exc:
            raise ObservabilityError(f"ingest body is not UTF-8: {exc}") from exc
        lines = text.splitlines()
        if not lines:
            raise ObservabilityError("ingest body contains no events")
        if len(lines) > MAX_BATCH_EVENTS:
            raise ObservabilityError(f"ingest batch exceeds {MAX_BATCH_EVENTS} events")
        events: list[Event] = []
        for number, line in enumerate(lines, start=1):
            if not line:
                raise ObservabilityError(f"NDJSON line {number} is blank")
            if len(line.encode("utf-8")) > MAX_LINE_BYTES:
                raise ObservabilityError(f"NDJSON line {number} exceeds {MAX_LINE_BYTES} bytes")
            try:
                raw = json.loads(line, object_pairs_hook=_object_pairs)
            except ObservabilityError:
                raise
            except json.JSONDecodeError as exc:
                raise ObservabilityError(f"NDJSON line {number} is invalid JSON: {exc}") from exc
            try:
                events.append(parse_event(raw))
            except ObservabilityError as exc:
                raise ObservabilityError(f"NDJSON line {number}: {exc}") from exc
        return events

    def ingest_ndjson(self, data: bytes | str) -> IngestResult:
        events = self.decode_ndjson(data)
        now = self._now()
        for event in events:
            if event.observed_at_ms > now + self.max_future_ms:
                raise ObservabilityError(
                    f"event {event.process_id}/{event.sequence} is more than "
                    f"{self.max_future_ms} ms in the future")
        accepted = 0
        duplicates = 0
        with self._connection() as connection:
            try:
                connection.execute("BEGIN IMMEDIATE")
                for event in events:
                    metric = event.metric
                    try:
                        connection.execute(
                            """INSERT INTO events(
                                observed_at_ms, process_id, match_id, event_type,
                                correlation_id, sequence, status, metric_name, metric_unit,
                                metric_coordinate, metric_coordinate_unit, metric_kind,
                                metric_value, canonical)
                               VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)""",
                            (event.observed_at_ms, event.process_id, event.match_id,
                             event.event_type, event.correlation_id, event.sequence,
                             event.status, metric.name if metric else None,
                             metric.unit if metric else None,
                             metric.coordinate if metric else None,
                             metric.coordinate_unit if metric else None,
                             metric.kind if metric else None,
                             metric.value if metric else None, event.canonical))
                        accepted += 1
                    except sqlite3.IntegrityError:
                        row = connection.execute(
                            "SELECT canonical FROM events WHERE process_id=? AND sequence=?",
                            (event.process_id, event.sequence)).fetchone()
                        if row is None or row[0] != event.canonical:
                            raise ObservabilityError(
                                f"sequence collision for {event.process_id}/{event.sequence}")
                        duplicates += 1
                purged = self._purge_rows(connection, now)
                connection.commit()
            except BaseException:
                connection.rollback()
                raise
        # VACUUM cannot run inside the transaction.  It makes the byte cap meaningful.
        with self._connection() as connection:
            connection.execute("VACUUM")
            purged += self._purge_to_disk_cap(connection)
            stored = int(connection.execute("SELECT COUNT(*) FROM events").fetchone()[0])
        return IngestResult(accepted, duplicates, purged, stored,
                            self.path.stat().st_size <= self.retention.max_disk_bytes)

    def _purge_rows(self, connection: sqlite3.Connection, now: int) -> int:
        before = connection.total_changes
        cutoff = max(0, now - self.retention.max_age_ms)
        connection.execute("DELETE FROM events WHERE observed_at_ms < ?", (cutoff,))
        count = int(connection.execute("SELECT COUNT(*) FROM events").fetchone()[0])
        excess = count - self.retention.max_events
        if excess > 0:
            connection.execute(
                "DELETE FROM events WHERE id IN "
                "(SELECT id FROM events ORDER BY observed_at_ms, id LIMIT ?)", (excess,))
        return connection.total_changes - before

    def _purge_to_disk_cap(self, connection: sqlite3.Connection) -> int:
        purged = 0
        while self.path.stat().st_size > self.retention.max_disk_bytes:
            count = int(connection.execute("SELECT COUNT(*) FROM events").fetchone()[0])
            if count == 0:
                break
            amount = max(1, count // 4)
            connection.execute(
                "DELETE FROM events WHERE id IN "
                "(SELECT id FROM events ORDER BY observed_at_ms, id LIMIT ?)", (amount,))
            connection.commit()
            purged += amount
            connection.execute("VACUUM")
        return purged

    def enforce_retention(self) -> dict[str, Any]:
        now = self._now()
        with self._connection() as connection:
            purged = self._purge_rows(connection, now)
        with self._connection() as connection:
            connection.execute("VACUUM")
            purged += self._purge_to_disk_cap(connection)
            stored = int(connection.execute("SELECT COUNT(*) FROM events").fetchone()[0])
        return {
            "purged": purged, "stored": stored,
            "disk_bytes": self.path.stat().st_size,
            "within_disk_budget": self.path.stat().st_size <= self.retention.max_disk_bytes,
            "as_of_ms": now,
        }

    def correlate(self, match_id: str, correlation_id: str, *, limit: int = 1000) -> list[dict]:
        match = _text(match_id, "match_id", 64, _ID)
        correlation = _text(correlation_id, "correlation_id", 64, _ID)
        maximum = _integer(limit, "limit", 1, 1000)
        with self._connection() as connection:
            rows = connection.execute(
                """SELECT canonical FROM events
                   WHERE match_id=? AND correlation_id=?
                   ORDER BY observed_at_ms, process_id, sequence LIMIT ?""",
                (match, correlation, maximum)).fetchall()
        return [json.loads(row[0]) for row in rows]

    def rollup_metric(self, match_id: str, metric_name: str,
                      envelope: Envelope | None, *, fraction: float = 0.95) -> dict[str, Any]:
        match = _text(match_id, "match_id", 64, _ID)
        name = _text(metric_name, "metric_name", 64, _NAME)
        if envelope is None:
            return {"status": "not-measured", "metric": name,
                    "reason": "no evidence envelope was supplied"}
        if not isinstance(envelope, Envelope):
            raise ObservabilityError("envelope must be the validated evidence Envelope")
        with self._connection() as connection:
            metric_rows = connection.execute(
                """SELECT metric_value, metric_unit, metric_coordinate,
                          metric_coordinate_unit, metric_kind
                   FROM events WHERE match_id=? AND metric_name=?
                   ORDER BY metric_coordinate, process_id, sequence""",
                (match, name)).fetchall()
            gap_rows = connection.execute(
                "SELECT canonical FROM events WHERE match_id=? AND status='gap' "
                "ORDER BY observed_at_ms, process_id, sequence", (match,)).fetchall()

        gaps = [parse_event(json.loads(row[0])).gap for row in gap_rows]
        assert all(gap is not None for gap in gaps)
        relevant_gaps: list[TelemetryGap] = []
        ambiguous_gaps: list[TelemetryGap] = []
        for optional_gap in gaps:
            assert optional_gap is not None
            if optional_gap.coordinate_unit != envelope.window.unit:
                ambiguous_gaps.append(optional_gap)
            elif optional_gap.intersects(envelope.window.start, envelope.window.end):
                relevant_gaps.append(optional_gap)
        if relevant_gaps or ambiguous_gaps:
            return {
                "status": "unable", "metric": name,
                "reason": ("labelled telemetry gap intersects the envelope"
                           if relevant_gaps else
                           "gap coordinate unit cannot be reconciled with the envelope"),
                "gaps": [gap.to_dict() for gap in relevant_gaps + ambiguous_gaps],
                "envelope_id": envelope.identity,
            }
        if not metric_rows:
            return {"status": "unable", "metric": name,
                    "reason": "no metric samples were ingested in this match",
                    "envelope_id": envelope.identity}
        units = {row[1] for row in metric_rows}
        coordinate_units = {row[3] for row in metric_rows}
        kinds = {row[4] for row in metric_rows}
        if len(units) != 1:
            return {"status": "unable", "metric": name,
                    "reason": "metric samples use multiple units",
                    "envelope_id": envelope.identity}
        if coordinate_units != {envelope.window.unit}:
            return {"status": "unable", "metric": name,
                    "reason": "metric coordinate unit does not match the envelope",
                    "envelope_id": envelope.identity}
        if len(kinds) != 1:
            return {"status": "unable", "metric": name,
                    "reason": "metric samples use multiple metric kinds",
                    "envelope_id": envelope.identity}
        samples = [(float(row[2]), float(row[0])) for row in metric_rows]
        try:
            selection = envelope.select(samples)
            reduction = envelope.reduce(selection, name, next(iter(units)), fraction,
                                        metric_kind=next(iter(kinds)))
        except EvidenceError as exc:
            return {"status": "unable", "metric": name, "reason": str(exc),
                    "envelope_id": envelope.identity}
        # Gaps proven outside this envelope do not contaminate the number, but they
        # remain visible in the result.  Silence would make a sheddable stream appear
        # continuous to a caller that only retained the roll-up.
        return {"status": "measured", "reduction": reduction.to_dict(),
                "gaps": [gap.to_dict() for gap in gaps]}


def event_to_ndjson(events: Iterable[Event]) -> str:
    return "".join(event.canonical + "\n" for event in events)
