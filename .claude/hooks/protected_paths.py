#!/usr/bin/env python3
"""PreToolUse guard for Tarsiege protected paths.

Gate baselines, protocol goldens, and project settings are blessed by a human,
never edited by an agent (docs/FABLE_SAFE_WORK_PROMPT.md rule 4). This hook
denies Edit/Write/NotebookEdit and unityMCP script edits that target them.

stdin:  Claude Code hook JSON ({tool_name, tool_input, ...})
stdout: permissionDecision JSON on match; nothing on pass.
Exit 0 always — a crash here must not block normal work (fail-open for the
hook itself; the settings.json deny rules are the fail-closed backstop).
"""
import json
import os
import sys
from fnmatch import fnmatch

# Directory prefixes (everything underneath is protected).
PREFIXES = (
    "Tools/boundary/a2/golden/",
    "ProjectSettings/",
    ".claude/worktrees/",
)
# Exact files.
EXACT = (
    "Tools/boundary/baseline.json",
    "Tools/boundary/a2/protocol-history.tsv",
    "Tools/boundary/a2/evidence-baseline.tsv",
    "Packages/manifest.json",
    "Packages/packages-lock.json",
)
# Glob patterns.
GLOBS = (
    "Tools/release/*-baseline.tsv",
)

RULE = (
    "Protected path (Tarsiege contract): {rel}. Gate baselines, protocol goldens, "
    "and project settings are blessed deliberately by the owner, not edited by "
    "agents (docs/FABLE_SAFE_WORK_PROMPT.md rule 4). If this change is genuinely "
    "intended, ask the user to make it or to lift the rule in .claude/settings.json."
)


def candidate_paths(tool_input):
    if not isinstance(tool_input, dict):
        return
    for key in ("file_path", "path", "uri", "script_path", "notebook_path"):
        value = tool_input.get(key)
        if isinstance(value, str) and value:
            yield value


def to_relative(path, root):
    path = path.replace("\\", "/")
    if path.startswith("file://"):
        path = path[len("file://"):]
    if os.path.isabs(path):
        try:
            path = os.path.relpath(path, root)
        except ValueError:
            return None
    path = path.replace("\\", "/")
    return None if path.startswith("..") else path


def is_protected(rel):
    if rel in EXACT:
        return True
    if any(rel.startswith(p) for p in PREFIXES):
        return True
    return any(fnmatch(rel, g) for g in GLOBS)


def main():
    try:
        payload = json.load(sys.stdin)
    except Exception:
        return
    root = os.environ.get("CLAUDE_PROJECT_DIR") or os.getcwd()
    for raw in candidate_paths(payload.get("tool_input", {})):
        rel = to_relative(raw, root)
        if rel and is_protected(rel):
            print(json.dumps({
                "hookSpecificOutput": {
                    "hookEventName": "PreToolUse",
                    "permissionDecision": "deny",
                    "permissionDecisionReason": RULE.format(rel=rel),
                }
            }))
            return


if __name__ == "__main__":
    main()
    sys.exit(0)
