#!/usr/bin/env python3
"""D-3b row 8 — residual-findings attribution over the R2 prediction matrix.

Classifies every hard snap in every counted R2 run and measures the velocity-soft
thrust-bias fraction, per docs/proposed/phase-d-activation/BUNDLE_PLAN.md §14.
ATTRIBUTION ONLY: this tool proposes no fix, moves no threshold, and re-runs nothing.

Pre-registered readings (§14.2, fixed BEFORE the real read):
  - unexplained_hard == 0 across all runs  => the hard-budget breach is scenario-driven
  - velocity-soft thrust-bias fraction >= 0.6 in EVERY counted condition => H-soft dominates
  - both hold  => verdict "attributed", exit 0
  - either fails => verdict "residue", exit 1 (a measurement, not a failure to run)
  - missing/empty inputs, zero corrections anywhere => verdict "could-not-run", exit 2
    (a zero-event read is never a pass — the repo's zero-count rule)

Hard-snap classes, client-trace-only (no cross-process clock alignment):
  connect_burst : t < 2.0 s (the B1 spawn placement + its zero-magnitude follow-ups)
  placement     : magnitude > 100 m at t >= 2.0 s (course/combat scenario repositions)
  settlement    : 2 m < magnitude <= 50 m within 2.0 s AFTER a placement on the same client
  attachment    : reason == correction_attachment_threshold
  zero          : magnitude < 0.5 m (post-exhaustion follow-ups outside the burst window)
  unexplained   : everything else — candidate genuine misprediction

Thrust bias target: |dv| of ONE 60 Hz tick of Light-armor jet acceleration =
  jetThrust 26 * sqrt(1 + 0.75^2) / 60 = 0.541666... m/s
  (Assets/Resources/Data/Armors/Light.asset:24,26; soft velocity threshold 0.5 m/s at
  SandboxSimulationSessionInstaller.cs:151). Band: +/- 0.02 m/s.

Usage:
  analyze-d3-attribution.py <matrix-dir> [--json OUT]
  analyze-d3-attribution.py --self-test
"""

import json
import math
import os
import sys
import tempfile

THRUST_BIAS = 26.0 * math.sqrt(1.0 + 0.75 * 0.75) / 60.0  # 0.5416...
BIAS_BAND = 0.02
CONNECT_BURST_SECONDS = 2.0
PLACEMENT_METRES = 100.0
SETTLEMENT_MIN_M = 2.0
SETTLEMENT_MAX_M = 50.0
SETTLEMENT_WINDOW_SECONDS = 2.0
ZERO_METRES = 0.5
BIAS_FRACTION_FLOOR = 0.6

HARD_CLASSES = ("connect_burst", "placement", "settlement", "attachment", "zero",
                "unexplained")


def read_ndjson(path):
    events = []
    with open(path, "r") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            try:
                events.append(json.loads(line))
            except ValueError:
                continue
    return events


def classify_hards(corrections):
    """corrections: list of correction_applied dicts for ONE client, any blend.
    Returns (per-class counts, unexplained event list) over blend=false events."""
    hards = [e for e in corrections if not e.get("blend")]
    placements = [e["t"] for e in hards
                  if e.get("magnitude", 0.0) > PLACEMENT_METRES
                  and e.get("t", 0.0) >= CONNECT_BURST_SECONDS]
    counts = {k: 0 for k in HARD_CLASSES}
    unexplained = []
    for e in hards:
        t = e.get("t", 0.0)
        mag = e.get("magnitude", 0.0)
        reason = e.get("reason", "")
        if reason == "correction_attachment_threshold":
            cls = "attachment"
        elif t < CONNECT_BURST_SECONDS:
            cls = "connect_burst"
        elif mag > PLACEMENT_METRES:
            cls = "placement"
        elif SETTLEMENT_MIN_M < mag <= SETTLEMENT_MAX_M and any(
                0.0 <= t - pt <= SETTLEMENT_WINDOW_SECONDS for pt in placements):
            cls = "settlement"
        elif mag < ZERO_METRES:
            cls = "zero"
        else:
            cls = "unexplained"
            unexplained.append({"t": round(t, 3), "tick": e.get("tick"),
                                "magnitude": round(mag, 3), "reason": reason})
        counts[cls] += 1
    return counts, unexplained


