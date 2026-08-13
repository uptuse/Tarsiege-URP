#!/usr/bin/env python3
"""D-3b row 11 estimator/clock-phase/branch recon analyzer (BUNDLE_PLAN §18).

Reads a matrix produced by ``Tools/d3-prediction-matrix.sh`` whose player carried the
row-11 instruments (``estimator_sample``, ``clock_phase_sample``,
``prediction_branch_sample``) and scores the three pre-registered readings fixed in
BUNDLE_PLAN §18 BEFORE the first run:

  E1  the estimator's issued lead at mint tracks the server's admission margin:
      per (run x client), |median(command_accepted.delta) - median(estimator lead)|
      <= 2 ticks.  (The companion lock reading — every row phase-locked — is
      analyze-d3-serverskew.py's, an already-self-tested instrument; this tool does
      not re-implement it.)
  E2  the sim-clock / network-clock phase relation is a per-connection constant:
      per row, over the settled window (first 10%% of samples dropped), the
      per-frame offset (sim_tick - network_time_tick) spans <= 1 tick.
  E3  the branch instrument joins: aligning prediction_branch_sample against
      b1_authoritative_sample at the modal (server_time_tick - sim_tick) bridge
      (scanning +/-5 around it, best alignment reported), the attach-disagreement
      fraction is <= 0.05 per row — the standing tree has no storm, so the
      instrument must show none.

Verdicts: all rows pass all three -> ``characterized`` (exit 0); any counterexample
-> ``residue`` (exit 1) — a measurement, not a failure to run; missing inputs or
zero events -> ``could-not-run`` (exit 2): a zero-event read is never a pass.

Stdlib only.  ``--self-test`` proves every verdict reachable in BOTH directions,
red fixtures first, before any real read is trusted.
"""

import json
import os
import sys
import tempfile

E1_TRACK_TICKS = 2
E2_SPAN_TICKS = 1
E2_SETTLE_FRACTION = 0.10
E3_DISAGREE_MAX = 0.05
E3_SCAN = 5
CALIBRATION_PREFIX = "calibration"


