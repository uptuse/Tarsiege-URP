#!/usr/bin/env python3
"""reddiff.py — verdict on a test run's red set vs the expected-failures ledger.

Classifies every failure in a ledger record (ledger.py output) against
expected-failures.tsv and, optionally, the previous record:

  new_red            failed, no expectation row        → REGRESSED (exit 1)
  expired_red        failed, matching row past expiry  → REGRESSED (exit 1)
  still_red          failed, covered by a live row
  unexpected_green   passed, but a row expected it red (suggest removing row)
  fixed              failed in --previous, passes now  → IMPROVED

Usage:
  python3 Tools/testledger/reddiff.py [--mode EditMode] [--ledger path]
         [--previous path] [--expected path]
  python3 Tools/testledger/reddiff.py --bless --reason "..." [--owner X]
         [--expiry YYYY-MM-DD] [--mode EditMode]   # append rows for new reds
  python3 Tools/testledger/reddiff.py --self-test

Exit: 0 SAME/IMPROVED · 1 REGRESSED · 2 tool error.  Stdlib only.
"""
import datetime
import json
import os
import sys
from fnmatch import fnmatch

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
LEDGER_DIR = os.path.join(ROOT, "Artifacts", "test-ledger")
DEFAULT_EXPECTED = os.path.join(HERE, "expected-failures.tsv")


def load_expected(path):
    rows = []
    with open(path, encoding="utf-8") as fh:
        for n, line in enumerate(fh, 1):
            line = line.rstrip("\n")
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            parts = line.split("\t")
            if len(parts) < 5:
                raise ValueError("%s:%d: expected 5 tab-separated columns" % (path, n))
            rows.append({"pattern": parts[0].strip(), "mode": parts[1].strip(),
                         "reason": parts[2].strip(), "owner": parts[3].strip(),
                         "expiry": parts[4].strip(), "line": n})
    return rows


def row_matches(row, test_id, mode):
    if row["mode"].lower() not in ("any", (mode or "").lower()):
        return False
    return fnmatch(test_id, row["pattern"])


def row_expired(row, today):
    try:
        return datetime.date.fromisoformat(row["expiry"]) < today
    except ValueError:
        return False  # unparseable expiry = never expires; tsv-lint's problem


def diff(record, expected_rows, previous=None, today=None):
    today = today or datetime.date.today()
    mode = record.get("mode")
    failed = list(record.get("failed_ids") or [])
    passed = [t["id"] for t in record.get("tests", []) if t["outcome"] == "passed"]

    new_red, still_red, expired_red = [], [], []
    for test_id in failed:
        live = [r for r in expected_rows if row_matches(r, test_id, mode)]
        if not live:
            new_red.append(test_id)
        elif all(row_expired(r, today) for r in live):
            expired_red.append({"id": test_id,
                                "rows": [r["pattern"] for r in live]})
        else:
            still_red.append(test_id)

    unexpected_green = []
    for row in expected_rows:
        if row["mode"].lower() not in ("any", (mode or "").lower()):
            continue
        hits_pass = [t for t in passed if fnmatch(t, row["pattern"])]
        hits_fail = [t for t in failed if fnmatch(t, row["pattern"])]
        if hits_pass and not hits_fail:
            unexpected_green.append({"pattern": row["pattern"],
                                     "passing": len(hits_pass)})

    fixed = []
    if previous:
        prev_failed = set(previous.get("failed_ids") or [])
        now_passed = set(passed)
        fixed = sorted(prev_failed & now_passed)

    if new_red or expired_red:
        verdict = "REGRESSED"
    elif fixed or unexpected_green:
        verdict = "IMPROVED"
    else:
        verdict = "SAME"
    return {
        "verdict": verdict,
        "mode": mode,
        "summary": record.get("summary"),
        "new_red": new_red,
        "expired_red": expired_red,
        "still_red_count": len(still_red),
        "unexpected_green": unexpected_green,
        "fixed": fixed,
        "detail_complete": record.get("detail_complete", True),
    }


def bless(record, expected_path, reason, owner, expiry):
    rows = load_expected(expected_path)
    result = diff(record, rows)
    new_reds = result["new_red"] + [e["id"] for e in result["expired_red"]]
    if not new_reds:
        return {"verdict": "nothing-to-bless"}
    with open(expected_path, "a", encoding="utf-8") as fh:
        for test_id in new_reds:
            fh.write("%s\t%s\t%s\t%s\t%s\n" % (
                test_id, record.get("mode") or "any", reason, owner, expiry))
    return {"verdict": "blessed", "rows_added": len(new_reds), "ids": new_reds}


