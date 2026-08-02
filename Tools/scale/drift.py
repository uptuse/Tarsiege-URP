#!/usr/bin/env python3
"""Analyze preregistered multi-hour durability samples without inventing evidence.

Exit 0 means every declared drift rule passed (or that a labelled fixture exercised the
rules). Exit 1 means a threshold failed. Exit 2 means analysis was impossible. Fixture
reports always carry ``evidence_claim: false`` and ``gate_verdict: fixture-only``.
"""

from __future__ import annotations

import argparse
import json
import math
import statistics
import sys
from pathlib import Path
from typing import Any, Mapping

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
EVIDENCE_DIR = REPO_ROOT / "Tools" / "evidence"
if str(EVIDENCE_DIR) not in sys.path:
    sys.path.insert(0, str(EVIDENCE_DIR))

import envelope as evidence_envelope  # noqa: E402
import manifest as evidence_manifest  # noqa: E402

from contract import (  # noqa: E402
    ContractError, load_json, require_bool, require_int, require_mapping,
    require_descendant, require_number, require_sha256, resolve_declared_path,
    sha256_file,
)


SAMPLE_SCHEMA = 1
REPORT_SCHEMA = 1
PRODUCTION_WARM_UP_SECONDS = 600.0
PRODUCTION_MIN_DURATION_SECONDS = 14400.0
PRODUCTION_MIN_SAMPLES = 120
PRODUCTION_MAX_SAMPLE_GAP_SECONDS = 60.0
FIXTURE_MIN_SAMPLES = 6

RSS_SLOPE_LIMIT_BYTES_PER_MINUTE = 1024 * 1024
RSS_MEDIAN_GROWTH_LIMIT_PERCENT = 10.0
ALLOCATION_GROWTH_LIMIT_PERCENT = 10.0
TICK_P95_GROWTH_LIMIT_PERCENT = 10.0
TICK_P95_LIMIT_MS = 16.67
ID_HIGH_WATER_LIMIT_PERCENT = 80.0
DEDUP_HIGH_WATER_LIMIT_PERCENT = 80.0
DEDUP_LATE_GROWTH_LIMIT_PERCENT_CAPACITY = 1.0

FIELDS = (
    "t", "rss_bytes", "alloc_bytes_per_s", "tick_ms", "live_ids",
    "id_capacity", "dedup_keys", "dedup_capacity", "tick_counter",
    "sequence_counter", "tick_wrap_count", "sequence_wrap_count",
    "integrity_errors",
)


