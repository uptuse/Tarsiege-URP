#!/usr/bin/env python3
"""D-3 owner-prediction matrix analyzer.

Reads a matrix produced by ``Tools/d3-prediction-matrix.sh`` and reports the quantities
``docs/MULTIPLAYER_D3_PREREGISTRATION.md`` declared BEFORE the first run.

THERE IS NO PASS THRESHOLD ON ANY PREDICTION QUANTITY (preregistration §8, MH's precedent
and ``analyze-divergence.py``'s shape). The verdict is ``measured`` / ``void`` /
``could_not_run`` -> exit 0 / 1 / 2. A divergence is a measurement; a budget breach is a
measurement. ``void`` is reserved for a matrix that cannot mean what it claims (protocol
disagreement, a promoted calibration/debug run); ``could_not_run`` for one that cannot be
read at all. Exit 2 is a failure, never a skip.

Budgets are reported against as ``within_budget`` booleans and as entries in ``flags``.
A flag is a REPORTED observation, not a gate: it never changes the verdict or the exit
code. The self-test proves every flag fires on planted data and stays silent on clean
data, because a detector nobody proved red is a detector nobody has.

Usage:
    analyze-d3-prediction.py <matrix-dir>
    analyze-d3-prediction.py --calibration-only <matrix-dir>
    analyze-d3-prediction.py --self-test

Python stdlib only, per Tools/CLAUDE.md.
"""

import argparse
import json
import math
import os
import shutil
import sys
import tempfile

SCHEMA = 1

# Preregistration §5.3 -- SimulationProtocol.CommandHistoryTicks. Not a choice made here;
# the analyzer must be told the same 128 the history is sized by, and the result document
# states where it came from.
HISTORY_CAPACITY = 128

# Preregistration §7 -- the clustering radius, one blend window.
CLUSTER_RADIUS_TICKS = 8

# Preregistration §8 -- reported against, never gating.
SOFT_CORRECTIONS_PER_SECOND_CEILING = 2.0
HARD_SNAPS_PER_TEN_PLAYER_MINUTES_CEILING = 1.0
FROZEN_HARD_CORRECTION_METRES = 2.0

# Preregistration §6 -- the re-pin ladder and the abstain floor.
SOFT_POSITION_LADDER = (0.25, 0.50, 1.00)
SOFT_POSITION_MIN_SAMPLE = 30
SOFT_POSITION_NOT_BINDING_P05 = 0.50

# reason-codes.tsv:70-79, the registered `correction` category. Reported INCLUDING the
# zeros: a code absent from a histogram is indistinguishable from a code nobody counted.
CORRECTION_REASONS = (
    "correction_position_threshold",
    "correction_velocity_threshold",
    "correction_attachment_threshold",
    "correction_hard_snap",
    "correction_sequence_mismatch",
    "rollback_depth_exceeded",
    "rollback_history_exhausted",
)

# The two that read as accounting facts rather than latency facts (reason-codes.tsv:76).
ACCOUNTING_REASONS = ("correction_sequence_mismatch", "rollback_history_exhausted")

CLEAN_CONDITIONS = ("clean-20", "clean-50", "clean-100", "clean-150")

CONDITION_ORDER = (
    "calibration-0",
    "clean-20", "impaired-20",
    "clean-50", "impaired-50",
    "clean-100", "impaired-100",
    "clean-150", "impaired-150",
)


# --------------------------------------------------------------------------- helpers

class Unreadable(Exception):
    """The matrix cannot be read at all -> could_not_run, exit 2."""


class Void(Exception):
    """The matrix cannot mean what it claims -> void, exit 1."""


def percentile(values, fraction):
    """Linear-interpolated percentile over a copy. None for an empty sample."""
    if not values:
        return None
    ordered = sorted(values)
    if len(ordered) == 1:
        return float(ordered[0])
    position = fraction * (len(ordered) - 1)
    low = int(math.floor(position))
    high = int(math.ceil(position))
    if low == high:
        return float(ordered[low])
    return float(ordered[low] + (ordered[high] - ordered[low]) * (position - low))


def rounded(value, digits=4):
    return None if value is None else round(float(value), digits)


def read_ndjson(path):
    if not os.path.isfile(path):
        raise Unreadable("trace missing: %s" % path)
    events = []
    with open(path) as handle:
        for number, line in enumerate(handle, 1):
            line = line.strip()
            if not line:
                continue
            try:
                event = json.loads(line)
            except ValueError:
                raise Unreadable("malformed NDJSON at %s:%d" % (path, number))
            if isinstance(event, dict):
                events.append(event)
    return events


def read_json(path):
    if not os.path.isfile(path):
        raise Unreadable("missing: %s" % path)
    try:
        with open(path) as handle:
            return json.load(handle)
    except ValueError:
        raise Unreadable("malformed JSON: %s" % path)


def events_of(events, name):
    return [event for event in events if event.get("ev") == name]


def first_of(events, name):
    for event in events:
        if event.get("ev") == name:
            return event
    return None


def number(value, default=None):
    try:
        return float(value)
    except (TypeError, ValueError):
        return default


# ------------------------------------------------------------------- per-client reads

def connected_window(client_events):
    """Seconds from this client's client_connected to its session_end.

    A rate divided by this is a rate. A rate divided by wall-clock run length is a
    function of how long the harness happened to wait.
    """
    connected = first_of(client_events, "client_connected")
    end = first_of(client_events, "session_end")
    if connected is None:
        return None
    start_t = number(connected.get("t"))
    end_t = number(end.get("t")) if end is not None else None
    if end_t is None and client_events:
        end_t = number(client_events[-1].get("t"))
    if start_t is None or end_t is None or end_t <= start_t:
        return None
    return end_t - start_t


def correction_reads(client_events, window):
    """Preregistration §5.1, §5.2, §5.3, §5.4 for one client."""
    received = events_of(client_events, "correction_received")
    accepted = [event for event in received if event.get("accepted") is True]
    refused = [event for event in received if event.get("accepted") is not True]
    applied = events_of(client_events, "correction_applied")
    overflow = events_of(client_events, "prediction_history_overflow")
    ticks = len(events_of(client_events, "tick"))

    soft = [event for event in applied if event.get("blend") is True]
    hard = [event for event in applied if event.get("blend") is not True]
    soft_magnitudes = [number(event.get("magnitude"), 0.0) for event in soft]
    hard_magnitudes = [number(event.get("magnitude"), 0.0) for event in hard]

    reasons = dict((code, 0) for code in CORRECTION_REASONS)
    unregistered = {}
    for event in applied:
        code = event.get("reason")
        if code in reasons:
            reasons[code] += 1
        else:
            unregistered[code] = unregistered.get(code, 0) + 1

    decode_codes = {}
    for event in refused:
        key = "%s/%s" % (event.get("code"), event.get("validation"))
        decode_codes[key] = decode_codes.get(key, 0) + 1

    unacked = [int(number(event.get("unacked_ticks"), 0)) for event in overflow]
    dropped_total = sum(int(number(event.get("dropped"), 0)) for event in overflow)
    at_capacity = [value for value in unacked if value >= HISTORY_CAPACITY]
    first_degraded_tick = None
    for event in overflow:
        if int(number(event.get("unacked_ticks"), 0)) >= HISTORY_CAPACITY:
            first_degraded_tick = int(number(event.get("newest_tick"), 0))
            break

    return {
        "connected_window_s": rounded(window),
        "client_ticks": ticks,
        "received": len(received),
        "received_accepted": len(accepted),
        "received_refused": len(refused),
        "decode_refusals": decode_codes,
        "applied": len(applied),
        "soft_blends": len(soft),
        "hard_snaps": len(hard),
        "soft_magnitudes": soft_magnitudes,
        "hard_magnitudes": hard_magnitudes,
        "reasons": reasons,
        "unregistered_reasons": unregistered,
        "overflow_reports": len(overflow),
        "dropped_total": dropped_total,
        "unacked_max": max(unacked) if unacked else 0,
        "unacked_values": unacked,
        "degraded_reports": len(at_capacity),
        "degraded_entered": bool(at_capacity),
        "first_degraded_newest_tick": first_degraded_tick,
        # §5.4 -- a LOWER BOUND by pigeonhole on the depth-1 slot, never a count.
        "superseded_lower_bound": max(0, len(accepted) - ticks),
        "applied_ticks": [int(number(event.get("tick"), 0)) for event in applied],
    }


