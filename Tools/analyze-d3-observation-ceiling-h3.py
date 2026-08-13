#!/usr/bin/env python3
"""Score D-3b row 14's frozen H3 reading (BUNDLE_PLAN section 21).

The existing prediction analyzer remains the source of truth for trace integrity,
connected windows, correction classification, and reason-code rollups.  This tool
composes those functions and adds only row 14's pre-registered H3 thresholds:

* attachment corrections <= 10 per condition;
* soft blends <= 6.5 per connected player-second per condition;
* grid-total soft blends <= 12,618;
* hard snaps <= 60 per condition; and
* ``rollback_history_exhausted`` is non-absorbing.

The last clause is made operational without inventing a count allowance: every
client trace must have a zero-length terminal suffix of RHX corrections.  In other
words, each observed RHX must be followed later in that trace by a correction from
another rung.  A trace ending in RHX cannot prove recovery and therefore fails H3.

Exit 0 is ``fixed``, exit 1 is measured ``residue``, and exit 2 is
``could-not-run``.  Missing, partial, malformed, or integrity-invalid evidence is
never a pass.  Stdlib only.
"""

import importlib.util
import json
import os
import sys
import tempfile


ATTACHMENT_MAX_PER_CONDITION = 10
SOFT_RATE_MAX_PER_SECOND = 6.5
SOFT_GRID_TOTAL_MAX = 12618
HARD_MAX_PER_CONDITION = 60
RHX_REASON = "rollback_history_exhausted"
EXPECTED_REPETITIONS = 3


