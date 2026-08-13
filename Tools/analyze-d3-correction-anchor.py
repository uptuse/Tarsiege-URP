#!/usr/bin/env python3
"""D-3b row 15 correction-echo authority-anchor recon (BUNDLE_PLAN §22).

Reads the complete counted grids from BOTH R5 and R8.  For each run/client row it
joins ``command_sent(seq -> tick)`` to decoded
``correction_received(AuthoritativeTick, LastAcceptedSequence)`` and replays the
landed estimator algebra with the newest echoed sent tick as its observation.

Counterfactual stamps remain exactly actual through the first causal echo.
The next sample seeds from the prior actual stamp, then performs
``AdvanceOneTick()`` followed by ``EstimateSendTick(anchor + h, rtt=0)``.  Terminal
eligibility at each actual acceptance observation is computed without inventing
packet-attempt order:

    actual command_accepted.delta
      + TickMath.Distance(counterfactualStamp, actualStamp)

Exit 0 is ``characterized``, exit 1 is measured ``residue``, and exit 2 is
``could-not-run``.  A missing/partial matrix, event, join, or row is never a pass.
Stdlib only; ``--self-test`` runs red fixtures first and the green fixture last.
"""

import json
import os
import sys
import tempfile


EXPECTED_CONDITIONS = (
    "clean-20", "clean-50", "clean-100", "clean-150",
    "impaired-20", "impaired-50", "impaired-100", "impaired-150",
)
EXPECTED_REPETITIONS = 3
EXPECTED_ROWS_PER_MATRIX = len(EXPECTED_CONDITIONS) * EXPECTED_REPETITIONS * 2
EXPECTED_TOTAL_ROWS = EXPECTED_ROWS_PER_MATRIX * 2
HEADROOMS = tuple(range(13))
SETTLED_TIME_S = 10.0
WINDOW_STALE = -12
WINDOW_FUTURE = 12
REJECTION_FRACTION_MAX = 0.005
DELTA_P50_MIN = 4.0
DELTA_P50_MAX = 14.0
UINT32_MASK = (1 << 32) - 1
UINT32_HALF = 1 << 31


class CouldNotRun(Exception):
    """The frozen two-matrix evidence cannot support the requested read."""


def tick_add(value, amount):
    return (int(value) + int(amount)) & UINT32_MASK


def tick_distance(candidate, baseline):
    """Python equivalent of TickMath.Distance(uint candidate, uint baseline)."""
    distance = (int(candidate) - int(baseline)) & UINT32_MASK
    return distance - (1 << 32) if distance >= UINT32_HALF else distance


def median(values):
    if not values:
        raise CouldNotRun("median requested for zero values")
    ordered = sorted(values)
    middle = len(ordered) // 2
    if len(ordered) % 2:
        return float(ordered[middle])
    return (ordered[middle - 1] + ordered[middle]) / 2.0


def load_json(path):
    try:
        with open(path, "r", encoding="utf-8") as handle:
            return json.load(handle)
    except (OSError, ValueError) as exc:
        raise CouldNotRun("%s: %s" % (path, exc))


def load_events(path):
    events = []
    try:
        with open(path, "r", encoding="utf-8") as handle:
            for line_number, line in enumerate(handle, 1):
                if not line.strip():
                    continue
                try:
                    event = json.loads(line)
                except ValueError as exc:
                    raise CouldNotRun("%s:%d: %s" %
                                      (path, line_number, exc))
                if not isinstance(event, dict):
                    raise CouldNotRun("%s:%d: event is not an object" %
                                      (path, line_number))
                events.append(event)
    except OSError as exc:
        raise CouldNotRun("%s: %s" % (path, exc))
    return events


def require_fields(event, names, context):
    missing = [name for name in names if name not in event]
    if missing:
        raise CouldNotRun("%s missing fields %s" % (context, missing))