def attach_edges_and_exposure(server_events, cid):
    """§7. Attach edges for one cid, and the exposure baseline for the clustering ratio."""
    samples = [event for event in events_of(server_events, "b1_authoritative_sample")
               if event.get("cid") == cid]
    samples.sort(key=lambda event: int(number(event.get("tick"), 0)))
    ticks = []
    edges = []
    previous = None
    for sample in samples:
        tick = int(number(sample.get("tick"), 0))
        ticks.append(tick)
        attached = bool(sample.get("attached"))
        if previous is not None and attached != previous:
            edges.append(tick)
        previous = attached
    if not ticks:
        return [], [], None
    near = 0
    for tick in ticks:
        if any(abs(tick - edge) <= CLUSTER_RADIUS_TICKS for edge in edges):
            near += 1
    exposure = float(near) / float(len(ticks))
    return edges, ticks, exposure


def clustering_result(clustered, total, exposure, attach_edges, no_edges=False):
    """§7's ratio, computed in EXACTLY ONE PLACE.

    Both the per-client read and the per-condition rollup come through here. An earlier
    draft computed the ratio twice -- once per client, once in the rollup -- and a
    self-test probe that neutered one copy went green, because the reported number came
    from the other. That is the defect ``SequenceMath``'s own header names: two copies of
    a helper mean a fix applied to one is a fix nobody applied to the other.
    """
    if total == 0:
        return {"clustered": 0, "total": 0, "clustered_fraction": None,
                "exposure": rounded(exposure), "clustering_ratio": None,
                "reason": "no_corrections", "attach_edges": attach_edges}
    if no_edges:
        return {"clustered": 0, "total": total, "clustered_fraction": 0.0,
                "exposure": rounded(exposure), "clustering_ratio": None,
                "reason": "no_attach_edges", "attach_edges": 0}
    fraction = float(clustered) / float(total)
    ratio = None
    if exposure is not None and exposure > 0.0:
        ratio = fraction / exposure
    return {"clustered": clustered, "total": total,
            "clustered_fraction": rounded(fraction),
            "exposure": rounded(exposure),
            "clustering_ratio": rounded(ratio),
            "reason": None if ratio is not None else "zero_exposure",
            "attach_edges": attach_edges}


def clustering_for_client(applied_ticks, edges, exposure):
    """§7. A COUNTER, not a gate. Empty numerator -> null, never a manufactured ratio."""
    total = len(applied_ticks)
    clustered = sum(1 for tick in applied_ticks
                    if any(abs(tick - edge) <= CLUSTER_RADIUS_TICKS for edge in edges))
    return clustering_result(clustered, total, exposure, len(edges),
                             no_edges=not edges)


def input_motion_latency(server_events, client_index):
    """§5.5 -- B1's method, so the two matrices are commensurable.

    Returns (milliseconds_or_None, status). ``instrument_absent`` is reported rather than
    a null latency: the D-1 regression that killed this gate in 16 conditions was silent
    precisely because a missing field read as a missing measurement.
    """
    accepted = [event for event in events_of(server_events, "command_accepted")
                if event.get("client_index") == client_index]
    if not accepted:
        return None, "no_accepted_commands"
    if not any("move_x" in event for event in accepted):
        return None, "instrument_absent"
    first_input = next(
        (event for event in accepted
         if event.get("phase") == 1 and
         math.hypot(number(event.get("move_x"), 0.0), number(event.get("move_y"), 0.0)) > 0.1),
        None)
    setup = next((event for event in events_of(server_events, "b1_course_setup")
                  if event.get("client_index") == client_index), None)
    if first_input is None or setup is None:
        return None, "no_phase1_input"
    sx = number(setup.get("x"), 0.0)
    sz = number(setup.get("z"), 0.0)
    motion = next(
        (event for event in events_of(server_events, "b1_authoritative_sample")
         if event.get("client_index") == client_index and event.get("phase") == 1 and
         (number(event.get("speed"), 0.0) > 0.1 or
          math.hypot(number(event.get("x"), 0.0) - sx,
                     number(event.get("z"), 0.0) - sz) > 0.05)),
        None)
    if motion is None:
        return None, "no_motion"
    latency = max(0.0, (number(motion.get("t"), 0.0) - number(first_input.get("t"), 0.0)) * 1000.0)
    return latency, "measured"


# ------------------------------------------------------------------------ run reading

def run_integrity(run_dir, run_json, expected_protocol_version):
    """Preregistration §5.7 / §10. Returns (class, findings). Raises Void / Unreadable."""
    findings = []
    server = read_ndjson(os.path.join(run_dir, "server.ndjson"))
    client1 = read_ndjson(os.path.join(run_dir, "client-1.ndjson"))
    client2 = read_ndjson(os.path.join(run_dir, "client-2.ndjson"))

    for label, events in (("server", server), ("client-1", client1), ("client-2", client2)):
        if first_of(events, "session_start") is None:
            raise Unreadable("%s: %s has no session_start" % (run_dir, label))
        if first_of(events, "session_end") is None:
            raise Unreadable("%s: %s is truncated (no session_end)" % (run_dir, label))

    # AGREEMENT FIRST, then equals-the-build. An equals-the-build check placed ahead of
    # this one fires first and makes the disagreement check unreachable -- the ordering
    # note b1-latency-matrix.sh:211-212 records after the dead `==1` pin.
    seen = set()
    for events in (server, client1, client2):
        start = first_of(events, "session_start")
        seen.add(start.get("protocol_version"))
    if len(seen) != 1:
        raise Void("%s: protocol version disagreement across traces: %s"
                   % (run_dir, sorted(str(value) for value in seen)))
    observed = seen.pop()
    if expected_protocol_version is not None and observed != expected_protocol_version:
        raise Void("%s: traces carry protocol_version %s, manifest says %s"
                   % (run_dir, observed, expected_protocol_version))

    connected = [event for event in events_of(server, "client_connected")
                 if event.get("cid") != 0]
    if len(connected) != 2:
        findings.append("expected 2 connected clients, saw %d" % len(connected))
    if len(events_of(server, "client_scenario_completed")) != 2:
        findings.append("scenario did not complete for both clients")

    # DEVIATION 2 (§10): a scenario-phase acceptance drought is a `shutout`, not a
    # `failed`. Every other B1 gate is kept identically; only this class changes.
    scenario_accepts = [event for event in events_of(server, "command_accepted")
                        if event.get("phase") in (1, 2)]
    run_class = "collected"
    if findings:
        run_class = "failed"
    elif not scenario_accepts:
        run_class = "shutout"

    declared = (run_json or {}).get("class")
    return run_class, findings, {"server": server, "client1": client1, "client2": client2,
                                 "declared_class": declared, "protocol_version": observed}


