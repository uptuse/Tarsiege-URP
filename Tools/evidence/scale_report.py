#!/usr/bin/env python3
"""The scale report: MULTIPLAYER_PLAN.md's budget table, filled from artifacts.

E9's gate, in full: "The report fills the `MULTIPLAYER_PLAN.md` budget table from
artifacts, with a named source for each cell and an explicit `not measured` for each
cell without one. **No cell is ever computed by arithmetic from another cell.**"

That last sentence is a constraint on the code, not on the discipline of whoever runs
it, so this module is built so the arithmetic is not available:

*   There is one function that produces cells (`_cell`) and it reads exactly one input
    key. It is never passed the other cells and has no access to them.
*   `envelope.Cell` refuses a value without a source and refuses a source without a
    value, so "not measured" cannot quietly become 0.
*   Compound plan rows — "Per-client downstream / upstream" is two numbers, "Packets/sec,
    MTU fragmentation rate, serialization CPU" is three — are modelled as separate
    metrics that share a row label. A report that averaged them, or filled one from the
    other, would satisfy the table's shape and destroy its meaning.
*   The ledger's unattributed residual is an input, never a subtraction. E2's rule is
    that the residual is "reported, never silently absorbed"; computing it as
    total-minus-attributed would report zero whenever the decoder was incomplete, which
    is the precise failure the rule names.

Input contract — `scale-inputs.json` beside the run manifest:

    {"schema": 1,
     "run": "scale-64-20260810-r1",
     "cells": {"server_frame_ms_p95": {"value": 7.2, "unit": "ms",
                                       "source": "runs/64-01/server.ndjson",
                                       "samples": 36000, "envelope_id": "a1b2…"}}}

An unknown key is an error, not an ignored extra: a scale driver that emits a metric
this table does not know about has either renamed one or invented one, and both need a
person. A missing key is `not measured` with a reason naming what would have supplied it.

CLI:  python3 Tools/evidence/scale_report.py RUN_DIR [--format markdown|json]
      exit 0 = every gate passed
      exit 1 = at least one gate failed, or the report is UNABLE to state one
      exit 2 = the run directory could not be read
"""

from __future__ import annotations

import json
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Mapping, Sequence

from envelope import Cell, CELL_MEASURED, EvidenceError, dumps, rounded
from manifest import ManifestError, RunManifest, load_manifest
from registry import (
    BANDWIDTH_BUDGET_TSV, BudgetLedger, RegistryError, load_bandwidth_budget,
)


INPUTS_SCHEMA = 1
REPORT_SCHEMA = 1


@dataclass(frozen=True)
class PlanMetric:
    """One number in MULTIPLAYER_PLAN.md's budget table.

    `row` is the plan's row label, verbatim, so the generated table can be compared to
    the document it claims to fill. `gate` is the plan's gate text, verbatim, for the
    same reason: a report that paraphrases its own pass condition is a report whose
    threshold can drift away from the plan without anyone noticing.
    """

    key: str
    row: str
    label: str
    unit: str
    gate: str
    op: str                # "<=" "<" ">=" ">" "==" or "" for report-only
    bound: float | None
    supplied_by: str       # the artifact or lane that must produce it
    metric_kind: str = "generic"

    def evaluate(self, cell: Cell) -> tuple[str, str]:
        """(verdict, detail). A cell without a number is UNABLE, never a pass.

        A metric with no threshold is not exempt. The §7.1 and §7.3 gates require
        per-client downstream and upstream, total server ingress/egress, packets/sec,
        fragmentation and serialization CPU to be *reported* — reporting them is the
        gate — so an unmeasured one is UNABLE rather than a quietly satisfied row.
        """
        if cell.state != CELL_MEASURED:
            return "unable", cell.reason
        if not self.op:
            return "report-only", ""
        value = float(cell.value)  # type: ignore[arg-type]
        bound = float(self.bound)  # type: ignore[arg-type]
        passed = {
            "<=": value <= bound, "<": value < bound, ">=": value >= bound,
            ">": value > bound, "==": value == bound,
        }[self.op]
        return ("pass" if passed else "fail",
                "" if passed else f"{rounded(value)} {self.unit} against {self.op} {bound}")


