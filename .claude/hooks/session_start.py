#!/usr/bin/env python3
"""SessionStart hook: inject Tarsiege state-of-world + editor lease into context.

Runs Tools/session/state_of_world.sh --cached when it exists (wave-1 tooling);
degrades to a short pointer note when it does not. Never fails the session.
"""
import json
import os
import subprocess
import sys


def main():
    root = os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd()
    parts = []

    sow = os.path.join(root, "Tools", "session", "state_of_world.sh")
    if os.access(sow, os.X_OK):
        try:
            out = subprocess.run(
                [sow, "--cached"], capture_output=True, text=True, timeout=25,
                cwd=root,
            )
            if out.returncode == 0 and out.stdout.strip():
                parts.append("state-of-world: " + out.stdout.strip())
            else:
                parts.append(
                    "state-of-world FAILED (exit %d) — run it manually: "
                    "Tools/session/state_of_world.sh" % out.returncode)
        except Exception as exc:  # timeout, missing python, etc.
            parts.append("state-of-world error: %s" % exc)
    else:
        parts.append(
            "state_of_world.sh not present; orient via git status, "
            "Tools/forge-graph.tsv, and CLAUDE.md gate table.")

    lease = os.path.join(root, ".claude", "editor-lease.json")
    if os.path.isfile(lease):
        try:
            with open(lease, "r", encoding="utf-8") as fh:
                parts.append("editor-lease: " + fh.read().strip())
        except Exception:
            parts.append("editor-lease: unreadable")
    else:
        parts.append("editor-lease: none held (no .claude/editor-lease.json)")

    print(json.dumps({
        "hookSpecificOutput": {
            "hookEventName": "SessionStart",
            "additionalContext": "Tarsiege session context — " + " | ".join(parts),
        }
    }))


if __name__ == "__main__":
    main()
    sys.exit(0)