def soft_stats(corrections):
    vel = [e.get("magnitude", 0.0) for e in corrections
           if e.get("blend") and e.get("reason") == "correction_velocity_threshold"]
    pos = [e.get("magnitude", 0.0) for e in corrections
           if e.get("blend") and e.get("reason") == "correction_position_threshold"]
    in_band = sum(1 for m in vel if abs(m - THRUST_BIAS) <= BIAS_BAND)
    return {
        "velocity_n": len(vel),
        "velocity_bias_in_band": in_band,
        "velocity_bias_fraction": round(in_band / len(vel), 4) if vel else None,
        "position_n": len(pos),
        "position_p50": round(sorted(pos)[len(pos) // 2], 4) if pos else None,
    }


def duplicate_ratio(server_events):
    accepted = sum(1 for e in server_events if e.get("ev") == "command_accepted")
    dup = sum(1 for e in server_events
              if e.get("ev") == "command_rejected"
              and e.get("reason") == "command_duplicate")
    other_rej = sum(1 for e in server_events
                    if e.get("ev") == "command_rejected"
                    and e.get("reason") != "command_duplicate")
    return {"accepted": accepted, "command_duplicate": dup,
            "other_rejections": other_rej,
            "duplicate_per_accepted": round(dup / accepted, 3) if accepted else None}


def analyze_run(run_dir):
    server_path = os.path.join(run_dir, "server.ndjson")
    if not os.path.isfile(server_path):
        raise FileNotFoundError(server_path)
    clients = sorted(
        f for f in os.listdir(run_dir)
        if f.startswith("client-") and f.endswith(".ndjson"))
    if not clients:
        raise FileNotFoundError(os.path.join(run_dir, "client-*.ndjson"))

    hard_counts = {k: 0 for k in HARD_CLASSES}
    unexplained = []
    soft = {"velocity_n": 0, "velocity_bias_in_band": 0, "position_n": 0}
    pos_p50s = []
    corrections_total = 0
    for cf in clients:
        events = read_ndjson(os.path.join(run_dir, cf))
        corr = [e for e in events if e.get("ev") == "correction_applied"]
        corrections_total += len(corr)
        counts, unexp = classify_hards(corr)
        for k in HARD_CLASSES:
            hard_counts[k] += counts[k]
        for u in unexp:
            u["client"] = cf
            unexplained.append(u)
        s = soft_stats(corr)
        soft["velocity_n"] += s["velocity_n"]
        soft["velocity_bias_in_band"] += s["velocity_bias_in_band"]
        soft["position_n"] += s["position_n"]
        if s["position_p50"] is not None:
            pos_p50s.append(s["position_p50"])

    soft["velocity_bias_fraction"] = (
        round(soft["velocity_bias_in_band"] / soft["velocity_n"], 4)
        if soft["velocity_n"] else None)
    soft["position_p50_per_client"] = pos_p50s
    return {
        "corrections_total": corrections_total,
        "hard": hard_counts,
        "unexplained_events": unexplained,
        "soft": soft,
        "ambient": duplicate_ratio(read_ndjson(server_path)),
    }


def analyze_matrix(matrix_dir):
    runs_dir = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_dir):
        return {"verdict": "could-not-run",
                "reason": "missing runs dir: %s" % runs_dir}, 2
    run_names = sorted(
        d for d in os.listdir(runs_dir)
        if os.path.isdir(os.path.join(runs_dir, d))
        and not d.startswith("calibration-"))
    if not run_names:
        return {"verdict": "could-not-run", "reason": "no counted runs"}, 2

    conditions = {}
    total_corrections = 0
    try:
        for name in run_names:
            cond = name.rsplit("-", 1)[0]
            result = analyze_run(os.path.join(runs_dir, name))
            total_corrections += result["corrections_total"]
            bucket = conditions.setdefault(cond, {
                "runs": 0,
                "hard": {k: 0 for k in HARD_CLASSES},
                "unexplained_events": [],
                "velocity_n": 0, "velocity_bias_in_band": 0, "position_n": 0,
                "duplicate_per_accepted": [],
            })
            bucket["runs"] += 1
            for k in HARD_CLASSES:
                bucket["hard"][k] += result["hard"][k]
            for u in result["unexplained_events"]:
                u["run"] = name
                bucket["unexplained_events"].append(u)
            bucket["velocity_n"] += result["soft"]["velocity_n"]
            bucket["velocity_bias_in_band"] += result["soft"]["velocity_bias_in_band"]
            bucket["position_n"] += result["soft"]["position_n"]
            if result["ambient"]["duplicate_per_accepted"] is not None:
                bucket["duplicate_per_accepted"].append(
                    result["ambient"]["duplicate_per_accepted"])
    except FileNotFoundError as exc:
        return {"verdict": "could-not-run", "reason": "missing input: %s" % exc}, 2

    if total_corrections == 0:
        return {"verdict": "could-not-run",
                "reason": "zero correction_applied events across all runs "
                          "(a zero-event read is never a pass)"}, 2

    unexplained_total = 0
    bias_ok = True
    for cond, b in conditions.items():
        unexplained_total += b["hard"]["unexplained"]
        b["velocity_bias_fraction"] = (
            round(b["velocity_bias_in_band"] / b["velocity_n"], 4)
            if b["velocity_n"] else None)
        if b["velocity_bias_fraction"] is None or \
                b["velocity_bias_fraction"] < BIAS_FRACTION_FLOOR:
            bias_ok = False

    attributed = (unexplained_total == 0) and bias_ok
    report = {
        "verdict": "attributed" if attributed else "residue",
        "matrix_dir": matrix_dir,
        "counted_runs": len(run_names),
        "corrections_total": total_corrections,
        "thrust_bias_target": round(THRUST_BIAS, 6),
        "bias_band": BIAS_BAND,
        "bias_fraction_floor": BIAS_FRACTION_FLOOR,
        "unexplained_hard_total": unexplained_total,
        "readings": {
            "hard_breach_scenario_driven": unexplained_total == 0,
            "soft_dominated_by_one_tick_thrust_bias": bias_ok,
        },
        "conditions": conditions,
    }
    return report, (0 if attributed else 1)


# ---------------------------------------------------------------- self-test

def _write_run(root, name, client_events, server_events=None):
    d = os.path.join(root, "runs", name)
    os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, "client-1.ndjson"), "w") as fh:
        for e in client_events:
            fh.write(json.dumps(e) + "\n")
    with open(os.path.join(d, "server.ndjson"), "w") as fh:
        for e in (server_events or [{"ev": "command_accepted"}] * 10):
            fh.write(json.dumps(e) + "\n")