def _load_prediction_module():
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        "analyze-d3-prediction.py")
    spec = importlib.util.spec_from_file_location("d3_prediction", path)
    if spec is None or spec.loader is None:
        raise ImportError("could not load %s" % path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


PREDICTION = _load_prediction_module()
EXPECTED_CONDITIONS = tuple(
    name for name in PREDICTION.CONDITION_ORDER if name != "calibration-0")


class CouldNotRun(Exception):
    """The H3 evidence is absent, partial, malformed, or integrity-invalid."""


def _terminal_rhx_suffix(client_events):
    """Return (RHX total, consecutive RHX corrections at trace end)."""
    applied = [event for event in client_events
               if event.get("ev") == "correction_applied"]
    # Trace order is authoritative.  Timestamps are not used to break equal-time
    # events because the recorder's append order is the only ordering they possess.
    total = sum(event.get("reason") == RHX_REASON for event in applied)
    suffix = 0
    for event in reversed(applied):
        if event.get("reason") != RHX_REASON:
            break
        suffix += 1
    return total, suffix


def _collect(matrix_dir):
    """Compose the existing analyzer and add exact windows + RHX suffixes."""
    try:
        analysis = PREDICTION.analyse(matrix_dir)
    except (PREDICTION.Unreadable, PREDICTION.Void) as exc:
        raise CouldNotRun(str(exc))
    except (OSError, ValueError, TypeError) as exc:
        raise CouldNotRun(str(exc))

    if analysis.get("verdict") != "measured":
        raise CouldNotRun("prediction analyzer did not return measured")
    matrix = analysis.get("matrix", {})
    if matrix.get("partial"):
        raise CouldNotRun("partial matrix: missing %s" %
                          matrix.get("missing_conditions"))
    analyzed = analysis.get("conditions", {})
    if set(analyzed) != set(EXPECTED_CONDITIONS):
        raise CouldNotRun("expected conditions %s, got %s" %
                          (list(EXPECTED_CONDITIONS), sorted(analyzed)))

    manifest = PREDICTION.read_json(os.path.join(matrix_dir, "manifest.json"))
    protocol_version = manifest.get("protocol_version")
    runs_root = os.path.join(matrix_dir, "runs")
    if not os.path.isdir(runs_root):
        raise CouldNotRun("missing runs directory: %s" % runs_root)

    rollups = dict((name, {
        "condition": name,
        "repetitions": 0,
        "client_rows": 0,
        "connected_window_s": 0.0,
        "attachment_corrections": 0,
        "soft_blends": 0,
        "hard_snaps": 0,
        "rollback_history_exhausted": 0,
        "terminal_rhx_suffix_max": 0,
        "terminal_rhx_clients": [],
        "run_classes": {},
    }) for name in EXPECTED_CONDITIONS)

    for run_name in sorted(os.listdir(runs_root)):
        run_dir = os.path.join(runs_root, run_name)
        if not os.path.isdir(run_dir):
            continue
        run_json = PREDICTION.read_json(os.path.join(run_dir, "run.json"))
        condition = run_json.get("condition")
        if condition == "calibration-0":
            continue
        if condition not in rollups:
            raise CouldNotRun("unexpected counted condition %r in %s" %
                              (condition, run_name))
        if run_json.get("class") != "counted":
            raise CouldNotRun("%s is not declared counted" % run_name)
        try:
            run_class, findings, traces = PREDICTION.run_integrity(
                run_dir, run_json, protocol_version)
        except (PREDICTION.Unreadable, PREDICTION.Void) as exc:
            raise CouldNotRun(str(exc))
        if run_class == "failed":
            raise CouldNotRun("%s failed integrity: %s" %
                              (run_name, "; ".join(findings) or "unknown"))

        entry = rollups[condition]
        entry["repetitions"] += 1
        entry["run_classes"][run_class] = (
            entry["run_classes"].get(run_class, 0) + 1)
        for client_name in ("client1", "client2"):
            client_events = traces[client_name]
            window = PREDICTION.connected_window(client_events)
            if window is None or window <= 0:
                raise CouldNotRun("%s/%s has no connected window" %
                                  (run_name, client_name))
            reads = PREDICTION.correction_reads(client_events, window)
            rhx_total, suffix = _terminal_rhx_suffix(client_events)
            # Both reads come from the same event stream through the existing reason
            # classifier.  A disagreement means this composition drifted.
            if reads["reasons"][RHX_REASON] != rhx_total:
                raise CouldNotRun("%s/%s RHX classifier disagreement" %
                                  (run_name, client_name))

            entry["client_rows"] += 1
            entry["connected_window_s"] += window
            entry["attachment_corrections"] += reads["reasons"][
                "correction_attachment_threshold"]
            entry["soft_blends"] += reads["soft_blends"]
            entry["hard_snaps"] += reads["hard_snaps"]
            entry["rollback_history_exhausted"] += rhx_total
            entry["terminal_rhx_suffix_max"] = max(
                entry["terminal_rhx_suffix_max"], suffix)
            if suffix:
                entry["terminal_rhx_clients"].append({
                    "run": run_name,
                    "client": client_name.replace("client", "client-"),
                    "suffix": suffix,
                })

    for condition in EXPECTED_CONDITIONS:
        entry = rollups[condition]
        if entry["repetitions"] != EXPECTED_REPETITIONS:
            raise CouldNotRun("%s has %d repetitions, expected %d" %
                              (condition, entry["repetitions"],
                               EXPECTED_REPETITIONS))
        if entry["client_rows"] != EXPECTED_REPETITIONS * 2:
            raise CouldNotRun("%s has %d client rows, expected %d" %
                              (condition, entry["client_rows"],
                               EXPECTED_REPETITIONS * 2))

        existing = analyzed[condition]
        expected_counts = {
            "attachment_corrections": existing["clustering"][
                "attachment_reason_corrections"],
            "soft_blends": existing["corrections"]["soft_blends"],
            "hard_snaps": existing["corrections"]["hard_snaps"],
            "rollback_history_exhausted": existing["reasons"][RHX_REASON],
        }
        for field, expected in expected_counts.items():
            if entry[field] != expected:
                raise CouldNotRun("%s %s disagrees with prediction analysis (%s != %s)" %
                                  (condition, field, entry[field], expected))
        entry["soft_rate_per_s"] = (
            entry["soft_blends"] / entry["connected_window_s"])

    return rollups, {
        "protocol_version": protocol_version,
        "surface_fingerprint": manifest.get("surface_fingerprint"),
        "executable_sha256": manifest.get("executable_sha256"),
        "prediction_analysis_verdict": analysis.get("verdict"),
    }


def _evaluate(rollups, provenance=None):
    if set(rollups) != set(EXPECTED_CONDITIONS):
        raise CouldNotRun("H3 rollup is incomplete")

    failures = []
    per_condition = {}
    grid_soft_total = 0
    for condition in EXPECTED_CONDITIONS:
        source = rollups[condition]
        attachment = int(source["attachment_corrections"])
        soft = int(source["soft_blends"])
        soft_rate = float(source["soft_rate_per_s"])
        hard = int(source["hard_snaps"])
        rhx = int(source["rollback_history_exhausted"])
        suffix = int(source["terminal_rhx_suffix_max"])
        row_failures = []
        if attachment > ATTACHMENT_MAX_PER_CONDITION:
            row_failures.append("attachment_corrections_above_10")
        if soft_rate > SOFT_RATE_MAX_PER_SECOND:
            row_failures.append("soft_rate_above_6.5_per_s")
        if hard > HARD_MAX_PER_CONDITION:
            row_failures.append("hard_snaps_above_60")
        if suffix != 0:
            row_failures.append("rollback_history_exhausted_terminal_suffix")
        failures.extend("%s:%s" % (condition, item) for item in row_failures)
        grid_soft_total += soft
        per_condition[condition] = {
            "attachment_corrections": attachment,
            "soft_blends": soft,
            "soft_rate_per_s": round(soft_rate, 8),
            "hard_snaps": hard,
            "rollback_history_exhausted": rhx,
            "terminal_rhx_suffix_max": suffix,
            "terminal_rhx_clients": source.get("terminal_rhx_clients", []),
            "pass": not row_failures,
            "failures": row_failures,
        }

    if grid_soft_total > SOFT_GRID_TOTAL_MAX:
        failures.append("grid:soft_blends_above_12618")
    fixed = not failures
    return {
        "verdict": "fixed" if fixed else "residue",
        "scope": "BUNDLE_PLAN section 21 H3 only; H1-H2 are scored separately",
        "thresholds": {
            "attachment_max_per_condition": ATTACHMENT_MAX_PER_CONDITION,
            "soft_rate_max_per_second_per_condition": SOFT_RATE_MAX_PER_SECOND,
            "soft_grid_total_max": SOFT_GRID_TOTAL_MAX,
            "hard_max_per_condition": HARD_MAX_PER_CONDITION,
            "terminal_rhx_suffix_max": 0,
        },
        "grid_soft_total": grid_soft_total,
        "failures": failures,
        "per_condition": per_condition,
        "provenance": provenance or {},
    }, (0 if fixed else 1)


def run_analysis(matrix_dir):
    try:
        rollups, provenance = _collect(matrix_dir)
        return _evaluate(rollups, provenance)
    except (CouldNotRun, PREDICTION.Unreadable, PREDICTION.Void,
            OSError, ValueError, TypeError, KeyError) as exc:
        return {"verdict": "could-not-run", "reason": str(exc)}, 2


# ---------------------------------------------------------------- self-test

def _unit_rollups():
    return dict((name, {
        "attachment_corrections": 0,
        "soft_blends": 100,
        "soft_rate_per_s": 1.0,
        "hard_snaps": 0,
        "rollback_history_exhausted": 0,
        "terminal_rhx_suffix_max": 0,
        "terminal_rhx_clients": [],
    }) for name in EXPECTED_CONDITIONS)


def _write_events(path, events):
    with open(path, "w", encoding="utf-8") as handle:
        for event in events:
            handle.write(json.dumps(event) + "\n")


def _write_matrix(root, terminal_rhx=False, truncate=False):
    os.makedirs(os.path.join(root, "runs"))
    with open(os.path.join(root, "manifest.json"), "w", encoding="utf-8") as handle:
        json.dump({
            "schema": 1,
            "protocol_version": 10,
            "surface_fingerprint": "c84c03cf571ad49e",
            "executable_sha256": "a" * 64,
        }, handle)
    for condition in EXPECTED_CONDITIONS:
        for repetition in range(1, EXPECTED_REPETITIONS + 1):
            run_name = "%s-%02d" % (condition, repetition)
            run_dir = os.path.join(root, "runs", run_name)
            os.makedirs(run_dir)
            with open(os.path.join(run_dir, "run.json"), "w",
                      encoding="utf-8") as handle:
                json.dump({
                    "schema": 1,
                    "condition": condition,
                    "repetition": repetition,
                    "class": "counted",
                    "result": "collected",
                }, handle)
            server = [
                {"t": 0.0, "ev": "session_start", "protocol_version": 10},
                {"t": 0.1, "ev": "client_connected", "cid": 1,
                 "client_index": 1},
                {"t": 0.2, "ev": "client_connected", "cid": 2,
                 "client_index": 2},
                {"t": 1.0, "ev": "command_accepted", "cid": 1,
                 "client_index": 1, "seq": 1, "delta": 8, "phase": 1,
                 "move_x": 0.0, "move_y": 0.0},
                {"t": 1.0, "ev": "command_accepted", "cid": 2,
                 "client_index": 2, "seq": 1, "delta": 8, "phase": 1,
                 "move_x": 0.0, "move_y": 0.0},
                {"t": 2.0, "ev": "client_scenario_completed", "client_index": 1},
                {"t": 2.0, "ev": "client_scenario_completed", "client_index": 2},
                {"t": 10.5, "ev": "session_end"},
            ]
            _write_events(os.path.join(run_dir, "server.ndjson"), server)
            for client_index in (1, 2):
                client = [
                    {"t": 0.0, "ev": "session_start", "protocol_version": 10},
                    {"t": 0.5, "ev": "client_connected", "cid": client_index,
                     "client_index": client_index},
                ]
                if (terminal_rhx and condition == EXPECTED_CONDITIONS[0]
                        and repetition == 1 and client_index == 1):
                    client.append({
                        "t": 5.0,
                        "ev": "correction_applied",
                        "blend": False,
                        "magnitude": 3.0,
                        "reason": RHX_REASON,
                        "tick": 300,
                    })
                if not (truncate and condition == EXPECTED_CONDITIONS[0]
                        and repetition == 1 and client_index == 1):
                    client.append({"t": 10.5, "ev": "session_end"})
                _write_events(os.path.join(
                    run_dir, "client-%d.ndjson" % client_index), client)
    return root


def self_test():
    checks = []

    def record(name, ok, report=None, code=None):
        checks.append({
            "fixture": name,
            "ok": bool(ok),
            "verdict": None if report is None else report.get("verdict"),
            "exit": code,
        })

    # RED DIRECTIONS FIRST: every threshold and the evidence refusal are planted.
    for name, mutate, expected_failure in (
            ("attachment-red",
             lambda rows: rows[EXPECTED_CONDITIONS[0]].update(
                 attachment_corrections=11),
             "attachment_corrections_above_10"),
            ("soft-rate-red",
             lambda rows: rows[EXPECTED_CONDITIONS[0]].update(
                 soft_rate_per_s=6.5001),
             "soft_rate_above_6.5_per_s"),
            ("hard-red",
             lambda rows: rows[EXPECTED_CONDITIONS[0]].update(hard_snaps=61),
             "hard_snaps_above_60"),
            ("terminal-rhx-unit-red",
             lambda rows: rows[EXPECTED_CONDITIONS[0]].update(
                 rollback_history_exhausted=1, terminal_rhx_suffix_max=1),
             "rollback_history_exhausted_terminal_suffix")):
        rows = _unit_rollups()
        mutate(rows)
        report, code = _evaluate(rows)
        record(name, code == 1 and any(expected_failure in item
                                       for item in report["failures"]), report, code)

    rows = _unit_rollups()
    # 8 * 100 is green; plant 12,619 without violating the per-condition rate.
    rows[EXPECTED_CONDITIONS[0]]["soft_blends"] = 11919
    report, code = _evaluate(rows)
    record("grid-soft-red", code == 1 and
           "grid:soft_blends_above_12618" in report["failures"], report, code)

    with tempfile.TemporaryDirectory() as root:
        report, code = run_analysis(_write_matrix(
            os.path.join(root, "terminal"), terminal_rhx=True))
        record("terminal-rhx-trace-red", code == 1 and
               any("terminal_suffix" in item for item in report.get("failures", [])),
               report, code)
    with tempfile.TemporaryDirectory() as root:
        report, code = run_analysis(_write_matrix(
            os.path.join(root, "truncated"), truncate=True))
        record("could-not-run-truncated", code == 2, report, code)
    with tempfile.TemporaryDirectory() as root:
        report, code = run_analysis(os.path.join(root, "missing"))
        record("could-not-run-missing", code == 2, report, code)

    # GREEN DIRECTION LAST.
    with tempfile.TemporaryDirectory() as root:
        report, code = run_analysis(_write_matrix(os.path.join(root, "green")))
        record("fixed-complete-grid", code == 0 and report.get("verdict") == "fixed",
               report, code)

    failures = [item for item in checks if not item["ok"]]
    print(json.dumps({
        "verdict": "pass" if not failures else "fail",
        "checks": checks,
        "failures": failures,
    }, indent=2, sort_keys=True))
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
            "reason": "usage: analyze-d3-observation-ceiling-h3.py "
                      "<matrix-dir> [--json OUT] | --self-test",
        }))
        return 2

    report, code = run_analysis(args[0])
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
