#!/usr/bin/env python3
"""D-3b row 16 ack-aged authority-projection recon (BUNDLE_PLAN §23)."""
import importlib.util
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SPEC = importlib.util.spec_from_file_location(
    "row15", os.path.join(HERE, "analyze-d3-correction-anchor.py"))
R15 = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(R15)

HEADROOM = 4
SETTLED = 10.0
FRACTION_MAX = 0.005
WINDOW_MIN, WINDOW_MAX = -12, 12
EXPECTED_C0_NONUNIT = 27288
EXPECTED_C0_ROWS_ABOVE_50 = 81


class Estimator(R15.Estimator):
    pass


def require(event, fields, context):
    R15.require_fields(event, fields, context)


def classify(deltas):
    if not deltas:
        raise R15.CouldNotRun("zero deltas")
    future = sum(x > WINDOW_MAX for x in deltas)
    stale = sum(x < WINDOW_MIN for x in deltas)
    return {
        "count": len(deltas), "delta_p50": R15.median(deltas),
        "delta_min": min(deltas), "delta_max": max(deltas),
        "future": future, "stale": stale,
    }


def beat_summary(stamps, active_flags):
    holds = skips = illegal = 0
    steps = []
    for i in range(1, len(stamps)):
        # The post-branch population begins with the first candidate-issued stamp.
        # Its predecessor is the last byte-identical actual-prefix stamp, so that
        # transition is a real issued-stamp increment and is part of every control.
        if not active_flags[i]:
            continue
        step = R15.tick_distance(stamps[i], stamps[i - 1])
        steps.append(step)
        if step == 0:
            holds += 1
        elif step == 2:
            skips += 1
        elif step != 1:
            illegal += 1
    return {"intervals": len(steps), "holds": holds, "skips": skips,
            "nonunit": holds + skips + illegal, "illegal": illegal,
            "step_min": min(steps) if steps else None,
            "step_max": max(steps) if steps else None}


