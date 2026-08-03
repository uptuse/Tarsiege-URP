#!/usr/bin/env python3
"""SessionStart hook: inject Tarsiege state-of-world + editor lease + posture.

Runs Tools/session/state_of_world.sh --cached when it exists (wave-1 tooling);
degrades to a short pointer note when it does not. Never fails the session.

The three parts are kept separate on purpose: state-of-world and the lease are
cheap MEASURED facts, posture is a human ASSERTION with a review date. A reader
must be able to tell which is which, so posture never merges into state_of_world.sh.
"""
import datetime
import json
import os
import re
import subprocess
import sys

POSTURE_STALE_DAYS = 7


def posture(root):
    """docs/POSTURE.md body, prefixed with its age. Never raises."""
    path = os.path.join(root, "docs", "POSTURE.md")
    if not os.path.isfile(path):
        return ("posture: docs/POSTURE.md missing — lane state is UNKNOWN; "
                "ask the user before acting on any roadmap doc.")
    try:
        with open(path, "r", encoding="utf-8") as fh:
            body = fh.read().strip()
    except Exception as exc:
        return "posture: docs/POSTURE.md unreadable (%s)" % exc

    m = re.search(r"^Last-Reviewed:\s*(\d{4}-\d{2}-\d{2})\s*$", body, re.M)
    if not m:
        return ("posture (NO Last-Reviewed DATE — treat as unverified):\n" + body)
    try:
        reviewed = datetime.date.fromisoformat(m.group(1))
        age = (datetime.date.today() - reviewed).days
    except Exception:
        return ("posture (unparseable Last-Reviewed — treat as unverified):\n" + body)

    if age > POSTURE_STALE_DAYS:
        head = ("posture STALE (%d days since review) — treat as unverified; "
                "ask the user before acting on it:" % age)
    else:
        head = "posture (reviewed %d day%s ago):" % (age, "" if age == 1 else "s")
    return head + "\n" + body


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

    parts.append(posture(root))

    print(json.dumps({
        "hookSpecificOutput": {
            "hookEventName": "SessionStart",
            "additionalContext": "Tarsiege session context — " + " | ".join(parts),
        }
    }))


if __name__ == "__main__":
    main()
    sys.exit(0)