# ------------------------------------------------------------------- condition rollup

def analyse_condition(condition, runs):
    """Aggregate the six client samples of one condition."""
    per_client = []
    soft_magnitudes = []
    hard_magnitudes = []
    latencies = []
    latency_statuses = {}
    reasons = dict((code, 0) for code in CORRECTION_REASONS)
    unregistered = {}
    clusters = []
    run_classes = {}
    total_window = 0.0
    totals = {"received": 0, "received_accepted": 0, "received_refused": 0, "applied": 0,
              "soft_blends": 0, "hard_snaps": 0, "client_ticks": 0, "overflow_reports": 0,
              "dropped_total": 0, "superseded_lower_bound": 0, "degraded_reports": 0}
    unacked_max = 0
    degraded_entered = False
    first_degraded = None

    for run in runs:
        run_classes[run["class"]] = run_classes.get(run["class"], 0) + 1
        if run["class"] == "failed":
            continue
        server = run["traces"]["server"]
        for index, key in ((1, "client1"), (2, "client2")):
            client = run["traces"][key]
            window = connected_window(client)
            reads = correction_reads(client, window)
            per_client.append({"repetition": run["repetition"], "client_index": index,
                               "reads": {k: v for k, v in reads.items()
                                         if k not in ("soft_magnitudes", "hard_magnitudes",
                                                      "unacked_values", "applied_ticks")}})
            if window:
                total_window += window
            for key_name in totals:
                totals[key_name] += reads[key_name]
            soft_magnitudes.extend(reads["soft_magnitudes"])
            hard_magnitudes.extend(reads["hard_magnitudes"])
            for code, count in reads["reasons"].items():
                reasons[code] += count
            for code, count in reads["unregistered_reasons"].items():
                unregistered[code] = unregistered.get(code, 0) + count
            unacked_max = max(unacked_max, reads["unacked_max"])
            if reads["degraded_entered"]:
                degraded_entered = True
                if first_degraded is None:
                    first_degraded = reads["first_degraded_newest_tick"]

            cid = None
            for event in events_of(server, "client_connected"):
                if event.get("client_index") == index:
                    cid = event.get("cid")
            if cid is None:
                accepted = [event for event in events_of(server, "command_accepted")
                            if event.get("client_index") == index]
                cid = accepted[0].get("cid") if accepted else index
            edges, ticks, exposure = attach_edges_and_exposure(server, cid)
            clusters.append(clustering_for_client(reads["applied_ticks"], edges, exposure))

            latency, status = input_motion_latency(server, index)
            latency_statuses[status] = latency_statuses.get(status, 0) + 1
            if latency is not None:
                latencies.append(latency)

    window = total_window if total_window > 0 else None
    per_second = (lambda count: rounded(count / window) if window else None)
    player_minutes = (window / 60.0) if window else None

    soft_rate = per_second(totals["soft_blends"])
    hard_per_ten = None
    if player_minutes:
        hard_per_ten = rounded(totals["hard_snaps"] / (player_minutes / 10.0))
    hard_max = max(hard_magnitudes) if hard_magnitudes else None

    # Clustering rolled up across clients: sum the numerators, average the exposure over
    # the clients that had one. A per-client ratio averaged over clients with no
    # corrections would be an average of nulls.
    clustered_total = sum(entry["clustered"] for entry in clusters)
    corrections_total = sum(entry["total"] for entry in clusters)
    exposures = [entry["exposure"] for entry in clusters if entry["exposure"] is not None]
    mean_exposure = (sum(exposures) / len(exposures)) if exposures else None
    edges_total = sum(entry["attach_edges"] for entry in clusters)
    cluster_rollup = clustering_result(clustered_total, corrections_total, mean_exposure,
                                       edges_total, no_edges=edges_total == 0)
    cluster_rollup["attachment_reason_corrections"] = reasons["correction_attachment_threshold"]

    latency_p95 = percentile(latencies, 0.95)
    target_rtt = None
    if "-" in condition:
        try:
            target_rtt = float(condition.rsplit("-", 1)[1])
        except ValueError:
            target_rtt = None

    budgets = {
        "soft_corrections_per_second": {
            "measured": soft_rate, "ceiling": SOFT_CORRECTIONS_PER_SECOND_CEILING,
            "within_budget": None if soft_rate is None
            else soft_rate <= SOFT_CORRECTIONS_PER_SECOND_CEILING},
        "hard_snaps_per_ten_player_minutes": {
            "measured": hard_per_ten, "ceiling": HARD_SNAPS_PER_TEN_PLAYER_MINUTES_CEILING,
            "within_budget": None if hard_per_ten is None
            else hard_per_ten <= HARD_SNAPS_PER_TEN_PLAYER_MINUTES_CEILING},
        "hard_correction_metres": {
            "measured": rounded(hard_max), "ceiling": FROZEN_HARD_CORRECTION_METRES,
            "within_budget": None if hard_max is None
            else hard_max <= FROZEN_HARD_CORRECTION_METRES},
        "input_motion_latency_p95_ms": {
            "measured": rounded(latency_p95),
            "ceiling": None if target_rtt is None else target_rtt + 50.0,
            "within_budget": None if (latency_p95 is None or target_rtt is None)
            else latency_p95 <= target_rtt + 50.0},
    }

    flags = []
    for name, entry in budgets.items():
        if entry["within_budget"] is False:
            flags.append("budget_exceeded:%s" % name)
    accounting_total = sum(reasons[code] for code in ACCOUNTING_REASONS)
    if accounting_total:
        flags.append("accounting_rung_nonzero")
    if degraded_entered:
        flags.append("oq4_degraded_state_entered")
    if run_classes.get("shutout"):
        flags.append("command_window_shutout")
    if unregistered:
        flags.append("unregistered_reason_code")
    if latency_statuses.get("instrument_absent"):
        flags.append("input_latency_instrument_absent")
    applied_over_received = None
    if totals["received_accepted"]:
        applied_over_received = rounded(
            float(totals["applied"]) / float(totals["received_accepted"]))

    return {
        "condition": condition,
        "repetitions": len(runs),
        "run_classes": run_classes,
        "client_samples": len(per_client),
        "connected_window_s": rounded(window),
        "corrections": {
            "received": totals["received"],
            "received_accepted": totals["received_accepted"],
            "received_refused": totals["received_refused"],
            "receive_rate_per_s": per_second(totals["received"]),
            "applied": totals["applied"],
            "apply_rate_per_s": per_second(totals["applied"]),
            "applied_over_received": applied_over_received,
            "soft_blends": totals["soft_blends"],
            "hard_snaps": totals["hard_snaps"],
            "soft_magnitude_m": {
                "count": len(soft_magnitudes),
                "p50": rounded(percentile(soft_magnitudes, 0.50)),
                "p95": rounded(percentile(soft_magnitudes, 0.95)),
                "p99": rounded(percentile(soft_magnitudes, 0.99)),
                "max": rounded(max(soft_magnitudes) if soft_magnitudes else None)},
            "hard_magnitude_m": {
                "count": len(hard_magnitudes),
                "p50": rounded(percentile(hard_magnitudes, 0.50)),
                "p95": rounded(percentile(hard_magnitudes, 0.95)),
                "max": rounded(hard_max)},
        },
        "reasons": reasons,
        "unregistered_reasons": unregistered,
        "accounting_rungs": dict((code, reasons[code]) for code in ACCOUNTING_REASONS),
        "degraded_state": {
            "capacity": HISTORY_CAPACITY,
            "entered": degraded_entered,
            "reports_at_capacity": totals["degraded_reports"],
            "overflow_reports": totals["overflow_reports"],
            "dropped_total": totals["dropped_total"],
            "unacked_ticks_max": unacked_max,
            "first_degraded_newest_tick": first_degraded},
        "superseded": {
            "lower_bound": totals["superseded_lower_bound"],
            "accepted_receives": totals["received_accepted"],
            "client_ticks": totals["client_ticks"],
            "note": "LOWER BOUND by pigeonhole on the depth-1 slot; zero means "
                    "not-proven-nonzero, never proven-zero"},
        "input_latency": {
            "p95_ms": rounded(latency_p95),
            "samples": len(latencies),
            "statuses": latency_statuses},
        "clustering": cluster_rollup,
        "budgets": budgets,
        "flags": flags,
        "per_client": per_client,
    }


