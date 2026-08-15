#!/usr/bin/env bash
# Run a Unity test platform to NUnit XML, record it, and emit a red-set verdict.
#
# Why this exists
# ---------------
# The MCP path (run_tests -> get_test_job) CANNOT produce a red-set verdict on this project.
# Three independent limits stack up, and the failure mode is a false green:
#
#   1. MCPForUnity's TestJobManager caps failures at 25 (FailureCap), and the cap is applied
#      IN MEMORY - polling harder does not reveal the 26th.
#   2. job.Result (the full per-test detail) is null for any run that failed, so the one field
#      that would carry the whole set is exactly the field you lose when you need it.
#   3. test_names and group_names are accepted and then SILENTLY IGNORED - passing either still
#      runs the whole suite - so the set cannot be partitioned under the cap either. Only
#      category_names is honoured.
#
# EditMode carries ~43 known-red tests, well past 25. So `reddiff` had no complete input, and
# "the failures I can see are all pre-existing" is a guess wearing a verdict's clothes.
#
# Tools/testledger/ledger.py has always had a --nunit path (and a fixture for it); nothing in the
# repo produced the XML. Unity's own -runTests writes exactly that format. This wires the two
# together, so the gate is real rather than suggestive.
#
# Usage
# -----
#   Tools/run-tests.sh [EditMode|PlayMode] [--timeout SECONDS] [--no-lease] [--keep-xml]
#   Tools/run-tests.sh --self-test
#
# Exit codes: 0 pass (reddiff SAME or IMPROVED), 1 fail (REGRESSED), 2 could-not-run, 64 usage.
# 2 is a failure, never a skip.
set -uo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project_root="$(cd "$script_dir/.." && pwd)"

mode="EditMode"
timeout_secs=1800
skip_lease=0
keep_xml=0

while (($#)); do
  case "$1" in
    EditMode|PlayMode) mode="$1"; shift ;;
    --timeout) timeout_secs="${2:-}"; shift 2 ;;
    --no-lease) skip_lease=1; shift ;;
    --keep-xml) keep_xml=1; shift ;;
    --self-test) self_test=1; shift ;;
    *) echo "{\"verdict\":\"tool-error\",\"message\":\"unknown argument '$1'\"}"; exit 64 ;;
  esac
done

emit() { printf '%s\n' "$1"; }

# --- self-test: prove the parse+verdict path before trusting a green ------------
# Uses the ledger's own NUnit fixture, so this exercises the real reader rather than a mock.
#
# ledger.py derives its output directory from its own __file__ and offers no override, so a naive
# self-test WRITES A FIXTURE RECORD OVER latest-<mode>.json - which is what reddiff reads. That
# turns a 4-test toy into the baseline the next real verdict is measured against: a self-test that
# manufactures a false green is worse than no self-test. So snapshot and restore, and verify the
# restore rather than trusting it.
if [[ "${self_test:-0}" == "1" ]]; then
  fixture="$script_dir/testledger/fixtures/nunit-sample.xml"
  if [[ ! -f "$fixture" ]]; then
    emit "{\"verdict\":\"tool-error\",\"message\":\"missing fixture $fixture\"}"; exit 2
  fi
  ledger_dir="$project_root/Artifacts/test-ledger"
  latest="$ledger_dir/latest-EditMode.json"
  backup=""
  if [[ -f "$latest" ]]; then
    backup="$(mktemp -t tarsiege-ledger)" || { emit '{"verdict":"tool-error","message":"mktemp failed"}'; exit 2; }
    cp "$latest" "$backup"
  fi
  before="$(ls "$ledger_dir" 2>/dev/null | wc -l | tr -d ' ')"

  out="$(python3 "$script_dir/testledger/ledger.py" --nunit "$fixture" --mode EditMode 2>&1)"
  written="$(printf '%s' "$out" | python3 -c 'import json,sys
try: print(json.load(sys.stdin).get("path",""))
except Exception: print("")' 2>/dev/null)"
  [[ -n "$written" && -f "$written" ]] && rm -f "$written"
  if [[ -n "$backup" ]]; then cp "$backup" "$latest"; rm -f "$backup"; else rm -f "$latest"; fi

  after="$(ls "$ledger_dir" 2>/dev/null | wc -l | tr -d ' ')"
  if [[ "$before" != "$after" ]]; then
    emit "{\"verdict\":\"tool-error\",\"message\":\"self-test leaked ledger records ($before -> $after); restore by hand before trusting any verdict\"}"
    exit 2
  fi
  if printf '%s' "$out" | grep -q '"detail_complete": true'; then
    emit "{\"verdict\":\"pass\",\"message\":\"ledger parsed the NUnit fixture with COMPLETE per-test detail (the thing the MCP path cannot supply); ledger dir restored\",\"detail\":$out}"
    exit 0
  fi
  emit "{\"verdict\":\"fail\",\"message\":\"ledger did not report complete detail from the NUnit fixture\",\"detail\":$(printf '%s' "$out" | head -c 400 | python3 -c 'import json,sys; print(json.dumps(sys.stdin.read()))')}"
  exit 1
fi

project_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' "$project_root/ProjectSettings/ProjectVersion.txt")"
if [[ -z "$project_version" ]]; then
  emit '{"verdict":"tool-error","message":"ProjectVersion.txt has no m_EditorVersion"}'
  exit 2
fi
unity_editor="/Applications/Unity/Hub/Editor/$project_version/Unity.app/Contents/MacOS/Unity"
if [[ ! -x "$unity_editor" ]]; then
  emit "{\"verdict\":\"tool-error\",\"message\":\"Unity $project_version not found at $unity_editor\"}"
  exit 2
