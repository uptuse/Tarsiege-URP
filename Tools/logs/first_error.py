#!/usr/bin/env python3
"""first_error.py — extract the first actionable error from a Unity batch log.

A failed Unity batch boot leaves a 5k-15k line log; the cause is almost always
one line. This finds it, chronologically first (a compile error precedes the
exceptions it causes), and reports machine-readable JSON.

Usage:
  python3 Tools/logs/first_error.py <logfile>      # JSON on stdout
  python3 Tools/logs/first_error.py --self-test    # run planted fixtures

Exit codes: 0 = clean log, 1 = error found, 2 = tool error (unreadable log,
self-test failure). Convention: exit 2 is a failure of the tool, never a pass.

Stdlib only. bash-3.2-free zone: this is pure python.
"""
import json
import os
import re
import sys

CONTEXT_LINES = 6

# Ordered patterns; scanning is line-by-line so the FIRST hit of ANY kind wins.
RE_COMPILE = re.compile(
    r"^(?P<file>[^\r\n(]+?)\((?P<line>\d+),(?P<col>\d+)\):\s+error\s+"
    r"(?P<code>(?:CS|BC|UDR)\d+):\s*(?P<msg>.*)$")
RE_SHADER = re.compile(
    r"^Shader error in '(?P<file>[^']+)':\s*(?P<msg>.*?)(?:\s+at line\s+(?P<line>\d+))?\s*$")
RE_FORGE = re.compile(r"^\[Forge\] STEP FAILED:\s*(?P<msg>.*)$")
RE_SMOKE = re.compile(r"^\[Smoke\] FAIL[:\s]\s*(?P<msg>.*)$")
RE_EXCEPTION = re.compile(
    r"^(?P<code>[A-Za-z_][\w.]*(?:Exception|Error)):\s+(?P<msg>.*)$")
RE_UNHANDLED = re.compile(r"^Unhandled Exception:\s*(?P<msg>.*)$")
FATAL_SUBSTRINGS = (
    "Scripts have compiler errors",
    "Aborting batchmode due to failure",
    "Aborting batchmode due to fatal error",
    "Fatal Error",
    "No valid Unity license",
    "another Unity instance is running with this project open",
    "Multiple Unity instances cannot open the same project",
    "Failed to activate/update license",
    "burst compiler failed",
)
# Benign lines that would otherwise trip the exception regex.
BENIGN_PREFIXES = (
    "Exception caught and handled",
)


def classify_line(line):
    """Return (kind, fields) when this line starts an error, else None."""
    m = RE_COMPILE.match(line)
    if m:
        return "compile", {
            "file": m.group("file").strip(), "line": int(m.group("line")),
            "code": m.group("code"), "message": m.group("msg").strip()}
    m = RE_SHADER.match(line)
    if m:
        return "shader", {
            "file": m.group("file"), "line": int(m.group("line") or 0),
            "code": "SHADER", "message": m.group("msg").strip()}
    m = RE_FORGE.match(line)
    if m:
        return "forge", {"file": None, "line": None, "code": "FORGE",
                         "message": m.group("msg").strip()}
    m = RE_SMOKE.match(line)
    if m:
        return "smoke", {"file": None, "line": None, "code": "SMOKE",
                         "message": m.group("msg").strip()}
    m = RE_UNHANDLED.match(line)
    if m:
        return "exception", {"file": None, "line": None, "code": "UNHANDLED",
                             "message": m.group("msg").strip()}
    for s in FATAL_SUBSTRINGS:
        if s in line:
            return "fatal", {"file": None, "line": None, "code": "FATAL",
                             "message": line.strip()}
    if not any(line.startswith(p) for p in BENIGN_PREFIXES):
        m = RE_EXCEPTION.match(line)
        if m:
            return "exception", {
                "file": None, "line": None, "code": m.group("code"),
                "message": m.group("msg").strip()}
    return None


def analyze(lines, log_path):
    first = None
    first_idx = None
    compile_count = 0
    for idx, raw in enumerate(lines):
        line = raw.rstrip("\r\n")
        if RE_COMPILE.match(line):
            compile_count += 1
        if first is None:
            hit = classify_line(line)
            if hit:
                first = hit
                first_idx = idx
    result = {
        "verdict": "error" if first else "clean",
        "kind": first[0] if first else None,
        "file": None, "line": None, "code": None, "message": None,
        "context": [],
        "compile_error_count": compile_count,
        "log": log_path,
        "log_lines": len(lines),
    }
    if first:
        result.update(first[1])
        lo = max(0, first_idx - CONTEXT_LINES)
        hi = min(len(lines), first_idx + CONTEXT_LINES + 1)
        result["context"] = [lines[i].rstrip("\r\n") for i in range(lo, hi)]
    return result


# --- planted-fixture self-test (repo convention: prove it red before green) ---
FIXTURES = {
    "compile-error.log": ("error", "compile"),
    "forge-failed.log": ("error", "forge"),
    "exception.log": ("error", "exception"),
    "multi-instance.log": ("error", "fatal"),
    "clean.log": ("clean", None),
}


def self_test():
    base = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures")
    failures = []
    for name, (verdict, kind) in sorted(FIXTURES.items()):
        path = os.path.join(base, name)
        try:
            with open(path, "r", encoding="utf-8", errors="replace") as fh:
                got = analyze(fh.readlines(), path)
        except OSError as exc:
            failures.append("%s: unreadable (%s)" % (name, exc))
            continue
        if got["verdict"] != verdict or got["kind"] != kind:
            failures.append("%s: expected %s/%s got %s/%s" % (
                name, verdict, kind, got["verdict"], got["kind"]))
    print(json.dumps({
        "verdict": "pass" if not failures else "fail",
        "fixtures": len(FIXTURES), "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    if len(argv) == 2 and argv[1] == "--self-test":
        return self_test()
    if len(argv) != 2:
        print(json.dumps({"verdict": "tool-error",
                          "message": "usage: first_error.py <logfile>|--self-test"}))
        return 2
    path = argv[1]
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            lines = fh.readlines()
    except OSError as exc:
        print(json.dumps({"verdict": "tool-error",
                          "message": "cannot read %s: %s" % (path, exc)}))
        return 2
    result = analyze(lines, path)
    print(json.dumps(result))
    return 1 if result["verdict"] == "error" else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
