#!/usr/bin/env python3
"""D-3b row 9 — server-half recon: application-tick skew over the R2 AND R3 matrices.

Characterizes the server-side mechanism R3 (frozen) named as its successor's first
deliverable (docs/MULTIPLAYER_D3_B1_RESULT_R3.md section 4.4; plan section 16):
the stamp-vs-applied tick distribution, the hold/skip beat structure, the admission
margin, and the attachment-correction correlation. RECON ONLY: this tool proposes no
fix, moves no threshold, and re-runs nothing.

The join (verified zero-unjoined on six probed runs before this tool was written):
  command_sent (client)        seq -> stamp tick        (the client's estimator stamp)
  correction_received (client) (tick, seq)              seq = the sequence the server
                                                        applier ACTUALLY APPLIED at
                                                        that authoritative tick, 60 Hz
  applied-skew(T) = T - stamp(seq applied at T)
The per-(run, client) MODE of the skew is the connection-time tick-space bridge; the
OFF-MODE fraction is the phase-oscillation measurement. Applied-seq steps between
consecutive corrections decompose the oscillation: step 0 = hold (one command drove
two ticks), step >= 2 = skip (a sequence's input never drove any tick).
Admission margin: command_accepted.delta (server, per cid) — negative means the
command was already due at ingress and the due-now seam (SimCommandQueue.cs:377-443)
applied it at the CURRENT tick, not its stamped one.

Pre-registered readings (plan section 16.2, fixed BEFORE the real read):
  S1: every counted R2 (run x client): off-mode fraction <= 0.01 AND attachment
      corrections <= 10.
  S2: classify R3 (run x client): STORM = attachment corrections >= 100, QUIET = <= 10,
      GRAY otherwise (reported, refutes nothing, flagged). Every STORM has off-mode
      fraction >= 0.05; every QUIET <= 0.01.
  S3: every R3 STORM has admission delta p50 <= 0; every R3 QUIET and every R2
      (run x client) has delta p50 >= +1.
  all hold  => verdict "characterized", exit 0
  any fails => verdict "residue", exit 1 (a measurement, not a failure to run)
  missing/empty inputs, zero corrections, unjoined > 5% => "could-not-run", exit 2
  (a zero-event read is never a pass — the repo's zero-count rule)

Usage:
  analyze-d3-serverskew.py <r2-matrix-dir> <r3-matrix-dir> [--json OUT]
  analyze-d3-serverskew.py --self-test
"""

import json
import os
import sys
import tempfile

OFF_MODE_LOCKED_MAX = 0.01
OFF_MODE_STORM_MIN = 0.05
ATT_QUIET_MAX = 10
ATT_STORM_MIN = 100
DELTA_EARLY_MIN = 1
UNJOINED_MAX_FRACTION = 0.05
ATTACH_REASON = "correction_attachment_threshold"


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


def percentile50(values):
    if not values:
        return None
    ordered = sorted(values)
    n = len(ordered)
    mid = n // 2
    if n % 2 == 1:
        return float(ordered[mid])
    return (ordered[mid - 1] + ordered[mid]) / 2.0