#: MULTIPLAYER_PLAN.md's "Budgets and gates" table, one entry per NUMBER rather than one
#: per row. Row labels and gate text are quoted from the document.
PLAN_METRICS: tuple[PlanMetric, ...] = (
    PlanMetric("per_client_downstream_bytes_per_s",
               "Per-client downstream / upstream", "downstream", "B/s",
               "measured, both reported", "", None, "E2 attribution over an E5 capture"),
    PlanMetric("per_client_upstream_bytes_per_s",
               "Per-client downstream / upstream", "upstream", "B/s",
               "measured, both reported", "", None, "E2 attribution over an E5 capture"),
    PlanMetric("server_ingress_bytes_per_s",
               "Total server ingress/egress", "ingress", "B/s",
               "measured — owner correction is one stream per client, so it scales",
               "", None, "E2 attribution over an E5 capture"),
    PlanMetric("server_egress_bytes_per_s",
               "Total server ingress/egress", "egress", "B/s",
               "measured — owner correction is one stream per client, so it scales",
               "", None, "E2 attribution over an E5 capture"),
    PlanMetric("packets_per_s",
               "Packets/sec, MTU fragmentation rate, serialization CPU", "packets/sec",
               "pkt/s", "measured", "", None, "E2 decode of an E5 capture"),
    PlanMetric("mtu_fragmentation_rate",
               "Packets/sec, MTU fragmentation rate, serialization CPU",
               "MTU fragmentation rate", "fraction", "measured", "", None,
               "E2 decode of an E5 capture"),
    PlanMetric("serialization_cpu_ms_p95",
               "Packets/sec, MTU fragmentation rate, serialization CPU",
               "serialization CPU p95", "ms", "measured", "", None,
               "bandwidth_sample trace events under E5 load"),
    PlanMetric("server_frame_ms_p95",
               "Server frame @ 64 (full frame, 16.67 ms tick)", "p95", "ms",
               "≤ 8 ms p95, ≤ 12 ms p99", "<=", 8.0, "server trace under E5 64-client load",
               metric_kind="server_cpu"),
    PlanMetric("server_frame_ms_p99",
               "Server frame @ 64 (full frame, 16.67 ms tick)", "p99", "ms",
               "≤ 8 ms p95, ≤ 12 ms p99", "<=", 12.0, "server trace under E5 64-client load",
               metric_kind="server_cpu"),
    PlanMetric("server_tick_overruns", "Server tick overrun", "count", "overruns",
               "zero tolerated; a metric, never absorbed (§C2)", "==", 0.0,
               "tick_overrun events in the server trace", metric_kind="server_cpu"),
    PlanMetric("client_prediction_net_ms_p95", "Client prediction + net", "p95", "ms",
               "≤ 3 ms p95", "<=", 3.0, "client trace under E5 load"),
    PlanMetric("client_render_ms_p95", "Client render, 63 remotes, 1080p High", "p95",
               "ms", "≤ 16.67 ms p95, named hardware", "<=", 16.67,
               "client trace on named, non-co-tenanted hardware",
               metric_kind="client_render"),
    PlanMetric("soft_corrections_per_s",
               "Soft corrections (blended, under hard threshold)", "rate", "/s",
               "< 2 / sec", "<", 2.0, "correction_applied events (Phase D)"),
    PlanMetric("hard_snaps_per_10_player_minutes", "Hard snaps", "rate",
               "/10 player-min", "< 1 per 10 player-minutes", "<", 1.0,
               "correction_applied events with correction_hard_snap (Phase D)"),
    PlanMetric("concurrent_projectiles_max", "Concurrent projectiles", "peak", "count",
               "≥ 200", ">=", 200.0, "entity census under E5 projectile load"),
)