class Estimator:
    """The landed ClientTickEstimator algebra at rtt=0 and max slew 1."""

    def __init__(self):
        self.seeded = False
        self.estimate = 0

    def advance_one_tick(self):
        if self.seeded:
            self.estimate = tick_add(self.estimate, 1)

    def seed_existing_state(self, issued_stamp):
        """Reconstitute the already-live estimator from its prior issued stamp."""
        self.seeded = True
        self.estimate = int(issued_stamp) & UINT32_MASK

    def estimate_send_tick(self, observed):
        target = tick_add(observed, 1)  # rtt=0 => no half-trip lead.
        if not self.seeded:
            self.seeded = True
            self.estimate = target
            return self.estimate
        error = tick_distance(target, self.estimate)
        step = 1 if error > 1 else -1 if error < -1 else error
        self.estimate = tick_add(self.estimate, step)
        return self.estimate


def replay_client(client_events, server_events, row_name):
    """Return all A1/A2/A3 evidence for one run x client row."""
    connected = [event for event in client_events
                 if event.get("ev") == "client_connected"]
    if len(connected) != 1:
        raise CouldNotRun("%s: expected one client_connected, got %d" %
                          (row_name, len(connected)))
    require_fields(connected[0], ("cid",), "%s client_connected" % row_name)
    cid = connected[0]["cid"]

    sent = {}
    actual_stamps = {}
    counterfactual = dict((headroom, {}) for headroom in HEADROOMS)
    estimators = dict((headroom, Estimator()) for headroom in HEADROOMS)
    latest_anchor = None
    last_actual_stamp = None
    bridges = []
    accepted_corrections = 0
    unjoined_corrections = 0
    settled_samples = 0
    settled_covered = 0

    for event_index, event in enumerate(client_events):
        event_name = event.get("ev")
        context = "%s event %d (%s)" % (row_name, event_index, event_name)
        if event_name == "command_sent":
            require_fields(event, ("seq", "tick"), context)
            sequence = event["seq"]
            stamp = int(event["tick"]) & UINT32_MASK
            if sequence in sent and sent[sequence] != stamp:
                raise CouldNotRun("%s: sequence %s has conflicting sent ticks" %
                                  (row_name, sequence))
            sent[sequence] = stamp
        elif event_name == "correction_received" and event.get("accepted") is True:
            require_fields(event, ("seq", "tick"), context)
            accepted_corrections += 1
            sequence = event["seq"]
            if sequence not in sent:
                unjoined_corrections += 1
                continue
            latest_anchor = sent[sequence]
            bridges.append(tick_distance(latest_anchor, event["tick"]))
        elif event_name == "estimator_sample":
            require_fields(event, ("t", "seq", "stamp", "observed"), context)
            sequence = event["seq"]
            actual = int(event["stamp"]) & UINT32_MASK
            if sequence not in sent:
                raise CouldNotRun("%s: estimator sequence %s has no command_sent" %
                                  (row_name, sequence))
            if sent[sequence] != actual:
                raise CouldNotRun("%s: estimator/send stamp disagreement for seq %s" %
                                  (row_name, sequence))
            if sequence in actual_stamps and actual_stamps[sequence] != actual:
                raise CouldNotRun("%s: conflicting estimator samples for seq %s" %
                                  (row_name, sequence))
            actual_stamps[sequence] = actual

            if float(event["t"]) >= SETTLED_TIME_S:
                settled_samples += 1
                if latest_anchor is not None:
                    settled_covered += 1

            for headroom in HEADROOMS:
                if latest_anchor is None:
                    # Preserve the entire prefix, including the first packet that
                    # establishes ingress's rebase-once tick base.
                    counterfactual[headroom][sequence] = actual
                    continue
                estimator = estimators[headroom]
                if not estimator.seeded:
                    if last_actual_stamp is None:
                        raise CouldNotRun(
                            "%s: first causal echo precedes any prior actual stamp" %
                            row_name)
                    estimator.seed_existing_state(last_actual_stamp)
                estimator.advance_one_tick()
                counterfactual[headroom][sequence] = estimator.estimate_send_tick(
                    tick_add(latest_anchor, headroom))
            last_actual_stamp = actual

    if not sent:
        raise CouldNotRun("%s: zero command_sent events" % row_name)
    if not actual_stamps:
        raise CouldNotRun("%s: zero estimator_sample events" % row_name)
    if accepted_corrections == 0:
        raise CouldNotRun("%s: zero accepted correction_received events" % row_name)
    if not bridges:
        raise CouldNotRun("%s: zero joined accepted corrections" % row_name)
    if settled_samples == 0:
        raise CouldNotRun("%s: zero estimator samples at t >= 10 s" % row_name)

    accepted = []
    seen_accepted = set()
    for event_index, event in enumerate(server_events):
        if event.get("ev") != "command_accepted" or event.get("cid") != cid:
            continue
        context = "%s server event %d (command_accepted)" % (row_name, event_index)
        require_fields(event, ("seq", "delta"), context)
        sequence = event["seq"]
        if sequence in seen_accepted:
            raise CouldNotRun("%s: duplicate command_accepted seq %s" %
                              (row_name, sequence))
        seen_accepted.add(sequence)
        if sequence not in actual_stamps:
            raise CouldNotRun("%s: accepted seq %s has no actual stamp" %
                              (row_name, sequence))
        accepted.append((sequence, int(event["delta"])))
    if not accepted:
        raise CouldNotRun("%s: zero command_accepted events for cid %s" %
                          (row_name, cid))

    eligibility = {}
    first_sequence = next(iter(actual_stamps))
    first_base_shifts = set(
        tick_distance(counterfactual[headroom][first_sequence],
                      actual_stamps[first_sequence])
        for headroom in HEADROOMS)
    for headroom in HEADROOMS:
        deltas = []
        for sequence, actual_delta in accepted:
            if sequence not in counterfactual[headroom]:
                raise CouldNotRun("%s: accepted seq %s has no counterfactual stamp" %
                                  (row_name, sequence))
            stamp_shift = tick_distance(counterfactual[headroom][sequence],
                                        actual_stamps[sequence])
            deltas.append(actual_delta + stamp_shift)
        future = sum(value > WINDOW_FUTURE for value in deltas)
        stale = sum(value < WINDOW_STALE for value in deltas)
        eligibility[headroom] = {
            "accepted": len(deltas),
            "delta_p50": median(deltas),
            "delta_min": min(deltas),
            "delta_max": max(deltas),
            "future": future,
            "future_fraction": future / float(len(deltas)),
            "stale": stale,
            "stale_fraction": stale / float(len(deltas)),
        }

    return {
        "cid": cid,
        "sent": len(sent),
        "accepted_commands": len(accepted),
        "decoded_corrections": accepted_corrections,
        "joined_corrections": len(bridges),
        "unjoined_corrections": unjoined_corrections,
        "settled_samples": settled_samples,
        "settled_covered": settled_covered,
        "coverage_fraction": settled_covered / float(settled_samples),
        "bridge_min": min(bridges),
        "bridge_max": max(bridges),
        "bridge_span": max(bridges) - min(bridges),
        "first_base_shift": (next(iter(first_base_shifts))
                             if len(first_base_shifts) == 1 else None),
        "eligibility": eligibility,
    }


