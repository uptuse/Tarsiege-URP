#!/usr/bin/env python3
"""soak_diff.py — is this soak worse than the last one?

Compares two soak run directories' summary.json
({schema, result, requested, completed, seconds_per_run, ...}, written by
Tools/soak-multiplayer.sh) and emits BETTER | SAME | WORSE.

WORSE when: result regressed to non-pass, completion ratio dropped, or
seconds_per_run slowed by more than --threshold (default 15%).

Usage:
  python3 Tools/artifacts/soak_diff.py <candidate_dir> <baseline_dir>
  python3 Tools/artifacts/soak_diff.py <candidate_dir> --against-latest
  python3 Tools/artifacts/soak_diff.py --self-test

Exit: 0 BETTER/SAME · 1 WORSE · 2 tool error.  Stdlib only.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DEFAULT_THRESHOLD = 0.15


def load_summary(run_dir):
    path = os.path.join(run_dir, "summary.json")
    with open(path, encoding="utf-8") as fh:
        return json.load(fh)


def completion_ratio(summary):
    requested = summary.get("requested") or 0
    completed = summary.get("completed") or 0
    return (completed / requested) if requested else None


def diff(candidate, baseline, threshold=DEFAULT_THRESHOLD):
    reasons = []
    better = []

    def is_ok(summary):
        value = str(summary.get("result", "")).lower()
        return value.startswith("pass") or value in ("ok", "success", "succeeded")

    cand_ok = is_ok(candidate)
    base_ok = is_ok(baseline)
    if base_ok and not cand_ok:
        reasons.append("result regressed: %r -> %r"
                       % (baseline.get("result"), candidate.get("result")))
    elif cand_ok and not base_ok:
        better.append("result improved: %r -> %r"
                      % (baseline.get("result"), candidate.get("result")))

    cr_cand, cr_base = completion_ratio(candidate), completion_ratio(baseline)
    if cr_cand is not None and cr_base is not None:
        if cr_cand < cr_base:
            reasons.append("completion ratio dropped: %.2f -> %.2f"
                           % (cr_base, cr_cand))
        elif cr_cand > cr_base:
            better.append("completion ratio rose: %.2f -> %.2f"
                          % (cr_base, cr_cand))

    spr_cand = candidate.get("seconds_per_run")
    spr_base = baseline.get("seconds_per_run")
    if isinstance(spr_cand, (int, float)) and isinstance(spr_base, (int, float)) \
            and spr_base > 0:
        delta = (spr_cand - spr_base) / spr_base
        if delta > threshold:
            reasons.append("seconds_per_run slowed %.0f%% (%.1f -> %.1f)"
                           % (delta * 100, spr_base, spr_cand))
        elif delta < -threshold:
            better.append("seconds_per_run improved %.0f%% (%.1f -> %.1f)"
                          % (-delta * 100, spr_base, spr_cand))

    if reasons:
        verdict = "WORSE"
    elif better:
        verdict = "BETTER"
    else:
        verdict = "SAME"
    return {"verdict": verdict, "worse": reasons, "better": better,
            "candidate": {k: candidate.get(k) for k in
                          ("result", "requested", "completed", "seconds_per_run")},
            "baseline": {k: baseline.get(k) for k in
                         ("result", "requested", "completed", "seconds_per_run")}}


def latest_soak_before(exclude_name):
    out = subprocess.run(
        [sys.executable, os.path.join(HERE, "index.py")],
        capture_output=True, text=True)
    if out.returncode != 0:
        return None
    index_path = os.path.join(ROOT, "Artifacts", "index.jsonl")
    with open(index_path, encoding="utf-8") as fh:
        for line in fh:
            entry = json.loads(line)
            if entry["kind"] == "soak" and entry["name"] != exclude_name:
                return os.path.join(ROOT, "Artifacts", entry["name"])
    return None


def self_test():
    failures = []
    base = {"result": "pass", "requested": 3, "completed": 3, "seconds_per_run": 40.0}

    worse = diff({"result": "pass", "requested": 3, "completed": 2,
                  "seconds_per_run": 41.0}, base)
    if worse["verdict"] != "WORSE":
        failures.append("completion drop not WORSE: %r" % worse)

    slow = diff(dict(base, seconds_per_run=50.0), base)
    if slow["verdict"] != "WORSE":
        failures.append("20%% slowdown not WORSE: %r" % slow)

    same = diff(dict(base, seconds_per_run=42.0), base)
    if same["verdict"] != "SAME":
        failures.append("5%% slowdown should be SAME: %r" % same)

    better = diff(dict(base), dict(base, result="fail", completed=1))
    if better["verdict"] != "BETTER":
        failures.append("recovery not BETTER: %r" % better)

    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    if not args:
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: soak_diff.py <candidate> "
                                     "(<baseline>|--against-latest) [--threshold F]"}))
        return 2
    threshold = DEFAULT_THRESHOLD
    if "--threshold" in args:
        i = args.index("--threshold")
        threshold = float(args[i + 1])
        del args[i:i + 2]
    candidate_dir = args[0]
    try:
        candidate = load_summary(candidate_dir)
        if len(args) > 1 and args[1] == "--against-latest":
            baseline_dir = latest_soak_before(os.path.basename(
                os.path.normpath(candidate_dir)))
            if baseline_dir is None:
                print(json.dumps({"verdict": "no-baseline",
                                  "message": "no earlier soak in the index"}))
                return 0
        else:
            baseline_dir = args[1]
        baseline = load_summary(baseline_dir)
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    out = diff(candidate, baseline, threshold)
    out["candidate_dir"] = candidate_dir
    out["baseline_dir"] = baseline_dir
    print(json.dumps(out))
    return 1 if out["verdict"] == "WORSE" else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