def read_samples(path: Path, *, fixture_mode: bool) -> list[dict[str, float | int]]:
    samples: list[dict[str, float | int]] = []
    previous_t = -math.inf
    previous_tick_wrap = 0
    previous_sequence_wrap = 0
    previous_tick_counter: int | None = None
    previous_sequence_counter: int | None = None
    try:
        stream = path.open("r", encoding="utf-8")
    except OSError as exc:
        raise ContractError(f"cannot read durability samples {path}: {exc}") from exc
    with stream:
        for line_number, line in enumerate(stream, 1):
            if not line.strip():
                raise ContractError(f"{path}:{line_number}: blank NDJSON line")
            try:
                raw = json.loads(line)
            except json.JSONDecodeError as exc:
                raise ContractError(f"{path}:{line_number}: invalid JSON: {exc}") from exc
            record = require_mapping(raw, f"{path}:{line_number}")
            if record.get("schema") != SAMPLE_SCHEMA:
                raise ContractError(f"{path}:{line_number}: schema must be integer 1")
            if require_bool(record.get("fixture"),
                            f"{path}:{line_number}.fixture") != fixture_mode:
                raise ContractError(f"{path}:{line_number}: fixture flag contradicts mode")
            missing = sorted(set(FIELDS) - set(record))
            if missing:
                raise ContractError(
                    f"{path}:{line_number}: missing fields: {', '.join(missing)}")
            t = require_number(record["t"], f"{path}:{line_number}.t")
            if t <= previous_t:
                raise ContractError(f"{path}:{line_number}: t must be strictly increasing")
            sample: dict[str, float | int] = {
                "t": t,
                "rss_bytes": require_int(record["rss_bytes"],
                                         f"{path}:{line_number}.rss_bytes"),
                "alloc_bytes_per_s": require_number(
                    record["alloc_bytes_per_s"],
                    f"{path}:{line_number}.alloc_bytes_per_s"),
                "tick_ms": require_number(record["tick_ms"],
                                           f"{path}:{line_number}.tick_ms"),
                "live_ids": require_int(record["live_ids"],
                                        f"{path}:{line_number}.live_ids"),
                "id_capacity": require_int(record["id_capacity"],
                                           f"{path}:{line_number}.id_capacity", 1),
                "dedup_keys": require_int(record["dedup_keys"],
                                          f"{path}:{line_number}.dedup_keys"),
                "dedup_capacity": require_int(record["dedup_capacity"],
                                              f"{path}:{line_number}.dedup_capacity", 1),
                "tick_counter": require_int(record["tick_counter"],
                                             f"{path}:{line_number}.tick_counter"),
                "sequence_counter": require_int(record["sequence_counter"],
                                                 f"{path}:{line_number}.sequence_counter"),
                "tick_wrap_count": require_int(record["tick_wrap_count"],
                                                f"{path}:{line_number}.tick_wrap_count"),
                "sequence_wrap_count": require_int(
                    record["sequence_wrap_count"],
                    f"{path}:{line_number}.sequence_wrap_count"),
                "integrity_errors": require_int(record["integrity_errors"],
                                                f"{path}:{line_number}.integrity_errors"),
            }
            if sample["live_ids"] > sample["id_capacity"]:
                raise ContractError(f"{path}:{line_number}: live_ids exceeds id_capacity")
            if sample["dedup_keys"] > sample["dedup_capacity"]:
                raise ContractError(f"{path}:{line_number}: dedup_keys exceeds capacity")
            if sample["tick_wrap_count"] < previous_tick_wrap:
                raise ContractError(f"{path}:{line_number}: tick_wrap_count regressed")
            if sample["sequence_wrap_count"] < previous_sequence_wrap:
                raise ContractError(f"{path}:{line_number}: sequence_wrap_count regressed")
            if (previous_tick_counter is not None
                    and sample["tick_counter"] < previous_tick_counter
                    and sample["tick_wrap_count"] <= previous_tick_wrap):
                raise ContractError(
                    f"{path}:{line_number}: tick counter regressed without a wrap")
            if (previous_sequence_counter is not None
                    and sample["sequence_counter"] < previous_sequence_counter
                    and sample["sequence_wrap_count"] <= previous_sequence_wrap):
                raise ContractError(
                    f"{path}:{line_number}: sequence counter regressed without a wrap")
            previous_t = t
            previous_tick_wrap = int(sample["tick_wrap_count"])
            previous_sequence_wrap = int(sample["sequence_wrap_count"])
            previous_tick_counter = int(sample["tick_counter"])
            previous_sequence_counter = int(sample["sequence_counter"])
            samples.append(sample)
    if not samples:
        raise ContractError(f"durability samples are empty: {path}")
    if len({sample["id_capacity"] for sample in samples}) != 1:
        raise ContractError("id_capacity changed during the soak")
    if len({sample["dedup_capacity"] for sample in samples}) != 1:
        raise ContractError("dedup_capacity changed during the soak")
    return samples


def percentile(values: list[float], fraction: float) -> float:
    result = evidence_envelope.percentile(values, fraction)
    if result is None:
        raise ContractError("cannot compute percentile over no samples")
    return float(result)


def percent_growth(first: float, last: float) -> float:
    if first == 0.0:
        return 0.0 if last == 0.0 else math.inf
    return (last - first) / first * 100.0