def collect_matrix(matrix_dir, matrix_label):
    manifest = load_json(os.path.join(matrix_dir, "manifest.json"))
    if manifest.get("verdict") != "measured":
        raise CouldNotRun("%s manifest verdict is not measured" % matrix_label)
    runs_root = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_root):
        raise CouldNotRun("%s missing runs directory: %s" %
                          (matrix_label, runs_root))

    rows = []
    condition_repetitions = {}
    for run_name in sorted(os.listdir(runs_root)):
        run_dir = os.path.join(runs_root, run_name)
        if not os.path.isdir(run_dir):
            continue
        run_json_path = os.path.join(run_dir, "run.json")
        if not os.path.isfile(run_json_path):
            raise CouldNotRun("%s/%s missing run.json" %
                              (matrix_label, run_name))
        run_json = load_json(run_json_path)
        run_class = run_json.get("class")
        if run_class == "calibration":
            continue
        if run_class != "counted":
            raise CouldNotRun("%s/%s has unexpected class %r" %
                              (matrix_label, run_name, run_class))
        condition = run_json.get("condition")
        repetition = run_json.get("repetition")
        if condition not in EXPECTED_CONDITIONS:
            raise CouldNotRun("%s/%s has unexpected condition %r" %
                              (matrix_label, run_name, condition))
        key = (condition, repetition)
        if key in condition_repetitions:
            raise CouldNotRun("%s duplicates condition/repetition %s" %
                              (matrix_label, key))
        condition_repetitions[key] = run_name

        server_events = load_events(os.path.join(run_dir, "server.ndjson"))
        for client_index in (1, 2):
            row_name = "%s/%s/client-%d" % (
                matrix_label, run_name, client_index)
            client_events = load_events(os.path.join(
                run_dir, "client-%d.ndjson" % client_index))
            row = replay_client(client_events, server_events, row_name)
            row.update({
                "matrix": matrix_label,
                "run": run_name,
                "condition": condition,
                "repetition": repetition,
                "client": "client-%d" % client_index,
                "row": row_name,
            })
            rows.append(row)

    expected_keys = set((condition, repetition)
                        for condition in EXPECTED_CONDITIONS
                        for repetition in range(1, EXPECTED_REPETITIONS + 1))
    if set(condition_repetitions) != expected_keys:
        missing = sorted(expected_keys - set(condition_repetitions))
        extra = sorted(set(condition_repetitions) - expected_keys)
        raise CouldNotRun("%s incomplete grid: missing=%s extra=%s" %
                          (matrix_label, missing, extra))
    if len(rows) != EXPECTED_ROWS_PER_MATRIX:
        raise CouldNotRun("%s has %d rows, expected %d" %
                          (matrix_label, len(rows), EXPECTED_ROWS_PER_MATRIX))

    provenance = {
        "path": os.path.abspath(matrix_dir),
        "commit": manifest.get("commit"),
        "executable_sha256": manifest.get("executable_sha256"),
        "protocol_version": manifest.get("protocol_version"),
        "surface_fingerprint": manifest.get("surface_fingerprint"),
        "prereg_sha256": manifest.get("prereg_sha256"),
        "counted_rows": len(rows),
    }
    return rows, provenance


