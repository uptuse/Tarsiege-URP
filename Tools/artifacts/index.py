#!/usr/bin/env python3
"""index.py — index the Artifacts/ run directories into queryable JSONL.

38+ run dirs accumulate with no catalog; every "what was the last soak?"
becomes ls-archaeology. This scans Artifacts/, classifies each entry, extracts
a verdict where the run wrote one, and rewrites Artifacts/index.jsonl
(derived data — always safe to regenerate).

Usage:
  python3 Tools/artifacts/index.py            # rescan, write index, print summary
  python3 Tools/artifacts/index.py --latest soak   # newest entry of a kind
  python3 Tools/artifacts/index.py --gc-candidates # list (NEVER delete) old dirs

Exit: 0 ok · 2 tool error.  Stdlib only; read-only apart from index.jsonl.
"""
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
ARTIFACTS = os.path.join(ROOT, "Artifacts")
INDEX = os.path.join(ARTIFACTS, "index.jsonl")

GC_AGE_DAYS = 14


def classify(name, path):
    lowered = name.lower()
    if os.path.isfile(path):
        return "file"
    if lowered == "test-ledger":
        return "test-ledger"
    if lowered == "logs":
        return "logs"
    # Ordered substring match calibrated to the real run-dir naming
    # (multiplayer-soak-clean-final, multiplayer-b1-debug-7, ...).
    for kind in ("soak", "desync", "perf", "b1", "smoke", "calibration"):
        if kind in lowered:
            return kind
    if os.path.isfile(os.path.join(path, "summary.json")):
        return "run"
    return "dir"


def read_verdict(path):
    summary = os.path.join(path, "summary.json")
    if not os.path.isfile(summary):
        return None, None
    try:
        with open(summary, encoding="utf-8") as fh:
            data = json.load(fh)
    except Exception:
        return "unreadable-summary", None
    verdict = data.get("result") or data.get("verdict")
    return verdict, data


def du_bytes(path):
    if os.path.isfile(path):
        return os.path.getsize(path)
    total = 0
    for base, _dirs, files in os.walk(path):
        for f in files:
            try:
                total += os.path.getsize(os.path.join(base, f))
            except OSError:
                pass
    return total


def scan():
    entries = []
    if not os.path.isdir(ARTIFACTS):
        return entries
    for name in sorted(os.listdir(ARTIFACTS)):
        if name in ("index.jsonl",) or name.startswith("."):
            continue
        path = os.path.join(ARTIFACTS, name)
        kind = classify(name, path)
        verdict, summary = read_verdict(path) if os.path.isdir(path) else (None, None)
        entries.append({
            "name": name,
            "kind": kind,
            "mtime": int(os.path.getmtime(path)),
            "bytes": du_bytes(path),
            "verdict": verdict,
            "summary": {k: summary[k] for k in
                        ("requested", "completed", "seconds_per_run",
                         "started_at", "ended_at")
                        if summary and k in summary} if summary else None,
        })
    entries.sort(key=lambda e: e["mtime"], reverse=True)
    return entries


def main(argv):
    args = argv[1:]
    try:
        entries = scan()
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2

    if args[:1] == ["--latest"]:
        kind = args[1] if len(args) > 1 else "soak"
        for e in entries:
            if e["kind"] == kind:
                print(json.dumps({"verdict": "found", "entry": e}))
                return 0
        print(json.dumps({"verdict": "none", "kind": kind}))
        return 0

    if args[:1] == ["--gc-candidates"]:
        cutoff = time.time() - GC_AGE_DAYS * 86400
        old = [e for e in entries
               if e["mtime"] < cutoff and e["kind"] not in ("test-ledger", "logs")]
        print(json.dumps({
            "verdict": "listed", "gc_age_days": GC_AGE_DAYS,
            "candidates": [{"name": e["name"], "bytes": e["bytes"],
                            "mtime": e["mtime"]} for e in old],
            "total_bytes": sum(e["bytes"] for e in old),
            "note": "listing only — this tool never deletes",
        }))
        return 0

    os.makedirs(ARTIFACTS, exist_ok=True)
    with open(INDEX, "w", encoding="utf-8") as fh:
        for e in entries:
            fh.write(json.dumps(e) + "\n")
    by_kind = {}
    for e in entries:
        by_kind[e["kind"]] = by_kind.get(e["kind"], 0) + 1
    print(json.dumps({"verdict": "indexed", "entries": len(entries),
                      "by_kind": by_kind, "index": INDEX}))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
