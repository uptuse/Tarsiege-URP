#!/usr/bin/env python3
"""Stop hook: warn when sim/net edits happened after the last green gate run.

Catches the "declared done, never ran the gate" failure mode. Compares the
journal's sim/net edit timestamps against the gates cache's mtime; edits newer
than the last cached gate run produce a wrap-up warning. Advisory only — never
blocks the stop. Exit 0 always; must stay fast (<1s).
"""
import json
import os
import sys


def main():
    root = os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd()
    state_dir = os.path.join(root, ".claude", "session-state")
    journal_path = os.path.join(state_dir, "journal.ndjson")
    gates_path = os.path.join(state_dir, "gates.json")
    if not os.path.isfile(journal_path):
        return
    gates_mtime = os.path.getmtime(gates_path) if os.path.isfile(gates_path) else 0
    pending = []
    try:
        with open(journal_path, encoding="utf-8") as fh:
            for line in fh:
                try:
                    entry = json.loads(line)
                except ValueError:
                    continue
                if entry.get("kind") in ("sim", "net") and \
                        entry.get("ts", 0) > gates_mtime:
                    pending.append(entry.get("path"))
    except Exception:
        return
    if not pending:
        return
    unique = sorted(set(pending))
    print(json.dumps({
        "systemMessage": (
            "Tarsiege: %d sim/net file(s) edited since the last recorded gate run "
            "(no fresh gates cache): %s — run /verify or the gate-runbook commands "
            "before treating this work as done." % (
                len(unique), ", ".join(unique[:5])
                + ("…" if len(unique) > 5 else "")))
    }))


if __name__ == "__main__":
    main()
    sys.exit(0)