METRICS_BY_KEY = {metric.key: metric for metric in PLAN_METRICS}

#: The residual is an input, never a subtraction. See the module docstring.
RESIDUAL_KEY = "unattributed_bytes_per_s"
LEDGER_INPUT_PREFIX = "ledger_measured_bytes_per_s:"


class ScaleReportError(EvidenceError):
    """The report could not be built. Never downgraded to a partial report."""


# ------------------------------------------------------------------------- inputs

def load_inputs(path: Path) -> dict[str, dict[str, Any]]:
    """Read `scale-inputs.json`. Unknown keys fail; absent keys are simply absent."""
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except OSError as exc:
        raise ScaleReportError(f"cannot read {path}: {exc}") from exc
    except json.JSONDecodeError as exc:
        raise ScaleReportError(f"invalid JSON in {path}: {exc}") from exc
    if not isinstance(raw, dict):
        raise ScaleReportError(f"expected a JSON object in {path}")
    if raw.get("schema") != INPUTS_SCHEMA:
        raise ScaleReportError(
            f"{path}: schema must be {INPUTS_SCHEMA}, got {raw.get('schema')!r}")
    unknown_top = sorted(set(raw) - {"schema", "cells"})
    if unknown_top:
        raise ScaleReportError(
            f"{path}: unknown top-level field(s): {', '.join(unknown_top)}")
    cells = raw.get("cells")
    if not isinstance(cells, dict):
        raise ScaleReportError(f"{path}: 'cells' must be an object")

    known = set(METRICS_BY_KEY) | {RESIDUAL_KEY}
    for key, value in cells.items():
        if not isinstance(key, str):
            raise ScaleReportError(f"{path}: cell keys must be strings")
        if key not in known and not key.startswith(LEDGER_INPUT_PREFIX):
            raise ScaleReportError(
                f"{path}: unknown metric {key!r}. A driver emitting a metric this table "
                "does not know has renamed one or invented one; both need a person, so "
                "this is an error rather than an ignored extra.")
        if not isinstance(value, dict):
            raise ScaleReportError(f"{path}: cell {key!r} must be an object")
        for field_name in ("value", "unit", "source"):
            if field_name not in value:
                raise ScaleReportError(f"{path}: cell {key!r} is missing {field_name!r}")
        unknown_fields = sorted(
            set(value) - {"value", "unit", "source", "samples", "envelope_id"})
        if unknown_fields:
            raise ScaleReportError(
                f"{path}: cell {key!r} has unknown field(s): "
                f"{', '.join(unknown_fields)}")
        if not isinstance(value["source"], str) or not value["source"].strip():
            raise ScaleReportError(
                f"{path}: cell {key!r} has no source. A number without a named artifact "
                "behind it is the derived number this report exists to refuse.")
    return {key: dict(value) for key, value in cells.items()}


def _cell(metric: PlanMetric, inputs: Mapping[str, Mapping[str, Any]],
          blocked: str) -> Cell:
    """Build exactly one cell from exactly one input key.

    This function never sees the other cells. That is the mechanical guarantee behind
    "no cell is ever computed by arithmetic from another cell".
    """
    if blocked:
        return Cell.unable(metric.key, blocked, unit=metric.unit)
    supplied = inputs.get(metric.key)
    if supplied is None:
        return Cell.not_measured(
            metric.key, f"no artifact supplied it; expected from {metric.supplied_by}",
            unit=metric.unit)
    if supplied["unit"] != metric.unit:
        return Cell.unable(
            metric.key,
            f"unit mismatch: input says {supplied['unit']!r}, the plan's gate is in "
            f"{metric.unit!r}",
            unit=metric.unit)
    provenance = {name: supplied[name] for name in ("samples", "envelope_id")
                  if supplied.get(name) is not None}
    try:
        return Cell.measured(metric.key, supplied["value"], metric.unit,
                             supplied["source"], **provenance)
    except EvidenceError as exc:
        return Cell.unable(metric.key, str(exc), unit=metric.unit)