def analyze_client(client_events, server_events):
    """One (run, client). Returns (row dict, error string or None)."""
    cid = None
    stamp = {}
    received = []          # (tick, seq) in trace order
    attachment_ticks = []
    for e in client_events:
        ev = e.get("ev")
        if ev == "client_connected" and cid is None:
            cid = e.get("cid")
        elif ev == "command_sent":
            stamp[e.get("seq")] = e.get("tick")
        elif ev == "correction_received":
            received.append((e.get("tick"), e.get("seq")))
        elif ev == "correction_applied" and e.get("reason") == ATTACH_REASON:
            attachment_ticks.append(e.get("tick"))

    if cid is None:
        return None, "no client_connected event"
    if not received:
        return None, "zero correction_received events"

    skew_by_tick = {}
    skew_counts = {}
    unjoined = 0
    holds = 0
    skips = 0
    skipped_sequences = 0
    backwards = 0
    prev_seq = None
    for tick, seq in received:
        if seq in stamp:
            skew = tick - stamp[seq]
            skew_by_tick[tick] = skew
            skew_counts[skew] = skew_counts.get(skew, 0) + 1
        else:
            unjoined += 1
        if prev_seq is not None:
            step = seq - prev_seq
            if step == 0:
                holds += 1
            elif step >= 2:
                skips += 1
                skipped_sequences += step - 1
            elif step < 0:
                backwards += 1
        prev_seq = seq

    joined = len(received) - unjoined
    if joined == 0:
        return None, "zero joined corrections"
    if unjoined / float(len(received)) > UNJOINED_MAX_FRACTION:
        return None, "unjoined fraction %.3f exceeds %.2f" % (
            unjoined / float(len(received)), UNJOINED_MAX_FRACTION)

    mode = max(skew_counts, key=lambda k: skew_counts[k])
    off_mode = joined - skew_counts[mode]
    off_fraction = off_mode / float(joined)

    off_ticks = set(t for t, s in skew_by_tick.items() if s != mode)
    in_ticks = set(t for t, s in skew_by_tick.items() if s == mode)
    att_on_off = sum(1 for t in attachment_ticks if t in off_ticks)
    att_on_in = sum(1 for t in attachment_ticks if t in in_ticks)
    rate_off = att_on_off / float(len(off_ticks)) if off_ticks else None
    rate_in = att_on_in / float(len(in_ticks)) if in_ticks else None

    deltas = []
    fills = {"hold_last_input": 0, "zero_input": 0}
    for e in server_events:
        ev = e.get("ev")
        if e.get("cid") != cid:
            continue
        if ev == "command_accepted":
            deltas.append(e.get("delta"))
        elif ev == "command_missing":
            arm = e.get("arm")
            if arm in fills:
                fills[arm] += 1

    deviation_hist = {}
    for skew, count in sorted(skew_counts.items()):
        deviation_hist[str(skew - mode)] = count

    return {
        "cid": cid,
        "corrections": len(received),
        "unjoined": unjoined,
        "skew_mode": mode,
        "off_mode_fraction": round(off_fraction, 5),
        "deviation_hist": deviation_hist,
        "holds": holds,
        "skips": skips,
        "skipped_sequences": skipped_sequences,
        "backwards_steps": backwards,
        "attachment_corrections": len(attachment_ticks),
        "attachment_rate_off_phase": None if rate_off is None else round(rate_off, 5),
        "attachment_rate_in_phase": None if rate_in is None else round(rate_in, 5),
        "delta_p50": percentile50(deltas),
        "delta_negative_fraction":
            None if not deltas else round(
                sum(1 for d in deltas if d < 0) / float(len(deltas)), 5),
        "accepted_count": len(deltas),
        "fills": fills,
    }, None


def analyze_matrix(matrix_dir):
    """Returns (rows list, error string or None). rows: one per (run, client)."""
    runs_dir = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_dir):
        return None, "missing runs dir: %s" % runs_dir
    rows = []
    run_names = sorted(
        d for d in os.listdir(runs_dir)
        if os.path.isdir(os.path.join(runs_dir, d))
        and not d.startswith("calibration"))
    if not run_names:
        return None, "no counted runs in %s" % runs_dir
    for run in run_names:
        run_dir = os.path.join(runs_dir, run)
        server_path = os.path.join(run_dir, "server.ndjson")
        if not os.path.isfile(server_path):
            return None, "%s: missing server.ndjson" % run
        server_events = read_ndjson(server_path)
        clients = sorted(
            f for f in os.listdir(run_dir)
            if f.startswith("client-") and f.endswith(".ndjson"))
        if not clients:
            return None, "%s: no client traces" % run
        condition = run.rsplit("-", 1)[0]
        for client_file in clients:
            events = read_ndjson(os.path.join(run_dir, client_file))
            row, err = analyze_client(events, server_events)
            if err:
                return None, "%s/%s: %s" % (run, client_file, err)
            row["run"] = run
            row["condition"] = condition
            row["client"] = client_file.replace(".ndjson", "")
            rows.append(row)
    return rows, None


def classify_r3(row):
    att = row["attachment_corrections"]
    if att >= ATT_STORM_MIN:
        return "storm"
    if att <= ATT_QUIET_MAX:
        return "quiet"
    return "gray"