def family_table(rows):
    family = []
    for headroom in HEADROOMS:
        failed_rows = []
        p50s = []
        future_total = 0
        stale_total = 0
        future_fraction_max = 0.0
        stale_fraction_max = 0.0
        for row in rows:
            reading = row["eligibility"][headroom]
            p50s.append(reading["delta_p50"])
            future_total += reading["future"]
            stale_total += reading["stale"]
            future_fraction_max = max(future_fraction_max,
                                      reading["future_fraction"])
            stale_fraction_max = max(stale_fraction_max,
                                     reading["stale_fraction"])
            reasons = []
            if not DELTA_P50_MIN <= reading["delta_p50"] <= DELTA_P50_MAX:
                reasons.append("delta_p50_outside_4_to_14")
            if reading["future_fraction"] > REJECTION_FRACTION_MAX:
                reasons.append("future_fraction_above_0.5_percent")
            if reading["stale_fraction"] > REJECTION_FRACTION_MAX:
                reasons.append("stale_fraction_above_0.5_percent")
            if reasons:
                failed_rows.append({"row": row["row"], "reasons": reasons})
        family.append({
            "h": headroom,
            "pass": not failed_rows,
            "failed_row_count": len(failed_rows),
            "failed_rows": failed_rows,
            "delta_p50_min": min(p50s),
            "delta_p50_max": max(p50s),
            "future_total": future_total,
            "future_fraction_max": future_fraction_max,
            "stale_total": stale_total,
            "stale_fraction_max": stale_fraction_max,
        })
    return family


def select_headroom(family):
    """Return the unique smallest passing h; reject duplicate/invalid families."""
    values = [entry.get("h") for entry in family]
    if len(values) != len(set(values)):
        raise CouldNotRun("headroom family has duplicate h values")
    if sorted(values) != list(HEADROOMS):
        raise CouldNotRun("headroom family is incomplete or out of range")
    passing = sorted(entry["h"] for entry in family if entry.get("pass") is True)
    return passing[0] if passing else None