# -------------------------------------------------------------------- the report

@dataclass(frozen=True)
class MetricLine:
    metric: PlanMetric
    cell: Cell
    verdict: str
    detail: str

    def to_dict(self) -> dict[str, Any]:
        return {"key": self.metric.key, "row": self.metric.row,
                "label": self.metric.label, "gate": self.metric.gate,
                "verdict": self.verdict, "detail": self.detail,
                "cell": self.cell.to_dict()}


@dataclass(frozen=True)
class LedgerLine:
    scope: str
    key: str
    name: str
    allocation: Cell
    measured: Cell
    verdict: str
    detail: str

    def to_dict(self) -> dict[str, Any]:
        return {"scope": self.scope, "key": self.key, "name": self.name,
                "allocation": self.allocation.to_dict(),
                "measured": self.measured.to_dict(),
                "verdict": self.verdict, "detail": self.detail}


@dataclass(frozen=True)
class ScaleReport:
    schema: int
    run: str
    manifest_grade: dict[str, Any]
    metrics: tuple[MetricLine, ...]
    ledger: tuple[LedgerLine, ...]
    residual: Cell
    sum_check: dict[str, Any]

    @property
    def counts(self) -> dict[str, int]:
        tally = {"pass": 0, "fail": 0, "unable": 0, "report-only": 0}
        for line in self.metrics:
            tally[line.verdict] = tally.get(line.verdict, 0) + 1
        return tally

    @property
    def passed(self) -> bool:
        """Fail-closed: a gate this report cannot state is not a gate that passed."""
        if any(line.verdict == "fail" for line in self.metrics):
            return False
        if any(line.verdict == "unable" for line in self.metrics):
            return False
        if any(line.verdict in ("fail", "unable") for line in self.ledger):
            return False
        if self.residual.state != CELL_MEASURED:
            return False
        return self.sum_check.get("verdict") == "pass"

    def to_dict(self) -> dict[str, Any]:
        return {"schema": self.schema, "run": self.run,
                "manifest_grade": self.manifest_grade,
                "overall_pass": self.passed, "counts": self.counts,
                "metrics": [line.to_dict() for line in self.metrics],
                "ledger": [line.to_dict() for line in self.ledger],
                "unattributed_residual": self.residual.to_dict(),
                "ledger_sum_check": self.sum_check}