def slope_per_minute(samples: list[dict[str, float | int]], field: str) -> float:
    xs = [float(sample["t"]) / 60.0 for sample in samples]
    ys = [float(sample[field]) for sample in samples]
    x_mean = statistics.fmean(xs)
    y_mean = statistics.fmean(ys)
    denominator = sum((value - x_mean) ** 2 for value in xs)
    if denominator == 0.0:
        raise ContractError("durability sample times have no span")
    return sum((x - x_mean) * (y - y_mean) for x, y in zip(xs, ys)) / denominator


def cell(metric: str, value: float | int, unit: str, source: str,
         operator: str, limit: float, passed: bool) -> dict[str, Any]:
    return {
        "metric": metric, "state": "measured", "value": value, "unit": unit,
        "source": source, "rule": {"operator": operator, "limit": limit},
        "verdict": "pass" if passed else "fail",
    }


def analyze(samples: list[dict[str, float | int]], source: str, *,
            fixture_mode: bool, evidence_claim: bool) -> tuple[dict[str, Any], int]:
    if evidence_claim == fixture_mode:
        raise ContractError("evidence claim and fixture mode contradict each other")
    duration = float(samples[-1]["t"]) - float(samples[0]["t"])
    minimum = FIXTURE_MIN_SAMPLES if fixture_mode else PRODUCTION_MIN_SAMPLES
    if not fixture_mode and duration < PRODUCTION_MIN_DURATION_SECONDS:
        raise ContractError(
            f"soak spans {duration:g}s; {PRODUCTION_MIN_DURATION_SECONDS:g}s required")
    selected = samples if fixture_mode else [
        sample for sample in samples
        if float(sample["t"]) >= float(samples[0]["t"]) + PRODUCTION_WARM_UP_SECONDS]
    if len(selected) < minimum:
        raise ContractError(
            f"{len(selected)} samples after warm-up; {minimum} required")
    if not fixture_mode:
        maximum_gap = max(
            float(right["t"]) - float(left["t"])
            for left, right in zip(selected, selected[1:]))
        if maximum_gap > PRODUCTION_MAX_SAMPLE_GAP_SECONDS:
            raise ContractError(
                f"durability sample gap {maximum_gap:g}s exceeds "
                f"{PRODUCTION_MAX_SAMPLE_GAP_SECONDS:g}s")
    window_count = max(3, int(math.ceil(len(selected) * 0.2)))
    first = selected[:window_count]
    last = selected[-window_count:]

    first_rss = statistics.median(float(sample["rss_bytes"]) for sample in first)
    last_rss = statistics.median(float(sample["rss_bytes"]) for sample in last)
    rss_growth = percent_growth(first_rss, last_rss)
    rss_slope = slope_per_minute(selected, "rss_bytes")

    first_alloc = statistics.median(
        float(sample["alloc_bytes_per_s"]) for sample in first)
    last_alloc = statistics.median(
        float(sample["alloc_bytes_per_s"]) for sample in last)
    alloc_growth = percent_growth(first_alloc, last_alloc)

    first_tick = percentile([float(sample["tick_ms"]) for sample in first], 0.95)
    last_tick = percentile([float(sample["tick_ms"]) for sample in last], 0.95)
    tick_growth = percent_growth(first_tick, last_tick)
    tick_p95 = percentile([float(sample["tick_ms"]) for sample in selected], 0.95)

    id_capacity = float(selected[0]["id_capacity"])
    id_high_water = max(float(sample["live_ids"]) for sample in selected) / id_capacity * 100.0
    dedup_capacity = float(selected[0]["dedup_capacity"])
    dedup_high_water = (
        max(float(sample["dedup_keys"]) for sample in selected)
        / dedup_capacity * 100.0
    )
    first_dedup = statistics.median(float(sample["dedup_keys"]) for sample in first)
    last_dedup = statistics.median(float(sample["dedup_keys"]) for sample in last)
    dedup_growth_percent_capacity = (last_dedup - first_dedup) / dedup_capacity * 100.0
    tick_wraps = int(selected[-1]["tick_wrap_count"])
    sequence_wraps = int(selected[-1]["sequence_wrap_count"])
    integrity_errors = sum(int(sample["integrity_errors"]) for sample in selected)

    cells = {
        "rss_slope_bytes_per_minute": cell(
            "rss_slope_bytes_per_minute", rss_slope, "B/min", source, "<=",
            RSS_SLOPE_LIMIT_BYTES_PER_MINUTE,
            rss_slope <= RSS_SLOPE_LIMIT_BYTES_PER_MINUTE),
        "rss_median_growth_percent": cell(
            "rss_median_growth_percent", rss_growth, "%", source, "<=",
            RSS_MEDIAN_GROWTH_LIMIT_PERCENT,
            rss_growth <= RSS_MEDIAN_GROWTH_LIMIT_PERCENT),
        "allocation_growth_percent": cell(
            "allocation_growth_percent", alloc_growth, "%", source, "<=",
            ALLOCATION_GROWTH_LIMIT_PERCENT,
            alloc_growth <= ALLOCATION_GROWTH_LIMIT_PERCENT),
        "tick_p95_growth_percent": cell(
            "tick_p95_growth_percent", tick_growth, "%", source, "<=",
            TICK_P95_GROWTH_LIMIT_PERCENT,
            tick_growth <= TICK_P95_GROWTH_LIMIT_PERCENT),
        "tick_ms_p95": cell(
            "tick_ms_p95", tick_p95, "ms", source, "<=", TICK_P95_LIMIT_MS,
            tick_p95 <= TICK_P95_LIMIT_MS),
        "id_high_water_percent": cell(
            "id_high_water_percent", id_high_water, "%", source, "<",
            ID_HIGH_WATER_LIMIT_PERCENT, id_high_water < ID_HIGH_WATER_LIMIT_PERCENT),
        "dedup_high_water_percent": cell(
            "dedup_high_water_percent", dedup_high_water, "%", source, "<",
            DEDUP_HIGH_WATER_LIMIT_PERCENT,
            dedup_high_water < DEDUP_HIGH_WATER_LIMIT_PERCENT),
        "dedup_late_growth_percent_capacity": cell(
            "dedup_late_growth_percent_capacity", dedup_growth_percent_capacity,
            "% capacity", source, "<=", DEDUP_LATE_GROWTH_LIMIT_PERCENT_CAPACITY,
            dedup_growth_percent_capacity <= DEDUP_LATE_GROWTH_LIMIT_PERCENT_CAPACITY),
        "tick_wrap_count": cell(
            "tick_wrap_count", tick_wraps, "count", source, ">=", 1,
            tick_wraps >= 1),
        "sequence_wrap_count": cell(
            "sequence_wrap_count", sequence_wraps, "count", source, ">=", 1,
            sequence_wraps >= 1),
        "integrity_errors": cell(
            "integrity_errors", integrity_errors, "count", source, "==", 0,
            integrity_errors == 0),
    }
    failed = sorted(name for name, item in cells.items() if item["verdict"] == "fail")
    report = {
        "schema": REPORT_SCHEMA,
        "fixture": fixture_mode,
        "evidence_claim": False if fixture_mode else evidence_claim,
        "gate_verdict": ("fixture-only" if fixture_mode
                         else ("failed" if failed else "passed")),
        "source": source, "sample_count_total": len(samples),
        "sample_count_selected": len(selected), "duration_seconds": duration,
        "warm_up_seconds": 0.0 if fixture_mode else PRODUCTION_WARM_UP_SECONDS,
        "maximum_sample_gap_seconds": (None if fixture_mode
                                       else PRODUCTION_MAX_SAMPLE_GAP_SECONDS),
        "outlier_rule": "none", "window_fraction_each_end": 0.2,
        "cells": cells, "failed_cells": failed,
    }
    return report, 1 if failed else 0


