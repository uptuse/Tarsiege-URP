#!/usr/bin/env bash
# unity-batch.sh — the ONE way to run a Unity batch step on this project.
#
# Wraps `Unity -batchmode -executeMethod` with: editor-binary resolution,
# already-open-editor preflight, lease enforcement (when lease tooling is
# present), log capture to Artifacts/logs/, a watchdog timeout (macOS has no
# coreutils `timeout`), and first-error extraction on failure. Emits a single
# JSON envelope on stdout; the full log stays on disk.
#
# usage: Tools/unity-batch.sh [options] <PipelineStep|Full.Method.Name> [-- extra unity args]
#   --gpu            run WITH graphics (default adds -nographics)
#   --timeout SECS   watchdog (default 2400)
#   --no-lease       skip lease enforcement (CI / explicit override)
#   --unity PATH     editor binary (or UNITY_EDITOR env)
#   --dry-run        print the resolved invocation JSON and exit
#
# Exit: 0 step passed · 1 step failed/timeout · 2 preflight/tool error.
# No -quit is passed: Pipeline.Guard calls EditorApplication.Exit itself.

set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"

usage() { sed -n '3,20p' "$0" >&2; }

step=""
unity_editor="${UNITY_EDITOR:-}"
timeout_secs=2400
use_gpu=0
skip_lease=0
dry_run=0
extra_args=""

while (($# > 0)); do
  case "$1" in
    --gpu) use_gpu=1; shift ;;
    --timeout) (($# >= 2)) || { usage; exit 64; }; timeout_secs="$2"; shift 2 ;;
    --no-lease) skip_lease=1; shift ;;
    --unity) (($# >= 2)) || { usage; exit 64; }; unity_editor="$2"; shift 2 ;;
    --dry-run) dry_run=1; shift ;;
    -h|--help) usage; exit 0 ;;
    --) shift; extra_args="$*"; break ;;
    -*) echo "unknown option: $1" >&2; usage; exit 64 ;;
    *)
      if [[ -n "$step" ]]; then echo "only one step per invocation" >&2; exit 64; fi
      step="$1"; shift ;;
  esac
done

[[ -n "$step" ]] || { usage; exit 64; }

# Full method name when it contains a dot; otherwise a Pipeline step.
# RunSteps/VerifyBundle live on PipelineSteps (the non-exiting step table).
case "$step" in
  *.*) method="$step"; short_step="${step##*.}" ;;
  RunSteps|VerifyBundle)
       method="Tarsiege.EditorBuild.PipelineSteps.$step"; short_step="$step" ;;
  *)   method="Tarsiege.EditorBuild.Pipeline.$step"; short_step="$step" ;;
esac

# Steps that render: -nographics would break them. forge.sh passes --gpu from
# forge-graph.tsv; this fallback list keeps direct invocations honest.
case "$short_step" in
  BakeApv|RecordCliffFlythrough|Screenshot|VerifyBundle)
    if ((use_gpu == 0)); then
      echo "note: $short_step needs a GPU; enabling --gpu automatically" >&2
      use_gpu=1
    fi ;;
esac

# --- preflight: editor binary -------------------------------------------------
if [[ -z "$unity_editor" ]]; then
  editor_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' "$project_root/ProjectSettings/ProjectVersion.txt")"
  unity_editor="/Applications/Unity/Hub/Editor/$editor_version/Unity.app/Contents/MacOS/Unity"
fi
if [[ ! -x "$unity_editor" ]]; then
  echo "{\"verdict\":\"tool-error\",\"message\":\"Unity editor not found: $unity_editor (pass --unity or set UNITY_EDITOR)\"}"
  exit 2
fi

# --- dry-run reports the would-be invocation even when an editor is open -------
if ((dry_run == 1)); then
  ts="$(date +%Y%m%d-%H%M%S)"
  gfx_flag="-nographics"; ((use_gpu == 1)) && gfx_flag=""
  python3 - "$unity_editor" "$method" "$project_root/Artifacts/logs/${short_step}-${ts}.log" "$gfx_flag" "$timeout_secs" "$extra_args" <<'PY'
import json, sys
print(json.dumps({"verdict": "dry-run", "unity": sys.argv[1], "method": sys.argv[2],
                  "log": sys.argv[3], "graphics": "off" if sys.argv[4] else "on",
                  "timeout_s": int(sys.argv[5]), "extra_args": sys.argv[6]}))
PY
  exit 0
fi

# --- preflight: project already open? ------------------------------------------
# Two checks: EditorInstance.json's recorded pid (fast, but the file can be
# stale-dead OR not yet written by a freshly launched editor), and a live
# process scan (caught a real race: an editor relaunched between probe and
# boot; Unity's own lock then killed the batch 5s in).
instance_json="$project_root/Library/EditorInstance.json"
open_pid=""
if [[ -f "$instance_json" ]]; then
  open_pid="$(awk -F': ' '/"process_id"/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$instance_json")"
  if [[ -n "$open_pid" ]] && ! kill -0 "$open_pid" 2>/dev/null; then
    open_pid=""
  fi