def load_events(path):
    events = []
    with open(path, "r", encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            try:
                events.append(json.loads(line))
            except ValueError:
                continue
    return events


def median(values):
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
    leads = []
    phase = []            # (sample, server_time_tick, network_time_tick, sim_tick)
    branch = {}           # client sim tick -> attached (latest wins: replay rewrites)
    for e in client_events:
        ev = e.get("ev")
        if ev == "client_connected" and cid is None:
            cid = e.get("cid")
        elif ev == "estimator_sample":
            leads.append(e.get("lead"))
        elif ev == "clock_phase_sample":
            phase.append((e.get("sample"), e.get("server_time_tick"),
                          e.get("network_time_tick"), e.get("sim_tick")))
        elif ev == "prediction_branch_sample":
            branch[e.get("tick")] = bool(e.get("attached"))

    if cid is None:
        return None, "no client_connected event"
    if not leads:
        return None, "zero estimator_sample events"
    if not phase:
        return None, "zero clock_phase_sample events"
    if not branch:
        return None, "zero prediction_branch_sample events"

    deltas = []
    server_attach = {}    # server tick -> attached
    for e in server_events:
        if e.get("cid") != cid:
            continue
        ev = e.get("ev")
        if ev == "command_accepted":
            deltas.append(e.get("delta"))
        elif ev == "b1_authoritative_sample":
            server_attach[e.get("tick")] = bool(e.get("attached"))
    if not deltas:
        return None, "zero command_accepted events for cid %s" % cid
    if not server_attach:
        return None, "zero b1_authoritative_sample events for cid %s" % cid

    # E1 — the issued lead vs the admission margin.
    lead_p50 = median(leads)
    delta_p50 = median(deltas)
    e1_gap = abs(delta_p50 - lead_p50)
    e1_pass = e1_gap <= E1_TRACK_TICKS

    # E2 — phase constancy over the settled window.  Samples where either clock has
    # not started yet (zero) are pre-session and excluded.
    live = [(s, st, nt, sim) for (s, st, nt, sim) in phase
            if nt and sim]
    settled = live[int(len(live) * E2_SETTLE_FRACTION):]
    if not settled:
        return None, "zero settled clock_phase_sample rows"
    offsets = [sim - nt for (_, _, nt, sim) in settled]
    e2_span = max(offsets) - min(offsets)
    e2_pass = e2_span <= E2_SPAN_TICKS

    # E3 — branch join at the modal server<->sim bridge, best alignment in a
    # +/-E3_SCAN window.
    bridge_counts = {}
    for (_, st, _, sim) in settled:
        if st and sim:
            b = st - sim
            bridge_counts[b] = bridge_counts.get(b, 0) + 1
    if not bridge_counts:
        return None, "no usable server_time/sim bridge samples"
    bridge_mode = max(bridge_counts, key=lambda k: bridge_counts[k])
    best = None
    for candidate in range(bridge_mode - E3_SCAN, bridge_mode + E3_SCAN + 1):
        joined = 0
        disagreed = 0
        for tick, attached in branch.items():
            server = server_attach.get(tick + candidate)
            if server is None:
                continue
            joined += 1
            if server != attached:
                disagreed += 1
        if joined == 0:
            continue
        fraction = disagreed / float(joined)
        if best is None or fraction < best[1] or (
                fraction == best[1] and abs(candidate - bridge_mode) <
                abs(best[0] - bridge_mode)):
            best = (candidate, fraction, joined)
    if best is None:
        return None, "branch join found zero overlapping ticks"
    e3_offset, e3_fraction, e3_joined = best
    e3_pass = e3_fraction <= E3_DISAGREE_MAX

    return {
        "cid": cid,
        "mint_samples": len(leads),
        "lead_p50": lead_p50,
        "delta_p50": delta_p50,
        "e1_gap": round(e1_gap, 3),
        "e1_pass": e1_pass,
        "phase_samples": len(settled),
        "e2_offset_span": e2_span,
        "e2_pass": e2_pass,
        "bridge_mode": bridge_mode,
        "e3_alignment": e3_offset,
        "e3_joined": e3_joined,
        "e3_disagree_fraction": round(e3_fraction, 5),
        "e3_pass": e3_pass,
    }, None


def run_analysis(matrix_dir):
    runs_dir = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_dir):
        return {"verdict": "could-not-run",
                "reason": "missing runs dir: %s" % runs_dir}, 2

    rows = []
    errors = []
    for run_name in sorted(os.listdir(runs_dir)):
        if run_name.startswith(CALIBRATION_PREFIX):
            continue
        run_dir = os.path.join(runs_dir, run_name)
        if not os.path.isdir(run_dir):
            continue
        server_path = os.path.join(run_dir, "server.ndjson")
        if not os.path.isfile(server_path):
            errors.append("%s: missing server.ndjson" % run_name)
            continue
        server_events = load_events(server_path)
        for client_name in ("client-1", "client-2"):
            client_path = os.path.join(run_dir, client_name + ".ndjson")
            if not os.path.isfile(client_path):
                errors.append("%s/%s: missing trace" % (run_name, client_name))
                continue
            row, err = analyze_client(load_events(client_path), server_events)
            if err is not None:
                errors.append("%s/%s: %s" % (run_name, client_name, err))
                continue
            row["run"] = run_name
            row["client"] = client_name
            rows.append(row)

    if errors:
        return {"verdict": "could-not-run", "reason": "; ".join(errors[:8]),
                "error_count": len(errors), "rows_analyzed": len(rows)}, 2
    if not rows:
        return {"verdict": "could-not-run",
                "reason": "zero counted rows — a zero-event read is never a pass"}, 2

    failures = []
    for row in rows:
        for reading in ("e1", "e2", "e3"):
            if not row[reading + "_pass"]:
                failures.append({"row": "%s/%s" % (row["run"], row["client"]),
                                 "reading": reading.upper(),
                                 "detail": {k: row[k] for k in row
                                            if k.startswith(reading + "_")}})

    verdict = "characterized" if not failures else "residue"
    return {
        "verdict": verdict,
        "rows": len(rows),
        "failures": failures,
        "e1_gap_max": max(r["e1_gap"] for r in rows),
        "e2_span_max": max(r["e2_offset_span"] for r in rows),
        "e3_disagree_max": max(r["e3_disagree_fraction"] for r in rows),
        "per_row": rows,
    }, (0 if not failures else 1)


# ---------------------------------------------------------------- self-test

