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
    # Descend through envelope wrappers to a fixpoint. The single pass this
    # replaced stopped one level short of mcp get_test_job's real shape,
    # {result:{success, data:{mode, status, progress}}}, and handed the parser
    # below an envelope with no test fields in it — the first half of the false
    # green. Stop as soon as the node looks like a run, not after a fixed depth.
    # A payload can carry BOTH shapes at different depths — the runner's own
    # fixture has data.progress (counts only) wrapping data.result.summary
    # (per-test detail). Collect every envelope level, then prefer real per-test
    # detail over a bare progress node; never stop at the first level that merely
    # looks plausible.
    def envelopes(node, depth=0):
        if not isinstance(node, dict) or depth > 6:
            return
        yield node
        for key in ("data", "result"):
            inner = node.get(key)
            if isinstance(inner, dict):
                for deeper in envelopes(inner, depth + 1):
                    yield deeper

    levels = list(envelopes(payload))
    node = next((n for n in levels if "summary" in n or "results" in n), None)
    if node is None:
        node = next((n for n in levels if "progress" in n), None)
    if node is None:
        node = payload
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

    # The shape mcp get_test_job actually returns. It has no `summary`/`results`
    # pair at all: the counts live under `progress.completed`/`progress.total` and
    # the red set under `progress.failures_so_far`. Read as the block above reads
    # it, such a payload parses to zero tests and zero totals — which then records
    # a green ledger and makes reddiff say SAME no matter what broke. That false
    # green is a documented trap; this branch is what closes it.
    progress = node.get("progress")
    if not tests and not any(totals.values()) and isinstance(progress, dict):
        status = str(node.get("status") or "").lower()
        if status in ("running", "queued", "pending"):
            raise ValueError(
                "test job is still %r — poll get_test_job until it finishes "
                "before recording it" % status)
        declared = progress.get("total") or progress.get("completed")
        completed = progress.get("completed") or declared
        failures = progress.get("failures_so_far") or []
        if progress.get("failures_capped"):
            raise ValueError(
                "failures_so_far was capped by the runner — the red set is "
                "incomplete and must not be recorded as a ledger record")
        if declared and completed and completed < declared:
            raise ValueError(
                "job reports %s of %s tests complete — partial run, refusing to "
                "record" % (completed, declared))
        for f in failures:
            if not isinstance(f, dict):
                continue
            name = f.get("full_name") or f.get("fullName") or f.get("name") or "?"
            tests.append({"id": name, "outcome": "failed", "duration_ms": 0})
        failed = len(tests)
        totals = {
            "total": declared,
            "passed": (declared - failed) if declared is not None else None,
            "failed": failed,
            # This shape never reports skips separately; they are folded into the
            # completed count. Claiming 0 would be inventing a number.
            "skipped": None,
        }

    # A payload that yields neither per-test detail nor a total did not describe a
    # test run, whatever it described. Recording it writes a green record for a run
    # that never happened — exit 2 (could-not-run) is the honest answer.
    if not tests and not (totals.get("total") or 0):
        raise ValueError(
            "payload carried no test results and no totals — refusing to record "
            "a run that would read as green")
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

    # --- the false-green fixtures -------------------------------------------
    # These are planted failures: each payload below USED to parse as an empty
    # green record. If any of them ever records cleanly again, the trap is back.
    def progress_payload(**over):
        p = {"completed": 436, "total": 436, "failures_capped": False,
             "failures_so_far": [
                 {"full_name": "Tarsiege.Tests.AlphaTests.One"},
                 {"full_name": "Tarsiege.Tests.BetaTests.Two"},
             ]}
        p.update(over.pop("progress", {}))
        node = {"mode": "EditMode", "status": "failed", "progress": p}
        node.update(over)
        return {"result": {"success": True, "data": node}}

    tests, mode, totals = parse_mcp(progress_payload())
    if mode != "EditMode" or totals["total"] != 436 or totals["failed"] != 2 \
            or totals["passed"] != 434 or len(tests) != 2:
        failures.append("progress-shape parse mismatch: mode=%r totals=%r tests=%d"
                        % (mode, totals, len(tests)))
    if [t["id"] for t in tests] != ["Tarsiege.Tests.AlphaTests.One",
                                    "Tarsiege.Tests.BetaTests.Two"]:
        failures.append("progress-shape lost the red set: %r" % (tests,))

    for label, payload in (
        ("empty payload", {"result": {"data": {"mode": "EditMode"}}}),
        ("still running", progress_payload(status="running")),
        ("partial run", progress_payload(progress={"completed": 100})),
        ("capped red set", progress_payload(progress={"failures_capped": True})),
    ):
        try:
            parse_mcp(payload)
            failures.append("%s must not parse — it would record a false green"
                            % label)
        except ValueError:
            pass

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
