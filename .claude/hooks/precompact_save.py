#!/usr/bin/env python3
"""PreCompact hook: snapshot verification-relevant session state.

Compaction must not cost the session its verification memory. Saves lease,
cached gate results, and the journal tail to session-state; the SessionStart
hook's state-of-world injection restores awareness afterward.
Exit 0 always.
"""
import json
import os
import sys
import time


def load(path):
    try:
        with open(path, encoding="utf-8") as fh:
            return json.load(fh)
    except Exception:
        return None


def main():
    root = os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd()
    state_dir = os.path.join(root, ".claude", "session-state")
    os.makedirs(state_dir, exist_ok=True)
    journal_tail = []
    try:
        with open(os.path.join(state_dir, "journal.ndjson"), encoding="utf-8") as fh:
            journal_tail = [json.loads(l) for l in fh.readlines()[-25:]]
    except Exception:
        pass
    snapshot = {
        "saved_at": int(time.time()),
        "lease": load(os.path.join(root, ".claude", "editor-lease.json")),
        "gates_cache": load(os.path.join(state_dir, "gates.json")),
        "journal_tail": journal_tail,
    }
    try:
        with open(os.path.join(state_dir, "precompact-snapshot.json"), "w",
                  encoding="utf-8") as fh:
            json.dump(snapshot, fh, indent=1)
    except Exception:
        pass
    print(json.dumps({
        "hookSpecificOutput": {
            "hookEventName": "PreCompact",
            "additionalContext": (
                "Tarsiege pre-compaction snapshot saved "
                "(.claude/session-state/precompact-snapshot.json). Pending sim/net "
                "edits in the journal tail: "
                + str(sum(1 for j in journal_tail if j.get("kind") in ("sim", "net")))),
        }
    }))


if __name__ == "__main__":
    main()
    sys.exit(0)
