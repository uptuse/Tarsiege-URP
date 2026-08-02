#!/usr/bin/env bash
# state_of_world.sh — one JSON an AI session reads to orient instantly.
#
# Gathers CHEAP facts only (sub-second): git state, editor process + lease,
# last batch envelope, latest test-ledger verdicts, latest soak, tool
# availability, and any cached gate results (/verify writes those to
# .claude/session-state/gates.json — this script never runs gates itself).
#
# usage: Tools/session/state_of_world.sh [--cached]   # reuse if < 300s old
# exit: 0 (always, best-effort — missing lanes report as absent, not errors)

set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/../.." && pwd -P)"
cache_dir="$project_root/.claude/session-state"
cache_file="$cache_dir/state-of-world.json"

if [[ "${1:-}" == "--cached" && -f "$cache_file" ]]; then
  age=$(( $(date +%s) - $(stat -f %m "$cache_file" 2>/dev/null || echo 0) ))
  if ((age < 300)); then
    cat "$cache_file"
    exit 0
  fi
fi

mkdir -p "$cache_dir"
SOW_ROOT="$project_root" python3 - > "$cache_file.tmp" <<'PY'
import json, os, subprocess, time

root = os.environ["SOW_ROOT"]


def sh(*args, timeout=10):
    try:
        out = subprocess.run(list(args), capture_output=True, text=True,
                             timeout=timeout, cwd=root)
        return out.stdout.strip() if out.returncode == 0 else None
    except Exception:
        return None


def load_json(path):
    try:
        with open(os.path.join(root, path), encoding="utf-8") as fh:
            return json.load(fh)
    except Exception:
        return None


state = {"schema": "tarsiege-state-of-world/1",
         "generated_at": int(time.time())}

# --- git ---------------------------------------------------------------
dirty = sh("git", "status", "--porcelain")
state["git"] = {
    "branch": sh("git", "rev-parse", "--abbrev-ref", "HEAD"),
    "sha": (sh("git", "rev-parse", "--short", "HEAD") or ""),
    "dirty_files": len(dirty.splitlines()) if dirty is not None else None,
}

# --- editor process + lease ---------------------------------------------
editor = {"open": False, "pid": None}
inst = load_json("Library/EditorInstance.json")
if inst and inst.get("process_id"):
    pid = inst["process_id"]
    alive = sh("ps", "-p", str(pid), "-o", "pid=") is not None
    editor = {"open": bool(alive), "pid": pid if alive else None,
              "stale_instance_json": not alive}
state["editor"] = editor
state["lease"] = load_json(".claude/editor-lease.json")

# --- last batch + forge runs ---------------------------------------------
state["last_batch"] = load_json("Artifacts/logs/last-batch.json")
state["last_forge_run"] = load_json("Logs/forge-run.json")
state["last_verify_bundle"] = load_json("Logs/verify-bundle.json")

# --- test ledger ----------------------------------------------------------
tests = {}
for mode in ("EditMode", "PlayMode"):
    record = load_json("Artifacts/test-ledger/latest-%s.json" % mode)
    if record:
        entry = {"recorded_at": record.get("recorded_at"),
                 "summary": record.get("summary"),
                 "git_sha": record.get("git_sha")}
        reddiff = sh("python3", "Tools/testledger/reddiff.py", "--mode", mode,
                     timeout=20)
        if reddiff:
            try:
                verdict = json.loads(reddiff)
                entry["reddiff"] = {k: verdict.get(k) for k in
                                    ("verdict", "new_red", "expired_red",
                                     "still_red_count")}
            except ValueError:
                pass
        tests[mode] = entry
    else:
        tests[mode] = None
state["tests"] = tests

# --- artifacts -------------------------------------------------------------
latest_soak = sh("python3", "Tools/artifacts/index.py", "--latest", "soak",
                 timeout=30)
try:
    state["latest_soak"] = json.loads(latest_soak) if latest_soak else None
except ValueError:
    state["latest_soak"] = None

# --- cached gate results (/verify maintains this) ---------------------------
state["gates_cache"] = load_json(".claude/session-state/gates.json")

# --- tooling presence --------------------------------------------------------
tools = {}
for rel in ("Tools/unity-batch.sh", "Tools/forge.sh", "Tools/forge-graph.tsv",
            "Tools/session/lease.sh", "Tools/testledger/reddiff.py",
            "Tools/logs/first_error.py", "Tools/artifacts/index.py",
            "CLAUDE.md"):
    tools[rel] = os.path.exists(os.path.join(root, rel))
state["tooling"] = tools

print(json.dumps(state, indent=1))
PY

mv "$cache_file.tmp" "$cache_file"
cat "$cache_file"
