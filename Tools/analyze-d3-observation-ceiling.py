#!/usr/bin/env python3
"""Score D-3b row 14's frozen H1 and H2 readings (BUNDLE_PLAN section 21).

This analyzer reads one prediction-matrix directory.  It deliberately scores only
the row-level readings derivable from estimator/client/server traces and run
metadata:

  H1  lead p50 is 0 or +1; after trace time 10 s, ``slew == 0`` on at
      least 95% of estimator mints and absolute net slew is at most 1% of
      settled mints.
  H2  server application skew off-mode is at most 1%; holds + skips are at
      most 50; admission delta p50 is in [+4, +14]; command-future and
      command-stale rejections are each at most 0.5% of accepted commands;
      and the run is not a command-window shutout.

The server application-tick join is composed from ``analyze-d3-serverskew.py``
rather than reimplemented.  H3 is intentionally out of scope: it is a
condition/grid correction-budget reading scored from the frozen matrix analyzer.

Exit 0 means H1 and H2 are ``fixed``; exit 1 means measured ``residue``; exit 2
means ``could-not-run``.  Missing/empty evidence is never a pass.  ``--self-test``
exercises red fixtures first and the confirming direction last.  Stdlib only.
"""

import importlib.util
import json
import os
import sys
import tempfile


SETTLE_SECONDS = 10.0
H1_ALLOWED_LEAD_P50 = (0.0, 1.0)
H1_ZERO_SLEW_MIN = 0.95
H1_NET_SLEW_MAX = 0.01

H2_OFF_MODE_MAX = 0.01
H2_HOLDS_PLUS_SKIPS_MAX = 50
H2_DELTA_P50_MIN = 4.0
H2_DELTA_P50_MAX = 14.0
H2_REJECTION_FRACTION_MAX = 0.005

CALIBRATION_PREFIX = "calibration"
FUTURE_REASON = "command_future"
STALE_REASON = "command_stale"