def evaluate(rows, provenance=None, expected_rows=EXPECTED_TOTAL_ROWS):
    if len(rows) != expected_rows:
        raise CouldNotRun("two-matrix grid has %d rows, expected %d" %
                          (len(rows), expected_rows))

    a1_failures = []
    for row in rows:
        reasons = []
        if row["coverage_fraction"] != 1.0:
            reasons.append("post_10s_anchor_coverage_not_100_percent")
        if row["unjoined_corrections"] != 0:
            reasons.append("accepted_correction_unjoined")
        if row["bridge_span"] > 1:
            reasons.append("bridge_span_above_1")
        if row.get("first_base_shift") != 0:
            reasons.append("first_base_shift_nonzero")
        if reasons:
            a1_failures.append({"row": row["row"], "reasons": reasons})
    a1_pass = not a1_failures

    h0_failures = []
    for row in rows:
        reading = row["eligibility"][0]
        reasons = []
        if reading["future_fraction"] > REJECTION_FRACTION_MAX:
            reasons.append("future_fraction_above_0.5_percent")
        if reading["stale_fraction"] > REJECTION_FRACTION_MAX:
            reasons.append("stale_fraction_above_0.5_percent")
        if reasons:
            h0_failures.append({"row": row["row"], "reasons": reasons})
    h0_underheaded_rows = [row["row"] for row in rows
                           if row["eligibility"][0]["delta_p50"] < DELTA_P50_MIN]
    a2_pass = not h0_failures and bool(h0_underheaded_rows)

    family = family_table(rows)
    selected = select_headroom(family)
    a3_pass = selected is not None

    failures = []
    if not a1_pass:
        failures.append("A1")
    if not a2_pass:
        failures.append("A2")
    if not a3_pass:
        failures.append("A3")
    characterized = not failures

    compact_rows = []
    for row in rows:
        compact_rows.append({
            key: value for key, value in row.items() if key != "eligibility"
        } | {
            "eligibility": {str(headroom): row["eligibility"][headroom]
                            for headroom in HEADROOMS}
        })

    report = {
        "verdict": "characterized" if characterized else "residue",
        "scope": ("BUNDLE_PLAN section 22; trace-conditioned/open-loop "
                  "correction-echo authority-anchor eligibility recon"),
        "rows": len(rows),
        "thresholds": {
            "post_10s_anchor_coverage_fraction": 1.0,
            "unjoined_decoded_corrections": 0,
            "bridge_span_max_ticks": 1,
            "validator_window_inclusive": [WINDOW_STALE, WINDOW_FUTURE],
            "future_fraction_max": REJECTION_FRACTION_MAX,
            "stale_fraction_max": REJECTION_FRACTION_MAX,
            "delta_p50_band": [DELTA_P50_MIN, DELTA_P50_MAX],
            "headroom_family": list(HEADROOMS),
        },
        "A1": {
            "pass": a1_pass,
            "failed_rows": a1_failures,
            "coverage_fraction_min": min(row["coverage_fraction"] for row in rows),
            "unjoined_corrections_total": sum(
                row["unjoined_corrections"] for row in rows),
            "bridge_span_max": max(row["bridge_span"] for row in rows),
            "first_base_shift_max_abs": max(
                abs(row["first_base_shift"]) if row["first_base_shift"] is not None
                else UINT32_HALF for row in rows),
        },
        "A2": {
            "pass": a2_pass,
            "h": 0,
            "eligibility_safety_failed_rows": h0_failures,
            "underheaded_row_count": len(h0_underheaded_rows),
            "underheaded_rows": h0_underheaded_rows,
        },
        "A3": {
            "pass": a3_pass,
            "selected_headroom": selected,
            "passing_headrooms": [entry["h"] for entry in family
                                  if entry["pass"]],
            "family": family,
        },
        "failures": failures,
        "provenance": provenance or {},
        "per_row": compact_rows,
    }
    return report, (0 if characterized else 1)