def _write_run(root, run_name, leads, delta, offsets_pairs, branch_agree):
    """One synthetic run.  offsets_pairs: list of (server_time, network, sim)."""
    run_dir = os.path.join(root, "runs", run_name)
    os.makedirs(run_dir)
    client = [{"ev": "client_connected", "cid": 7, "t": 0.1}]
    for i, lead in enumerate(leads):
        client.append({"ev": "estimator_sample", "seq": i + 1, "stamp": 100 + i,
                       "observed": 100 + i - lead, "rtt_ms": 20.0, "lead": lead,
                       "slew": 0, "slew_total": 0, "seeded": True, "t": 1.0 + i})
    for i, (st, nt, sim) in enumerate(offsets_pairs):
        client.append({"ev": "clock_phase_sample", "sample": i,
                       "server_time_tick": st, "network_time_tick": nt,
                       "sim_tick": sim, "estimator_last": 100, "t": 1.0 + i})
    server = []
    for i in range(len(leads)):
        server.append({"ev": "command_accepted", "cid": 7, "seq": i + 1,
                       "delta": delta, "t": 1.0 + i})
    # branch: client ticks 10..29; server ticks bridged by +20.  The pattern is an
    # irregular (hash-derived) boolean rather than an alternation: the analyzer's
    # +/-5 alignment scan would alias an INVERTED alternating pattern as a 1-tick
    # shift and read it as agreement — the first self-test run caught exactly that.
    for tick in range(10, 30):
        attached = ((tick * 2654435761) >> 3) & 1 == 1
        client.append({"ev": "prediction_branch_sample", "tick": tick,
                       "attached": attached, "replayed": False, "t": 2.0})
        server_attached = attached if branch_agree else not attached
        server.append({"ev": "b1_authoritative_sample", "cid": 7,
                       "tick": tick + 20, "attached": server_attached,
                       "x": 0, "y": 0, "z": 0, "t": 2.0})
    with open(os.path.join(run_dir, "client-1.ndjson"), "w") as fh:
        for e in client:
            fh.write(json.dumps(e) + "\n")
    with open(os.path.join(run_dir, "client-2.ndjson"), "w") as fh:
        for e in client:
            fh.write(json.dumps(e) + "\n")
    with open(os.path.join(run_dir, "server.ndjson"), "w") as fh:
        for e in server:
            fh.write(json.dumps(e) + "\n")


def self_test():
    checks = []

    def expect(name, result, wanted_verdict, wanted_exit):
        payload, code = result
        ok = payload["verdict"] == wanted_verdict and code == wanted_exit
        checks.append({"fixture": name, "verdict": payload["verdict"],
                       "exit": code, "ok": ok})
        return ok

    passed = True
    steady = [(120 + i, 100 + i, 80 + i) for i in range(50)]

    # RED DIRECTIONS FIRST.
    with tempfile.TemporaryDirectory() as root:
        _write_run(root, "clean-20-01", leads=[4] * 30, delta=9,
                   offsets_pairs=steady, branch_agree=True)
        passed &= expect("e1-red (lead far from delta)",
                         run_analysis(root), "residue", 1)
    with tempfile.TemporaryDirectory() as root:
        drifting = [(120 + i, 100 + i, 80 + i + (i // 10)) for i in range(50)]
        _write_run(root, "clean-20-01", leads=[4] * 30, delta=4,
                   offsets_pairs=drifting, branch_agree=True)
        passed &= expect("e2-red (drifting sim/network offset)",
                         run_analysis(root), "residue", 1)
    with tempfile.TemporaryDirectory() as root:
        _write_run(root, "clean-20-01", leads=[4] * 30, delta=4,
                   offsets_pairs=steady, branch_agree=False)
        passed &= expect("e3-red (branch disagrees everywhere)",
                         run_analysis(root), "residue", 1)
    with tempfile.TemporaryDirectory() as root:
        _write_run(root, "clean-20-01", leads=[], delta=4,
                   offsets_pairs=steady, branch_agree=True)
        passed &= expect("could-not-run (zero estimator samples)",
                         run_analysis(root), "could-not-run", 2)
    with tempfile.TemporaryDirectory() as root:
        passed &= expect("could-not-run (no runs dir)",
                         run_analysis(root), "could-not-run", 2)

    # THE GREEN DIRECTION LAST, so a fixture defect cannot hide behind it.
    with tempfile.TemporaryDirectory() as root:
        _write_run(root, "clean-20-01", leads=[4] * 30, delta=5,
                   offsets_pairs=steady, branch_agree=True)
        passed &= expect("green (all three readings hold)",
                         run_analysis(root), "characterized", 0)

    print(json.dumps({"verdict": "pass" if passed else "fail",
                      "checks": checks}, indent=1))
    return 0 if passed else 1


def main():
    args = sys.argv[1:]
    if args and args[0] == "--self-test":
        return self_test()
    out_path = None
    if "--json" in args:
        i = args.index("--json")
        out_path = args[i + 1]
        args = args[:i] + args[i + 2:]
    if len(args) != 1:
        print(json.dumps({"verdict": "could-not-run",
                          "reason": "usage: analyze-d3-estimator.py <matrix-dir>"
                                    " [--json OUT] | --self-test"}))
        return 2
    payload, code = run_analysis(args[0])
    text = json.dumps(payload, indent=1)
    if out_path:
        with open(out_path, "w", encoding="utf-8") as fh:
            fh.write(text + "\n")
        print(json.dumps({"verdict": payload["verdict"], "written": out_path}))
    else:
        print(text)
    return code


if __name__ == "__main__":
    sys.exit(main())