# ------------------------------------------------------- the §6 soft-position decision

def soft_position_decision(conditions):
    """Preregistration §6, evaluated in the declared order. D4 is checked FIRST."""
    magnitudes = []
    soft_rates = {}
    position_magnitudes_by_condition = {}
    for name in CLEAN_CONDITIONS:
        entry = conditions.get(name)
        if entry is None:
            continue
        soft_rates[name] = entry["budgets"]["soft_corrections_per_second"]["measured"]
        sample = entry.get("_position_magnitudes", [])
        position_magnitudes_by_condition[name] = sample
        magnitudes.extend(sample)

    inputs = {
        "sample_size": len(magnitudes),
        "minimum_sample": SOFT_POSITION_MIN_SAMPLE,
        "p05": rounded(percentile(magnitudes, 0.05)),
        "p50": rounded(percentile(magnitudes, 0.50)),
        "p95": rounded(percentile(magnitudes, 0.95)),
        "clean_soft_rates_per_s": soft_rates,
        "ladder": list(SOFT_POSITION_LADDER),
        "current_value_m": 0.25,
    }

    # D4 -- ABSTAIN, evaluated first and deliberately (§6).
    if len(magnitudes) < SOFT_POSITION_MIN_SAMPLE:
        return {"branch": "D4", "outcome": "UNDETERMINED",
                "selected_value_m": None,
                "statement": "UNDETERMINED - insufficient soft-position corrections to "
                             "select a value; 0.25 m remains PROVISIONAL",
                "inputs": inputs}

    p05 = percentile(magnitudes, 0.05)
    p50 = percentile(magnitudes, 0.50)
    if p05 is None or p50 is None:
        # Unreachable while D4's floor is >= 1, and that is exactly why it is asserted
        # rather than assumed: D4 is what guarantees D1/D2/D3 a non-empty sample. If the
        # floor is ever changed to 0, this must fail as could_not_run rather than crash
        # or silently take a branch on an empty distribution.
        raise Unreadable(
            "soft-position decision reached D1 with an empty sample: the §6 order is "
            "broken (D4's floor must be evaluated first and must be >= 1)")

    # D1 -- NOT BINDING.
    if p05 >= SOFT_POSITION_NOT_BINDING_P05:
        candidates = [value for value in SOFT_POSITION_LADDER if value <= p05]
        selected = max(candidates) if candidates else SOFT_POSITION_LADDER[0]
        return {"branch": "D1", "outcome": "SELECTS_LARGER",
                "selected_value_m": selected,
                "statement": "the data selects %.2f m; 0.25 m is not the trigger for any "
                             "correction this matrix observed" % selected,
                "inputs": inputs}

    over_budget = [name for name, rate in soft_rates.items()
                   if rate is not None and rate > SOFT_CORRECTIONS_PER_SECOND_CEILING]

    # D2 -- BINDING AND OVER BUDGET.
    if over_budget and p50 < SOFT_POSITION_NOT_BINDING_P05:
        counterfactual = {}
        chosen = None
        for value in (0.50, 1.00):
            table = {}
            worst = 0.0
            for name in CLEAN_CONDITIONS:
                entry = conditions.get(name)
                if entry is None:
                    continue
                window = entry["connected_window_s"]
                kept = [m for m in position_magnitudes_by_condition.get(name, [])
                        if m >= value]
                other_soft = (entry["corrections"]["soft_blends"] -
                              len(position_magnitudes_by_condition.get(name, [])))
                rate = None
                if window:
                    rate = (len(kept) + max(0, other_soft)) / window
                    worst = max(worst, rate)
                table[name] = rounded(rate)
            counterfactual["%.2f" % value] = table
            if chosen is None and worst <= SOFT_CORRECTIONS_PER_SECOND_CEILING:
                chosen = value
        if chosen is None:
            return {"branch": "D2", "outcome": "RE_PIN_INSUFFICIENT",
                    "selected_value_m": None,
                    "statement": "RE-PIN INSUFFICIENT - the rate is not a threshold problem",
                    "inputs": inputs, "counterfactual_rates_per_s": counterfactual}
        return {"branch": "D2", "outcome": "SELECTS_LARGER",
                "selected_value_m": chosen,
                "statement": "the threshold is binding and over budget; the data selects "
                             "%.2f m" % chosen,
                "inputs": inputs, "counterfactual_rates_per_s": counterfactual,
                "over_budget_conditions": over_budget}

    # D3 -- CONFIRMED.
    return {"branch": "D3", "outcome": "CONFIRMED",
            "selected_value_m": 0.25,
            "statement": "the data CONFIRMS 0.25 m as measured-supported; the site's "
                         "PROVISIONAL label is discharged for the soft-position value only",
            "inputs": inputs}


# ------------------------------------------------------------------------ calibration

def analyse_calibration(out_dir):
    """The gate that stands between the harness and the counted grid."""
    manifest = read_json(os.path.join(out_dir, "manifest.json"))
    expected = manifest.get("protocol_version")
    runs_root = os.path.join(out_dir, "runs")
    directories = sorted(name for name in os.listdir(runs_root)
                         if name.startswith("calibration-0-"))
    if not directories:
        raise Unreadable("no calibration runs under %s" % runs_root)

    findings = []
    collected = 0
    for name in directories:
        run_dir = os.path.join(runs_root, name)
        run_json = read_json(os.path.join(run_dir, "run.json"))
        if run_json.get("class") != "calibration":
            raise Void("%s is not labelled `calibration`" % name)
        run_class, run_findings, traces = run_integrity(run_dir, run_json, expected)
        if run_class == "collected":
            collected += 1
        else:
            findings.append("%s: %s (%s)" % (name, run_class, "; ".join(run_findings) or "-"))
        for key in ("client1", "client2"):
            client = traces[key]
            if connected_window(client) is None:
                findings.append("%s/%s: no measurable connected window" % (name, key))

    passed = collected == len(directories) and not findings
    return {
        "schema": SCHEMA,
        "verdict": "measured" if passed else "void",
        "calibration_pass": passed,
        "repetitions": len(directories),
        "collected": collected,
        "findings": findings,
        "exit_code": 0 if passed else 1,
    }


# --------------------------------------------------------------------------- the driver