def run_analysis(r5_dir, r8_dir):
    try:
        if os.path.realpath(r5_dir) == os.path.realpath(r8_dir):
            raise CouldNotRun("R5 and R8 inputs resolve to the same directory")
        r5_rows, r5_provenance = collect_matrix(r5_dir, "r5")
        r8_rows, r8_provenance = collect_matrix(r8_dir, "r8")
        comparable = (r5_provenance["protocol_version"] ==
                      r8_provenance["protocol_version"] and
                      r5_provenance["surface_fingerprint"] ==
                      r8_provenance["surface_fingerprint"])
        if not comparable:
            raise CouldNotRun("R5/R8 protocol version or surface fingerprint differs")
        return evaluate(r5_rows + r8_rows, {
            "r5": r5_provenance,
            "r8": r8_provenance,
        })
    except (CouldNotRun, OSError, ValueError, TypeError, KeyError) as exc:
        return {"verdict": "could-not-run", "reason": str(exc)}, 2


# ---------------------------------------------------------------- self-test

def fixture_row(name="fixture", coverage=1.0, unjoined=0, bridge_span=1,
                first_base_shift=0, h0_future=0.0, no_passing_h=False):
    eligibility = {}
    for headroom in HEADROOMS:
        p50 = float(headroom)
        future_fraction = h0_future if headroom == 0 else 0.0
        if no_passing_h:
            future_fraction = 1.0
        eligibility[headroom] = {
            "accepted": 100,
            "delta_p50": p50,
            "delta_min": int(p50),
            "delta_max": int(p50),
            "future": int(future_fraction * 100),
            "future_fraction": future_fraction,
            "stale": 0,
            "stale_fraction": 0.0,
        }
    return {
        "row": name, "coverage_fraction": coverage,
        "unjoined_corrections": unjoined, "bridge_span": bridge_span,
        "first_base_shift": first_base_shift,
        "eligibility": eligibility,
    }


