#!/usr/bin/env python3
"""The one definition of a measurement envelope.

Every number this project quotes in a gate — a percentile, a rate, a count — is
meaningless without four declarations that today live inline in one 583-line analyzer
written for one experiment:

    window      which span of the run the samples came from
    warm-up     what was discarded before the window opened
    outliers    which samples were removed, and under what preregistered rule
    hardware    the machine identity the number is only valid for

`MULTIPLAYER_PLAN.md` states the requirement directly: "Reference hardware names CPU,
GPU, memory, OS, driver, power mode, build type, scene, quality settings. Percentiles
declare window, warm-up, sampling method, allowed outliers."

This module makes those declarations *structural* rather than documentary. A percentile
cannot be produced from a bare list: `Envelope.reduce` accepts a `Selection`, and a
`Selection` is either the output of `Envelope.select` (which applied the window and the
warm-up and counted what it dropped) or an explicitly justified `Selection.preselected`
(which records, in the number's own provenance, that selection happened elsewhere and
why). There is no third path, so "we forgot the warm-up" is not a silent failure mode.

Everything fails closed. Fewer samples than declared, a non-finite sample, an unknown
percentile method, an undeclared hardware field: `EvidenceError`, never a warning and
never a best-effort number.

Portable Python 3 — standard library only, no third-party packages, no Unity.
"""

from __future__ import annotations

import hashlib
import json
import math
import re
from dataclasses import dataclass, field
from typing import Any, Iterable, Mapping, Sequence


# --------------------------------------------------------------------- vocabulary
#
# These sets are deliberately tiny. Adding a member is a change to what this project
# means by "measured", so it belongs in docs/EVIDENCE_ENVELOPE.md and in review — not
# in a caller passing a new string.

PERCENTILE_NEAREST_RANK = "nearest-rank"
PERCENTILE_METHODS = frozenset({PERCENTILE_NEAREST_RANK})

OUTLIER_NONE = "none"
OUTLIER_RULES = frozenset({OUTLIER_NONE})

WINDOW_UNITS = frozenset({"scenario_seconds", "wall_seconds", "ticks"})
WARM_UP_UNITS = frozenset({"scenario_seconds", "wall_seconds", "ticks", "samples"})

SELECTION_APPLIED = "applied"
SELECTION_PRESELECTED = "preselected"

_SHA256 = re.compile(r"\A[0-9a-f]{64}\Z")


class EvidenceError(RuntimeError):
    """A number was requested that this library cannot honestly produce."""