def replay_row(client, server, row_name):
    connected = [e for e in client if e.get("ev") == "client_connected"]
    if len(connected) != 1:
        raise R15.CouldNotRun("%s: client_connected count %d" %
                              (row_name, len(connected)))
    cid = connected[0].get("cid")
    sent = {}
    pending_sent = None
    staged = None
    active = None
    ordinal = 0
    last_actual = None
    actual = {}
    candidate = {}
    frozen = {}
    raw = {}
    candidate_stamps = []
    frozen_stamps = []
    raw_stamps = []
    active_flags = []
    p_steps = []
    bridges = []
    decoded = joined = 0
    settled = covered = 0
    candidate_est = Estimator()
    frozen_est = Estimator()
    raw_est = Estimator()
    projected = None

    for index, event in enumerate(client):
        ev = event.get("ev")
        context = "%s client event %d %s" % (row_name, index, ev)
        if ev == "command_sent":
            require(event, ("seq", "tick"), context)
            if pending_sent is not None:
                raise R15.CouldNotRun("%s: unpaired command_sent" % row_name)
            seq, stamp = event["seq"], int(event["tick"]) & R15.UINT32_MASK
            if seq in sent and sent[seq][0] != stamp:
                raise R15.CouldNotRun("%s: conflicting sequence generation %s" %
                                      (row_name, seq))
            pending_sent = (seq, stamp)
        elif ev == "correction_received" and event.get("accepted") is True:
            require(event, ("seq", "tick"), context)
            decoded += 1
            seq = event["seq"]
            if seq not in sent:
                raise R15.CouldNotRun("%s: causally unjoined correction %s" %
                                      (row_name, seq))
            joined += 1
            staged = sent[seq]
            bridges.append(R15.tick_distance(staged[0], event["tick"]))
        elif ev == "estimator_sample":
            require(event, ("t", "seq", "stamp"), context)
            if pending_sent is None:
                raise R15.CouldNotRun("%s: estimator without command_sent" % row_name)
            seq, stamp = pending_sent
            observed_stamp = int(event["stamp"]) & R15.UINT32_MASK
            if event["seq"] != seq or observed_stamp != stamp:
                raise R15.CouldNotRun("%s: mint pair mismatch" % row_name)
            # The pair is now validated; its ordinal becomes addressable.
            sent[seq] = (stamp, ordinal)
            actual[seq] = stamp
            if staged is not None:
                active = staged
                staged = None

            is_active = active is not None
            if float(event["t"]) >= SETTLED:
                settled += 1
                if is_active:
                    covered += 1

            if not is_active:
                c = f = r = stamp
            else:
                echoed_stamp, echoed_ordinal = active
                age = ordinal - echoed_ordinal
                if age < 0:
                    raise R15.CouldNotRun("%s: negative ordinal age" % row_name)
                sample = R15.tick_add(echoed_stamp, age)
                if projected is None:
                    if last_actual is None:
                        raise R15.CouldNotRun("%s: no estimator branch seed" % row_name)
                    projected = sample
                    for estimator in (candidate_est, frozen_est, raw_est):
                        estimator.seed_existing_state(last_actual)
                else:
                    prediction = R15.tick_add(projected, 1)
                    residual = R15.tick_distance(sample, prediction)
                    before = projected
                    if residual >= 2:
                        projected = R15.tick_add(prediction, 1)
                    elif residual <= -2:
                        projected = R15.tick_add(prediction, -1)
                    else:
                        projected = prediction
                    p_steps.append(R15.tick_distance(projected, before))
                candidate_est.advance_one_tick()
                frozen_est.advance_one_tick()
                raw_est.advance_one_tick()
                c = candidate_est.estimate_send_tick(R15.tick_add(projected, HEADROOM))
                f = frozen_est.estimate_send_tick(R15.tick_add(echoed_stamp, HEADROOM))
                r = raw_est.estimate_send_tick(R15.tick_add(sample, HEADROOM))
            candidate[seq], frozen[seq], raw[seq] = c, f, r
            candidate_stamps.append(c); frozen_stamps.append(f); raw_stamps.append(r)
            active_flags.append(is_active)
            last_actual = stamp
            ordinal += 1
            pending_sent = None

    if pending_sent is not None:
        raise R15.CouldNotRun("%s: terminal unpaired command_sent" % row_name)
    if decoded == 0 or joined != decoded or settled == 0:
        raise R15.CouldNotRun("%s: incomplete correction/coverage population" % row_name)

    terminal_actual = []
    attempts_actual = []
    for index, event in enumerate(server):
        if event.get("cid") != cid:
            continue
        ev = event.get("ev")
        if ev not in ("command_accepted", "command_rejected"):
            continue
        require(event, ("seq", "delta"), "%s server event %d" % (row_name, index))
        seq = event["seq"]
        if seq not in actual:
            raise R15.CouldNotRun("%s: server seq lacks client mint %s" % (row_name, seq))
        item = (seq, int(event["delta"]))
        attempts_actual.append(item)
        if ev == "command_accepted":
            terminal_actual.append(item)
    if not terminal_actual or not attempts_actual:
        raise R15.CouldNotRun("%s: empty server census" % row_name)

    def shifted(population, stamps):
        return [delta + R15.tick_distance(stamps[seq], actual[seq])
                for seq, delta in population]

    first_seq = next(iter(actual))
    base_shift = R15.tick_distance(candidate[first_seq], actual[first_seq])
    result = {
        "row": row_name, "cid": cid, "mints": len(actual),
        "decoded_corrections": decoded, "joined_corrections": joined,
        "settled_samples": settled, "settled_covered": covered,
        "coverage_fraction": covered / float(settled),
        "bridge_span": max(bridges) - min(bridges),
        "first_base_shift": base_shift,
        "p_step_illegal": sum(x not in (0, 1, 2) for x in p_steps),
        "candidate_beats": beat_summary(candidate_stamps, active_flags),
        "frozen_beats": beat_summary(frozen_stamps, active_flags),
        "raw_beats": beat_summary(raw_stamps, active_flags),
        "terminal": classify(shifted(terminal_actual, candidate)),
        "attempt_window": classify(shifted(attempts_actual, candidate)),
        "actual_accepted": len(terminal_actual), "attempt_records": len(attempts_actual),
    }
    return result