def analyze_path(path: Path, *, fixture_mode: bool,
                 evidence_claim: bool) -> tuple[dict[str, Any], int]:
    samples = read_samples(path, fixture_mode=fixture_mode)
    return analyze(samples, str(path), fixture_mode=fixture_mode,
                   evidence_claim=evidence_claim)


def validate_evidence_context(samples: Path, manifest_path: Path,
                              native_evidence_path: Path) -> None:
    """Prove a standalone production analysis belongs to validated native artifacts."""
    run_dir = manifest_path.parent.resolve()
    if native_evidence_path.parent.resolve() != run_dir:
        raise ContractError("manifest and native evidence must belong to the same run")
    require_descendant(run_dir, samples.resolve(), "durability samples")
    try:
        manifest = evidence_manifest.load_manifest(manifest_path)
    except evidence_manifest.ManifestError as exc:
        raise ContractError(f"invalid run manifest: {exc}") from exc
    grade = manifest.grade()
    if not grade.quotable:
        raise ContractError(
            "run manifest is not evidence-grade: " + "; ".join(grade.deficiencies))
    if manifest.raw.get("fixture") is not False:
        raise ContractError("run manifest must declare fixture=false")
    artifacts = require_mapping(manifest.raw.get("artifact_hashes"),
                                "manifest.artifact_hashes")
    native = load_json(native_evidence_path, "native evidence")
    if require_bool(native.get("fixture"), "native evidence.fixture"):
        raise ContractError("fixture native evidence cannot support a soak verdict")
    if not require_bool(native.get("native"), "native evidence.native"):
        raise ContractError("native evidence must declare native=true")
    native_sha = sha256_file(native_evidence_path)
    if require_sha256(artifacts.get("native_evidence_sha256"),
                      "manifest.artifact_hashes.native_evidence_sha256") != native_sha:
        raise ContractError("manifest does not bind this native evidence")
    durability = require_mapping(native.get("durability_samples"),
                                 "native evidence.durability_samples")
    declared_samples = require_descendant(
        run_dir,
        resolve_declared_path(native_evidence_path.parent, durability.get("path"),
                              "native evidence.durability_samples"),
        "native evidence.durability_samples",
    )
    if declared_samples != samples.resolve():
        raise ContractError("native evidence binds a different durability sample file")
    sample_sha = sha256_file(samples)
    if require_sha256(durability.get("sha256"),
                      "native evidence.durability_samples.sha256") != sample_sha:
        raise ContractError("native evidence durability hash does not match samples")
    if require_sha256(artifacts.get("durability_samples_sha256"),
                      "manifest.artifact_hashes.durability_samples_sha256") != sample_sha:
        raise ContractError("manifest does not bind these durability samples")