def _corr(t, tick, blend, mag, reason):
    return {"ev": "correction_applied", "t": t, "tick": tick, "blend": blend,
            "magnitude": mag, "reason": reason}


def _scenario_shaped_run():
    """Hard snaps all scenario-shaped, softs at the thrust bias."""
    ev = [
        _corr(0.59, 74, False, 1326.7, "rollback_history_exhausted"),
        _corr(0.61, 76, False, 0.0, "rollback_history_exhausted"),
        _corr(9.2, 589, False, 478.4, "correction_position_threshold"),
        _corr(29.8, 1827, False, 0.24, "correction_attachment_threshold"),
        _corr(34.1, 2088, False, 1528.7, "correction_position_threshold"),
        _corr(34.4, 2101, False, 15.71, "correction_position_threshold"),
        _corr(34.6, 2117, False, 15.54, "correction_position_threshold"),
    ]
    for i in range(40):
        ev.append(_corr(10.0 + i * 0.5, 600 + i * 30, True, 0.5417,
                        "correction_velocity_threshold"))
    for i in range(10):
        ev.append(_corr(12.0 + i, 700 + i * 60, True, 0.28,
                        "correction_position_threshold"))
    return ev


def self_test():
    failures = []

    def check(label, expected_exit, expected_verdict, mutate=None):
        with tempfile.TemporaryDirectory() as root:
            events = _scenario_shaped_run()
            server = None
            if mutate:
                events, server = mutate(events)
            _write_run(root, "clean-20-01", events, server)
            report, code = analyze_matrix(root)
            ok = code == expected_exit and report["verdict"] == expected_verdict
            if not ok:
                failures.append("%s: expected (%s, %s) got (%s, %s)" % (
                    label, expected_exit, expected_verdict, code,
                    report["verdict"]))

    # 1. attributed in the positive direction
    check("scenario-shaped run", 0, "attributed")

    # 2. one unexplained mid-course hard flips the verdict
    def add_unexplained(ev):
        ev.append(_corr(20.0, 1200, False, 30.0, "correction_position_threshold"))
        return ev, None
    check("mid-course 30 m hard", 1, "residue", add_unexplained)

    # 3. off-bias softs flip the verdict
    def offbias(ev):
        out = [e for e in ev if not (e["blend"] if "blend" in e else False)]
        for i in range(40):
            out.append(_corr(10.0 + i * 0.5, 600 + i * 30, True, 0.9 + 0.01 * i,
                             "correction_velocity_threshold"))
        return out, None
    check("off-bias velocity softs", 1, "residue", offbias)

    # 4. missing client file => could-not-run
    with tempfile.TemporaryDirectory() as root:
        d = os.path.join(root, "runs", "clean-20-01")
        os.makedirs(d)
        with open(os.path.join(d, "server.ndjson"), "w") as fh:
            fh.write(json.dumps({"ev": "command_accepted"}) + "\n")
        report, code = analyze_matrix(root)
        if code != 2 or report["verdict"] != "could-not-run":
            failures.append("missing client file: got (%s, %s)" % (
                code, report["verdict"]))

    # 5. zero corrections anywhere => could-not-run (never a pass)
    def no_corrections(ev):
        return [{"ev": "tick", "t": 1.0}], None
    check("zero corrections", 2, "could-not-run", no_corrections)

    # 6. empty matrix => could-not-run
    with tempfile.TemporaryDirectory() as root:
        os.makedirs(os.path.join(root, "runs"))
        report, code = analyze_matrix(root)
        if code != 2:
            failures.append("empty matrix: got %s" % code)

    verdict = "pass" if not failures else "fail"
    print(json.dumps({"verdict": verdict, "self_test_failures": failures},
                     indent=2))
    return 0 if not failures else 1


def main(argv):
    if len(argv) >= 2 and argv[1] == "--self-test":
        return self_test()
    if len(argv) < 2:
        print(json.dumps({"verdict": "could-not-run",
                          "reason": "usage: analyze-d3-attribution.py "
                                    "<matrix-dir> [--json OUT] | --self-test"}))
        return 64
    matrix_dir = argv[1]
    out_path = None
    if "--json" in argv:
        i = argv.index("--json")
        if i + 1 >= len(argv):
            print(json.dumps({"verdict": "could-not-run",
                              "reason": "--json needs a path"}))
            return 64
        out_path = argv[i + 1]
    report, code = analyze_matrix(matrix_dir)
    text = json.dumps(report, indent=2)
    print(text)
    if out_path:
        with open(out_path, "w") as fh:
            fh.write(text + "\n")
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv))
