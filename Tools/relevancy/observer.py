#!/usr/bin/env python3
"""Assert E7 visibility/exposure invariants from relevance-transition NDJSON."""

from __future__ import annotations

import argparse
import csv
import json
import sys
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path
from typing import Sequence


TIERS = {"hidden": 0, "coarse": 1, "full": 2}
PATH_HEADER = (
    "tick", "cid", "entity", "observer_x", "observer_y", "observer_z",
    "target_x", "target_y", "target_z", "line_of_sight", "in_engagement",
    "carrier", "spotted", "expected_tier",
)


@dataclass(frozen=True)
class PathSample:
    tick: int
    cid: int
    entity: int
    line_of_sight: bool
    in_engagement: bool
    carrier: bool
    spotted: bool
    expected_tier: int


@dataclass(frozen=True)
class Transition:
    tick: int
    cid: int
    entity: int
    previous: int
    current: int
    reason: str


def _boolean(value: str, where: str) -> bool:
    if value == "1":
        return True
    if value == "0":
        return False
    raise ValueError(f"{where}: expected 0 or 1")


def expected_tier(sample: PathSample) -> int:
    if sample.line_of_sight and sample.in_engagement:
        return TIERS["full"]
    if sample.carrier or sample.spotted:
        return TIERS["coarse"]
    return TIERS["hidden"]


def load_paths(path: Path) -> list[PathSample]:
    with path.open(newline="", encoding="utf-8") as stream:
        reader = csv.DictReader(
            (line for line in stream if line.strip() and not line.startswith("#")),
            delimiter="\t",
        )
        if tuple(reader.fieldnames or ()) != PATH_HEADER:
            raise ValueError(f"{path}: unexpected path TSV header")
        samples = []
        for line, row in enumerate(reader, 2):
            where = f"{path}:{line}"
            try:
                tier_name = row["expected_tier"].lower()
                sample = PathSample(
                    int(row["tick"]), int(row["cid"]), int(row["entity"]),
                    _boolean(row["line_of_sight"], where),
                    _boolean(row["in_engagement"], where),
                    _boolean(row["carrier"], where),
                    _boolean(row["spotted"], where), TIERS[tier_name])
                for key in ("observer_x", "observer_y", "observer_z",
                            "target_x", "target_y", "target_z"):
                    float(row[key])
            except (KeyError, TypeError, ValueError) as error:
                raise ValueError(f"{where}: invalid path row: {error}") from error
            if sample.tick < 0 or sample.cid < 0 or sample.entity <= 0:
                raise ValueError(f"{where}: negative tick/client or zero entity")
            if sample.expected_tier != expected_tier(sample):
                raise ValueError(f"{where}: expected_tier contradicts policy inputs")
            samples.append(sample)
    if not samples:
        raise ValueError(f"{path}: no path samples")
    return samples


def _tier(value, where: str) -> int:
    if isinstance(value, int) and value in TIERS.values():
        return value
    if isinstance(value, str) and value.lower() in TIERS:
        return TIERS[value.lower()]
    raise ValueError(f"{where}: invalid relevance tier {value!r}")


def required_reason(previous: int, current: int) -> str:
    if previous == current:
        return "relevance_hysteresis_held"
    if current == TIERS["hidden"]:
        return "relevance_evicted"
    if current > previous:
        return "relevance_promoted"
    return "relevance_demoted"


def load_transitions(path: Path) -> list[Transition]:
    transitions = []
    with path.open(encoding="utf-8") as stream:
        for line_number, line in enumerate(stream, 1):
            if not line.strip():
                continue
            where = f"{path}:{line_number}"
            try:
                event = json.loads(line)
            except json.JSONDecodeError as error:
                raise ValueError(f"{where}: malformed JSON: {error}") from error
            if event.get("ev") != "relevance_transition":
                continue
            try:
                transition = Transition(
                    int(event["tick"]), int(event["cid"]), int(event["entity"]),
                    _tier(event["from_tier"], where),
                    _tier(event["to_tier"], where), str(event["reason"]))
            except (KeyError, TypeError, ValueError) as error:
                raise ValueError(f"{where}: invalid transition: {error}") from error
            expected = required_reason(transition.previous, transition.current)
            if transition.reason != expected:
                raise ValueError(
                    f"{where}: reason {transition.reason!r} does not match {expected!r}")
            transitions.append(transition)
    return transitions