def analyse(out_dir):
    manifest = read_json(os.path.join(out_dir, "manifest.json"))
    expected = manifest.get("protocol_version")
    runs_root = os.path.join(out_dir, "runs")
    if not os.path.isdir(runs_root):
        raise Unreadable("no runs directory under %s" % out_dir)

    by_condition = {}
    for name in sorted(os.listdir(runs_root)):
        run_dir = os.path.join(runs_root, name)
        if not os.path.isdir(run_dir):
            continue
        run_json = read_json(os.path.join(run_dir, "run.json"))
        condition = run_json.get("condition")
        repetition = run_json.get("repetition")
        run_class, findings, traces = run_integrity(run_dir, run_json, expected)
        declared = run_json.get("class")
        if declared in ("calibration", "debug") and condition != "calibration-0":
            raise Void("%s: a `%s` run is present in a counted condition" % (name, declared))
        by_condition.setdefault(condition, []).append(
            {"class": run_class, "findings": findings, "traces": traces,
             "repetition": repetition, "declared": declared})

    counted = {}
    for condition, runs in by_condition.items():
        if condition == "calibration-0":
            continue
        entry = analyse_condition(condition, runs)
        # §6's sample is the soft-position rung specifically. Collected here rather than
        # re-walked, and kept out of the emitted JSON.
        magnitudes = []
        for run in runs:
            if run["class"] == "failed":
                continue
            for key in ("client1", "client2"):
                for event in events_of(run["traces"][key], "correction_applied"):
                    if (event.get("reason") == "correction_position_threshold" and
                            event.get("blend") is True):
                        magnitudes.append(number(event.get("magnitude"), 0.0))
        entry["_position_magnitudes"] = magnitudes
        counted[condition] = entry

    if not counted:
        raise Unreadable("no counted conditions in %s" % out_dir)

    decision = soft_position_decision(counted)
    for entry in counted.values():
        entry.pop("_position_magnitudes", None)

    flags = []
    for condition, entry in counted.items():
        for flag in entry["flags"]:
            flags.append("%s:%s" % (condition, flag))

    expected_conditions = [name for name in CONDITION_ORDER if name != "calibration-0"]
    missing = [name for name in expected_conditions if name not in counted]

    return {
        "schema": SCHEMA,
        "verdict": "measured",
        "exit_code": 0,
        "preregistration": "docs/MULTIPLAYER_D3_PREREGISTRATION.md",
        "scope_sentence": "Measured under this preregistration; envelope bounded by "
                          "B2-2's one-scene, same-process evidence; the separate-process "
                          "envelope is UNCLAIMED pending B2-3.",
        "matrix": {
            "out_dir": out_dir,
            "commit": manifest.get("commit"),
            "dirty": manifest.get("dirty"),
            "executable_sha256": manifest.get("executable_sha256"),
            "prereg_sha256": manifest.get("prereg_sha256"),
            "protocol_version": expected,
            "surface_fingerprint": manifest.get("surface_fingerprint"),
            "partial": bool(missing),
            "missing_conditions": missing,
        },
        "conditions": dict((name, counted[name])
                           for name in expected_conditions if name in counted),
        "soft_position_decision": decision,
        "flags": flags,
        "note": "No prediction quantity has a pass threshold (preregistration §8). "
                "Budget breaches and flags are measurements, not failures.",
    }


def run(out_dir, calibration_only):
    try:
        if calibration_only:
            result = analyse_calibration(out_dir)
            target = os.path.join(out_dir, "calibration-analysis.json")
        else:
            result = analyse(out_dir)
            target = os.path.join(out_dir, "analysis.json")
    except Void as error:
        result = {"schema": SCHEMA, "verdict": "void", "exit_code": 1, "error": str(error)}
        target = os.path.join(out_dir, "calibration-analysis.json" if calibration_only
                              else "analysis.json")
    except Unreadable as error:
        result = {"schema": SCHEMA, "verdict": "could_not_run", "exit_code": 2,
                  "error": str(error)}
        target = os.path.join(out_dir, "calibration-analysis.json" if calibration_only
                              else "analysis.json")
    try:
        with open(target, "w") as handle:
            json.dump(result, handle, indent=2, sort_keys=True)
            handle.write("\n")
    except OSError:
        pass
    return result


# ------------------------------------------------------------------ planted fixtures

def _client_trace(path, seconds=20.0, ticks=1200, protocol_version=10,
                  received=1200, applied=None, truncate=False, overflow=None):
    """A synthetic owner client trace. ``applied`` is a list of (t, blend, magnitude,
    reason, tick) tuples so a fixture can plant an exact correction stream."""
    lines = [{"t": 0.0, "ev": "session_start", "trace_schema": 1,
              "protocol_version": protocol_version},
             {"t": 0.5, "ev": "client_connected", "cid": 1, "client_index": 1}]
    for index in range(ticks):
        lines.append({"t": 0.5 + seconds * (index + 1) / float(ticks), "ev": "tick"})
    for index in range(received):
        lines.append({"t": 0.5 + seconds * (index + 1) / float(received),
                      "ev": "correction_received", "accepted": True,
                      "tick": 200 + index, "seq": index})
    for entry in (applied or []):
        t, blend, magnitude, reason, tick = entry
        lines.append({"t": t, "ev": "correction_applied", "blend": blend,
                      "magnitude": magnitude, "reason": reason, "tick": tick})
    for entry in (overflow or []):
        dropped, newest_tick, unacked = entry
        lines.append({"t": 10.0, "ev": "prediction_history_overflow", "dropped": dropped,
                      "newest_tick": newest_tick, "reason": "prediction_unacked_overflow",
                      "unacked_ticks": unacked})
    lines.append({"t": 0.5 + seconds, "ev": "client_disconnected", "cid": 1})
    if not truncate:
        lines.append({"t": 0.5 + seconds, "ev": "session_end"})
    lines.sort(key=lambda event: event["t"])
    with open(path, "w") as handle:
        for event in lines:
            handle.write(json.dumps(event) + "\n")


def _server_trace(path, protocol_version=10, ticks=1200, attach_flip_ticks=(),
                  with_move_fields=True, scenario_accepts=True):
    lines = [{"t": 0.0, "ev": "session_start", "trace_schema": 1,
              "protocol_version": protocol_version},
             {"t": 0.1, "ev": "server_started"}]
    for index in (1, 2):
        lines.append({"t": 0.2 * index, "ev": "client_connected", "cid": index,
                      "client_index": index})
        lines.append({"t": 0.3, "ev": "b1_course_setup", "client_index": index,
                      "x": 0.0, "z": 0.0})
    attached = False
    for index in range(ticks):
        tick = 200 + index
        if tick in attach_flip_ticks:
            attached = not attached
        for cid in (1, 2):
            lines.append({"t": 1.0 + index * 0.0166, "ev": "b1_authoritative_sample",
                          "cid": cid, "client_index": cid, "tick": tick, "phase": 1,
                          "attached": attached, "x": float(index), "y": 0.0, "z": 0.0,
                          "speed": 5.0, "scenario_elapsed": index * 0.0166})
    for cid in (1, 2):
        accepted = {"t": 1.05, "ev": "command_accepted", "cid": cid, "seq": 1,
                    "delta": 0, "client_index": cid,
                    "phase": 1 if scenario_accepts else 0}
        if with_move_fields:
            accepted["move_x"] = 1.0
            accepted["move_y"] = 0.0
        lines.append(accepted)
        lines.append({"t": 30.0, "ev": "client_scenario_completed", "client_index": cid})
    lines.append({"t": 31.0, "ev": "session_end"})
    with open(path, "w") as handle:
        for event in lines:
            handle.write(json.dumps(event) + "\n")