def build(run: str, manifest: RunManifest | None, ledger: BudgetLedger,
          inputs: Mapping[str, Mapping[str, Any]],
          manifest_error: str = "") -> ScaleReport:
    """Assemble the report. Nothing here reads one cell to produce another."""
    if manifest is None:
        grade: dict[str, Any] = {"quotable": False, "envelope_declared": False,
                                 "schema": None,
                                 "deficiencies": [manifest_error or "no manifest"]}
        blocked = manifest_error or "no run manifest"
    else:
        graded = manifest.grade()
        grade = graded.to_dict()
        blocked = ("" if graded.quotable else
                   "manifest is not evidence-grade: " + "; ".join(graded.deficiencies))

    metrics: list[MetricLine] = []
    for metric in PLAN_METRICS:
        cell = _cell(metric, inputs, blocked)
        if cell.state == CELL_MEASURED and manifest is not None:
            permitted, why = manifest.envelope.hardware.permits(metric.metric_kind)
            if not permitted:
                cell = Cell.unable(metric.key, why, unit=metric.unit)
        verdict, detail = metric.evaluate(cell)
        metrics.append(MetricLine(metric, cell, verdict, detail))

    ledger_lines: list[LedgerLine] = []
    for row in ledger.rows:
        allocation = (Cell.measured(f"alloc:{row.scope}:{row.key}",
                                    row.allocation_bytes_per_s, "B/s", ledger.path)
                      if row.allocated else
                      Cell.not_measured(f"alloc:{row.scope}:{row.key}",
                                        "not allocated; set by the E preregistration",
                                        unit="B/s", absent_label="not allocated"))
        key = f"{LEDGER_INPUT_PREFIX}{row.scope}:{row.key}"
        supplied = inputs.get(key)
        if blocked:
            measured = Cell.unable(f"measured:{row.scope}:{row.key}", blocked, unit="B/s")
        elif supplied is not None and supplied.get("unit") != "B/s":
            measured = Cell.unable(
                f"measured:{row.scope}:{row.key}",
                f"unit mismatch: input says {supplied.get('unit')!r}, the ledger is "
                "declared in 'B/s'", unit="B/s")
        elif supplied is not None:
            try:
                measured = Cell.measured(f"measured:{row.scope}:{row.key}",
                                         supplied["value"], "B/s", supplied["source"])
            except EvidenceError as exc:
                measured = Cell.unable(f"measured:{row.scope}:{row.key}", str(exc),
                                       unit="B/s")
        elif row.measured:
            measured = Cell.measured(f"measured:{row.scope}:{row.key}",
                                     row.measured_bytes_per_s, "B/s", row.capture)
        else:
            measured = Cell.not_measured(
                f"measured:{row.scope}:{row.key}",
                f"no attribution yet; expected from the {row.capture} capture",
                unit="B/s")
        if allocation.state != CELL_MEASURED or measured.state != CELL_MEASURED:
            verdict, detail = "unable", (allocation.reason or measured.reason)
        elif float(measured.value) <= float(allocation.value):  # type: ignore[arg-type]
            verdict, detail = "pass", ""
        else:
            verdict = "fail"
            detail = (f"{rounded(measured.value)} B/s measured against a "
                      f"{rounded(allocation.value)} B/s allocation")
        ledger_lines.append(LedgerLine(row.scope, row.key, row.name, allocation,
                                       measured, verdict, detail))

    residual_input = inputs.get(RESIDUAL_KEY)
    if blocked:
        residual = Cell.unable(RESIDUAL_KEY, blocked, unit="B/s")
    elif residual_input is None:
        residual = Cell.not_measured(
            RESIDUAL_KEY,
            "no E2 attribution; the residual is reported from the decoder, never "
            "computed as total minus attributed — that subtraction reports zero "
            "whenever the decoder is incomplete",
            unit="B/s")
    elif residual_input.get("unit") != "B/s":
        residual = Cell.unable(
            RESIDUAL_KEY,
            f"unit mismatch: input says {residual_input.get('unit')!r}, the residual "
            "is declared in 'B/s'", unit="B/s")
    else:
        try:
            residual = Cell.measured(RESIDUAL_KEY, residual_input["value"], "B/s",
                                     residual_input["source"])
        except EvidenceError as exc:
            residual = Cell.unable(RESIDUAL_KEY, str(exc), unit="B/s")

    return ScaleReport(
        schema=REPORT_SCHEMA, run=run, manifest_grade=grade,
        metrics=tuple(metrics), ledger=tuple(ledger_lines), residual=residual,
        sum_check=ledger.sum_check("per_client_downstream").to_dict())


# ------------------------------------------------------------------------ render

_VERDICT_MARK = {"pass": "pass", "fail": "**fail**", "unable": "unable",
                 "report-only": "reported"}