def _load_serverskew_module():
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        "analyze-d3-serverskew.py")
    spec = importlib.util.spec_from_file_location("d3_serverskew", path)
    if spec is None or spec.loader is None:
        raise ImportError("could not load %s" % path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


SERVER_SKEW = _load_serverskew_module()


def median(values):
    if not values:
        return None
    ordered = sorted(values)
    middle = len(ordered) // 2
    if len(ordered) % 2:
        return float(ordered[middle])
    return (ordered[middle - 1] + ordered[middle]) / 2.0


def _required_number(event, field, event_name):
    value = event.get(field)
    if not isinstance(value, (int, float)) or isinstance(value, bool):
        raise ValueError("%s missing numeric %s" % (event_name, field))
    return value


def analyze_row(client_events, server_events, integrity):
    """Return (row, error).  One row is one counted run x client trace."""
    estimator = [event for event in client_events
                 if event.get("ev") == "estimator_sample"]
    if not estimator:
        return None, "zero estimator_sample events"

    try:
        leads = [_required_number(event, "lead", "estimator_sample")
                 for event in estimator]
        settled = [event for event in estimator
                   if _required_number(event, "t", "estimator_sample")
                   >= SETTLE_SECONDS]
        if not settled:
            return None, "zero estimator_sample events at/after trace time 10 s"
        settled_slews = [
            _required_number(event, "slew", "estimator_sample")
            for event in settled
        ]
    except ValueError as exc:
        return None, str(exc)

    skew, error = SERVER_SKEW.analyze_client(client_events, server_events)
    if error is not None:
        return None, "server-skew join: %s" % error

    cid = skew["cid"]
    future = 0
    stale = 0
    for event in server_events:
        if event.get("cid") != cid or event.get("ev") != "command_rejected":
            continue
        if event.get("reason") == FUTURE_REASON:
            future += 1
        elif event.get("reason") == STALE_REASON:
            stale += 1

    accepted = skew["accepted_count"]
    if accepted <= 0:
        return None, "zero command_accepted events for cid %s" % cid
    if integrity not in ("collected", "shutout"):
        return None, "unknown run integrity %r" % integrity

    lead_p50 = median(leads)
    zero_slew_fraction = sum(value == 0 for value in settled_slews) / float(
        len(settled_slews))
    # ``slew_total`` is cumulative ABSOLUTE work and therefore cannot represent
    # cancellation.  The frozen H1 reading is signed net slew over the settled
    # mints, reconstructed directly from each sample's signed ``slew``.
    net_slew_fraction = abs(sum(settled_slews)) / float(len(settled_slews))
    # Preserve the existing analyzer's join and mode choice, but evaluate the
    # frozen threshold from its integer histogram rather than its 5-decimal
    # display value.  A value just above 0.01 must not round down to a pass.
    skew_counts = [int(count) for count in skew["deviation_hist"].values()]
    skew_joined = sum(skew_counts)
    if skew_joined <= 0:
        return None, "server-skew join produced zero histogram samples"
    off_mode_fraction = (skew_joined - max(skew_counts)) / float(skew_joined)
    holds_plus_skips = skew["holds"] + skew["skips"]
    future_fraction = future / float(accepted)
    stale_fraction = stale / float(accepted)
    delta_p50 = skew["delta_p50"]

    h1_failures = []
    if lead_p50 not in H1_ALLOWED_LEAD_P50:
        h1_failures.append("lead_p50_not_0_or_1")
    if zero_slew_fraction < H1_ZERO_SLEW_MIN:
        h1_failures.append("zero_slew_fraction_below_0.95")
    if net_slew_fraction > H1_NET_SLEW_MAX:
        h1_failures.append("net_slew_fraction_above_0.01")

    h2_failures = []
    if off_mode_fraction > H2_OFF_MODE_MAX:
        h2_failures.append("off_mode_fraction_above_0.01")
    if holds_plus_skips > H2_HOLDS_PLUS_SKIPS_MAX:
        h2_failures.append("holds_plus_skips_above_50")
    if (delta_p50 is None or delta_p50 < H2_DELTA_P50_MIN
            or delta_p50 > H2_DELTA_P50_MAX):
        h2_failures.append("delta_p50_outside_4_to_14")
    if future_fraction > H2_REJECTION_FRACTION_MAX:
        h2_failures.append("command_future_fraction_above_0.005")
    if stale_fraction > H2_REJECTION_FRACTION_MAX:
        h2_failures.append("command_stale_fraction_above_0.005")
    if integrity == "shutout":
        h2_failures.append("command_window_shutout")

    return {
        "cid": cid,
        "mint_samples": len(estimator),
        "settled_mint_samples": len(settled),
        "lead_p50": lead_p50,
        "zero_slew_fraction": round(zero_slew_fraction, 8),
        "net_slew_fraction": round(net_slew_fraction, 8),
        "off_mode_fraction": round(off_mode_fraction, 8),
        "holds": skew["holds"],
        "skips": skew["skips"],
        "holds_plus_skips": holds_plus_skips,
        "delta_p50": delta_p50,
        "accepted_count": accepted,
        "command_future": future,
        "command_future_fraction": round(future_fraction, 8),
        "command_stale": stale,
        "command_stale_fraction": round(stale_fraction, 8),
        "integrity": integrity,
        "h1_pass": not h1_failures,
        "h1_failures": h1_failures,
        "h2_pass": not h2_failures,
        "h2_failures": h2_failures,
    }, None


def _load_json(path):
    with open(path, "r", encoding="utf-8") as handle:
        return json.load(handle)


def run_analysis(matrix_dir):
    runs_dir = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_dir):
        return {"verdict": "could-not-run",
                "reason": "missing runs dir: %s" % runs_dir}, 2

    run_names = sorted(
        name for name in os.listdir(runs_dir)
        if os.path.isdir(os.path.join(runs_dir, name))
        and not name.startswith(CALIBRATION_PREFIX)
    )
    if not run_names:
        return {"verdict": "could-not-run",
                "reason": "zero counted runs -- a zero-event read is never a pass"}, 2

    rows = []
    errors = []
    for run_name in run_names:
        run_dir = os.path.join(runs_dir, run_name)
        run_json = os.path.join(run_dir, "run.json")
        server_path = os.path.join(run_dir, "server.ndjson")
        if not os.path.isfile(run_json):
            errors.append("%s: missing run.json" % run_name)
            continue
        if not os.path.isfile(server_path):
            errors.append("%s: missing server.ndjson" % run_name)
            continue
        try:
            metadata = _load_json(run_json)
        except (OSError, ValueError) as exc:
            errors.append("%s: invalid run.json: %s" % (run_name, exc))
            continue
        if metadata.get("class") != "counted":
            errors.append("%s: expected counted run, got class %r" % (
                run_name, metadata.get("class")))
            continue
        integrity = metadata.get("integrity")
        server_events = SERVER_SKEW.read_ndjson(server_path)
        clients = sorted(
            name for name in os.listdir(run_dir)
            if name.startswith("client-") and name.endswith(".ndjson")
        )
        if not clients:
            errors.append("%s: no client traces" % run_name)
            continue
        for client_file in clients:
            client_path = os.path.join(run_dir, client_file)
            row, error = analyze_row(
                SERVER_SKEW.read_ndjson(client_path), server_events, integrity)
            if error is not None:
                errors.append("%s/%s: %s" % (run_name, client_file, error))
                continue
            row["run"] = run_name
            row["condition"] = metadata.get("condition", run_name.rsplit("-", 1)[0])
            row["client"] = client_file[:-len(".ndjson")]
            rows.append(row)

    if errors:
        return {
            "verdict": "could-not-run",
            "reason": "; ".join(errors[:8]),
            "error_count": len(errors),
            "rows_analyzed": len(rows),
        }, 2
    if not rows:
        return {"verdict": "could-not-run",
                "reason": "zero counted rows -- a zero-event read is never a pass"}, 2

    h1_failed = ["%s/%s" % (row["run"], row["client"])
                 for row in rows if not row["h1_pass"]]
    h2_failed = ["%s/%s" % (row["run"], row["client"])
                 for row in rows if not row["h2_pass"]]
    fixed = not h1_failed and not h2_failed
    report = {
        "verdict": "fixed" if fixed else "residue",
        "scope": "BUNDLE_PLAN section 21 H1-H2 only; H3 is scored separately",
        "rows": len(rows),
        "h1_failed_rows": h1_failed,
        "h2_failed_rows": h2_failed,
        "summary": {
            "lead_p50_histogram": {
                str(key): sum(row["lead_p50"] == key for row in rows)
                for key in sorted(set(row["lead_p50"] for row in rows))
            },
            "zero_slew_fraction_min": min(
                row["zero_slew_fraction"] for row in rows),
            "net_slew_fraction_max": max(
                row["net_slew_fraction"] for row in rows),
            "off_mode_fraction_max": max(
                row["off_mode_fraction"] for row in rows),
            "holds_plus_skips_max": max(
                row["holds_plus_skips"] for row in rows),
            "delta_p50_min": min(row["delta_p50"] for row in rows),
            "delta_p50_max": max(row["delta_p50"] for row in rows),
            "command_future_total": sum(row["command_future"] for row in rows),
            "command_future_fraction_max": max(
                row["command_future_fraction"] for row in rows),
            "command_stale_total": sum(row["command_stale"] for row in rows),
            "command_stale_fraction_max": max(
                row["command_stale_fraction"] for row in rows),
            "shutout_runs": len(set(
                row["run"] for row in rows if row["integrity"] == "shutout")),
            "shutout_rows": sum(row["integrity"] == "shutout" for row in rows),
        },
        "per_row": rows,
    }
    return report, (0 if fixed else 1)