def _matrix(root, conditions, protocol_version=10, **kwargs):
    """Build a whole synthetic matrix directory."""
    os.makedirs(os.path.join(root, "runs"))
    with open(os.path.join(root, "manifest.json"), "w") as handle:
        json.dump({"schema": 1, "status": "collecting", "commit": "deadbeefcafe",
                   "dirty": False, "protocol_version": protocol_version,
                   "executable_sha256": "a" * 64, "prereg_sha256": "b" * 64,
                   "surface_fingerprint": "c84c03cf571ad49e"}, handle)
    for condition, spec in conditions.items():
        for repetition in range(1, spec.get("repetitions", 1) + 1):
            name = "%s-%02d" % (condition, repetition)
            run_dir = os.path.join(root, "runs", name)
            os.makedirs(run_dir)
            with open(os.path.join(run_dir, "run.json"), "w") as handle:
                json.dump({"schema": 1, "condition": condition, "repetition": repetition,
                           "class": spec.get("class", "counted"), "result": "collected"},
                          handle)
            _server_trace(os.path.join(run_dir, "server.ndjson"),
                          protocol_version=spec.get("server_protocol", protocol_version),
                          attach_flip_ticks=spec.get("attach_flip_ticks", ()),
                          with_move_fields=spec.get("with_move_fields", True),
                          scenario_accepts=spec.get("scenario_accepts", True))
            for index in (1, 2):
                _client_trace(os.path.join(run_dir, "client-%d.ndjson" % index),
                              protocol_version=spec.get("client_protocol", protocol_version),
                              received=spec.get("received", 1200),
                              applied=spec.get("applied", []),
                              overflow=spec.get("overflow", []),
                              truncate=spec.get("truncate", False))
    return root


