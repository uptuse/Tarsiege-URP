#!/usr/bin/env python3
"""crash_match.py — name the crash instead of re-diagnosing it.

Matches a log against Tools/logs/crash-signatures.tsv (pattern → cause →
fix_hint); the first matching row wins. Companion to first_error.py: that
tool finds the first error line, this one tells you whether it's a KNOWN
failure class and what to do about it.

Usage:
  python3 Tools/logs/crash_match.py <logfile>
  python3 Tools/logs/crash_match.py --self-test

Exit: 0 no known crash matched · 1 known crash identified · 2 tool error.
(Exit 1 = "identified" so pipelines can branch on it; it is not a tool fault.)
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SIGNATURES = os.path.join(HERE, "crash-signatures.tsv")


def load_signatures(path=SIGNATURES):
    rows = []
    with open(path, encoding="utf-8") as fh:
        for n, line in enumerate(fh, 1):
            if line.startswith("#") or not line.strip():
                continue
            cols = line.rstrip("\n").split("\t")
            if len(cols) >= 3 and cols[0] != "pattern":
                rows.append({"pattern": cols[0], "cause": cols[1],
                             "fix_hint": cols[2], "row": n})
    return rows


def match(lines, signatures):
    for i, line in enumerate(lines, 1):
        for sig in signatures:
            if sig["pattern"] in line:
                return {"matched": True, "line": i,
                        "log_line": line.strip()[:300],
                        "pattern": sig["pattern"], "cause": sig["cause"],
                        "fix_hint": sig["fix_hint"]}
    return {"matched": False}


def self_test():
    failures = []
    signatures = load_signatures()
    hit = match(["boot", "Multiple Unity instances cannot open the same project", "x"],
                signatures)
    if not hit["matched"] or "lock" not in hit["cause"]:
        failures.append("second-instance signature not matched: %r" % hit)
    miss = match(["perfectly", "healthy", "log"], signatures)
    if miss["matched"]:
        failures.append("clean log matched something: %r" % miss)
    if len(signatures) < 8:
        failures.append("signature table suspiciously small: %d" % len(signatures))
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    if len(args) != 1:
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: crash_match.py <logfile>|--self-test"}))
        return 2
    try:
        with open(args[0], encoding="utf-8", errors="replace") as fh:
            lines = fh.readlines()
        result = match(lines, load_signatures())
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    result["verdict"] = "identified" if result["matched"] else "no-known-crash"
    result["log"] = args[0]
    print(json.dumps(result))
    return 1 if result["matched"] else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