fi
if [[ -z "$open_pid" ]]; then
  open_pid="$(pgrep -f "MacOS/Unity -projectPath $project_root\$" 2>/dev/null | head -1)"
fi
if [[ -n "$open_pid" ]]; then
  echo "{\"verdict\":\"tool-error\",\"message\":\"a Unity editor already has this project open (pid $open_pid); use the in-editor MCP tool tarsiege_forge_run, or close that editor\"}"
  exit 2
fi

# --- lease (single-writer, FABLE rule 5) ---------------------------------------
lease_sh="$script_dir/session/lease.sh"
acquired_lease=0
lease_owner="${TARSIEGE_LEASE_OWNER:-${USER}-batch}"
if ((skip_lease == 0)) && [[ -x "$lease_sh" ]]; then
  if "$lease_sh" ensure --owner "$lease_owner" --ttl "$((timeout_secs + 300))" >/dev/null; then
    acquired_lease=1
  else
    holder="$("$lease_sh" status 2>/dev/null || true)"
    echo "{\"verdict\":\"tool-error\",\"message\":\"editor lease held by another owner; not launching Unity\",\"lease\":$( [[ -n "$holder" ]] && printf '%s' "$holder" || printf 'null' )}"
    exit 2
  fi
elif ((skip_lease == 0)); then
  echo "note: lease tooling not present yet; proceeding (single-user mode)" >&2
fi

release_lease() {
  if ((acquired_lease == 1)) && [[ -x "$lease_sh" ]]; then
    "$lease_sh" release --owner "$lease_owner" >/dev/null 2>&1 || true
  fi
}
trap release_lease EXIT

# --- invocation -----------------------------------------------------------------
ts="$(date +%Y%m%d-%H%M%S)"
log_dir="$project_root/Artifacts/logs"
mkdir -p "$log_dir"
log="$log_dir/${short_step}-${ts}.log"

gfx_flag="-nographics"
((use_gpu == 1)) && gfx_flag=""

start_epoch="$(date +%s)"
# Pre-logfile fatals (licence, second-instance lock) go to stderr only —
# capture it in a sidecar so failure triage sees them.
# shellcheck disable=SC2086  # gfx_flag/extra_args intentionally word-split
"$unity_editor" -batchmode $gfx_flag \
  -projectPath "$project_root" \
  -executeMethod "$method" \
  -logFile "$log" $extra_args 2>"$log.stderr" &
unity_pid=$!

verdict=""
elapsed=0
while kill -0 "$unity_pid" 2>/dev/null; do
  sleep 5
  elapsed=$(( $(date +%s) - start_epoch ))
  if ((elapsed >= timeout_secs)); then
    kill -TERM "$unity_pid" 2>/dev/null || true
    sleep 10
    kill -KILL "$unity_pid" 2>/dev/null || true
    verdict="timeout"
    break
  fi
done

exit_code=0
if [[ "$verdict" == "timeout" ]]; then
  wait "$unity_pid" 2>/dev/null || true
  exit_code=124
else
  wait "$unity_pid"
  exit_code=$?
  verdict="pass"
  ((exit_code != 0)) && verdict="fail"
fi
duration=$(( $(date +%s) - start_epoch ))

first_error="null"
if [[ "$verdict" != "pass" ]]; then
  first_error="$(python3 "$script_dir/logs/first_error.py" "$log" 2>/dev/null)" || true
  # A clean main log on a failed run usually means the fatal never reached the
  # logfile — scan the stderr sidecar too.
  if [[ -s "$log.stderr" ]] && printf '%s' "$first_error" | grep -q '"verdict": *"clean"'; then
    stderr_error="$(python3 "$script_dir/logs/first_error.py" "$log.stderr" 2>/dev/null)" || true
    if [[ -n "$stderr_error" ]] && ! printf '%s' "$stderr_error" | grep -q '"verdict": *"clean"'; then
      first_error="$stderr_error"
    fi
  fi
  [[ -n "$first_error" ]] || first_error="null"
fi

envelope="$(python3 - "$verdict" "$short_step" "$method" "$exit_code" "$duration" "$log" "$first_error" <<'PY'
import json, sys
verdict, step, method, exit_code, duration, log, first_error = sys.argv[1:8]
try:
    fe = json.loads(first_error)
except Exception:
    fe = None
print(json.dumps({"verdict": verdict, "step": step, "method": method,
                  "exit_code": int(exit_code), "duration_s": int(duration),
                  "log": log, "first_error": fe}))
PY
)"
echo "$envelope"
printf '%s\n' "$envelope" > "$log_dir/last-batch.json"

[[ "$verdict" == "pass" ]] && exit 0 || exit 1