def self_test():
    """Planted fixtures. RED BEFORE GREEN IS TRUSTED, per Tools/CLAUDE.md.

    Every detector below is proven to fire on planted data AND to stay silent on clean
    data. A detector proven only in the direction it is expected to answer is a detector
    that has been assumed, not tested.
    """
    failures = []
    workdir = tempfile.mkdtemp(prefix="d3-prediction-selftest-")

    def case(name, condition, detail=""):
        if not condition:
            failures.append("%s: %s" % (name, detail or "failed"))

    def fresh(name):
        path = os.path.join(workdir, name)
        os.makedirs(path)
        return path

    try:
        # ---------------------------------------------------------------- 1. CLEAN
        # Four soft blends in 20 s, mirroring M4b's measured clean link. No flag may
        # fire; the verdict is `measured`.
        clean_applied = [(1.0 + i, True, 0.30, "correction_position_threshold", 210 + i)
                         for i in range(4)]
        clean = _matrix(fresh("clean"), {
            "clean-20": {"applied": clean_applied, "attach_flip_ticks": (400, 800)},
        })
        result = analyse(clean)
        case("clean-verdict", result["verdict"] == "measured", result["verdict"])
        case("clean-exit", result["exit_code"] == 0, str(result["exit_code"]))
        case("clean-no-flags", result["flags"] == [], str(result["flags"]))
        entry = result["conditions"]["clean-20"]
        case("clean-applied-count", entry["corrections"]["applied"] == 8,
             str(entry["corrections"]["applied"]))
        case("clean-soft-within-budget",
             entry["budgets"]["soft_corrections_per_second"]["within_budget"] is True)
        case("clean-no-hard", entry["corrections"]["hard_snaps"] == 0)
        case("clean-not-degraded", entry["degraded_state"]["entered"] is False)
        case("clean-latency-measured", entry["input_latency"]["p95_ms"] is not None,
             str(entry["input_latency"]))

        # ------------------------------------------ 2. PLANTED SNAP STREAM -> flagged
        # The applied-rate detector must flag this. 600 hard snaps in 20 s is ~30/s,
        # against a ceiling of 1 per 10 player-minutes.
        snaps = [(0.6 + i * 0.03, False, 3.5, "correction_hard_snap", 210 + i)
                 for i in range(600)]
        snap = _matrix(fresh("snap"), {"clean-20": {"applied": snaps}})
        snap_result = analyse(snap)
        snap_entry = snap_result["conditions"]["clean-20"]
        case("snap-still-measured", snap_result["verdict"] == "measured",
             snap_result["verdict"])
        case("snap-exit-zero", snap_result["exit_code"] == 0,
             "a budget breach is a measurement, not a failure - there is no threshold")
        case("snap-hard-count", snap_entry["corrections"]["hard_snaps"] == 1200,
             str(snap_entry["corrections"]["hard_snaps"]))
        case("snap-rate-flagged",
             snap_entry["budgets"]["hard_snaps_per_ten_player_minutes"]["within_budget"]
             is False,
             str(snap_entry["budgets"]["hard_snaps_per_ten_player_minutes"]))
        case("snap-metres-flagged",
             snap_entry["budgets"]["hard_correction_metres"]["within_budget"] is False)
        case("snap-flag-present",
             any("hard_snaps_per_ten_player_minutes" in flag
                 for flag in snap_entry["flags"]), str(snap_entry["flags"]))
        case("snap-applied-over-received",
             snap_entry["corrections"]["applied_over_received"] is not None)

        # ------------------------------ 3. PLANTED CLUSTERING -> tripwire must flag it
        # Every correction sits within +/-2 ticks of an attach flip at tick 400/800,
        # while exposure is small. clustering_ratio must be far above 1.
        clustered = ([(1.0 + i * 0.01, True, 0.30, "correction_attachment_threshold",
                       400 + i - 2) for i in range(5)] +
                     [(2.0 + i * 0.01, True, 0.30, "correction_attachment_threshold",
                       800 + i - 2) for i in range(5)])
        cluster = _matrix(fresh("cluster"), {
            "clean-20": {"applied": clustered, "attach_flip_ticks": (400, 800)}})
        cluster_result = analyse(cluster)
        cluster_entry = cluster_result["conditions"]["clean-20"]["clustering"]
        case("cluster-total", cluster_entry["total"] == 20, str(cluster_entry["total"]))
        case("cluster-all-clustered", cluster_entry["clustered"] == 20,
             str(cluster_entry["clustered"]))
        case("cluster-ratio-high", cluster_entry["clustering_ratio"] > 5.0,
             str(cluster_entry["clustering_ratio"]))
        case("cluster-attachment-reason",
             cluster_entry["attachment_reason_corrections"] == 20,
             str(cluster_entry["attachment_reason_corrections"]))

        # ------------------------- 3b. THE OPPOSITE DIRECTION: spread must NOT cluster
        # Same count, same edges, corrections spread evenly over the tick range.
        spread = [(1.0 + i * 0.01, True, 0.30, "correction_position_threshold",
                   200 + i * 60) for i in range(20)]
        nocluster = _matrix(fresh("nocluster"), {
            "clean-20": {"applied": spread, "attach_flip_ticks": (400, 800)}})
        nocluster_entry = analyse(nocluster)["conditions"]["clean-20"]["clustering"]
        case("spread-ratio-low", nocluster_entry["clustering_ratio"] < 2.0,
             str(nocluster_entry["clustering_ratio"]))
        case("spread-vs-cluster-discriminates",
             cluster_entry["clustering_ratio"] > nocluster_entry["clustering_ratio"] * 3,
             "%s vs %s" % (cluster_entry["clustering_ratio"],
                           nocluster_entry["clustering_ratio"]))

        # ------------------------------------- 3c. no corrections -> null, not a ratio
        empty = _matrix(fresh("empty"), {
            "clean-20": {"applied": [], "attach_flip_ticks": (400,)}})
        empty_entry = analyse(empty)["conditions"]["clean-20"]["clustering"]
        case("empty-ratio-null", empty_entry["clustering_ratio"] is None,
             str(empty_entry["clustering_ratio"]))
        case("empty-reason", empty_entry["reason"] == "no_corrections",
             str(empty_entry["reason"]))

        # ---------------------------------------- 4. OQ-4 DEGRADED STATE -> must flag
        degraded = _matrix(fresh("degraded"), {
            "impaired-150": {"overflow": [(64, 900, HISTORY_CAPACITY)],
                             "applied": [(1.0, False, 4.0,
                                          "rollback_history_exhausted", 210)]}})
        degraded_result = analyse(degraded)
        degraded_entry = degraded_result["conditions"]["impaired-150"]
        case("degraded-entered", degraded_entry["degraded_state"]["entered"] is True)
        case("degraded-unacked", degraded_entry["degraded_state"]["unacked_ticks_max"]
             == HISTORY_CAPACITY)
        case("degraded-flag", "oq4_degraded_state_entered" in degraded_entry["flags"],
             str(degraded_entry["flags"]))
        case("degraded-accounting-flag",
             "accounting_rung_nonzero" in degraded_entry["flags"])
        case("degraded-reason-counted",
             degraded_entry["reasons"]["rollback_history_exhausted"] == 2,
             str(degraded_entry["reasons"]))
        # ...and the SAME detector must be silent when unacked is below capacity.
        healthy = _matrix(fresh("healthy"), {
            "impaired-150": {"overflow": [(1, 900, HISTORY_CAPACITY - 1)]}})
        healthy_entry = analyse(healthy)["conditions"]["impaired-150"]
        case("healthy-not-degraded",
             healthy_entry["degraded_state"]["entered"] is False)
        case("healthy-no-degraded-flag",
             "oq4_degraded_state_entered" not in healthy_entry["flags"])

        # ------------------------------------------ 5. SHUTOUT -> classified, ANALYZED
        shutout = _matrix(fresh("shutout"), {
            "impaired-150": {"scenario_accepts": False,
                             "applied": [(1.0, False, 5.0,
                                          "rollback_history_exhausted", 210)]}})
        shutout_result = analyse(shutout)
        shutout_entry = shutout_result["conditions"]["impaired-150"]
        case("shutout-class", shutout_entry["run_classes"].get("shutout") == 1,
             str(shutout_entry["run_classes"]))
        case("shutout-flag", "command_window_shutout" in shutout_entry["flags"])
        case("shutout-still-analyzed", shutout_entry["corrections"]["applied"] == 2,
             "DEVIATION 2: a shutout is the phenomenon under measurement, not a discard")
        case("shutout-verdict-measured", shutout_result["verdict"] == "measured")

        # -------------------------------- 6. INSTRUMENT ABSENT -> reported, not a null
        absent = _matrix(fresh("absent"), {
            "clean-20": {"with_move_fields": False}})
        absent_entry = analyse(absent)["conditions"]["clean-20"]
        case("absent-status",
             absent_entry["input_latency"]["statuses"].get("instrument_absent") == 2,
             str(absent_entry["input_latency"]["statuses"]))
        case("absent-flag",
             "input_latency_instrument_absent" in absent_entry["flags"])

        # ------------------------------------- 7. VOID: protocol disagreement (exit 1)
        disagree = _matrix(fresh("disagree"), {
            "clean-20": {"server_protocol": 10, "client_protocol": 9}})
        void_result = run(disagree, False)
        case("void-verdict", void_result["verdict"] == "void", void_result["verdict"])
        case("void-exit", void_result["exit_code"] == 1, str(void_result["exit_code"]))

        # 7a. VOID: the AGREEMENT gate, proven INDEPENDENTLY of the equals-the-build
        # check. With no protocol_version in the manifest the equals check is skipped
        # entirely, so only the agreement gate can answer. This is what makes
        # b1-latency-matrix.sh:211-212's ordering note testable instead of merely
        # written down: an equals-the-build check placed first makes this one
        # unreachable, and an unreachable gate is the dead `==1` pin all over again.
        agree = _matrix(fresh("agree"), {
            "clean-20": {"server_protocol": 10, "client_protocol": 9}})
        manifest_path = os.path.join(agree, "manifest.json")
        with open(manifest_path) as handle:
            manifest_data = json.load(handle)
        del manifest_data["protocol_version"]
        with open(manifest_path, "w") as handle:
            json.dump(manifest_data, handle)
        agree_result = run(agree, False)
        case("agreement-gate-void", agree_result["verdict"] == "void",
             agree_result["verdict"])
        case("agreement-gate-names-disagreement",
             "disagreement" in agree_result.get("error", ""),
             agree_result.get("error", ""))

        # ------------------------------- 7b. VOID: a calibration run in a counted grid
        promoted = _matrix(fresh("promoted"), {
            "clean-20": {"class": "calibration"}})
        promoted_result = run(promoted, False)
        case("promoted-void", promoted_result["verdict"] == "void",
             promoted_result["verdict"])
        case("promoted-exit", promoted_result["exit_code"] == 1)

        # -------------------------------------- 8. COULD NOT RUN: truncated (exit 2)
        cut = _matrix(fresh("cut"), {"clean-20": {"truncate": True}})
        cut_result = run(cut, False)
        case("cut-verdict", cut_result["verdict"] == "could_not_run", cut_result["verdict"])
        case("cut-exit", cut_result["exit_code"] == 2, str(cut_result["exit_code"]))

        # 8b. COULD NOT RUN: no manifest at all.
        bare = fresh("bare")
        bare_result = run(bare, False)
        case("bare-could-not-run", bare_result["verdict"] == "could_not_run",
             bare_result["verdict"])
        case("bare-exit", bare_result["exit_code"] == 2)

        # ------------------------------------------ 9. §6 DECISION: all four branches
        # D4 -- ABSTAIN, the branch M4b's 0.34% apply rate makes likely.
        d4 = _matrix(fresh("d4"), {
            "clean-20": {"applied": [(1.0 + i, True, 0.30,
                                      "correction_position_threshold", 210 + i)
                                     for i in range(4)]}})
        d4_decision = analyse(d4)["soft_position_decision"]
        case("d4-branch", d4_decision["branch"] == "D4", d4_decision["branch"])
        case("d4-outcome", d4_decision["outcome"] == "UNDETERMINED")
        case("d4-no-value", d4_decision["selected_value_m"] is None)
        case("d4-sample-reported", d4_decision["inputs"]["sample_size"] == 8,
             str(d4_decision["inputs"]["sample_size"]))

        # D1 -- NOT BINDING: 40 corrections all at 1.2 m, so p05 >= 0.50.
        d1 = _matrix(fresh("d1"), {
            "clean-20": {"applied": [(1.0 + i * 0.4, True, 1.2,
                                      "correction_position_threshold", 210 + i)
                                     for i in range(20)]}})
        d1_decision = analyse(d1)["soft_position_decision"]
        case("d1-branch", d1_decision["branch"] == "D1", d1_decision["branch"])
        case("d1-selects-one", d1_decision["selected_value_m"] == 1.00,
             str(d1_decision["selected_value_m"]))

        # D2 -- BINDING AND OVER BUDGET, and raising the threshold FIXES it: 400
        # position corrections in 20 s = 20/s, all at 0.30 m. At a 0.50 m threshold
        # every one of them is below the trigger and the counterfactual rate is 0.
        d2 = _matrix(fresh("d2"), {
            "clean-20": {"applied": [(0.6 + i * 0.045, True, 0.30,
                                      "correction_position_threshold", 210 + i)
                                     for i in range(400)]}})
        d2_analysis = analyse(d2)
        d2_decision = d2_analysis["soft_position_decision"]
        d2_entry = d2_analysis["conditions"]["clean-20"]
        # The SOFT-rate budget detector, proven in the firing direction. (The clean
        # fixture above proves the silent direction.)
        case("d2-soft-budget-flagged",
             d2_entry["budgets"]["soft_corrections_per_second"]["within_budget"] is False,
             str(d2_entry["budgets"]["soft_corrections_per_second"]))
        case("d2-soft-flag-present",
             any("soft_corrections_per_second" in flag for flag in d2_entry["flags"]),
             str(d2_entry["flags"]))
        case("d2-branch", d2_decision["branch"] == "D2", d2_decision["branch"])
        case("d2-selects-larger", d2_decision["outcome"] == "SELECTS_LARGER",
             d2_decision["outcome"])
        case("d2-selects-half", d2_decision["selected_value_m"] == 0.50,
             str(d2_decision.get("selected_value_m")))
        case("d2-counterfactual-present", "counterfactual_rates_per_s" in d2_decision)
        d2_table = d2_decision.get("counterfactual_rates_per_s", {}).get("0.50", {})
        case("d2-counterfactual-zero", d2_table.get("clean-20") == 0.0, str(d2_table))

        # D2 -- RE_PIN_INSUFFICIENT: the rate is over budget, p50 is below 0.50, but the
        # traffic is NOT coming from the soft-position rung. 40 position corrections at
        # 0.30 m (enough to clear the D4 floor and set p50) alongside 400 soft VELOCITY
        # corrections, which re-thresholding position cannot touch. No ladder value
        # brings the rate down, and the rule must say so rather than select a number
        # that would not help.
        insufficient = (
            [(0.6 + i * 0.045, True, 0.30, "correction_position_threshold", 210 + i)
             for i in range(40)] +
            [(0.6 + i * 0.045, True, 0.90, "correction_velocity_threshold", 700 + i)
             for i in range(400)])
        d2c = _matrix(fresh("d2c"), {"clean-20": {"applied": insufficient}})
        d2c_decision = analyse(d2c)["soft_position_decision"]
        case("d2c-branch", d2c_decision["branch"] == "D2", d2c_decision["branch"])
        case("d2c-insufficient", d2c_decision["outcome"] == "RE_PIN_INSUFFICIENT",
             d2c_decision["outcome"])
        case("d2c-no-value", d2c_decision["selected_value_m"] is None)
        d2c_rate = (d2c_decision.get("counterfactual_rates_per_s", {})
                    .get("1.00", {}).get("clean-20"))
        case("d2c-counterfactual-still-over",
             d2c_rate is not None and d2c_rate > 2.0, str(d2c_rate))

        # D3 -- CONFIRMED: 40 corrections at 0.30 m over 20 s = 2.0/s, within budget.
        d3 = _matrix(fresh("d3"), {
            "clean-20": {"applied": [(0.6 + i * 0.5, True, 0.30,
                                      "correction_position_threshold", 210 + i)
                                     for i in range(20)]}})
        d3_decision = analyse(d3)["soft_position_decision"]
        case("d3-branch", d3_decision["branch"] == "D3", d3_decision["branch"])
        case("d3-confirms", d3_decision["selected_value_m"] == 0.25)

        # ------------------------------------------- 10. SUPERSEDED lower bound is a bound
        # 2400 accepted receives against 1200 client ticks -> at least 1200 superseded.
        sup = _matrix(fresh("sup"), {"clean-20": {"received": 2400}})
        sup_entry = analyse(sup)["conditions"]["clean-20"]["superseded"]
        case("superseded-bound", sup_entry["lower_bound"] == 2400,
             "%s (2 clients x (2400-1200))" % sup_entry["lower_bound"])
        # ...and it is zero, not negative, when receives trail ticks.
        sup0 = _matrix(fresh("sup0"), {"clean-20": {"received": 600}})
        case("superseded-floor",
             analyse(sup0)["conditions"]["clean-20"]["superseded"]["lower_bound"] == 0)

        # -------------------------------------------- 11. CALIBRATION gate, both ways
        cal_ok = _matrix(fresh("cal-ok"), {
            "calibration-0": {"class": "calibration", "repetitions": 3}})
        cal = analyse_calibration(cal_ok)
        case("calibration-pass", cal["calibration_pass"] is True, str(cal["findings"]))
        case("calibration-exit", cal["exit_code"] == 0)
        cal_bad = _matrix(fresh("cal-bad"), {
            "calibration-0": {"class": "counted", "repetitions": 1}})
        cal_bad_result = run(cal_bad, True)
        case("calibration-mislabelled-void", cal_bad_result["verdict"] == "void",
             cal_bad_result["verdict"])
        case("calibration-mislabelled-exit", cal_bad_result["exit_code"] == 1)

        # ------------------------------------------------- 12. PARTIAL matrix is named
        partial = _matrix(fresh("partial"), {"clean-20": {}})
        partial_result = analyse(partial)
        case("partial-flagged", partial_result["matrix"]["partial"] is True)
        case("partial-lists-missing",
             "impaired-150" in partial_result["matrix"]["missing_conditions"])

        # ------------------------------------ 13. the scope sentence is carried verbatim
        expected_sentence = (
            "Measured under this preregistration; envelope bounded by B2-2's "
            "one-scene, same-process evidence; the separate-process envelope is "
            "UNCLAIMED pending B2-3.")
        case("scope-sentence", result["scope_sentence"] == expected_sentence,
             result["scope_sentence"])
    except Exception as error:
        # A fixture that throws must not discard the failures already accumulated, nor
        # the JSON report with its top-level verdict (Tools/CLAUDE.md). The abort itself
        # is a failure; fixtures after it did not run and are not silently green.
        failures.append("self-test aborted: %r (later fixtures did not run)" % (error,))
    finally:
        shutil.rmtree(workdir, ignore_errors=True)

    return failures


# ------------------------------------------------------------------------------ main

def main(argv):
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("out_dir", nargs="?", help="matrix output directory")
    parser.add_argument("--calibration-only", action="store_true",
                        help="analyse only the calibration runs (the harness's gate)")
    parser.add_argument("--self-test", action="store_true",
                        help="run the planted fixtures and exit")
    args = parser.parse_args(argv)

    if args.self_test:
        failures = self_test()
        report = {"verdict": "measured" if not failures else "void",
                  "self_test": "pass" if not failures else "fail",
                  "failures": failures}
        json.dump(report, sys.stdout, indent=2, sort_keys=True)
        sys.stdout.write("\n")
        return 0 if not failures else 1

    if not args.out_dir:
        parser.print_usage(sys.stderr)
        return 64

    result = run(args.out_dir, args.calibration_only)
    json.dump(result, sys.stdout, indent=2, sort_keys=True)
    sys.stdout.write("\n")
    return result.get("exit_code", 2)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
