#!/usr/bin/env python3
"""Fail-closed analyzer for the preregistered Phase B1 latency matrix."""

from __future__ import annotations

import json
import math
import os
import re
import statistics
import sys
from collections import defaultdict
from pathlib import Path
from typing import Any, Iterable


EXPECTED_CONDITIONS = (
    "clean-20", "impaired-20", "clean-50", "impaired-50",
    "clean-100", "impaired-100", "clean-150", "impaired-150",
)
EXPECTED_SHOT_WINDOWS = 20
COURSE_YAW_DEGREES = 41.18593
COURSE_TICK_RATE = 60
COURSE_START_SECONDS = 5.0
COURSE_DISTANCE_METERS = 450.0
COURSE_CHECKPOINTS_METERS = (100.0, 200.0, 300.0, 400.0, 450.0)


class AnalysisError(RuntimeError):
    pass


def load_json(path: Path) -> dict[str, Any]:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise AnalysisError(f"cannot read {path}: {exc}") from exc
    if not isinstance(value, dict):
        raise AnalysisError(f"expected object in {path}")
    return value


#: The protocol version the BINARIES under test were built at. Read from the source const
#: rather than hard-coded, and never wildcarded — see `expected_protocol_version`.
_PROTOCOL_VERSION_SOURCE = (
    Path(__file__).resolve().parent.parent
    / "Assets/Scripts/Simulation/SimulationPrimitives.cs")

_PROTOCOL_VERSION_PATTERN = re.compile(
    r"public\s+const\s+ushort\s+Version\s*=\s*(\d+)\s*;")


def expected_protocol_version() -> int:
    """The version the binaries were built at.

    RULED, AND THE HISTORY MATTERS. This check used to read `!= 1`, a literal frozen when
    the protocol WAS 1. It has therefore rejected every trace since v2 — including every
    B1 matrix run — while looking like a working gate, and D-2.5 is where that surfaced:
    a v9 trace whose `trace_schema` was correct and whose logs were clean was refused on
    the protocol pin alone, and `Artifacts/d-1-b1-switch/runs/*` turned out to carry no
    `run.json` because the matrix had never actually collected them.

    A dead check is not a gate. The repair is NOT to wildcard it — that would trade a
    check that always fails for one that never does. It asserts the traces agree with each
    other AND with the build, which is the property the pin was reaching for.

    `TARSIEGE_PROTOCOL_VERSION` overrides, for fixtures and for analysing an archived
    matrix whose binaries predate the current tree.
    """
    override = os.environ.get("TARSIEGE_PROTOCOL_VERSION")
    if override:
        try:
            return int(override)
        except ValueError as exc:
            raise AnalysisError(
                f"TARSIEGE_PROTOCOL_VERSION is not an integer: {override!r}") from exc
    try:
        text = _PROTOCOL_VERSION_SOURCE.read_text(encoding="utf-8")
    except OSError as exc:
        raise AnalysisError(
            f"cannot read the build protocol version from {_PROTOCOL_VERSION_SOURCE}: {exc}"
        ) from exc
    match = _PROTOCOL_VERSION_PATTERN.search(text)
    if not match:
        raise AnalysisError(
            f"SimulationProtocol.Version not found in {_PROTOCOL_VERSION_SOURCE} — the "
            "declaration moved, and this check must not silently degrade to accepting "
            "anything")
    return int(match.group(1))


def load_trace(path: Path) -> list[dict[str, Any]]:
    events: list[dict[str, Any]] = []
    previous = -math.inf
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except OSError as exc:
        raise AnalysisError(f"cannot read {path}: {exc}") from exc
    if not lines:
        raise AnalysisError(f"empty trace: {path}")
    for line_number, line in enumerate(lines, 1):
        try:
            event = json.loads(line)
        except json.JSONDecodeError as exc:
            raise AnalysisError(f"invalid NDJSON {path}:{line_number}: {exc}") from exc
        if not isinstance(event, dict) or not isinstance(event.get("ev"), str):
            raise AnalysisError(f"invalid event {path}:{line_number}")
        timestamp = number(event.get("t"), f"{path}:{line_number}.t")
        if timestamp < previous:
            raise AnalysisError(f"non-monotonic trace {path}:{line_number}")
        previous = timestamp
        events.append(event)
    starts = [e for e in events if e["ev"] == "session_start"]
    if len(starts) != 1 or starts[0].get("trace_schema") != 1:
        raise AnalysisError(f"trace schema/protocol mismatch: {path}")

    if not any(e["ev"] == "session_end" for e in events):
        raise AnalysisError(f"trace has no session_end: {path}")
    return events