def render_report(report: Mapping[str, Any]) -> dict[str, Any]:
    return dict(report)


def parser() -> argparse.ArgumentParser:
    subject = argparse.ArgumentParser(description=__doc__)
    subject.add_argument("samples", type=Path)
    subject.add_argument("--out", type=Path)
    subject.add_argument("--manifest", type=Path)
    subject.add_argument("--native-evidence", type=Path)
    subject.add_argument("--fixture-test-only", action="store_true")
    return subject


def main(argv: list[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        if not args.fixture_test_only:
            if args.manifest is None or args.native_evidence is None:
                raise ContractError(
                    "production drift analysis requires --manifest and --native-evidence")
            validate_evidence_context(
                args.samples.resolve(), args.manifest.resolve(),
                args.native_evidence.resolve())
        report, status = analyze_path(
            args.samples.resolve(), fixture_mode=args.fixture_test_only,
            evidence_claim=not args.fixture_test_only,
        )
    except (ContractError, evidence_envelope.EvidenceError) as exc:
        report = {
            "schema": REPORT_SCHEMA, "fixture": args.fixture_test_only,
            "evidence_claim": False, "gate_verdict": "unable",
            "cells": {}, "reason": str(exc),
        }
        status = 2
    rendered = json.dumps(report, indent=2, sort_keys=True) + "\n"
    if args.out:
        args.out.write_text(rendered, encoding="utf-8")
    else:
        sys.stdout.write(rendered)
    return status


if __name__ == "__main__":
    raise SystemExit(main())