def load_json(path):
    with open(path, encoding="utf-8") as fh:
        return json.load(fh)


def self_test():
    failures = []
    record = {
        "mode": "EditMode",
        "detail_complete": True,
        "summary": {"total": 5, "passed": 2, "failed": 3, "skipped": 0},
        "failed_ids": [
            "NS.MatchWorldResetTests.Reset_RestoresGenerator",   # covered
            "NS.BrandNewTests.Totally_New_Failure",              # new red
            "NS.OldDebtTests.Expired_Failure",                   # expired row
        ],
        "tests": [
            {"id": "NS.MatchWorldResetTests.Reset_RestoresGenerator", "outcome": "failed"},
            {"id": "NS.BrandNewTests.Totally_New_Failure", "outcome": "failed"},
            {"id": "NS.OldDebtTests.Expired_Failure", "outcome": "failed"},
            {"id": "NS.CreditsTests.Attribution_Verbatim", "outcome": "passed"},
            {"id": "NS.CoreMathTests.Intercept_HeadOn", "outcome": "passed"},
        ],
    }
    rows = [
        {"pattern": "*MatchWorldResetTests*", "mode": "EditMode",
         "reason": "known", "owner": "x", "expiry": "2099-01-01", "line": 1},
        {"pattern": "*OldDebtTests*", "mode": "EditMode",
         "reason": "old", "owner": "x", "expiry": "2020-01-01", "line": 2},
        {"pattern": "*CreditsTests*", "mode": "EditMode",
         "reason": "red by design", "owner": "x", "expiry": "2099-01-01", "line": 3},
    ]
    got = diff(record, rows, previous={"failed_ids":
                                       ["NS.CoreMathTests.Intercept_HeadOn"]})
    if got["verdict"] != "REGRESSED":
        failures.append("expected REGRESSED, got %s" % got["verdict"])
    if got["new_red"] != ["NS.BrandNewTests.Totally_New_Failure"]:
        failures.append("new_red wrong: %r" % got["new_red"])
    if [e["id"] for e in got["expired_red"]] != ["NS.OldDebtTests.Expired_Failure"]:
        failures.append("expired_red wrong: %r" % got["expired_red"])
    if got["unexpected_green"] != [{"pattern": "*CreditsTests*", "passing": 1}]:
        failures.append("unexpected_green wrong: %r" % got["unexpected_green"])
    if got["fixed"] != ["NS.CoreMathTests.Intercept_HeadOn"]:
        failures.append("fixed wrong: %r" % got["fixed"])

    clean = dict(record, failed_ids=["NS.MatchWorldResetTests.R"], tests=[
        {"id": "NS.MatchWorldResetTests.R", "outcome": "failed"}])
    got2 = diff(clean, rows)
    if got2["verdict"] != "SAME":
        failures.append("expected SAME, got %s" % got2["verdict"])

    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    opts = {"mode": "EditMode", "ledger": None, "previous": None,
            "expected": DEFAULT_EXPECTED, "bless": False,
            "reason": None, "owner": "unassigned", "expiry": None}
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--bless":
            opts["bless"] = True; i += 1
        elif a in ("--mode", "--ledger", "--previous", "--expected",
                   "--reason", "--owner", "--expiry") and i + 1 < len(args):
            opts[a[2:]] = args[i + 1]; i += 2
        else:
            print(json.dumps({"verdict": "tool-error",
                              "message": "unknown argument %r" % a}))
            return 2
    try:
        ledger_path = opts["ledger"] or os.path.join(
            LEDGER_DIR, "latest-%s.json" % opts["mode"])
        record = load_json(ledger_path)
        if opts["bless"]:
            if not opts["reason"]:
                print(json.dumps({"verdict": "tool-error",
                                  "message": "--bless requires --reason"}))
                return 2
            expiry = opts["expiry"] or (
                datetime.date.today() + datetime.timedelta(days=60)).isoformat()
            out = bless(record, opts["expected"], opts["reason"],
                        opts["owner"], expiry)
            print(json.dumps(out))
            return 0
        rows = load_expected(opts["expected"])
        previous = load_json(opts["previous"]) if opts["previous"] else None
        out = diff(record, rows, previous)
        print(json.dumps(out))
        return 1 if out["verdict"] == "REGRESSED" else 0
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
