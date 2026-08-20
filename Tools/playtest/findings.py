#!/usr/bin/env python3
"""Playtest findings ledger — the queue of broken things a play session produced.

Append-only TSV at Tools/playtest/findings.tsv. Each row is one finding with
enough context to reproduce/investigate later without the session that found it.

  findings.py add --kind bug --sev S2 --title "..." --detail "..." \
      [--evidence path] [--pos x,y,z] [--session sessions/20260802.jsonl]
  findings.py list [--kind bug] [--sev S1] [--status open]
  findings.py resolve F0003 --note "fixed in <sha>"

Kinds: bug (wrong behavior) · crash (error/exception) · exploit (unintended
advantage) · feel (subjective quality) · balance (numbers) · perf.
Severity: S1 breaks the match · S2 breaks a mechanic · S3 papercut · S4 note.
JSON out with a top-level verdict, stdlib only.
"""

import argparse
import csv
import json
import os
import sys
import time

COLUMNS = ["id", "utc", "status", "kind", "sev", "title", "detail",
           "pos", "session", "evidence", "resolution"]
KINDS = {"bug", "crash", "exploit", "feel", "balance", "perf"}
SEVS = {"S1", "S2", "S3", "S4"}


def ledger_path():
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "findings.tsv")


def read_rows():
    path = ledger_path()
    if not os.path.exists(path):
        return []
    with open(path, newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t", restval=""))
    # A legacy row with stray extra tabs lands its overflow under the None
    # key, which DictWriter refuses mid-rewrite — and a crash there once
    # truncated the ledger. Fold overflow into the last column instead.
    for r in rows:
        extra = r.pop(None, None)
        if extra:
            r["resolution"] = " ".join(
                [r.get("resolution", "")] + [x for x in extra if x]).strip()
    return rows


def write_rows(rows):
    # Write-to-temp + atomic rename: a failure mid-write must never be able
    # to leave a half-written ledger behind (it did once — 22 rows lost).
    path = ledger_path()
    tmp = path + ".tmp"
    with open(tmp, "w", newline="") as f:
        w = csv.DictWriter(f, COLUMNS, delimiter="\t", lineterminator="\n")
        w.writeheader()
        for r in rows:
            w.writerow(r)
    os.replace(tmp, path)


def out(verdict, **extra):
    print(json.dumps(dict(verdict=verdict, **extra), indent=2))
    return 0 if verdict == "ok" else 1


def cmd_add(args):
    if args.kind not in KINDS:
        return out("error", error="kind must be one of %s" % sorted(KINDS))
    if args.sev not in SEVS:
        return out("error", error="sev must be one of %s" % sorted(SEVS))
    rows = read_rows()
    next_id = "F%04d" % (1 + max([int(r["id"][1:]) for r in rows] or [0]))
    row = {
        "id": next_id,
        "utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "status": "open",
        "kind": args.kind,
        "sev": args.sev,
        "title": args.title.replace("\t", " ").replace("\n", " "),
        "detail": args.detail.replace("\t", " ").replace("\n", " "),
        "pos": args.pos or "",
        "session": args.session or "",
        "evidence": args.evidence or "",
        "resolution": "",
    }
    rows.append(row)
    write_rows(rows)
    return out("ok", added=row)


def cmd_list(args):
    rows = read_rows()
    if args.kind:
        rows = [r for r in rows if r["kind"] == args.kind]
    if args.sev:
        rows = [r for r in rows if r["sev"] == args.sev]
    if args.status:
        rows = [r for r in rows if r["status"] == args.status]
    return out("ok", count=len(rows), findings=rows)


def cmd_resolve(args):
    rows = read_rows()
    for r in rows:
        if r["id"] == args.id:
            r["status"] = "resolved"
            r["resolution"] = args.note.replace("\t", " ").replace("\n", " ")
            write_rows(rows)
            return out("ok", resolved=r)
    return out("error", error="no finding with id %s" % args.id)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    sub = p.add_subparsers(dest="cmd", required=True)

    a = sub.add_parser("add")
    a.add_argument("--kind", required=True)
    a.add_argument("--sev", required=True)
    a.add_argument("--title", required=True)
    a.add_argument("--detail", required=True)
    a.add_argument("--pos", default="")
    a.add_argument("--session", default="")
    a.add_argument("--evidence", default="")
    a.set_defaults(fn=cmd_add)

    ls = sub.add_parser("list")
    ls.add_argument("--kind", default="")
    ls.add_argument("--sev", default="")
    ls.add_argument("--status", default="")
    ls.set_defaults(fn=cmd_list)

    r = sub.add_parser("resolve")
    r.add_argument("id")
    r.add_argument("--note", required=True)
    r.set_defaults(fn=cmd_resolve)

    args = p.parse_args()
    return args.fn(args)


if __name__ == "__main__":
    sys.exit(main())
