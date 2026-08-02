#!/usr/bin/env python3
"""ledger.py — record Unity test runs as canonical machine-readable ledger records.

Replaces prose accounting ("red set identical to baseline" by eyeball) with
data. Accepts either runner output:
  • NUnit3 XML from batch  -runTests -testResults foo.xml
  • the JSON payload of mcp get_test_job (the whole tool response, its `data`,
    or the inner `result` object — all accepted)

Writes Artifacts/test-ledger/<utc>-<mode>.json and latest-<mode>.json.

Usage:
  python3 Tools/testledger/ledger.py --nunit Artifacts/ci/editmode.xml
  python3 Tools/testledger/ledger.py --mcp-json job.json [--mode EditMode]
  ... | python3 Tools/testledger/ledger.py --mcp-json - --mode EditMode
  python3 Tools/testledger/ledger.py --self-test

Exit: 0 recorded · 2 tool error. (Failed tests do NOT fail this tool — the
verdict belongs to reddiff.py.)  Stdlib only.
"""
import datetime
import json
import os
import subprocess
import sys
import xml.etree.ElementTree as ET

SCHEMA = "tarsiege-test-ledger/1"
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
LEDGER_DIR = os.path.join(ROOT, "Artifacts", "test-ledger")

OUTCOME_MAP = {
    "passed": "passed", "failed": "failed", "skipped": "skipped",
    "inconclusive": "inconclusive", "ignored": "skipped",
}


def normalize_outcome(raw):
    if not raw:
        return "inconclusive"
    key = str(raw).strip().lower()
    for prefix, value in OUTCOME_MAP.items():
        if key.startswith(prefix):
            return value
    if "fail" in key:
        return "failed"
    if "pass" in key or "success" in key:
        return "passed"
    return "inconclusive"


def parse_nunit(path):
    tree = ET.parse(path)
    tests = []
    for case in tree.iter("test-case"):
        name = case.get("fullname") or case.get("name") or "?"
        outcome = normalize_outcome(case.get("result"))
        try:
            duration_ms = int(float(case.get("duration") or 0) * 1000)
        except ValueError:
            duration_ms = 0
        tests.append({"id": name, "outcome": outcome, "duration_ms": duration_ms})
    root = tree.getroot()
    mode = None
    # Batch runs carry the platform in the command line / settings; callers can
    # override with --mode. Heuristic: test-suite name containing Editor.
    return tests, mode


def parse_mcp(payload):
    """Accept the get_test_job response at any nesting level."""
    node = payload
    for key in ("data", "result"):
        if isinstance(node, dict) and key in node and isinstance(node[key], dict):
            inner = node[key]
            # {success, data:{...}} or {..., result:{mode, summary, results}}
            if "summary" in inner or "results" in inner or "result" in inner:
                node = inner
            elif key == "data":
                node = inner
    if isinstance(node, dict) and "result" in node and isinstance(node["result"], dict):
        node = node["result"]
    if not isinstance(node, dict):
        raise ValueError("unrecognized MCP payload shape")

    mode = node.get("mode")
    summary = node.get("summary") or {}
    raw_results = node.get("results") or []
    tests = []
    for r in raw_results:
        if not isinstance(r, dict):
            continue
        name = r.get("fullName") or r.get("full_name") or r.get("name") or "?"
        outcome = normalize_outcome(r.get("state") or r.get("result") or r.get("outcome"))
        dur = r.get("durationSeconds") or r.get("duration_seconds") or 0
        try:
            duration_ms = int(float(dur) * 1000)
        except (TypeError, ValueError):
            duration_ms = 0
        tests.append({"id": name, "outcome": outcome, "duration_ms": duration_ms})
    totals = {
        "total": summary.get("total"),
        "passed": summary.get("passed"),
        "failed": summary.get("failed"),
        "skipped": summary.get("skipped"),
    }
    return tests, mode, totals


def git_info():
    def run(*args):
        try:
            out = subprocess.run(["git", "-C", ROOT] + list(args),
                                 capture_output=True, text=True, timeout=15)
            return out.stdout.strip() if out.returncode == 0 else None
        except Exception:
            return None
    sha = run("rev-parse", "HEAD")
    dirty = run("status", "--porcelain")
    return sha, (len(dirty.splitlines()) if dirty is not None else None)