def _text(value: Any, label: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise EvidenceError(f"{label} must be a non-empty string")
    return value.strip()


def _finite(value: Any, label: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise EvidenceError(f"{label} must be a number")
    result = float(value)
    if not math.isfinite(result):
        raise EvidenceError(f"{label} must be finite")
    return result


def _sha256_field(value: Any, label: str) -> str:
    text = _text(value, label)
    if not _SHA256.match(text):
        raise EvidenceError(f"{label} must be a lowercase 64-hex SHA-256, got {text!r}")
    return text


def _identity(parts: Sequence[str]) -> str:
    """A short stable identity for a declaration, so numbers can cite it by value."""
    canonical = "|".join(parts)
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()[:16]


#: The sibling modules validate the same way this one does, so the failure text a
#: caller sees does not depend on which file happened to check the field.
require_text = _text
require_finite = _finite
require_sha256 = _sha256_field


# ------------------------------------------------------------- reference hardware

#: The nine names MULTIPLAYER_PLAN.md's measurement-hygiene paragraph requires, plus the
#: host identity E5 requires so a report can refuse to state a client-render percentile
#: from a co-tenanted run.
HARDWARE_FIELDS = (
    "cpu", "gpu", "memory", "os", "driver",
    "power_mode", "build_type", "scene", "quality_settings", "host_id",
)


@dataclass(frozen=True)
class ReferenceHardware:
    """The machine a number is valid for. Every field is required; none defaults.

    `co_tenanted` is *declared*, never inferred. E5 runs 64 clients somewhere, and
    client CPU contention on one host is a confound for the client-render gate but not
    for the server-CPU or bandwidth gates. A report that cannot see the topology cannot
    make that distinction, so the topology says it here and the report obeys.
    """

    cpu: str
    gpu: str
    memory: str
    os: str
    driver: str
    power_mode: str
    build_type: str
    scene: str
    quality_settings: str
    host_id: str
    co_tenanted: bool

    def __post_init__(self) -> None:
        for name in HARDWARE_FIELDS:
            object.__setattr__(self, name, _text(getattr(self, name), f"hardware.{name}"))
        if not isinstance(self.co_tenanted, bool):
            raise EvidenceError("hardware.co_tenanted must be a bool, declared not inferred")

    @property
    def identity(self) -> str:
        return _identity([f"{name}={getattr(self, name)}" for name in HARDWARE_FIELDS]
                         + [f"co_tenanted={self.co_tenanted}"])

    def permits(self, metric_kind: str) -> tuple[bool, str]:
        """Whether this hardware record may back a metric of `metric_kind`.

        The only rule today is E5's: a co-tenanted host cannot support a client-render
        percentile, because the contention is in the measurement. Server-side and
        bandwidth metrics are unaffected and are permitted.
        """
        kind = _text(metric_kind, "metric_kind")
        if kind == "client_render" and self.co_tenanted:
            return False, ("client-render percentiles are not stateable from a co-tenanted "
                           f"host (host_id={self.host_id})")
        return True, ""

    def to_dict(self) -> dict[str, Any]:
        record = {name: getattr(self, name) for name in HARDWARE_FIELDS}
        record["co_tenanted"] = self.co_tenanted
        record["identity"] = self.identity
        return record

    @staticmethod
    def from_dict(raw: Mapping[str, Any]) -> "ReferenceHardware":
        if not isinstance(raw, Mapping):
            raise EvidenceError("reference hardware must be an object")
        missing = [name for name in HARDWARE_FIELDS if name not in raw]
        if missing:
            raise EvidenceError(f"reference hardware is missing: {', '.join(sorted(missing))}")
        if "co_tenanted" not in raw:
            raise EvidenceError("reference hardware is missing: co_tenanted")
        return ReferenceHardware(
            **{name: raw[name] for name in HARDWARE_FIELDS},
            co_tenanted=raw["co_tenanted"],
        )


# ------------------------------------------------------ window, warm-up, outliers

@dataclass(frozen=True)
class Window:
    """The half-open span [start, end) a sample must fall in to be counted."""

    unit: str
    start: float
    end: float

    def __post_init__(self) -> None:
        object.__setattr__(self, "unit", _text(self.unit, "window.unit"))
        if self.unit not in WINDOW_UNITS:
            raise EvidenceError(
                f"window.unit {self.unit!r} is not one of {sorted(WINDOW_UNITS)}")
        object.__setattr__(self, "start", _finite(self.start, "window.start"))
        object.__setattr__(self, "end", _finite(self.end, "window.end"))
        if self.end <= self.start:
            raise EvidenceError("window.end must be greater than window.start")

    def contains(self, coordinate: float) -> bool:
        return self.start <= coordinate < self.end

    def to_dict(self) -> dict[str, Any]:
        return {"unit": self.unit, "start": self.start, "end": self.end}


@dataclass(frozen=True)
class WarmUp:
    """What is discarded before the window opens.

    B1 declared "a 5-second connected warm-up"; that is `WarmUp("wall_seconds", 5.0)`.
    Zero is a legal declaration and an explicit one — it is not the same as silence.
    """

    unit: str
    amount: float

    def __post_init__(self) -> None:
        object.__setattr__(self, "unit", _text(self.unit, "warm_up.unit"))
        if self.unit not in WARM_UP_UNITS:
            raise EvidenceError(
                f"warm_up.unit {self.unit!r} is not one of {sorted(WARM_UP_UNITS)}")
        object.__setattr__(self, "amount", _finite(self.amount, "warm_up.amount"))
        if self.amount < 0:
            raise EvidenceError("warm_up.amount must not be negative")
        if self.unit == "samples" and self.amount != int(self.amount):
            raise EvidenceError("warm_up.amount in samples must be a whole number")

    def to_dict(self) -> dict[str, Any]:
        return {"unit": self.unit, "amount": self.amount}


@dataclass(frozen=True)
class OutlierPolicy:
    """Which samples may be removed, and on whose authority.

    B1 preregistered "no outlier is removed". That is a *policy*, recorded as one, so a
    later run that removes outliers has to say so in the same place and cannot present
    the two as the same kind of number.
    """

    rule: str
    note: str = ""

    def __post_init__(self) -> None:
        object.__setattr__(self, "rule", _text(self.rule, "outliers.rule"))
        if self.rule not in OUTLIER_RULES:
            raise EvidenceError(
                f"outliers.rule {self.rule!r} is not one of {sorted(OUTLIER_RULES)}; "
                "a new rule is a preregistration change, not a caller's choice")
        if not isinstance(self.note, str):
            raise EvidenceError("outliers.note must be a string")

    def apply(self, values: Sequence[float]) -> tuple[list[float], int]:
        if self.rule == OUTLIER_NONE:
            return list(values), 0
        raise EvidenceError(f"no implementation for outlier rule {self.rule!r}")

    def to_dict(self) -> dict[str, Any]:
        return {"rule": self.rule, "note": self.note}


# ------------------------------------------------------------------- the envelope

@dataclass(frozen=True)
class Selection:
    """Samples that have passed an envelope's window, warm-up and outlier rules.

    This type exists so that a reported percentile cannot be computed from a list whose
    provenance nobody checked. Construct it with `Envelope.select`, or — when selection
    genuinely happened upstream — with `Selection.preselected`, which forces the caller
    to write down where and why in a field that travels with every number derived from
    it.
    """

    values: tuple[float, ...]
    mode: str
    total: int
    dropped_warm_up: int
    dropped_out_of_window: int
    dropped_outlier: int
    justification: str

    @property
    def kept(self) -> int:
        return len(self.values)

    @staticmethod
    def preselected(values: Iterable[float], justification: str) -> "Selection":
        reason = _text(justification, "justification")
        materialized = [_finite(v, "sample") for v in values]
        return Selection(
            values=tuple(materialized), mode=SELECTION_PRESELECTED,
            total=len(materialized), dropped_warm_up=0, dropped_out_of_window=0,
            dropped_outlier=0, justification=reason,
        )

    def to_dict(self) -> dict[str, Any]:
        return {
            "mode": self.mode, "total": self.total, "kept": self.kept,
            "dropped_warm_up": self.dropped_warm_up,
            "dropped_out_of_window": self.dropped_out_of_window,
            "dropped_outlier": self.dropped_outlier,
            "justification": self.justification,
        }


@dataclass(frozen=True)
class Reduction:
    """A number and everything needed to know what it means.

    Serialize this, never the bare float. A p95 that has lost its envelope identity,
    its sample count and its selection mode is a number that cannot be reproduced or
    contradicted, which is the state §C13 exists to prevent.
    """

    metric: str
    statistic: str
    fraction: float | None
    value: float
    unit: str
    samples: int
    method: str
    envelope_id: str
    source: str
    selection: Selection

    def to_dict(self) -> dict[str, Any]:
        return {
            "metric": self.metric, "statistic": self.statistic,
            "fraction": self.fraction, "value": self.value, "unit": self.unit,
            "samples": self.samples, "method": self.method,
            "envelope_id": self.envelope_id, "source": self.source,
            "selection": self.selection.to_dict(),
        }


@dataclass(frozen=True)
class Envelope:
    """A declared measurement envelope. Numbers come out of this or out of nowhere."""

    method: str
    window: Window
    warm_up: WarmUp
    outliers: OutlierPolicy
    hardware: ReferenceHardware
    min_samples: int
    source: str
    preregistration_sha256: str
    note: str = ""

    def __post_init__(self) -> None:
        object.__setattr__(self, "method", _text(self.method, "method"))
        if self.method not in PERCENTILE_METHODS:
            raise EvidenceError(
                f"percentile method {self.method!r} is not one of {sorted(PERCENTILE_METHODS)}")
        for name, kind in (("window", Window), ("warm_up", WarmUp),
                           ("outliers", OutlierPolicy), ("hardware", ReferenceHardware)):
            if not isinstance(getattr(self, name), kind):
                raise EvidenceError(f"envelope.{name} must be a {kind.__name__}")
        if isinstance(self.min_samples, bool) or not isinstance(self.min_samples, int):
            raise EvidenceError("envelope.min_samples must be an int")
        if self.min_samples < 1:
            raise EvidenceError("envelope.min_samples must be at least 1; "
                                "a percentile over zero samples is not a measurement")
        object.__setattr__(self, "source", _text(self.source, "envelope.source"))
        object.__setattr__(self, "preregistration_sha256",
                           _sha256_field(self.preregistration_sha256,
                                         "envelope.preregistration_sha256"))
        if not isinstance(self.note, str):
            raise EvidenceError("envelope.note must be a string")

    @property
    def identity(self) -> str:
        return _identity([
            f"method={self.method}",
            f"window={self.window.unit}:{self.window.start}:{self.window.end}",
            f"warm_up={self.warm_up.unit}:{self.warm_up.amount}",
            f"outliers={self.outliers.rule}",
            f"hardware={self.hardware.identity}",
            f"min_samples={self.min_samples}",
            f"prereg={self.preregistration_sha256}",
        ])

    # -- selection ---------------------------------------------------------------

    def select(self, samples: Iterable[tuple[float, float]]) -> Selection:
        """Apply warm-up, then the window, then the outlier rule, counting every drop.

        `samples` are `(coordinate, value)` pairs. The coordinate is in `window.unit`
        when the warm-up shares that unit, and is a sample ordinal when the warm-up is
        declared in samples. Mixed units are rejected rather than coerced: a warm-up in
        seconds against a window in ticks is a declaration nobody has reconciled.
        """
        pairs = [(_finite(c, "sample.coordinate"), _finite(v, "sample.value"))
                 for c, v in samples]
        total = len(pairs)

        dropped_warm_up = 0
        if self.warm_up.amount > 0:
            if self.warm_up.unit == "samples":
                keep = int(self.warm_up.amount)
                dropped_warm_up = min(keep, total)
                pairs = pairs[keep:]
            elif self.warm_up.unit == self.window.unit:
                threshold = self.window.start + self.warm_up.amount
                kept_pairs = [p for p in pairs if p[0] >= threshold]
                dropped_warm_up = len(pairs) - len(kept_pairs)
                pairs = kept_pairs
            else:
                raise EvidenceError(
                    f"warm_up.unit {self.warm_up.unit!r} cannot be applied to a window "
                    f"measured in {self.window.unit!r}; declare both in the same unit")

        in_window = [p for p in pairs if self.window.contains(p[0])]
        dropped_out_of_window = len(pairs) - len(in_window)

        values, dropped_outlier = self.outliers.apply([p[1] for p in in_window])
        return Selection(
            values=tuple(values), mode=SELECTION_APPLIED, total=total,
            dropped_warm_up=dropped_warm_up,
            dropped_out_of_window=dropped_out_of_window,
            dropped_outlier=dropped_outlier,
            justification=f"selected by envelope {self.identity}",
        )

    # -- reduction ---------------------------------------------------------------

    def reduce(self, selection: Selection, metric: str, unit: str,
               fraction: float, *, metric_kind: str = "generic") -> Reduction:
        """The percentile of a `Selection`, or `EvidenceError`. Never a bare float."""
        if not isinstance(selection, Selection):
            raise EvidenceError(
                "reduce() requires a Selection; pass Envelope.select(...) or an "
                "explicitly justified Selection.preselected(...) so the number carries "
                "its own window and warm-up provenance")
        permitted, why = self.hardware.permits(metric_kind)
        if not permitted:
            raise EvidenceError(f"{metric}: {why}")
        if selection.kept < self.min_samples:
            raise EvidenceError(
                f"{metric}: {selection.kept} samples in envelope, "
                f"{self.min_samples} declared as the minimum")
        value = percentile(selection.values, fraction, self.method)
        assert value is not None  # min_samples >= 1 guarantees a non-empty selection
        return Reduction(
            metric=_text(metric, "metric"), statistic=f"p{_percentile_label(fraction)}",
            fraction=float(fraction), value=value, unit=_text(unit, "unit"),
            samples=selection.kept, method=self.method, envelope_id=self.identity,
            source=self.source, selection=selection,
        )

    def to_dict(self) -> dict[str, Any]:
        return {
            "identity": self.identity, "method": self.method,
            "window": self.window.to_dict(), "warm_up": self.warm_up.to_dict(),
            "outliers": self.outliers.to_dict(), "hardware": self.hardware.to_dict(),
            "min_samples": self.min_samples, "source": self.source,
            "preregistration_sha256": self.preregistration_sha256, "note": self.note,
        }

    @staticmethod
    def from_dict(raw: Mapping[str, Any]) -> "Envelope":
        if not isinstance(raw, Mapping):
            raise EvidenceError("envelope must be an object")
        required = ("method", "window", "warm_up", "outliers", "hardware",
                    "min_samples", "source", "preregistration_sha256")
        missing = [name for name in required if name not in raw]
        if missing:
            raise EvidenceError(f"envelope is missing: {', '.join(sorted(missing))}")
        window = raw["window"]
        warm_up = raw["warm_up"]
        outliers = raw["outliers"]
        for name, value in (("window", window), ("warm_up", warm_up), ("outliers", outliers)):
            if not isinstance(value, Mapping):
                raise EvidenceError(f"envelope.{name} must be an object")
        for name, value, keys in (("window", window, ("unit", "start", "end")),
                                  ("warm_up", warm_up, ("unit", "amount")),
                                  ("outliers", outliers, ("rule",))):
            absent = [k for k in keys if k not in value]
            if absent:
                raise EvidenceError(f"envelope.{name} is missing: {', '.join(absent)}")
        return Envelope(
            method=raw["method"],
            window=Window(window["unit"], window["start"], window["end"]),
            warm_up=WarmUp(warm_up["unit"], warm_up["amount"]),
            outliers=OutlierPolicy(outliers["rule"], outliers.get("note", "")),
            hardware=ReferenceHardware.from_dict(raw["hardware"]),
            min_samples=raw["min_samples"], source=raw["source"],
            preregistration_sha256=raw["preregistration_sha256"],
            note=raw.get("note", ""),
        )


def _percentile_label(fraction: float) -> str:
    scaled = float(fraction) * 100.0
    return str(int(round(scaled))) if abs(scaled - round(scaled)) < 1e-9 else f"{scaled:g}"


# ----------------------------------------------------------- the arithmetic itself

def percentile(values: Iterable[float], fraction: float,
               method: str = PERCENTILE_NEAREST_RANK) -> float | None:
    """Nearest-rank percentile — the single arithmetic definition in this project.

    Deliberately identical to `Tools/analyze-b1.py::percentile`, including the empty
    case returning None and the index clamp. `test_envelope.py` differential-tests the
    two implementations over generated inputs, so a divergence is a test failure rather
    than a discrepancy discovered while comparing two reports.

    Callers that want a *reported* number use `Envelope.reduce`. This function is the
    kernel, exposed for that differential test and for callers reproducing a frozen
    result whose envelope predates this library.
    """
    if method not in PERCENTILE_METHODS:
        raise EvidenceError(f"percentile method {method!r} is not one of "
                            f"{sorted(PERCENTILE_METHODS)}")
    if isinstance(fraction, bool) or not isinstance(fraction, (int, float)):
        raise EvidenceError("percentile fraction must be a number")
    if not (0.0 < float(fraction) <= 1.0):
        raise EvidenceError(f"percentile fraction must be in (0, 1], got {fraction!r}")
    ordered = sorted(_finite(v, "sample") for v in values)
    if not ordered:
        return None
    index = max(0, min(len(ordered) - 1, math.ceil(float(fraction) * len(ordered)) - 1))
    return ordered[index]


def rounded(value: float | None, digits: int = 3) -> float | None:
    """The project's reporting precision, matching `Tools/analyze-b1.py::rounded`."""
    return None if value is None else round(float(value), digits)


# ------------------------------------------------------------------------- cells
#
# A scale-report cell. Kept here rather than in scale_report.py because the invariant
# it encodes — a stated value names its source, and an unstated one says "not measured"
# out loud — is an envelope invariant that every report shares.

CELL_MEASURED = "measured"
CELL_NOT_MEASURED = "not-measured"
CELL_UNABLE = "unable"
CELL_STATES = frozenset({CELL_MEASURED, CELL_NOT_MEASURED, CELL_UNABLE})


@dataclass(frozen=True)
class Cell:
    """One table cell: measured with a named source, or explicitly not measured.

    There is no arithmetic on this type and no constructor that takes other cells.
    E9's gate is "no cell is ever computed by arithmetic from another cell", and the
    cheapest way to hold that line is to give the code no way to do it.
    """

    metric: str
    state: str
    value: float | None = None
    unit: str = ""
    source: str = ""
    reduction: Reduction | None = None
    reason: str = ""
    #: How an absent value reads in a table. "not measured" is right for a metric and
    #: wrong for a budget allocation, which was never a measurement to begin with.
    absent_label: str = "not measured"
    extra: Mapping[str, Any] = field(default_factory=dict)

    def __post_init__(self) -> None:
        object.__setattr__(self, "metric", _text(self.metric, "cell.metric"))
        object.__setattr__(self, "state", _text(self.state, "cell.state"))
        if self.state not in CELL_STATES:
            raise EvidenceError(f"cell.state {self.state!r} is not one of {sorted(CELL_STATES)}")
        if self.state == CELL_MEASURED:
            if self.value is None:
                raise EvidenceError(f"{self.metric}: a measured cell needs a value")
            _finite(self.value, f"{self.metric}.value")
            _text(self.unit, f"{self.metric}.unit")
            _text(self.source, f"{self.metric}.source")
        else:
            if self.value is not None:
                raise EvidenceError(
                    f"{self.metric}: a {self.state} cell must not carry a value; "
                    "that is how a placeholder becomes a quoted number")
            _text(self.reason, f"{self.metric}.reason")

    @staticmethod
    def measured(metric: str, value: float, unit: str, source: str,
                 reduction: Reduction | None = None, **extra: Any) -> "Cell":
        numeric = _finite(value, f"{metric}.value")
        return Cell(metric=metric, state=CELL_MEASURED, value=numeric, unit=unit,
                    source=source, reduction=reduction, extra=dict(extra))

    @staticmethod
    def not_measured(metric: str, reason: str, unit: str = "",
                     absent_label: str = "not measured", **extra: Any) -> "Cell":
        return Cell(metric=metric, state=CELL_NOT_MEASURED, unit=unit, reason=reason,
                    absent_label=absent_label, extra=dict(extra))

    @staticmethod
    def unable(metric: str, reason: str, unit: str = "", **extra: Any) -> "Cell":
        return Cell(metric=metric, state=CELL_UNABLE, unit=unit, reason=reason,
                    extra=dict(extra))

    def render(self) -> str:
        """How the cell reads in a Markdown table. Never blank, never a bare dash."""
        if self.state == CELL_MEASURED:
            return f"{rounded(self.value)} {self.unit}".strip()
        return self.absent_label if self.state == CELL_NOT_MEASURED else "unable"

    def to_dict(self) -> dict[str, Any]:
        record: dict[str, Any] = {"metric": self.metric, "state": self.state,
                                  "unit": self.unit}
        if self.state == CELL_MEASURED:
            record["value"] = self.value
            record["source"] = self.source
            if self.reduction is not None:
                record["reduction"] = self.reduction.to_dict()
        else:
            record["reason"] = self.reason
        if self.extra:
            record["extra"] = dict(self.extra)
        return record


def dumps(payload: Any) -> str:
    """Canonical JSON, matching the analyzer's `indent=2, sort_keys=True` output."""
    return json.dumps(payload, indent=2, sort_keys=True) + "\n"