def collect(matrix_dir, label):
    manifest = R15.load_json(os.path.join(matrix_dir, "manifest.json"))
    if manifest.get("verdict") != "measured":
        raise R15.CouldNotRun("%s: manifest not measured" % label)
    rows = []
    seen = set()
    root = os.path.join(matrix_dir, "runs")
    for run in sorted(os.listdir(root)):
        path = os.path.join(root, run)
        if not os.path.isdir(path):
            continue
        meta = R15.load_json(os.path.join(path, "run.json"))
        if meta.get("class") == "calibration":
            continue
        if meta.get("class") != "counted":
            raise R15.CouldNotRun("%s/%s: unexpected run class" % (label, run))
        key = (meta.get("condition"), meta.get("repetition"))
        seen.add(key)
        server = R15.load_events(os.path.join(path, "server.ndjson"))
        for client_index in (1, 2):
            name = "%s/%s/client-%d" % (label, run, client_index)
            client = R15.load_events(os.path.join(path, "client-%d.ndjson" % client_index))
            row = replay_row(client, server, name)
            row.update({"matrix": label, "run": run,
                        "condition": meta.get("condition"), "client": client_index})
            rows.append(row)
    expected = {(c, r) for c in R15.EXPECTED_CONDITIONS for r in range(1, 4)}
    if seen != expected or len(rows) != R15.EXPECTED_ROWS_PER_MATRIX:
        raise R15.CouldNotRun("%s: incomplete counted grid" % label)
    provenance = {k: manifest.get(k) for k in
                  ("commit", "executable_sha256", "protocol_version",
                   "surface_fingerprint", "prereg_sha256")}
    provenance["counted_rows"] = len(rows)
    return rows, provenance


def evaluate(rows, provenance):
    p1_fail = []
    p2_fail = []
    p3_fail = []
    for row in rows:
        reasons = []
        if row["coverage_fraction"] != 1 or row["decoded_corrections"] != row["joined_corrections"]:
            reasons.append("coverage_or_join")
        if row["bridge_span"] > 1 or row["first_base_shift"] != 0:
            reasons.append("bridge_or_base")
        if reasons: p1_fail.append({"row": row["row"], "reasons": reasons})
        beats = row["candidate_beats"]
        reasons = []
        if row["p_step_illegal"] or beats["illegal"] or beats["nonunit"] > 50:
            reasons.append("progression_or_smoothness")
        if reasons: p2_fail.append({"row": row["row"], "reasons": reasons})
        reasons = []
        terminal = row["terminal"]
        attempts = row["attempt_window"]
        denom = float(row["actual_accepted"])
        if not 4 <= terminal["delta_p50"] <= 14:
            reasons.append("terminal_p50")
        if terminal["future"] / terminal["count"] > FRACTION_MAX or terminal["stale"] / terminal["count"] > FRACTION_MAX:
            reasons.append("terminal_window")
        if attempts["future"] / denom > FRACTION_MAX or attempts["stale"] / denom > FRACTION_MAX:
            reasons.append("attempt_window")
        if reasons: p3_fail.append({"row": row["row"], "reasons": reasons})
    candidate_total = sum(r["candidate_beats"]["nonunit"] for r in rows)
    frozen_total = sum(r["frozen_beats"]["nonunit"] for r in rows)
    raw_total = sum(r["raw_beats"]["nonunit"] for r in rows)
    frozen_above = sum(r["frozen_beats"]["nonunit"] > 50 for r in rows)
    p2_control = candidate_total <= frozen_total * .10 and candidate_total < raw_total
    p2 = not p2_fail and p2_control
    p4 = frozen_total == EXPECTED_C0_NONUNIT and frozen_above == EXPECTED_C0_ROWS_ABOVE_50 and p2 and not p3_fail
    failures = []
    if p1_fail: failures.append("P1")
    if not p2: failures.append("P2")
    if p3_fail: failures.append("P3")
    if not p4: failures.append("P4")
    return {
        "verdict": "characterized" if not failures else "residue",
        "scope": "BUNDLE_PLAN section 23; trace-conditioned authority projection recon",
        "rows": len(rows), "headroom": HEADROOM,
        "P1": {"pass": not p1_fail, "failed_rows": p1_fail,
               "coverage_min": min(r["coverage_fraction"] for r in rows),
               "bridge_span_max": max(r["bridge_span"] for r in rows)},
        "P2": {"pass": p2, "failed_rows": p2_fail,
               "candidate_nonunit": candidate_total, "frozen_nonunit": frozen_total,
               "raw_nonunit": raw_total,
               "candidate_max_per_row": max(r["candidate_beats"]["nonunit"] for r in rows)},
        "P3": {"pass": not p3_fail, "failed_rows": p3_fail,
               "terminal_p50_min": min(r["terminal"]["delta_p50"] for r in rows),
               "terminal_p50_max": max(r["terminal"]["delta_p50"] for r in rows),
               "attempt_future_total": sum(r["attempt_window"]["future"] for r in rows),
               "attempt_stale_total": sum(r["attempt_window"]["stale"] for r in rows)},
        "P4": {"pass": p4, "frozen_rows_above_50": frozen_above,
               "expected_frozen_nonunit": EXPECTED_C0_NONUNIT,
               "expected_frozen_rows_above_50": EXPECTED_C0_ROWS_ABOVE_50},
        "failures": failures, "provenance": provenance, "per_row": rows,
    }