def evaluate(r2_rows, r3_rows):
    failures = []
    grays = []

    for row in r2_rows:
        label = "R2 %s/%s" % (row["run"], row["client"])
        if row["off_mode_fraction"] > OFF_MODE_LOCKED_MAX:
            failures.append("S1: %s off-mode fraction %.4f > %.2f" % (
                label, row["off_mode_fraction"], OFF_MODE_LOCKED_MAX))
        if row["attachment_corrections"] > ATT_QUIET_MAX:
            failures.append("S1: %s attachment corrections %d > %d" % (
                label, row["attachment_corrections"], ATT_QUIET_MAX))
        if row["delta_p50"] is None or row["delta_p50"] < DELTA_EARLY_MIN:
            failures.append("S3: %s delta p50 %s < +%d" % (
                label, row["delta_p50"], DELTA_EARLY_MIN))

    for row in r3_rows:
        label = "R3 %s/%s" % (row["run"], row["client"])
        cls = classify_r3(row)
        row["classification"] = cls
        if cls == "gray":
            grays.append(label)
            continue
        if cls == "storm":
            if row["off_mode_fraction"] < OFF_MODE_STORM_MIN:
                failures.append("S2: %s STORM but off-mode fraction %.4f < %.2f" % (
                    label, row["off_mode_fraction"], OFF_MODE_STORM_MIN))
            if row["delta_p50"] is None or row["delta_p50"] > 0:
                failures.append("S3: %s STORM but delta p50 %s > 0" % (
                    label, row["delta_p50"]))
        else:
            if row["off_mode_fraction"] > OFF_MODE_LOCKED_MAX:
                failures.append("S2: %s QUIET but off-mode fraction %.4f > %.2f" % (
                    label, row["off_mode_fraction"], OFF_MODE_LOCKED_MAX))
            if row["delta_p50"] is None or row["delta_p50"] < DELTA_EARLY_MIN:
                failures.append("S3: %s QUIET but delta p50 %s < +%d" % (
                    label, row["delta_p50"], DELTA_EARLY_MIN))

    return failures, grays


def run_analysis(r2_dir, r3_dir):
    r2_rows, err = analyze_matrix(r2_dir)
    if err:
        return {"verdict": "could-not-run", "reason": "R2: %s" % err}, 2
    r3_rows, err = analyze_matrix(r3_dir)
    if err:
        return {"verdict": "could-not-run", "reason": "R3: %s" % err}, 2

    failures, grays = evaluate(r2_rows, r3_rows)
    storms = sum(1 for r in r3_rows if r.get("classification") == "storm")
    quiets = sum(1 for r in r3_rows if r.get("classification") == "quiet")

    report = {
        "verdict": "characterized" if not failures else "residue",
        "readings_failed": failures,
        "r3_gray_rows": grays,
        "r3_storm_rows": storms,
        "r3_quiet_rows": quiets,
        "r2": r2_rows,
        "r3": r3_rows,
    }
    return report, 0 if not failures else 1


# ---------------------------------------------------------------- self-test