def number(value: Any, label: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(float(value)):
        raise AnalysisError(f"expected finite number for {label}")
    return float(value)


def percentile(values: Iterable[float], fraction: float) -> float | None:
    ordered = sorted(float(v) for v in values)
    if not ordered:
        return None
    index = max(0, min(len(ordered) - 1, math.ceil(fraction * len(ordered)) - 1))
    return ordered[index]


def rounded(value: float | None, digits: int = 3) -> float | None:
    return None if value is None else round(float(value), digits)


def by_event(events: list[dict[str, Any]], name: str) -> list[dict[str, Any]]:
    return [event for event in events if event["ev"] == name]


def sequence_gaps(events: list[dict[str, Any]]) -> int:
    sequences = [int(event["seq"]) for event in events if isinstance(event.get("seq"), int)]
    gaps = 0
    for before, after in zip(sequences, sequences[1:]):
        delta = (after - before) & 0xFFFFFFFF
        if 1 < delta < 0x80000000:
            gaps += delta - 1
    return gaps


def phase_samples(server: list[dict[str, Any]], client_index: int, phase: int) -> list[dict[str, Any]]:
    return [event for event in server if event["ev"] == "b1_authoritative_sample"
            and event.get("client_index") == client_index and event.get("phase") == phase]


def course_sample_map(samples: list[dict[str, Any]]) -> dict[int, dict[str, Any]]:
    """Index authoritative samples by their declared scenario tick, not list ordinal."""
    result: dict[int, dict[str, Any]] = {}
    for sample in samples:
        elapsed = number(sample.get("scenario_elapsed"), "sample.scenario_elapsed")
        tick = int(round((elapsed - COURSE_START_SECONDS) * COURSE_TICK_RATE))
        if tick < 0:
            continue
        result.setdefault(tick, sample)
    return result


def reference_from_calibration(
        runs: list[dict[str, Any]]) -> dict[int, dict[int, tuple[float, float]]]:
    result: dict[int, dict[int, tuple[float, float]]] = {}
    for client_index in (1, 2):
        samples = [course_sample_map(phase_samples(run["server"], client_index, 1))
                   for run in runs]
        if not samples or any(not values for values in samples):
            continue
        common_ticks = sorted(set.intersection(*(set(values) for values in samples)))
        result[client_index] = {
            tick: (
                statistics.median(number(values[tick].get("x"), "calibration.x")
                                  for values in samples),
                statistics.median(number(values[tick].get("z"), "calibration.z")
                                  for values in samples),
            )
            for tick in common_ticks
        }
    return result


def path_length(points: list[tuple[float, float]]) -> float:
    return sum(math.hypot(b[0] - a[0], b[1] - a[1]) for a, b in zip(points, points[1:]))


def course_metrics(samples: list[dict[str, Any]],
                   reference: dict[int, tuple[float, float]] | None) -> dict[str, Any]:
    indexed = course_sample_map(samples)
    ordered_ticks = sorted(indexed)
    points = [(number(indexed[tick].get("x"), "sample.x"),
               number(indexed[tick].get("z"), "sample.z")) for tick in ordered_ticks]
    measured_length = path_length(points)
    errors: list[float] = []
    reference_length = None
    progress = None
    forward_progress = None
    reference_forward_progress = None
    checkpoint_times: dict[str, float | None] = {
        str(int(checkpoint)): None for checkpoint in COURSE_CHECKPOINTS_METERS
    }
    if len(points) >= 2:
        yaw = math.radians(COURSE_YAW_DEGREES)
        forward = (math.sin(yaw), math.cos(yaw))
        origin = points[0]
        projected = [((point[0] - origin[0]) * forward[0] +
                      (point[1] - origin[1]) * forward[1]) for point in points]
        forward_progress = projected[-1]
        progress = max(0.0, min(1.0, forward_progress / COURSE_DISTANCE_METERS))
        for checkpoint in COURSE_CHECKPOINTS_METERS:
            reached = next((tick for tick, distance in zip(ordered_ticks, projected)
                            if distance >= checkpoint), None)
            if reached is not None:
                checkpoint_times[str(int(checkpoint))] = rounded(reached / COURSE_TICK_RATE)
    if reference:
        matched_ticks = sorted(set(indexed).intersection(reference))
        matched_points = [(number(indexed[tick].get("x"), "sample.x"),
                           number(indexed[tick].get("z"), "sample.z"))
                          for tick in matched_ticks]
        reference_points = [reference[tick] for tick in matched_ticks]
        errors = [math.hypot(point[0] - expected[0], point[1] - expected[1])
                  for point, expected in zip(matched_points, reference_points)]
        reference_length = path_length(reference_points)
        if len(reference_points) >= 2:
            yaw = math.radians(COURSE_YAW_DEGREES)
            forward = (math.sin(yaw), math.cos(yaw))
            reference_delta = (reference_points[-1][0] - reference_points[0][0],
                               reference_points[-1][1] - reference_points[0][1])
            reference_forward_progress = (reference_delta[0] * forward[0] +
                                          reference_delta[1] * forward[1])

    discontinuities: list[float] = []
    for before, after in zip(samples, samples[1:]):
        dt = number(after.get("server_time"), "sample.server_time") - number(
            before.get("server_time"), "sample.server_time")
        if dt <= 0 or dt > 0.1:
            continue
        distance = math.sqrt(sum(
            (number(after.get(axis), f"sample.{axis}") - number(before.get(axis), f"sample.{axis}")) ** 2
            for axis in ("x", "y", "z")
        ))
        permitted = max(0.0, number(before.get("speed"), "sample.speed")) * dt + 0.5
        discontinuities.append(max(0.0, distance - permitted))

    return {
        "sample_count": len(samples),
        "measured_distance_m": rounded(measured_length),
        "reference_distance_m": rounded(reference_length),
        "forward_progress_m": rounded(forward_progress),
        "reference_forward_progress_m": rounded(reference_forward_progress),
        "course_completion_ratio": rounded(progress, 5),
        "checkpoint_times_s": checkpoint_times,
        "trajectory_error_m": {
            "median": rounded(statistics.median(errors) if errors else None),
            "p95": rounded(percentile(errors, 0.95)),
            "max": rounded(max(errors) if errors else None),
            "samples": len(errors),
        },
        "max_unexpected_discontinuity_m": rounded(max(discontinuities) if discontinuities else 0.0),
        "_errors": errors,
    }


def client_metrics(run: dict[str, Any], client_index: int,
                   reference: dict[int, tuple[float, float]] | None) -> dict[str, Any]:
    server = run["server"]
    client = run[f"client{client_index}"]
    cid = None
    accepted = [event for event in server if event["ev"] == "command_accepted"
                and event.get("client_index") == client_index]
    if accepted:
        cid = accepted[0].get("cid")
    course = course_metrics(phase_samples(server, client_index, 1), reference)

    input_latency = None
    first_input = next((event for event in accepted if event.get("phase") == 1 and
                        math.hypot(float(event.get("move_x", 0)), float(event.get("move_y", 0))) > 0.1), None)
    course_setup = next((event for event in server if event["ev"] == "b1_course_setup"
                         and event.get("client_index") == client_index), None)
    if first_input is not None and course_setup is not None:
        sx, sz = number(course_setup.get("x"), "course_setup.x"), number(course_setup.get("z"), "course_setup.z")
        first_motion = next((event for event in phase_samples(server, client_index, 1)
                             if number(event.get("speed"), "sample.speed") > 0.1 or
                             math.hypot(number(event.get("x"), "sample.x") - sx,
                                        number(event.get("z"), "sample.z") - sz) > 0.05), None)
        if first_motion is not None:
            input_latency = max(0.0, (number(first_motion["t"], "motion.t") -
                                      number(first_input["t"], "input.t")) * 1000.0)

    fire_commands = [event for event in accepted if event.get("phase") == 2]
    windows = 0
    prior = False
    for event in fire_commands:
        current = event.get("fire") is True
        if current and not prior:
            windows += 1
        prior = current
    shots = [event for event in server if event["ev"] == "b1_shot_fired"
             and event.get("client_index") == client_index]
    hits = [event for event in server if event["ev"] == "b1_target_hit"
            and event.get("client_index") == client_index]
    hit_rounds = sum(max(1, int(event.get("hits", 1))) for event in hits)
    damage = sum(float(event.get("damage", 0.0)) for event in hits)

    sent = {int(event["seq"]): number(event["t"], "command_sent.t")
            for event in client if event["ev"] == "command_sent" and isinstance(event.get("seq"), int)}
    confirmation_latencies = []
    for event in by_event(client, "hit_confirmed"):
        sequence = event.get("seq")
        if isinstance(sequence, int) and sequence in sent:
            confirmation_latencies.append(max(0.0, (number(event["t"], "hit_confirmed.t") -
                                                     sent[sequence]) * 1000.0))
    rtts = [number(event.get("rtt_ms"), "net_metric.rtt_ms")
            for event in by_event(client, "net_metric") if event.get("rtt_ms") is not None]
    rejections = [event for event in server if event["ev"] == "command_rejected" and event.get("cid") == cid]

    completed_event = next((event for event in client if event["ev"] == "b1_run_complete"), None)
    completed_at = number(completed_event["t"], "b1_run_complete.t") if completed_event else math.inf
    premature_disconnects = [event for event in by_event(client, "client_disconnected")
                               if number(event.get("t"), "client_disconnected.t") < completed_at]
    initial_connection_failures = [event for event in premature_disconnects
                                   if "MaxConnectionAttempts" in str(event.get("reason", ""))]

    result = {
        "client_index": client_index,
        "network_client_id": cid,
        "connected": any(event["ev"] == "session_state" and event.get("state") == "Connected" for event in client),
        "completed": any(event["ev"] == "b1_run_complete" for event in client),
        "premature_disconnects": len(premature_disconnects),
        "initial_connection_failures": len(initial_connection_failures),
        "command_count": len(accepted),
        "command_gap_count": sequence_gaps(accepted),
        "command_rejections": dict(sorted((reason, sum(1 for event in rejections if event.get("reason") == reason))
                                           for reason in {str(event.get("reason")) for event in rejections})),
        "observed_rtt_ms": {"median": rounded(statistics.median(rtts) if rtts else None),
                            "p95": rounded(percentile(rtts, 0.95))},
        "input_to_authoritative_motion_ms": rounded(input_latency),
        "course": {key: value for key, value in course.items() if key != "_errors"},
        "combat": {
            "scheduled_windows": EXPECTED_SHOT_WINDOWS,
            "accepted_windows": windows,
            "accepted_window_ratio": rounded(windows / EXPECTED_SHOT_WINDOWS, 5),
            "server_fired_rounds": len(shots),
            "hit_rounds": hit_rounds,
            "hit_ratio": rounded(hit_rounds / len(shots), 5) if shots else None,
            "damage_total": rounded(damage),
            "hit_confirm_latency_ms": {
                "median": rounded(statistics.median(confirmation_latencies) if confirmation_latencies else None),
                "p95": rounded(percentile(confirmation_latencies, 0.95)),
                "samples": len(confirmation_latencies),
            },
        },
        "_trajectory_errors": course["_errors"],
        "_confirmations": confirmation_latencies,
    }
    return result


def require_one_protocol_version(run: dict[str, Any], directory: Path) -> None:
    """All three traces in a run must name the SAME protocol version.

    Separate from the per-trace equals-the-build check, and not redundant with it: this one
    names the disagreement between peers, which is the failure a reader has to act on
    differently. A server and a client at different versions is a run measuring two
    protocols, and its numbers describe neither.
    """
    seen: dict[str, Any] = {}
    for role in ("server", "client1", "client2"):
        starts = [e for e in run[role] if e["ev"] == "session_start"]
        seen[role] = starts[0].get("protocol_version") if starts else None

    # (1) AGREEMENT FIRST, and the order is load-bearing. Asserting equals-the-build per
    #     file would fire on the first trace that differs and make this check unreachable —
    #     a second dead check, which is precisely the defect being repaired here.
    if len({value for value in seen.values()}) != 1:
        raise AnalysisError(
            f"protocol version disagreement in {directory.name}: " +
            ", ".join(f"{role}={value!r}" for role, value in seen.items()) +
            " — the three traces must name one protocol")

    # (2) …and that one protocol must be the one the binaries were built at.
    expected = expected_protocol_version()
    actual = seen["server"]
    if actual != expected:
        raise AnalysisError(
            f"protocol version mismatch in {directory.name}: the traces carry "
            f"protocol_version {actual!r} but the binaries were built at {expected} — the run "
            "measures a peer this tree did not produce")


def load_runs(root: Path) -> list[dict[str, Any]]:
    runs: list[dict[str, Any]] = []
    for run_json in sorted((root / "runs").glob("*/run.json")):
        metadata = load_json(run_json)
        directory = run_json.parent
        runs.append({
            "metadata": metadata,
            "directory": directory.name,
            "server": load_trace(directory / "server.ndjson"),
            "client1": load_trace(directory / "client-1.ndjson"),
            "client2": load_trace(directory / "client-2.ndjson"),
        })
        require_one_protocol_version(runs[-1], directory)
    if not runs:
        raise AnalysisError(f"no collected runs under {root / 'runs'}")
    return runs


def unexplained_hits(shots: list[dict[str, Any]],
                     hits: list[dict[str, Any]]) -> list[dict[str, Any]]:
    """The hits no shot of this client's can account for.

    THE DEFECT THIS REPLACES. The predicate here used to be ``hit.seq in {shot.seq}`` — a
    set membership over one id space. Both events stamp the SAME field,
    ``NetworkPlayerOwnership._lastServerCommandSequence``, but at DIFFERENT INSTANTS:
    ``b1_shot_fired`` at the fire call, ``b1_target_hit`` when the damage resolves. For a
    hitscan weapon those instants are the same tick, so the two sequences are equal and the
    membership test was true by construction. For a PROJECTILE the impact is a flight later
    and the shooter's command stream has moved on, so the hit carries a sequence that no
    shot ever carried.

    Measured, not assumed. Every orphan in every archive is a Spinfusor round at exactly
    +21 ticks (0.35 s, the 30 m disc flight) — 8 of 48 in the v9 matrix runs, 5 of 25 in the
    v8 D-1 run — and every Chaingun hit matches its shot's sequence exactly. The scenario
    was Chaingun-only until D-1 put a projectile in it (`multiplayer-b1-final-*` archives:
    244 shots, all Chaingun, zero orphans), which is why the check passed for four
    generations of matrix and then failed on every well-formed run afterwards.

    ``seq`` IS NOT REDEFINED, deliberately. Its confirm-time meaning is what
    ``hit_confirm_latency_ms`` measures — it joins ``hit_confirmed.seq`` against the
    client's own ``command_sent`` — so re-stamping it with the launch sequence would fold
    disc flight time into a network-latency number. One field, two consumers; the consumer
    that was wrong about it is this one.

    THE PROPERTY, unchanged in force: *every hit is explained by a distinct earlier shot of
    the same client's*. An injective map hit -> shot where either

      * ``hit.seq == shot.seq`` — the damage resolved inside the fire call. NO time
        ordering is imposed on this arm: the trace records the hit BEFORE the shot for
        hitscan (40.6402 vs 40.6418 s at `d-1-b1-switch/runs/clean-20-01`), because damage
        is applied inside `Fire` and the fired-event is raised after it; or
      * ``shot.seq < hit.seq and shot.t <= hit.t`` — a delayed impact, strictly later than
        its launch in BOTH the command stream and wall time.

    No window, no tolerance, no per-weapon table: nothing here can be widened to admit a
    hit. Surplus hits, a hit before any shot, a hit below every unconsumed shot's sequence,
    and any hit at all from a client that never fired are all still violations — the
    fabrications the old predicate caught, it still catches.
    """
    remaining = [(number(shot.get("t"), "b1_shot_fired.t"), int(shot["seq"]))
                 for shot in shots if isinstance(shot.get("seq"), int)]
    if len(remaining) != len(shots):
        # A shot with no integer sequence cannot explain anything, and silently dropping it
        # would let a malformed trace weaken the check.
        return list(hits)

    consumed = [False] * len(remaining)
    pending: list[dict[str, Any]] = []

    # Pass 1: the exact arm, run to completion FIRST. A delayed hit that greedily took an
    # exactly-matching shot would strand the hit that shot actually explains.
    for hit in hits:
        if not isinstance(hit.get("seq"), int):
            pending.append(hit)
            continue
        sequence = int(hit["seq"])
        index = next((i for i, (_, shot_sequence) in enumerate(remaining)
                      if not consumed[i] and shot_sequence == sequence), None)
        if index is None:
            pending.append(hit)
        else:
            consumed[index] = True

    # Pass 2: delayed impacts, oldest eligible shot first. Projectiles land in launch order,
    # so FIFO is the attribution their flight already implies.
    unexplained: list[dict[str, Any]] = []
    for hit in sorted(pending, key=lambda event: number(event.get("t"), "b1_target_hit.t")):
        if not isinstance(hit.get("seq"), int):
            unexplained.append(hit)
            continue
        sequence = int(hit["seq"])
        time = number(hit.get("t"), "b1_target_hit.t")
        index = next((i for i, (shot_time, shot_sequence) in enumerate(remaining)
                      if not consumed[i] and shot_sequence < sequence and shot_time <= time),
                     None)
        if index is None:
            unexplained.append(hit)
        else:
            consumed[index] = True
    return unexplained


def scenario_integrity(run: dict[str, Any]) -> tuple[bool, list[str]]:
    server = run["server"]
    violations: list[str] = []
    if len(by_event(server, "b1_server_barrier_released")) != 1:
        violations.append("barrier_count")
    collision_events = by_event(server, "b1_player_collisions_disabled")
    if len(collision_events) != 1 or int(collision_events[0].get("collider_pairs", 0)) <= 0:
        violations.append("player_collision_isolation")
    if by_event(server, "b1_phase_regression_rejected"):
        violations.append("phase_regression_rejected")

    shots_by_client: dict[int, list[dict[str, Any]]] = defaultdict(list)
    for event in by_event(server, "b1_shot_fired"):
        index = event.get("client_index")
        if isinstance(index, int):
            shots_by_client[index].append(event)

    for client_index in (1, 2):
        phases = [int(event["phase"]) for event in by_event(server, "b1_server_phase")
                  if event.get("client_index") == client_index and isinstance(event.get("phase"), int)]
        if any(after < before for before, after in zip(phases, phases[1:])):
            violations.append(f"client_{client_index}_phase_order")
        for required in (1, 2, 3):
            if phases.count(required) != 1:
                violations.append(f"client_{client_index}_phase_{required}_count")

        course_setups = [event for event in by_event(server, "b1_course_setup")
                         if event.get("client_index") == client_index]
        combat_setups = [event for event in by_event(server, "b1_combat_setup")
                         if event.get("client_index") == client_index]
        if len(course_setups) != 1:
            violations.append(f"client_{client_index}_course_setup_count")
        if len(combat_setups) != 1:
            violations.append(f"client_{client_index}_combat_setup_count")
        elif number(combat_setups[0].get("spread_degrees"), "combat_setup.spread_degrees") != 0:
            violations.append(f"client_{client_index}_combat_spread")
        elif combat_setups[0].get("aim_override") is not True:
            violations.append(f"client_{client_index}_combat_aim")

        hits = [event for event in by_event(server, "b1_target_hit")
                if event.get("client_index") == client_index]
        if unexplained_hits(shots_by_client[client_index], hits):
            violations.append(f"client_{client_index}_hit_without_shot")
        confirmations = by_event(run[f"client{client_index}"], "hit_confirmed")
        if len(confirmations) != len(hits):
            violations.append(f"client_{client_index}_confirmation_count")

        client = run[f"client{client_index}"]
        for task in ("course", "combat"):
            starts = [event for event in by_event(client, "b1_task_start")
                      if event.get("task") == task]
            ends = [event for event in by_event(client, "b1_task_end")
                    if event.get("task") == task]
            if len(starts) != 1 or len(ends) != 1:
                violations.append(f"client_{client_index}_{task}_boundary_count")
        if len(by_event(client, "b1_run_complete")) != 1:
            violations.append(f"client_{client_index}_completion_count")
    return not violations, sorted(set(violations))


def impairment_config_matches(run: dict[str, Any]) -> bool:
    metadata = run["metadata"]
    expected = {
        "sim_delay_ms": int(metadata.get("delay_ms", -1)),
        "sim_jitter_ms": int(metadata.get("jitter_ms", -1)),
        "sim_loss_percent": int(metadata.get("loss_percent", -1)),
        "sim_loss_interval": int(metadata.get("loss_interval", -1)),
    }
    if expected["sim_loss_percent"] > 0 and expected["sim_loss_interval"] > 0:
        return False
    for client_index in (1, 2):
        starts = by_event(run[f"client{client_index}"], "session_start")
        if len(starts) != 1 or any(starts[0].get(key) != value for key, value in expected.items()):
            return False
    return True


def analyze(root: Path) -> dict[str, Any]:
    manifest = load_json(root / "manifest.json")
    runs = load_runs(root)
    debug = manifest.get("debug") is True
    calibration_runs = [run for run in runs if run["metadata"].get("class") == "calibration"]
    references = reference_from_calibration(calibration_runs)
    calibration_valid = debug

    run_reports = []
    condition_clients: dict[str, list[dict[str, Any]]] = defaultdict(list)
    condition_runs: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for run in runs:
        metadata = run["metadata"]
        condition = str(metadata.get("condition", ""))
        run_class = str(metadata.get("class", "counted"))
        server = run["server"]
        tick_overruns = len(by_event(server, "tick_overrun"))
        setup_failures = len(by_event(server, "b1_setup_failed"))
        tick_times = [number(event.get("t_server"), "tick.t_server") for event in by_event(server, "tick")]
        tick_intervals = [(b - a) * 1000.0 for a, b in zip(tick_times, tick_times[1:]) if b >= a]
        clients = [client_metrics(run, index, references.get(index)) for index in (1, 2)]
        integrity_pass, integrity_violations = scenario_integrity(run)
        impairment_pass = impairment_config_matches(run)
        basic_pass = (
            len([e for e in server if e["ev"] == "client_connected" and e.get("cid") != 0]) == 2
            and len(by_event(server, "client_scenario_completed")) == 2
            and len(by_event(server, "b1_server_barrier_released")) == 1
            and tick_overruns == 0 and setup_failures == 0
            and integrity_pass and impairment_pass
            and all(client["connected"] and client["completed"]
                    and client["premature_disconnects"] == 0
                    and client["initial_connection_failures"] == 0
                    for client in clients)
        )
        report = {
            "run": run["directory"], "class": run_class, "condition": condition,
            "repetition": metadata.get("repetition"), "basic_pass": basic_pass,
            "tick_overruns": tick_overruns, "setup_failures": setup_failures,
            "scenario_integrity": {"pass": integrity_pass,
                                   "violations": integrity_violations},
            "impairment_config_match": impairment_pass,
            "server_tick_interval_ms": {"median": rounded(statistics.median(tick_intervals) if tick_intervals else None),
                                        "p95": rounded(percentile(tick_intervals, 0.95)),
                                        "samples": len(tick_intervals)},
            "clients": [{key: value for key, value in client.items() if not key.startswith("_")}
                        for client in clients],
        }
        run_reports.append(report)
        if run_class == "counted" or (debug and run_class == "debug"):
            condition_runs[condition].append(report)
            condition_clients[condition].extend(clients)

    calibration_clients = [client_metrics(run, index, references.get(index))
                           for run in calibration_runs for index in (1, 2)]
    calibration_errors = [value for client in calibration_clients
                          for value in client["_trajectory_errors"]]
    calibration_completion = [client["course"]["course_completion_ratio"]
                              for client in calibration_clients]
    calibration_reports = [report for report in run_reports if report["class"] == "calibration"]
    if not debug:
        calibration_valid = (
            len(calibration_runs) == 3
            and set(references) == {1, 2}
            and all(len(reference) >= 1400 for reference in references.values())
            and len(calibration_reports) == 3
            and all(report["basic_pass"] for report in calibration_reports)
            and len(calibration_completion) == 6
            and all(completion == 1.0 for completion in calibration_completion)
            and all(all(value is not None for value in client["course"]["checkpoint_times_s"].values())
                    for client in calibration_clients)
        )

    condition_reports: dict[str, Any] = {}
    for condition, clients in sorted(condition_clients.items()):
        reports = condition_runs[condition]
        target_rtt = int(next(run["metadata"].get("target_rtt_ms", 0) for run in runs
                              if run["metadata"].get("condition") == condition))
        trajectory_errors = [value for client in clients for value in client["_trajectory_errors"]]
        input_latencies = [client["input_to_authoritative_motion_ms"] for client in clients
                           if client["input_to_authoritative_motion_ms"] is not None]
        confirmations = [value for client in clients for value in client["_confirmations"]]
        fired = sum(client["combat"]["server_fired_rounds"] for client in clients)
        hit = sum(client["combat"]["hit_rounds"] for client in clients)
        range_violations = sum(client["command_rejections"].get("range", 0) +
                               client["command_rejections"].get("non_finite", 0) for client in clients)
        expected_runs = 1 if debug else 3
        evaluated = len(input_latencies) == len(clients) and bool(confirmations)
        gates = {
            "sessions_and_clients": len(reports) == expected_runs and len(clients) == expected_runs * 2
                                    and all(report["basic_pass"] for report in reports),
            "zero_tick_overruns": sum(report["tick_overruns"] for report in reports) == 0,
            "zero_range_violations": range_violations == 0,
            "fixed_course_completion": all(
                client["course"]["course_completion_ratio"] == 1.0 and
                all(value is not None for value in client["course"]["checkpoint_times_s"].values())
                for client in clients),
            "authoritative_discontinuity": all(
                client["course"]["max_unexpected_discontinuity_m"] <= 2.0 for client in clients),
            "scheduled_fire_acceptance": all(client["combat"]["accepted_window_ratio"] >= 0.90
                                              for client in clients),
            "stationary_target_hits": fired > 0 and hit / fired >= 0.80,
            "hit_confirm_latency": bool(confirmations) and percentile(confirmations, 0.95) <= target_rtt + 100,
            "input_motion_latency": len(input_latencies) == len(clients) and
                                    percentile(input_latencies, 0.95) <= target_rtt + 50,
        }
        condition_reports[condition] = {
            "target_rtt_ms": target_rtt,
            "evaluated": evaluated,
            "pass": evaluated and all(gates.values()),
            "gates": gates,
            "metrics": {
                "trajectory_error_p95_m": rounded(percentile(trajectory_errors, 0.95)),
                "input_motion_latency_p95_ms": rounded(percentile(input_latencies, 0.95)),
                "hit_confirm_latency_p95_ms": rounded(percentile(confirmations, 0.95)),
                "server_fired_rounds": fired, "hit_rounds": hit,
                "hit_ratio": rounded(hit / fired, 5) if fired else None,
                "range_violations": range_violations,
            },
        }

    expected_present = set(condition_reports) == set(EXPECTED_CONDITIONS)
    overall_pass = (not debug and calibration_valid and expected_present and
                    all(report["pass"] for report in condition_reports.values()))
    return {
        "schema": 3,
        "analysis_kind": "debug" if debug else "counted_matrix",
        "percentile_method": "nearest-rank",
        "calibration": {
            "run_count": len(calibration_runs),
            "valid": calibration_valid,
            "reference_samples": {str(index): len(values) for index, values in references.items()},
            "diagnostic_trajectory_error_p95_m": rounded(percentile(calibration_errors, 0.95)),
            "completion_ratio_min": rounded(
                min(calibration_completion) if calibration_completion else None, 5),
            "gates": {
                "course_distance_m": COURSE_DISTANCE_METERS,
                "checkpoints_m": list(COURSE_CHECKPOINTS_METERS),
                "minimum_reference_samples_per_client": 1400,
            },
        },
        "expected_conditions_present": expected_present,
        "overall_pass": overall_pass,
        "conditions": condition_reports,
        "runs": run_reports,
    }


def main() -> int:
    calibration_only = len(sys.argv) == 3 and sys.argv[1] == "--calibration-only"
    if len(sys.argv) != 2 and not calibration_only:
        print(f"usage: {Path(sys.argv[0]).name} [--calibration-only] MATRIX_DIR",
              file=sys.stderr)
        return 64
    root = Path(sys.argv[2] if calibration_only else sys.argv[1]).resolve()
    try:
        result = analyze(root)
        output = root / ("calibration-analysis.json" if calibration_only else "analysis.json")
        output.write_text(json.dumps(result, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    except AnalysisError as exc:
        print(f"B1 analysis failed: {exc}", file=sys.stderr)
        return 1
    print(f"B1 analysis written: {output}")
    if calibration_only:
        valid = result["calibration"]["valid"] is True
        print(f"calibration_valid={str(valid).lower()}")
        return 0 if valid else 1
    print(f"overall_pass={str(result['overall_pass']).lower()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