def analyze(samples: Sequence[PathSample], transitions: Sequence[Transition],
            *, tick_rate: int = 60, rate_ceiling: float = 12.0,
            minimum_rate_window_ticks: int = 3600) -> dict:
    by_relation = defaultdict(list)
    for transition in transitions:
        by_relation[(transition.cid, transition.entity)].append(transition)
    for relation, rows in by_relation.items():
        rows.sort(key=lambda row: row.tick)
        current = TIERS["hidden"]
        last_tick = -1
        for row in rows:
            if row.tick < last_tick or row.previous != current:
                raise ValueError(f"transition chain is discontinuous for {relation}")
            current, last_tick = row.current, row.tick

    failures = []
    indices = defaultdict(int)
    states = defaultdict(int)
    ordered_samples = sorted(samples, key=lambda row: (row.tick, row.cid, row.entity))
    for sample in ordered_samples:
        relation = (sample.cid, sample.entity)
        rows = by_relation[relation]
        index = indices[relation]
        while index < len(rows) and rows[index].tick <= sample.tick:
            states[relation] = rows[index].current
            index += 1
        indices[relation] = index
        observed = states[relation]
        if observed != sample.expected_tier:
            kind = ("missing_visible" if sample.expected_tier == TIERS["full"]
                    else "exposure" if sample.expected_tier == TIERS["hidden"]
                    else "coarse_floor")
            failures.append({"kind": kind, "tick": sample.tick,
                             "cid": sample.cid, "entity": sample.entity,
                             "expected": sample.expected_tier, "observed": observed})

    changed = defaultdict(int)
    for row in transitions:
        if row.previous != row.current:
            changed[(row.cid, row.entity)] += 1
    min_tick = min(sample.tick for sample in samples)
    max_tick = max(sample.tick for sample in samples)
    window_ticks = max_tick - min_tick + 1
    rate_eligible = window_ticks >= minimum_rate_window_ticks
    max_rate = 0.0
    if window_ticks > 0:
        minutes = window_ticks / tick_rate / 60.0
        max_rate = max((count / minutes for count in changed.values()), default=0.0)
    if rate_eligible and max_rate > rate_ceiling:
        failures.append({"kind": "transition_rate", "observed_per_minute": max_rate,
                         "ceiling_per_minute": rate_ceiling})

    return {
        "schema": 1,
        "claim": "path-observer-correctness-not-native-release-evidence",
        "verdict": "pass" if not failures else "fail",
        "samples": len(samples), "transitions": len(transitions),
        "relations": len({(row.cid, row.entity) for row in samples}),
        "window_ticks": window_ticks, "rate_eligible": rate_eligible,
        "transition_rate_ceiling_per_minute": rate_ceiling,
        "max_transition_rate_per_minute": max_rate, "failures": failures,
    }


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--paths", type=Path, required=True)
    parser.add_argument("--trace", type=Path, required=True)
    parser.add_argument("--tick-rate", type=int, default=60)
    parser.add_argument("--rate-ceiling", type=float, default=12.0)
    parser.add_argument("--minimum-rate-window-ticks", type=int, default=3600)
    parser.add_argument("--json-out", type=Path)
    return parser.parse_args(argv)


def main(argv=None) -> int:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    try:
        result = analyze(load_paths(args.paths), load_transitions(args.trace),
                         tick_rate=args.tick_rate, rate_ceiling=args.rate_ceiling,
                         minimum_rate_window_ticks=args.minimum_rate_window_ticks)
    except (OSError, ValueError) as error:
        print(f"relevancy_observer: {error}", file=sys.stderr)
        return 2
    encoded = json.dumps(result, indent=2, sort_keys=True) + "\n"
    if args.json_out:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(encoded, encoding="utf-8")
    sys.stdout.write(encoded)
    return 0 if result["verdict"] == "pass" else 1


if __name__ == "__main__":
    raise SystemExit(main())