fi

# --- an open editor holds the project lock; batch would die 5s in ---------------
instance_json="$project_root/Library/EditorInstance.json"
open_pid=""
if [[ -f "$instance_json" ]]; then
  open_pid="$(awk -F': ' '/"process_id"/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$instance_json")"
  [[ -n "$open_pid" ]] && ! kill -0 "$open_pid" 2>/dev/null && open_pid=""
fi
if [[ -n "$open_pid" ]]; then
  emit "{\"verdict\":\"tool-error\",\"message\":\"a Unity editor has this project open (pid $open_pid); close it first - batch tests cannot share the project lock\"}"
  exit 2
fi

# --- lease (single-writer) ------------------------------------------------------
lease_sh="$script_dir/session/lease.sh"
acquired_lease=0
lease_owner="${TARSIEGE_LEASE_OWNER:-${USER}-tests}"
if ((skip_lease == 0)) && [[ -x "$lease_sh" ]]; then
  if "$lease_sh" ensure --owner "$lease_owner" --ttl "$((timeout_secs + 300))" >/dev/null; then
    acquired_lease=1
  else
    holder="$("$lease_sh" status 2>/dev/null || true)"
    emit "{\"verdict\":\"tool-error\",\"message\":\"editor lease held by another owner\",\"lease\":${holder:-null}}"
    exit 2
  fi
fi
release_lease() {
  if ((acquired_lease == 1)) && [[ -x "$lease_sh" ]]; then
    "$lease_sh" release --owner "$lease_owner" >/dev/null 2>&1 || true
  fi
}
trap release_lease EXIT

ts="$(date +%Y%m%d-%H%M%S)"
log_dir="$project_root/Artifacts/logs"
res_dir="$project_root/Artifacts/testresults"
mkdir -p "$log_dir" "$res_dir"
log="$log_dir/tests-${mode}-${ts}.log"
xml="$res_dir/${mode}-${ts}.xml"

# -runTests exits by itself; it needs no -quit. PlayMode needs a GPU, EditMode does not.
gfx_flag="-nographics"
[[ "$mode" == "PlayMode" ]] && gfx_flag=""

start_epoch="$(date +%s)"
# shellcheck disable=SC2086
"$unity_editor" -batchmode $gfx_flag \
  -projectPath "$project_root" \
  -runTests -testPlatform "$mode" -testResults "$xml" \
  -logFile "$log" 2>"$log.stderr" &
unity_pid=$!

timed_out=0
while kill -0 "$unity_pid" 2>/dev/null; do
  sleep 5
  if (( $(date +%s) - start_epoch >= timeout_secs )); then
    kill -TERM "$unity_pid" 2>/dev/null || true
    sleep 10
    kill -KILL "$unity_pid" 2>/dev/null || true
    timed_out=1
    break
  fi
done
wait "$unity_pid" 2>/dev/null
unity_exit=$?
duration=$(( $(date +%s) - start_epoch ))

if ((timed_out == 1)); then
  emit "{\"verdict\":\"tool-error\",\"message\":\"timed out after ${timeout_secs}s\",\"log\":\"$log\"}"
  exit 2
fi

# Unity's -runTests exit codes: 0 all passed, 2 some tests failed, 3 run could not start.
# 2 is NOT a tool error here - a failing test is exactly what reddiff exists to adjudicate.
if [[ ! -s "$xml" ]]; then
  first_err="$(python3 "$script_dir/logs/first_error.py" "$log" 2>/dev/null | head -c 300 || true)"
  emit "{\"verdict\":\"tool-error\",\"message\":\"no test results written (unity exit $unity_exit)\",\"log\":\"$log\",\"first_error\":$(printf '%s' "${first_err:-}" | python3 -c 'import json,sys; print(json.dumps(sys.stdin.read()))')}"
  exit 2
fi

rec="$(python3 "$script_dir/testledger/ledger.py" --nunit "$xml" --mode "$mode" 2>&1)"
if ! printf '%s' "$rec" | grep -q '"verdict": "recorded"'; then
  emit "{\"verdict\":\"tool-error\",\"message\":\"ledger did not record the run\",\"detail\":$(printf '%s' "$rec" | head -c 400 | python3 -c 'import json,sys; print(json.dumps(sys.stdin.read()))'),\"xml\":\"$xml\"}"
  exit 2
fi

diffout="$(python3 "$script_dir/testledger/reddiff.py" --mode "$mode" 2>&1)"
rc=$?
((keep_xml == 0)) && : # XML is kept regardless; the flag exists for symmetry with future pruning

python3 - "$mode" "$xml" "$log" "$duration" "$unity_exit" "$rec" "$diffout" <<'PY'
import json, sys
mode, xml, log, duration, uexit, rec, diffout = sys.argv[1:8]
def loads(s):
    try: return json.loads(s)
    except Exception: return {"raw": s[:400]}
record, diff = loads(rec), loads(diffout)
print(json.dumps({
    "verdict": diff.get("verdict", "unknown"),
    "mode": mode,
    "summary": record.get("summary"),
    "detail_complete": record.get("detail_complete"),
    "reddiff": diff,
    "unity_exit": int(uexit),
    "duration_s": int(duration),
    "results_xml": xml,
    "log": log,
}, indent=1))
PY

case "$(printf '%s' "$diffout" | python3 -c 'import json,sys;
try: print(json.load(sys.stdin).get("verdict",""))
except Exception: print("")')" in
  SAME|IMPROVED) exit 0 ;;
  REGRESSED)     exit 1 ;;
  *)             exit 2 ;;
esac