# ---------------------------------------------------------------- self-test

def _write_fixture(root, name="clean-20-01", lead=1, zero_slew_fraction=1.0,
                   off_mode_count=0, beat_pattern=False, delta=8,
                   future=0, stale=0, integrity="collected", estimator=True,
                   accepted=True):
    matrix = os.path.join(root, "matrix")
    run_dir = os.path.join(matrix, "runs", name)
    os.makedirs(run_dir)
    n = 120
    client = [{"ev": "client_connected", "cid": 7, "t": 0.1}]
    server = []

    if estimator:
        zero_count = int(n * zero_slew_fraction)
        total = 0
        for index in range(n):
            slew = 0 if index < zero_count else 1
            total += slew
            client.append({
                "ev": "estimator_sample", "seq": index + 1,
                "stamp": 101 + index, "observed": 100 + index,
                "rtt_ms": 0, "lead": lead, "slew": slew,
                "slew_total": total, "seeded": True,
                "t": 10.0 + index / 60.0,
            })

    for index in range(n):
        seq = index + 1
        stamp = 100 + seq
        client.append({"ev": "command_sent", "seq": seq, "tick": stamp,
                       "t": 10.0 + index / 60.0})
        applied_seq = (index // 2) * 2 + 1 if beat_pattern else seq
        correction_tick = 110 + seq + (1 if index < off_mode_count else 0)
        client.append({"ev": "correction_received", "seq": applied_seq,
                       "tick": correction_tick,
                       "t": 10.0 + index / 60.0})
        if accepted:
            server.append({"ev": "command_accepted", "cid": 7,
                           "seq": seq, "delta": delta,
                           "t": 10.0 + index / 60.0})
    for index in range(future):
        server.append({"ev": "command_rejected", "cid": 7,
                       "seq": 1000 + index, "reason": FUTURE_REASON,
                       "t": 11.0})
    for index in range(stale):
        server.append({"ev": "command_rejected", "cid": 7,
                       "seq": 2000 + index, "reason": STALE_REASON,
                       "t": 11.0})

    for filename, events in (("client-1.ndjson", client),
                             ("server.ndjson", server)):
        with open(os.path.join(run_dir, filename), "w", encoding="utf-8") as handle:
            for event in events:
                handle.write(json.dumps(event) + "\n")
    with open(os.path.join(run_dir, "run.json"), "w", encoding="utf-8") as handle:
        json.dump({"schema": 1, "result": "collected", "class": "counted",
                   "integrity": integrity, "condition": "clean-20"}, handle)
    return matrix


def self_test():
    checks = []

    def check(name, expected_code, expected_verdict, **fixture):
        with tempfile.TemporaryDirectory() as root:
            matrix = _write_fixture(root, **fixture)
            report, code = run_analysis(matrix)
            ok = code == expected_code and report.get("verdict") == expected_verdict
            checks.append({"fixture": name, "exit": code,
                           "verdict": report.get("verdict"), "ok": ok})

    # RED DIRECTIONS FIRST: every frozen clause has an independently red fixture.
    check("h1-lead-red", 1, "residue", lead=2)
    check("h1-zero-slew-red", 1, "residue", zero_slew_fraction=0.94)
    # Two physically consistent +1 samples leave zero-slew at 118/120 (> .95)
    # while signed net slew is 2/120 (> .01).
    check("h1-net-slew-red", 1, "residue",
          zero_slew_fraction=118.0 / 120.0)
    check("h2-off-mode-red", 1, "residue", off_mode_count=2)
    check("h2-holds-skips-red", 1, "residue", beat_pattern=True)
    check("h2-delta-low-red", 1, "residue", delta=3)
    check("h2-delta-high-red", 1, "residue", delta=15)
    check("h2-future-red", 1, "residue", future=1)
    check("h2-stale-red", 1, "residue", stale=1)
    check("h2-shutout-red", 1, "residue", integrity="shutout")
    check("could-not-run-zero-estimator", 2, "could-not-run", estimator=False)
    check("could-not-run-zero-accepted", 2, "could-not-run", accepted=False)
    with tempfile.TemporaryDirectory() as root:
        report, code = run_analysis(os.path.join(root, "missing"))
        checks.append({"fixture": "could-not-run-missing-runs", "exit": code,
                       "verdict": report.get("verdict"),
                       "ok": code == 2 and report.get("verdict") == "could-not-run"})

    # GREEN DIRECTION LAST: both allowed H1 lead modes are accepted.
    check("fixed-lead-zero", 0, "fixed", lead=0)
    check("fixed-lead-one", 0, "fixed", lead=1)

    failures = [item for item in checks if not item["ok"]]
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "checks": checks, "failures": failures}, indent=2))
    return 0 if not failures else 1


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()

    out_path = None
    if "--json" in args:
        index = args.index("--json")
        if index + 1 >= len(args):
            print(json.dumps({"verdict": "could-not-run",
                              "reason": "--json needs a path"}))
            return 2
        out_path = args[index + 1]
        args = args[:index] + args[index + 2:]
    if len(args) != 1:
        print(json.dumps({
            "verdict": "could-not-run",
            "reason": "usage: analyze-d3-observation-ceiling.py "
                      "<matrix-dir> [--json OUT] | --self-test",
        }))
        return 2

    try:
        report, code = run_analysis(args[0])
    except (OSError, ValueError) as exc:
        report, code = {"verdict": "could-not-run", "reason": str(exc)}, 2
    output = json.dumps(report, indent=2, sort_keys=True)
    if out_path:
        try:
            with open(out_path, "w", encoding="utf-8") as handle:
                handle.write(output + "\n")
        except OSError as exc:
            print(json.dumps({"verdict": "could-not-run", "reason": str(exc)}))
            return 2
        print(json.dumps({"verdict": report["verdict"], "written": out_path},
                         sort_keys=True))
    else:
        print(output)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv))