def build_record(tests, mode, source, totals=None, filter_desc=None):
    counted = {
        "total": len(tests),
        "passed": sum(1 for t in tests if t["outcome"] == "passed"),
        "failed": sum(1 for t in tests if t["outcome"] == "failed"),
        "skipped": sum(1 for t in tests if t["outcome"] == "skipped"),
    }
    # Trust the runner's summary when per-test detail was withheld
    # (include_details=false gives summary counts with an empty results list).
    if totals and (totals.get("total") or 0) > counted["total"]:
        summary = {k: totals.get(k) for k in ("total", "passed", "failed", "skipped")}
        detail_complete = False
    else:
        summary = counted
        detail_complete = True
    sha, dirty = git_info()
    return {
        "schema": SCHEMA,
        "recorded_at": datetime.datetime.now(datetime.timezone.utc)
            .strftime("%Y-%m-%dT%H:%M:%SZ"),
        "mode": mode or "Unknown",
        "source": source,
        "git_sha": sha,
        "git_dirty_files": dirty,
        "filter": filter_desc,
        "summary": summary,
        "detail_complete": detail_complete,
        "tests": sorted(tests, key=lambda t: t["id"]),
        "failed_ids": sorted(t["id"] for t in tests if t["outcome"] == "failed"),
    }


def write_record(record):
    os.makedirs(LEDGER_DIR, exist_ok=True)
    stamp = record["recorded_at"].replace(":", "").replace("-", "")
    path = os.path.join(LEDGER_DIR, "%s-%s.json" % (stamp, record["mode"]))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(record, fh, indent=1)
    latest = os.path.join(LEDGER_DIR, "latest-%s.json" % record["mode"])
    with open(latest, "w", encoding="utf-8") as fh:
        json.dump(record, fh, indent=1)
    return path


def self_test():
    fixtures = os.path.join(HERE, "fixtures")
    failures = []

    tests, _ = parse_nunit(os.path.join(fixtures, "nunit-sample.xml"))
    got = {t["id"]: t["outcome"] for t in tests}
    want = {
        "Tarsiege.Tests.EditMode.CoreMathTests.Intercept_HeadOn": "passed",
        "Tarsiege.Tests.EditMode.MatchWorldResetTests.Reset_RestoresGenerator": "failed",
        "Tarsiege.Tests.EditMode.CreditsTests.Attribution_Verbatim": "failed",
        "Tarsiege.Tests.EditMode.PingTests.Ping_Expires": "skipped",
    }
    if got != want:
        failures.append("nunit parse mismatch: %r" % got)

    with open(os.path.join(fixtures, "mcp-sample.json"), encoding="utf-8") as fh:
        payload = json.load(fh)
    tests, mode, totals = parse_mcp(payload)
    if mode != "EditMode" or totals["failed"] != 2 or len(tests) != 2:
        failures.append("mcp parse mismatch: mode=%r totals=%r tests=%d"
                        % (mode, totals, len(tests)))
    rec = build_record(tests, mode, "mcp-job", totals)
    if rec["summary"]["total"] != 368 or rec["detail_complete"]:
        failures.append("summary trust logic broken: %r" % rec["summary"])

    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    nunit = mcp_json = mode = filter_desc = None
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--nunit" and i + 1 < len(args):
            nunit = args[i + 1]; i += 2
        elif a == "--mcp-json" and i + 1 < len(args):
            mcp_json = args[i + 1]; i += 2
        elif a == "--mode" and i + 1 < len(args):
            mode = args[i + 1]; i += 2
        elif a == "--filter" and i + 1 < len(args):
            filter_desc = args[i + 1]; i += 2
        else:
            print(json.dumps({"verdict": "tool-error",
                              "message": "unknown argument %r" % a}))
            return 2
        continue
    try:
        if nunit:
            tests, detected = parse_nunit(nunit)
            record = build_record(tests, mode or detected, "nunit-xml",
                                  filter_desc=filter_desc)
        elif mcp_json:
            raw = sys.stdin.read() if mcp_json == "-" else open(
                mcp_json, encoding="utf-8").read()
            tests, detected, totals = parse_mcp(json.loads(raw))
            record = build_record(tests, mode or detected, "mcp-job", totals,
                                  filter_desc=filter_desc)
        else:
            print(json.dumps({"verdict": "tool-error",
                              "message": "need --nunit or --mcp-json (or --self-test)"}))
            return 2
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2

    path = write_record(record)
    print(json.dumps({"verdict": "recorded", "path": path,
                      "summary": record["summary"],
                      "failed_ids": record["failed_ids"][:25],
                      "detail_complete": record["detail_complete"]}))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