def self_test():
    checks = []

    def expect(name, action, wanted_verdict=None, wanted_exit=None,
               wanted_exception=False):
        try:
            payload, code = action()
            ok = (not wanted_exception and payload.get("verdict") == wanted_verdict
                  and code == wanted_exit)
            checks.append({"fixture": name, "verdict": payload.get("verdict"),
                           "exit": code, "ok": ok})
        except CouldNotRun as exc:
            ok = wanted_exception
            checks.append({"fixture": name, "exception": str(exc), "ok": ok})

    # RED DIRECTIONS FIRST.
    expect("bridge-drift", lambda: evaluate(
        [fixture_row(bridge_span=2)], expected_rows=1), "residue", 1)
    expect("missing-post-10s-coverage", lambda: evaluate(
        [fixture_row(coverage=0.99)], expected_rows=1), "residue", 1)
    expect("unjoined-accepted-correction", lambda: evaluate(
        [fixture_row(unjoined=1)], expected_rows=1), "residue", 1)
    expect("nonzero-first-base-shift", lambda: evaluate(
        [fixture_row(first_base_shift=1)], expected_rows=1), "residue", 1)
    expect("anchor-only-false-safety", lambda: evaluate(
        [fixture_row(h0_future=0.01)], expected_rows=1), "residue", 1)
    expect("no-passing-headroom", lambda: evaluate(
        [fixture_row(no_passing_h=True)], expected_rows=1), "residue", 1)
    expect("non-unique-headroom-family", lambda: (
        select_headroom([{"h": value, "pass": False} for value in HEADROOMS]
                        + [{"h": 4, "pass": True}]), 0),
        wanted_exception=True)
    expect("could-not-run-incomplete-grid", lambda: evaluate([], expected_rows=1),
           wanted_exception=True)
    expect("could-not-run-exit", lambda: run_analysis("missing-r5", "missing-r8"),
           "could-not-run", 2)

    # Exercise event joining/replay itself, including wrap-safe tick arithmetic.
    client = [{"ev": "client_connected", "cid": 7, "t": 0.1}]
    server = []
    for index in range(20):
        sequence = index + 1
        stamp = tick_add(UINT32_MASK - 5, index)
        client.append({"ev": "command_sent", "seq": sequence,
                       "tick": stamp, "t": 9.0 + index})
        if index >= 1:
            client.append({"ev": "correction_received", "accepted": True,
                           "seq": sequence, "tick": tick_add(stamp, -20),
                           "t": 9.1 + index})
        client.append({"ev": "estimator_sample", "seq": sequence,
                       "stamp": stamp, "observed": tick_add(stamp, -1),
                       "t": 9.2 + index})
        server.append({"ev": "command_accepted", "cid": 7,
                       "seq": sequence, "delta": 0, "t": 10.0 + index})
    replay = replay_client(client, server, "wrap-replay")
    checks.append({
        "fixture": "wrap-safe-event-replay",
        "ok": replay["bridge_span"] == 0
              and replay["unjoined_corrections"] == 0
              and replay["coverage_fraction"] == 1.0,
    })

    # Sequence zero is a legal ushort value, not a sentinel.  An echo for it must
    # obey the same causal-prior join rule as every other sequence.
    zero_client = [
        {"ev": "client_connected", "cid": 9, "t": 0.1},
        {"ev": "command_sent", "seq": 1, "tick": 101, "t": 9.0},
        {"ev": "estimator_sample", "seq": 1, "stamp": 101,
         "observed": 100, "t": 9.01},
        {"ev": "correction_received", "accepted": True, "seq": 0,
         "tick": 80, "t": 9.1},
        {"ev": "command_sent", "seq": 2, "tick": 102, "t": 10.0},
        {"ev": "correction_received", "accepted": True, "seq": 1,
         "tick": 81, "t": 10.01},
        {"ev": "estimator_sample", "seq": 2, "stamp": 102,
         "observed": 101, "t": 10.02},
    ]
    zero_server = [
        {"ev": "command_accepted", "cid": 9, "seq": 1,
         "delta": 0, "t": 10.1},
        {"ev": "command_accepted", "cid": 9, "seq": 2,
         "delta": 0, "t": 10.2},
    ]
    zero_replay = replay_client(zero_client, zero_server, "sequence-zero")
    zero_replay["row"] = "sequence-zero"
    zero_report, zero_code = evaluate([zero_replay], expected_rows=1)
    checks.append({
        "fixture": "causally-unjoined-sequence-zero",
        "verdict": zero_report["verdict"],
        "exit": zero_code,
        "ok": (zero_code == 1 and not zero_report["A1"]["pass"]
               and zero_replay["unjoined_corrections"] == 1),
    })

    # A repeated anchor is repeated INPUT, not an inferred advancing authority.
    # After seeding at 100: Advance=>101, target=101 => 101; next Advance=>102,
    # same target=>slew -1=>101, so the issued stamp holds.
    repeated = Estimator()
    repeated.seed_existing_state(100)
    repeated.advance_one_tick()
    repeated_first = repeated.estimate_send_tick(100)
    repeated.advance_one_tick()
    repeated_second = repeated.estimate_send_tick(100)
    checks.append({"fixture": "repeated-anchor-holds-via-slew",
                   "ok": repeated_first == 101 and repeated_second == 101})

    # GREEN DIRECTION LAST.
    expect("green-characterized", lambda: evaluate(
        [fixture_row()], expected_rows=1), "characterized", 0)

    failures = [check for check in checks if not check["ok"]]
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "checks": checks, "failures": failures}, indent=2,
                     sort_keys=True))
    return 0 if not failures else 1


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()

    output_path = None
    if "--json" in args:
        index = args.index("--json")
        if index + 1 >= len(args):
            print(json.dumps({"verdict": "could-not-run",
                              "reason": "--json needs a path"}))
            return 2
        output_path = args[index + 1]
        args = args[:index] + args[index + 2:]
    if len(args) != 2:
        print(json.dumps({
            "verdict": "could-not-run",
            "reason": "usage: analyze-d3-correction-anchor.py "
                      "<r5-matrix-dir> <r8-matrix-dir> [--json OUT] | --self-test",
        }))
        return 2

    report, code = run_analysis(args[0], args[1])
    output = json.dumps(report, indent=2, sort_keys=True)
    if output_path:
        try:
            with open(output_path, "w", encoding="utf-8") as handle:
                handle.write(output + "\n")
        except OSError as exc:
            print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}))
            return 2
        print(json.dumps({"verdict": report["verdict"],
                          "written": output_path}, sort_keys=True))
    else:
        print(output)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv))
