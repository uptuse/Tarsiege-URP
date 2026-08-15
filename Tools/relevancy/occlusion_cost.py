#!/usr/bin/env python3
"""Deterministic broadphase cost model for the E6 64-player LOS schedule.

The model consumes Unity-exported world AABBs. Its timing describes Python and
is diagnostic only; the Unity Physics probe owns the provisional 2 ms p99 gate.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import platform
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence


HEADER = ("stable_id", "collider_type", "min_x", "min_y", "min_z",
          "max_x", "max_y", "max_z")


@dataclass(frozen=True)
class Box:
    stable_id: int
    collider_type: str
    minimum: tuple[float, float, float]
    maximum: tuple[float, float, float]

    def center(self, axis: int) -> float:
        return (self.minimum[axis] + self.maximum[axis]) * 0.5


class Node:
    __slots__ = ("minimum", "maximum", "left", "right", "boxes")

    def __init__(self, minimum, maximum, *, left=None, right=None, boxes=()):
        self.minimum = minimum
        self.maximum = maximum
        self.left = left
        self.right = right
        self.boxes = boxes


def load_geometry(path: Path) -> list[Box]:
    lines = path.read_text(encoding="utf-8").splitlines()
    if not lines or lines[0] != "# schema=1":
        raise ValueError(f"{path}: expected '# schema=1' on line 1")
    data = [line for line in lines if line and not line.startswith("#")]
    if not data or tuple(data[0].split("\t")) != HEADER:
        raise ValueError(f"{path}: unexpected TSV header")
    boxes, ids = [], set()
    for line_number, line in enumerate(data[1:], 2):
        cols = line.split("\t")
        if len(cols) != len(HEADER):
            raise ValueError(f"{path}:{line_number}: expected {len(HEADER)} columns")
        stable_id = int(cols[0])
        values = tuple(float(value) for value in cols[2:])
        if stable_id <= 0 or stable_id in ids:
            raise ValueError(f"{path}:{line_number}: invalid or duplicate stable_id")
        if not all(math.isfinite(value) for value in values):
            raise ValueError(f"{path}:{line_number}: non-finite bound")
        minimum, maximum = values[:3], values[3:]
        if any(minimum[axis] >= maximum[axis] for axis in range(3)):
            raise ValueError(f"{path}:{line_number}: empty or inverted bound")
        ids.add(stable_id)
        boxes.append(Box(stable_id, cols[1], minimum, maximum))
    if not boxes:
        raise ValueError(f"{path}: no collider rows")
    return boxes


def _bounds(boxes: Sequence[Box]):
    return (
        tuple(min(box.minimum[a] for box in boxes) for a in range(3)),
        tuple(max(box.maximum[a] for box in boxes) for a in range(3)),
    )


def build_bvh(boxes: Sequence[Box], leaf_size: int = 8) -> Node:
    if leaf_size < 1 or not boxes:
        raise ValueError("BVH needs geometry and a positive leaf_size")
    minimum, maximum = _bounds(boxes)
    if len(boxes) <= leaf_size:
        return Node(minimum, maximum, boxes=tuple(boxes))
    extent = tuple(maximum[a] - minimum[a] for a in range(3))
    axis = max(range(3), key=lambda candidate: (extent[candidate], -candidate))
    ordered = sorted(boxes, key=lambda box: (box.center(axis), box.stable_id))
    middle = len(ordered) // 2
    return Node(minimum, maximum,
                left=build_bvh(ordered[:middle], leaf_size),
                right=build_bvh(ordered[middle:], leaf_size))


def segment_intersects(start, delta, minimum, maximum) -> bool:
    lower, upper = 0.0, 1.0
    for axis in range(3):
        component = delta[axis]
        if abs(component) < 1e-12:
            if start[axis] < minimum[axis] or start[axis] > maximum[axis]:
                return False
            continue
        first = (minimum[axis] - start[axis]) / component
        second = (maximum[axis] - start[axis]) / component
        if first > second:
            first, second = second, first
        lower, upper = max(lower, first), min(upper, second)
        if lower > upper:
            return False
    return True


def query_candidates(root: Node, start, end) -> tuple[int, int]:
    delta = tuple(end[a] - start[a] for a in range(3))
    visits, candidates, stack = 0, 0, [root]
    while stack:
        node = stack.pop()
        if not segment_intersects(start, delta, node.minimum, node.maximum):
            continue
        visits += 1
        if node.boxes:
            candidates += sum(segment_intersects(start, delta, box.minimum, box.maximum)
                              for box in node.boxes)
        else:
            if node.right is not None:
                stack.append(node.right)
            if node.left is not None:
                stack.append(node.left)
    return visits, candidates


def _halton(index: int, base: int) -> float:
    value, fraction = 0.0, 1.0 / base
    while index:
        value += fraction * (index % base)
        index //= base
        fraction /= base
    return value


def player_points(boxes: Sequence[Box], count: int):
    minimum, maximum = _bounds(boxes)
    ys = sorted(box.center(1) for box in boxes)
    low_y, high_y = ys[len(ys) // 3], ys[(len(ys) * 2) // 3]
    return [
        (minimum[0] + _halton(i + 1, 2) * (maximum[0] - minimum[0]),
         low_y + _halton(i + 1, 5) * max(1.0, high_y - low_y),
         minimum[2] + _halton(i + 1, 3) * (maximum[2] - minimum[2]))
        for i in range(count)
    ]


def relation_batches(player_count: int, batch_count: int):
    if player_count < 2 or batch_count < 1:
        raise ValueError("at least two players and one batch are required")
    batches = [[] for _ in range(batch_count)]
    ordinal = 0
    for observer in range(player_count):
        for target in range(player_count):
            if observer != target:
                batches[ordinal % batch_count].append((observer, target))
                ordinal += 1
    return batches


def percentile(values, fraction: float) -> float:
    ordered = sorted(values)
    return ordered[max(0, math.ceil(fraction * len(ordered)) - 1)]


def run_model(boxes, *, players, tick_rate, occlusion_rate,
              warmup_ticks, sample_ticks, leaf_size):
    if tick_rate <= 0 or occlusion_rate <= 0 or tick_rate % occlusion_rate:
        raise ValueError("tick_rate must be evenly divisible by occlusion_rate")
    if warmup_ticks < 0 or sample_ticks < 1:
        raise ValueError("invalid warmup/sample count")
    root = build_bvh(boxes, leaf_size)
    points = player_points(boxes, players)
    batches = relation_batches(players, tick_rate // occlusion_rate)

    def trace(batch: Iterable[tuple[int, int]]):
        visits = candidates = 0
        for observer, target in batch:
            v, c = query_candidates(root, points[observer], points[target])
            visits, candidates = visits + v, candidates + c
        return visits, candidates

    for tick in range(warmup_ticks):
        trace(batches[tick % len(batches)])
    durations, visits, candidates = [], 0, 0
    for tick in range(sample_ticks):
        start = time.perf_counter_ns()
        v, c = trace(batches[tick % len(batches)])
        durations.append((time.perf_counter_ns() - start) / 1_000_000.0)
        visits, candidates = visits + v, candidates + c
    queries = sum(len(batches[tick % len(batches)]) for tick in range(sample_ticks))
    return {
        "observer_target_relations": players * (players - 1),
        "schedule_batches": len(batches),
        "queries_per_tick_min": min(map(len, batches)),
        "queries_per_tick_max": max(map(len, batches)),
        "queries_measured": queries,
        "node_visits_per_query_mean": visits / queries,
        "aabb_candidates_per_query_mean": candidates / queries,
        "model_p50_ms": percentile(durations, .50),
        "model_p95_ms": percentile(durations, .95),
        "model_p99_ms": percentile(durations, .99),
        "model_max_ms": max(durations),
    }


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--geometry", type=Path,
                        default=Path(__file__).with_name("collider-aabbs.tsv"))
    parser.add_argument("--players", type=int, default=64)
    parser.add_argument("--tick-rate", type=int, default=60)
    parser.add_argument("--occlusion-rate", type=int, default=10)
    parser.add_argument("--warmup-ticks", type=int, default=10)
    parser.add_argument("--sample-ticks", type=int, default=120)
    parser.add_argument("--leaf-size", type=int, default=8)
    parser.add_argument("--p99-budget-ms", type=float, default=2.0)
    parser.add_argument("--json-out", type=Path)
    parser.add_argument("--enforce-model-budget", action="store_true")
    return parser.parse_args(argv)


def main(argv=None) -> int:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    try:
        boxes = load_geometry(args.geometry)
        model = run_model(boxes, players=args.players, tick_rate=args.tick_rate,
                          occlusion_rate=args.occlusion_rate,
                          warmup_ticks=args.warmup_ticks,
                          sample_ticks=args.sample_ticks, leaf_size=args.leaf_size)
    except (OSError, ValueError) as error:
        print(f"occlusion_cost: {error}", file=sys.stderr)
        return 2
    p99 = float(model["model_p99_ms"])
    result = {
        "schema": 1,
        "claim": "standalone-broadphase-model-not-server-evidence",
        "geometry": str(args.geometry),
        "geometry_sha256": hashlib.sha256(args.geometry.read_bytes()).hexdigest(),
        "colliders": len(boxes), "players": args.players,
        "tick_rate_hz": args.tick_rate,
        "occlusion_refresh_hz": args.occlusion_rate,
        "warmup_ticks": args.warmup_ticks, "sample_ticks": args.sample_ticks,
        "leaf_size": args.leaf_size, "p99_budget_ms": args.p99_budget_ms,
        "model_budget_verdict": "pass" if p99 <= args.p99_budget_ms else "fail",
        "runtime": {"python": platform.python_version(), "platform": platform.platform()},
        **model,
    }
    encoded = json.dumps(result, indent=2, sort_keys=True) + "\n"
    if args.json_out:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(encoded, encoding="utf-8")
    sys.stdout.write(encoded)
    return int(args.enforce_model_budget and p99 > args.p99_budget_ms)


if __name__ == "__main__":
    raise SystemExit(main())
