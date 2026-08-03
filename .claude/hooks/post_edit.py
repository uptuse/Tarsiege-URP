#!/usr/bin/env python3
"""PostToolUse hook: journal C# edits and nudge the right follow-up.

Two jobs, both cheap:
  1. Append {ts, path, kind} to .claude/session-state/journal.ndjson so the
     Stop hook can flag unverified sim/net work.
  2. Inject a context nudge after C# edits: settle the compile before stacking
     more edits; sim-path edits get the exact gate commands.

Never blocks, never fails the tool call. Exit 0 always.
"""
import json
import os
import sys
import time


def classify(rel):
    if rel.startswith("Assets/Scripts/Simulation"):
        return "sim"
    if rel.startswith("Assets/Scripts/Networking") or \
            rel.startswith("Assets/Scripts/Runtime/Net"):
        return "net"
    if rel.endswith(".cs"):
        return "cs"
    return None


def main():
    try:
        payload = json.load(sys.stdin)
    except Exception:
        return
    root = os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd()
    tool_input = payload.get("tool_input") or {}
    path = tool_input.get("file_path") or tool_input.get("path") or ""
    if not path:
        return
    rel = path.replace("\\", "/")
    if os.path.isabs(rel):
        try:
            rel = os.path.relpath(rel, root)
        except ValueError:
            return
    kind = classify(rel)
    if kind is None:
        return

    try:
        state_dir = os.path.join(root, ".claude", "session-state")
        os.makedirs(state_dir, exist_ok=True)
        with open(os.path.join(state_dir, "journal.ndjson"), "a",
                  encoding="utf-8") as fh:
            fh.write(json.dumps({"ts": int(time.time()), "path": rel,
                                 "kind": kind}) + "\n")
    except Exception:
        pass

    if kind == "sim":
        note = ("Simulation/** edited (" + rel + "). Before claiming done: "
                "RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh "
                "+ Tools/boundary/boundary check + Simulation EditMode tests. "
                "Protocol-surface changes need a human-blessed golden bump — stop and ask.")
    elif kind == "net":
        note = ("Net-layer file edited (" + rel + "). Trace/protocol contracts apply: "
                "trace-events.tsv rows, reason codes, NdjsonTraceTests.")
    else:
        note = ("C# edited (" + rel + "). Settle before stacking edits: "
                "tarsiege_compile_settle (MCP) or validate_script; don't proceed "
                "three steps on a broken compile.")
    print(json.dumps({
        "hookSpecificOutput": {
            "hookEventName": "PostToolUse",
            "additionalContext": note,
        }
    }))


if __name__ == "__main__":
    main()
    sys.exit(0)