def render_markdown(report: ScaleReport) -> str:
    lines: list[str] = []
    lines.append(f"# Scale report — {report.run}")
    lines.append("")
    grade = report.manifest_grade
    lines.append(f"**Evidence grade:** {'quotable' if grade['quotable'] else 'NOT quotable'}"
                 f" · envelope declared: {str(grade['envelope_declared']).lower()}")
    for deficiency in grade.get("deficiencies", []):
        lines.append(f"- {deficiency}")
    lines.append("")
    lines.append(f"**Overall:** {'PASS' if report.passed else 'FAIL'} — "
                 + ", ".join(f"{count} {name}" for name, count in sorted(report.counts.items())
                             if count))
    lines.append("")
    lines.append("## Budgets and gates")
    lines.append("")
    lines.append("| Metric | Gate | Value | Source | Verdict |")
    lines.append("|---|---|---:|---|---|")
    previous_row = None
    for line in report.metrics:
        row_label = line.metric.row if line.metric.row != previous_row else "↳"
        previous_row = line.metric.row
        source = (line.cell.source if line.cell.state == CELL_MEASURED
                  else f"*{line.cell.reason}*")
        lines.append(f"| {row_label} · {line.metric.label} | {line.metric.gate} | "
                     f"{line.cell.render()} | {source} | "
                     f"{_VERDICT_MARK.get(line.verdict, line.verdict)}"
                     f"{' — ' + line.detail if line.detail else ''} |")
    lines.append("")
    lines.append("## Per-type ledger (§C11)")
    lines.append("")
    lines.append("| Scope | Key | Name | Allocation | Measured | Verdict |")
    lines.append("|---|---|---|---:|---:|---|")
    for entry in report.ledger:
        lines.append(f"| {entry.scope} | {entry.key} | {entry.name} | "
                     f"{entry.allocation.render()} | {entry.measured.render()} | "
                     f"{_VERDICT_MARK.get(entry.verdict, entry.verdict)}"
                     f"{' — ' + entry.detail if entry.detail else ''} |")
    lines.append("")
    lines.append(f"**Unattributed residual:** {report.residual.render()}"
                 + (f" ({report.residual.source})" if report.residual.state == CELL_MEASURED
                    else f" — *{report.residual.reason}*"))
    summary = report.sum_check
    lines.append("")
    lines.append(f"**Allocation sum vs per-client total:** {summary['verdict'].upper()}"
                 + (f" — {summary['detail']}" if summary.get("detail") else ""))
    if summary.get("undeclared"):
        lines.append("")
        lines.append("Undeclared ledger rows: " + ", ".join(summary["undeclared"]))
    lines.append("")
    return "\n".join(lines)


# --------------------------------------------------------------------------- CLI

def build_from_directory(run_dir: Path, root: Path) -> ScaleReport:
    ledger = load_bandwidth_budget(root / BANDWIDTH_BUDGET_TSV)
    manifest: RunManifest | None = None
    manifest_error = ""
    try:
        manifest = load_manifest(run_dir / "manifest.json")
    except ManifestError as exc:
        manifest_error = str(exc)
    inputs_path = run_dir / "scale-inputs.json"
    inputs = load_inputs(inputs_path) if inputs_path.exists() else {}
    return build(run_dir.name, manifest, ledger, inputs, manifest_error)


def main(argv: Sequence[str]) -> int:
    args = list(argv)
    if not args:
        print("usage: scale_report.py RUN_DIR [--root DIR] [--format markdown|json]",
              file=sys.stderr)
        return 64
    run_dir = Path(args.pop(0))
    root = Path(".")
    fmt = "markdown"
    while args:
        flag = args.pop(0)
        if flag == "--root" and args:
            root = Path(args.pop(0))
        elif flag == "--format" and args:
            fmt = args.pop(0)
        else:
            print(f"unexpected argument: {flag}", file=sys.stderr)
            return 64
    if fmt not in ("markdown", "json"):
        print(f"unknown format: {fmt}", file=sys.stderr)
        return 64
    if not run_dir.is_dir():
        print(f"not a directory: {run_dir}", file=sys.stderr)
        return 2
    try:
        report = build_from_directory(run_dir, root)
    except (ScaleReportError, RegistryError) as exc:
        print(f"scale report failed: {exc}", file=sys.stderr)
        return 2
    print(dumps(report.to_dict()) if fmt == "json" else render_markdown(report), end="")
    return 0 if report.passed else 1


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