def _write_fixture_run(run_dir, n_ticks, locked, storm, delta_p50, cid=1):
    """Synthesize one run: client-1.ndjson + server.ndjson."""
    os.makedirs(run_dir)
    client = [{"ev": "client_connected", "cid": cid, "t": 0.1}]
    server = []
    base_stamp = 100          # client stamp space
    bridge = -20              # applied tick = stamp + bridge when in phase
    seq = 0
    applied = []              # (tick, seq)
    tick = base_stamp + bridge
    while seq < n_ticks:
        seq += 1
        client.append({"ev": "command_sent", "seq": seq,
                       "tick": base_stamp + seq, "t": 0.1 + seq * 0.016})
        server.append({"ev": "command_accepted", "cid": cid, "seq": seq,
                       "delta": delta_p50, "t": 0.1 + seq * 0.016})
    if locked:
        for s in range(1, n_ticks + 1):
            applied.append((base_stamp + bridge + s, s))
    else:
        # hold/skip beat: every 4th sequence is held one tick then skipped past,
        # yielding ~25% off-mode ticks.
        s = 1
        t = base_stamp + bridge + 1
        while s <= n_ticks:
            if s % 4 == 0 and s + 1 <= n_ticks:
                applied.append((t, s - 1))      # hold: previous seq drives this tick
                applied.append((t + 1, s + 1))  # skip: seq s never applied
                s += 2
                t += 2
            else:
                applied.append((t, s))
                s += 1
                t += 1
    for tick, s in applied:
        client.append({"ev": "correction_received", "tick": tick, "seq": s,
                       "t": 0.5 + tick * 0.016})
    if storm:
        for tick, s in applied[: n_ticks // 2]:
            client.append({"ev": "correction_applied", "tick": tick,
                           "reason": ATTACH_REASON, "blend": False,
                           "magnitude": 0.004, "t": 0.5 + tick * 0.016})
    with open(os.path.join(run_dir, "client-1.ndjson"), "w") as fh:
        for e in client:
            fh.write(json.dumps(e) + "\n")
    with open(os.path.join(run_dir, "server.ndjson"), "w") as fh:
        for e in server:
            fh.write(json.dumps(e) + "\n")


def _write_fixture_matrix(root, name, runs):
    """runs: list of (run_name, locked, storm, delta_p50)."""
    matrix = os.path.join(root, name)
    for run_name, locked, storm, delta in runs:
        _write_fixture_run(os.path.join(matrix, "runs", run_name),
                           400, locked, storm, delta)
    return matrix


def self_test():
    failures = []

    def check(label, r2_runs, r3_runs, expected_exit, expected_verdict,
              mutate=None):
        with tempfile.TemporaryDirectory() as root:
            r2 = _write_fixture_matrix(root, "r2", r2_runs)
            r3 = _write_fixture_matrix(root, "r3", r3_runs)
            if mutate:
                mutate(r2, r3)
            report, code = run_analysis(r2, r3)
            if code != expected_exit or report["verdict"] != expected_verdict:
                failures.append(
                    "%s: expected %d/%s got %d/%s (%s)" % (
                        label, expected_exit, expected_verdict, code,
                        report["verdict"],
                        "; ".join(report.get("readings_failed", []))[:300]
                        or report.get("reason", "")))

    good_r2 = [("clean-20-01", True, False, 4), ("clean-50-01", True, False, 4)]
    good_r3 = [("clean-50-01", False, True, -1), ("clean-100-01", True, False, 4)]

    # 1. the confirming direction: locked R2, storm-oscillating R3 => characterized
    check("all-good", good_r2, good_r3, 0, "characterized")

    # 2. S1 red: an R2 run oscillates
    check("r2-oscillates",
          [("clean-20-01", False, False, 4), ("clean-50-01", True, False, 4)],
          good_r3, 1, "residue")

    # 3. S2 red: an R3 storm run is phase-locked
    check("storm-but-locked", good_r2,
          [("clean-50-01", True, True, -1), ("clean-100-01", True, False, 4)],
          1, "residue")

    # 4. S3 red: an R3 storm run has early admission margin
    check("storm-but-early", good_r2,
          [("clean-50-01", False, True, 4), ("clean-100-01", True, False, 4)],
          1, "residue")

    # 5. S2 red the other way: a quiet R3 run oscillates
    check("quiet-but-oscillating", good_r2,
          [("clean-50-01", False, True, -1), ("clean-100-01", False, False, 4)],
          1, "residue")

    # 6. could-not-run: a client trace with zero corrections
    def strip_corrections(r2, r3):
        path = os.path.join(r3, "runs", "clean-50-01", "client-1.ndjson")
        kept = [line for line in open(path)
                if '"ev": "correction_received"' not in line
                and '"ev":"correction_received"' not in line]
        with open(path, "w") as fh:
            fh.writelines(kept)
    check("zero-corrections", good_r2, good_r3, 2, "could-not-run",
          mutate=strip_corrections)

    # 7. could-not-run: missing runs dir
    with tempfile.TemporaryDirectory() as root:
        r2 = _write_fixture_matrix(root, "r2", good_r2)
        report, code = run_analysis(r2, os.path.join(root, "nope"))
        if code != 2 or report["verdict"] != "could-not-run":
            failures.append("missing-dir: expected 2/could-not-run got %d/%s" % (
                code, report["verdict"]))

    verdict = "pass" if not failures else "fail"
    print(json.dumps({"verdict": verdict, "self_test_failures": failures},
                     indent=2))
    return 0 if not failures else 1


def main(argv):
    if len(argv) >= 2 and argv[1] == "--self-test":
        return self_test()
    if len(argv) < 3:
        print(json.dumps({"verdict": "could-not-run",
                          "reason": "usage: analyze-d3-serverskew.py "
                                    "<r2-dir> <r3-dir> [--json OUT] | --self-test"}))
        return 2
    r2_dir, r3_dir = argv[1], argv[2]
    out_path = None
    if "--json" in argv:
        idx = argv.index("--json")
        if idx + 1 >= len(argv):
            print(json.dumps({"verdict": "could-not-run",
                              "reason": "--json needs a path"}))
            return 2
        out_path = argv[idx + 1]
    report, code = run_analysis(r2_dir, r3_dir)
    text = json.dumps(report, indent=2, sort_keys=True)
    if out_path:
        with open(out_path, "w") as fh:
            fh.write(text + "\n")
        summary = {k: v for k, v in report.items() if k not in ("r2", "r3")}
        print(json.dumps(summary, indent=2, sort_keys=True))
    else:
        print(text)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv))