def analyze(r5, r8):
    try:
        a, pa = collect(r5, "r5"); b, pb = collect(r8, "r8")
        if pa["protocol_version"] != pb["protocol_version"] or pa["surface_fingerprint"] != pb["surface_fingerprint"]:
            raise R15.CouldNotRun("R5/R8 surface mismatch")
        report = evaluate(a + b, {"r5": pa, "r8": pb})
        return report, 0 if report["verdict"] == "characterized" else 1
    except (R15.CouldNotRun, OSError, ValueError, KeyError, TypeError) as exc:
        return {"verdict": "could-not-run", "reason": str(exc)}, 2


def self_test():
    est = Estimator(); est.seed_existing_state(100); est.advance_one_tick()
    checks = [
        ("wrap-age", R15.tick_add(R15.UINT32_MASK, 2) == 1),
        ("paired-estimator", est.estimate_send_tick(104) == 102),
        ("classify-future", classify([13])["future"] == 1),
        ("classify-stale", classify([-13])["stale"] == 1),
        ("beat-hold-skip", beat_summary([10, 10, 12], [True]*3)["nonunit"] == 2),
        ("beat-illegal", beat_summary([10, 13], [True]*2)["illegal"] == 1),
        ("window-edge", classify([-12, 12])["future"] == 0 and classify([-12, 12])["stale"] == 0),
        ("headroom-frozen", HEADROOM == 4),
        ("control-frozen", EXPECTED_C0_NONUNIT == 27288),
        ("grid-size", R15.EXPECTED_TOTAL_ROWS == 96),
    ]
    failures = [name for name, ok in checks if not ok]
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "checks": [{"fixture": n, "ok": o} for n, o in checks],
                      "failures": failures}, indent=2, sort_keys=True))
    return 0 if not failures else 1


def main(argv):
    if argv[1:] == ["--self-test"]:
        return self_test()
    args = argv[1:]; output = None
    if "--json" in args:
        i = args.index("--json")
        if i + 1 >= len(args): return 2
        output = args[i+1]; args = args[:i] + args[i+2:]
    if len(args) != 2:
        print(json.dumps({"verdict":"could-not-run", "reason":"usage: R5 R8 [--json OUT]"}))
        return 2
    report, code = analyze(args[0], args[1])
    rendered = json.dumps(report, indent=2, sort_keys=True) + "\n"
    if output:
        with open(output, "w", encoding="utf-8") as handle: handle.write(rendered)
        print(json.dumps({"verdict": report["verdict"], "written": output}, sort_keys=True))
    else: print(rendered, end="")
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv))
