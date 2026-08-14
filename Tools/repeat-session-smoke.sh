#!/usr/bin/env bash
# Run the D-10 repeated-session PlayMode fixture twice, one fresh Unity process per run.
#
# Exit 0: both exact four-test runs passed in distinct Unity processes.
# Exit 1: Unity ran the fixture, but a test/evidence assertion failed.
# Exit 2: the proof could not run (tooling, editor lock, timeout, or malformed evidence).
# Exit 64: bad invocation. Exit 2 is a failure, never a skip or pass.

set -u
set -o pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"

usage() {
  cat >&2 <<'USAGE'
usage: Tools/repeat-session-smoke.sh [--out PATH] [--unity PATH] [--timeout SECONDS]
       Tools/repeat-session-smoke.sh --self-test

Runs Tarsiege.Tests.RepeatedSessionTests twice in separate Unity PlayMode processes.
The output directory must not exist; its parent directory must already exist.
USAGE
}

unity_editor="${UNITY_EDITOR:-}"
timeout_secs=1800
out_dir=""
self_test=0

while (($# > 0)); do
  case "$1" in
    --out)
      (($# >= 2)) || { usage; exit 64; }
      out_dir="$2"
      shift 2
      ;;
    --unity)
      (($# >= 2)) || { usage; exit 64; }
      unity_editor="$2"
      shift 2
      ;;
    --timeout)
      (($# >= 2)) || { usage; exit 64; }
      timeout_secs="$2"
      shift 2
      ;;
    --self-test)
      self_test=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "unknown argument: $1" >&2
      usage
      exit 64
      ;;
  esac
done

[[ "$timeout_secs" =~ ^[0-9]+$ ]] && ((timeout_secs > 0)) || {
  echo "invalid timeout: $timeout_secs" >&2
  exit 64
}

test_filter="Tarsiege.Tests.RepeatedSessionTests"
expected_tests=(
  "Tarsiege.Tests.RepeatedSessionTests.FiveSessionCycles_LeaveNoSessionShellResidue"
  "Tarsiege.Tests.RepeatedSessionTests.ShutdownDuringStarting_IsSafe"
  "Tarsiege.Tests.RepeatedSessionTests.ShutdownTwice_IsIdempotent"
  "Tarsiege.Tests.RepeatedSessionTests.TraceRecorder_DisposesExactlyOnceWithoutSubscriptionGrowth"
)

validate_xml() {
  local xml="$1"
  local output="$2"
  python3 - "$xml" "$output" "${expected_tests[@]}" <<'PY'
import json
import sys
import xml.etree.ElementTree as ET

xml_path, output_path, *expected = sys.argv[1:]
record = {
    "verdict": "could_not_run",
    "expected": len(expected),
    "found": 0,
    "passed": 0,
    "failed": 0,
    "skipped": 0,
    "missing": expected,
    "extra": [],
    "duplicate": [],
    "unity_test_pid": None,
}

try:
    root = ET.parse(xml_path).getroot()
except (OSError, ET.ParseError) as exc:
    record["error"] = "unreadable NUnit XML: %s" % exc
    with open(output_path, "w", encoding="utf-8") as handle:
        json.dump(record, handle, indent=2, sort_keys=True)
        handle.write("\n")
    sys.exit(2)

cases = root.findall(".//test-case")
names = [case.get("fullname", "") for case in cases]
counts = {name: names.count(name) for name in set(names)}
missing = sorted(set(expected) - set(names))
extra = sorted(set(names) - set(expected))
duplicate = sorted(name for name, count in counts.items() if count != 1)
passed = sum(case.get("result") == "Passed" for case in cases)
failed = sum(case.get("result") == "Failed" for case in cases)
skipped = sum(case.get("result") in ("Skipped", "Ignored", "Inconclusive") for case in cases)
pids = sorted({
    prop.get("value", "")
    for prop in root.findall(".//property[@name='_PID']")
    if prop.get("value", "")
})

record.update({
    "found": len(cases),
    "passed": passed,
    "failed": failed,
    "skipped": skipped,
    "missing": missing,
    "extra": extra,
    "duplicate": duplicate,
    "unity_test_pid": pids[0] if len(pids) == 1 else None,
    "reported_result": root.get("result"),
    "reported_total": root.get("total"),
    "reported_passed": root.get("passed"),
    "reported_failed": root.get("failed"),
    "reported_skipped": root.get("skipped"),
})

exact = (
    len(cases) == len(expected)
    and not missing
    and not extra
    and not duplicate
    and passed == len(expected)
    and failed == 0
    and skipped == 0
    and root.get("result") == "Passed"
    and root.get("total") == str(len(expected))
    and root.get("passed") == str(len(expected))
    and root.get("failed") == "0"
    and root.get("skipped") == "0"
    and len(pids) == 1
)
record["verdict"] = "pass" if exact else "fail"
if len(pids) != 1:
    record["pid_error"] = "expected one NUnit _PID value, found %d" % len(pids)

with open(output_path, "w", encoding="utf-8") as handle:
    json.dump(record, handle, indent=2, sort_keys=True)
    handle.write("\n")
sys.exit(0 if exact else 1)
PY
}

if ((self_test == 1)); then
  tmp_dir="$(mktemp -d "${TMPDIR:-/tmp}/tarsiege-repeat-session.XXXXXX")" || exit 2
  cleanup_self_test() { rm -rf "$tmp_dir"; }
  trap cleanup_self_test EXIT
  fixture="$tmp_dir/results.xml"
  result="$tmp_dir/validation.json"
  python3 - "$fixture" "${expected_tests[@]}" <<'PY'
import sys
from xml.sax.saxutils import quoteattr

path, *tests = sys.argv[1:]
with open(path, "w", encoding="utf-8") as handle:
    handle.write('<test-run result="Passed" total="4" passed="4" failed="0" skipped="0">')
    handle.write('<test-suite><properties><property name="_PID" value="12345" /></properties>')
    for name in tests:
        handle.write('<test-case fullname=%s result="Passed" />' % quoteattr(name))
    handle.write('</test-suite></test-run>\n')
PY
  validate_xml "$fixture" "$result" || {
    echo '{"verdict":"fail","message":"exact NUnit fixture was rejected"}'
    exit 1
  }
  python3 - "$fixture" <<'PY'
import sys
path = sys.argv[1]
text = open(path, encoding="utf-8").read()
text = text.replace(' total="4" passed="4"', ' total="3" passed="3"', 1)
start = text.rfind("<test-case ")
end = text.find("/>", start) + 2
open(path, "w", encoding="utf-8").write(text[:start] + text[end:])
PY
  if validate_xml "$fixture" "$result"; then
    echo '{"verdict":"fail","message":"incomplete NUnit fixture was accepted"}'
    exit 1
  else
    status=$?
    if ((status != 1)); then
      echo '{"verdict":"fail","message":"incomplete NUnit fixture did not produce a test-evidence failure"}'
      exit 1
    fi
  fi
  echo '{"verdict":"pass","checks":2,"message":"exact fixture accepted and missing-test fixture rejected"}'
  exit 0
fi

for required_tool in python3 git; do
  command -v "$required_tool" >/dev/null 2>&1 || {
    echo "{\"verdict\":\"could_not_run\",\"message\":\"missing tool: $required_tool\"}"
    exit 2
  }
done

editor_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' "$project_root/ProjectSettings/ProjectVersion.txt")"
[[ -n "$editor_version" ]] || {
  echo '{"verdict":"could_not_run","message":"could not resolve pinned Unity version"}'
  exit 2
}
if [[ -z "$unity_editor" ]]; then
  unity_editor="/Applications/Unity/Hub/Editor/$editor_version/Unity.app/Contents/MacOS/Unity"
fi
if [[ ! -x "$unity_editor" ]]; then
  python3 - "$unity_editor" "$editor_version" <<'PY'
import json, sys
print(json.dumps({"verdict": "could_not_run",
                  "message": "pinned Unity editor is unavailable",
                  "unity": sys.argv[1], "version": sys.argv[2]}))
PY
  exit 2
fi

find_open_editor() {
  local instance_json="$project_root/Library/EditorInstance.json"
  local open_pid=""
  if [[ -f "$instance_json" ]]; then
    open_pid="$(awk -F': ' '/"process_id"/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$instance_json")"
    if [[ -n "$open_pid" ]] && ! kill -0 "$open_pid" 2>/dev/null; then
      open_pid=""
    fi
  fi
  if [[ -z "$open_pid" ]]; then
    open_pid="$(pgrep -f "MacOS/Unity -projectPath $project_root\\$" 2>/dev/null | head -1)"
  fi
  printf '%s' "$open_pid"
}

open_pid="$(find_open_editor)"
if [[ -n "$open_pid" ]]; then
  echo "{\"verdict\":\"could_not_run\",\"message\":\"a Unity editor already has this project open\",\"pid\":$open_pid}"
  exit 2
fi

lease_sh="$script_dir/session/lease.sh"
[[ -x "$lease_sh" ]] || {
  echo '{"verdict":"could_not_run","message":"Unity session lease tool is unavailable"}'
  exit 2
}
lease_owner="${USER:-unknown}-d10-repeat-$$"
if ! "$lease_sh" ensure --owner "$lease_owner" --ttl "$((timeout_secs * 2 + 600))" >/dev/null; then
  holder="$("$lease_sh" status 2>/dev/null || true)"
  echo "{\"verdict\":\"could_not_run\",\"message\":\"Unity editor lease is unavailable\",\"lease\":${holder:-null}}"
  exit 2
fi
lease_held=1
unity_pid=""

cleanup() {
  if [[ -n "$unity_pid" ]] && kill -0 "$unity_pid" 2>/dev/null; then
    kill -TERM "$unity_pid" 2>/dev/null || true
    sleep 2
    kill -KILL "$unity_pid" 2>/dev/null || true
  fi
  if ((lease_held == 1)); then
    "$lease_sh" release --owner "$lease_owner" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM

if [[ -z "$out_dir" ]]; then
  out_dir="$project_root/Artifacts/d10-repeated-session-$(date -u +%Y%m%d-%H%M%S)-$$"
elif [[ "$out_dir" != /* ]]; then
  out_dir="$project_root/$out_dir"
fi
if [[ "$out_dir" == "/" || "$out_dir" == "$project_root" ]]; then
  echo '{"verdict":"could_not_run","message":"unsafe output directory"}'
  exit 2
fi
if [[ -e "$out_dir" || -L "$out_dir" ]]; then
  python3 - "$out_dir" <<'PY'
import json, sys
print(json.dumps({"verdict": "could_not_run",
                  "message": "create-only output path already exists", "out": sys.argv[1]}))
PY
  exit 2
fi
out_parent="$(dirname "$out_dir")"
if [[ ! -d "$out_parent" ]]; then
  python3 - "$out_parent" <<'PY'
import json, sys
print(json.dumps({"verdict": "could_not_run",
                  "message": "output parent directory does not exist", "parent": sys.argv[1]}))
PY
  exit 2
fi
if ! mkdir "$out_dir"; then
  echo '{"verdict":"could_not_run","message":"could not create the new output directory"}'
  exit 2
fi

started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
tree="$(git -C "$project_root" rev-parse HEAD)" || exit 2
dirty=false
[[ -n "$(git -C "$project_root" status --porcelain --untracked-files=normal)" ]] && dirty=true
manifest="$out_dir/manifest.json"

python3 - "$manifest" "$started_at" "$tree" "$dirty" "$editor_version" "$unity_editor" \
  "$test_filter" "$project_root" <<'PY'
import json, sys
path, started, tree, dirty, version, editor, test_filter, project = sys.argv[1:]
data = {
    "schema": 1,
    "status": "running",
    "started_at": started,
    "ended_at": None,
    "tree": tree,
    "dirty": dirty == "true",
    "unity": version,
    "unity_editor": editor,
    "project": project,
    "test_platform": "PlayMode",
    "test_filter": test_filter,
    "requested_runs": 2,
    "completed_runs": 0,
    "runs": [],
}
with open(path, "x", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2, sort_keys=True)
    handle.write("\n")
PY
if (($? != 0)); then
  echo '{"verdict":"could_not_run","message":"could not create the run manifest"}'
  exit 2
fi

tool_error=0
for ordinal in 1 2; do
  run_name="run-$(printf '%03d' "$ordinal")"
  run_dir="$out_dir/$run_name"
  mkdir "$run_dir" || { tool_error=1; break; }
  xml="$run_dir/results.xml"
  log="$run_dir/unity.log"
  stderr_log="$run_dir/unity.stderr.log"
  validation="$run_dir/validation.json"

  open_pid="$(find_open_editor)"
  if [[ -n "$open_pid" ]]; then
    python3 - "$validation" "$open_pid" <<'PY'
import json, sys
with open(sys.argv[1], "x", encoding="utf-8") as handle:
    json.dump({"verdict": "could_not_run",
               "error": "a Unity editor appeared before this run",
               "pid": int(sys.argv[2])}, handle, indent=2, sort_keys=True)
    handle.write("\n")
PY
    tool_error=1
    break
  fi

  run_started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  start_epoch="$(date +%s)"
  "$unity_editor" -batchmode \
    -projectPath "$project_root" \
    -runTests -testPlatform PlayMode -testFilter "$test_filter" \
    -testResults "$xml" -logFile "$log" 2>"$stderr_log" &
  unity_pid=$!
  launched_pid="$unity_pid"
  timed_out=0
  while kill -0 "$unity_pid" 2>/dev/null; do
    sleep 5
    if (( $(date +%s) - start_epoch >= timeout_secs )); then
      kill -TERM "$unity_pid" 2>/dev/null || true
      sleep 5
      kill -KILL "$unity_pid" 2>/dev/null || true
      timed_out=1
      break
    fi
  done
  wait "$unity_pid" 2>/dev/null
  unity_exit=$?
  unity_pid=""
  run_ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  duration=$(( $(date +%s) - start_epoch ))

  if ((timed_out == 1)); then
    python3 - "$validation" "$launched_pid" "$unity_exit" "$duration" <<'PY'
import json, sys
with open(sys.argv[1], "x", encoding="utf-8") as handle:
    json.dump({"verdict": "could_not_run", "error": "Unity timed out",
               "launched_pid": int(sys.argv[2]), "unity_exit": int(sys.argv[3]),
               "duration_seconds": int(sys.argv[4])}, handle, indent=2, sort_keys=True)
    handle.write("\n")
PY
    tool_error=1
  elif [[ ! -s "$xml" ]]; then
    python3 - "$validation" "$launched_pid" "$unity_exit" "$duration" <<'PY'
import json, sys
with open(sys.argv[1], "x", encoding="utf-8") as handle:
    json.dump({"verdict": "could_not_run", "error": "Unity wrote no NUnit XML",
               "launched_pid": int(sys.argv[2]), "unity_exit": int(sys.argv[3]),
               "duration_seconds": int(sys.argv[4])}, handle, indent=2, sort_keys=True)
    handle.write("\n")
PY
    tool_error=1
  else
    validate_xml "$xml" "$validation"
    validation_status=$?
    if ((validation_status == 2)); then tool_error=1; fi
    python3 - "$validation" "$launched_pid" "$unity_exit" "$duration" \
      "$run_started_at" "$run_ended_at" <<'PY'
import json, os, sys, tempfile
path, launched, unity_exit, duration, started, ended = sys.argv[1:]
with open(path, encoding="utf-8") as handle:
    data = json.load(handle)
data.update({"launched_pid": int(launched), "unity_exit": int(unity_exit),
             "duration_seconds": int(duration), "started_at": started, "ended_at": ended})
if int(unity_exit) != 0 and data.get("verdict") == "pass":
    data["verdict"] = "fail"
    data["exit_mismatch"] = "tests passed but Unity exited nonzero"
fd, tmp = tempfile.mkstemp(prefix="validation-", suffix=".json", dir=os.path.dirname(path))
with os.fdopen(fd, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2, sort_keys=True)
    handle.write("\n")
os.replace(tmp, path)
PY
  fi

  if [[ -f "$validation" ]]; then
    python3 - "$manifest" "$run_name" "$xml" "$log" "$stderr_log" "$validation" <<'PY'
import json, os, sys, tempfile
manifest, name, xml, log, stderr_log, validation = sys.argv[1:]
with open(manifest, encoding="utf-8") as handle:
    data = json.load(handle)
with open(validation, encoding="utf-8") as handle:
    result = json.load(handle)
data["runs"].append({"name": name, "results_xml": xml, "log": log,
                     "stderr_log": stderr_log, "validation": result})
data["completed_runs"] = len(data["runs"])
fd, tmp = tempfile.mkstemp(prefix="manifest-", suffix=".json", dir=os.path.dirname(manifest))
with os.fdopen(fd, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2, sort_keys=True)
    handle.write("\n")
os.replace(tmp, manifest)
PY
    if (($? != 0)); then tool_error=1; fi
  fi
  if ((tool_error == 1)); then break; fi
done

ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
final_status="failed"
final_exit=1
if ((tool_error == 1)); then
  final_status="could_not_run"
  final_exit=2
else
  final_status="$(python3 - "$manifest" <<'PY'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
runs = data.get("runs", [])
pids = [run.get("validation", {}).get("unity_test_pid") for run in runs]
passed = (len(runs) == 2 and all(run.get("validation", {}).get("verdict") == "pass" for run in runs)
          and None not in pids and len(set(pids)) == 2)
print("complete" if passed else "failed")
PY
)"
  aggregate_status=$?
  if ((aggregate_status != 0)); then
    final_status="could_not_run"
    final_exit=2
  elif [[ "$final_status" == "complete" ]]; then
    final_exit=0
  fi
fi

python3 - "$manifest" "$final_status" "$ended_at" <<'PY'
import json, os, sys, tempfile
path, status, ended = sys.argv[1:]
with open(path, encoding="utf-8") as handle:
    data = json.load(handle)
data["status"] = status
data["ended_at"] = ended
pids = [run.get("validation", {}).get("unity_test_pid") for run in data.get("runs", [])]
data["validation"] = {
    "verdict": "pass" if status == "complete" else status,
    "expected_runs": 2,
    "completed_runs": len(data.get("runs", [])),
    "expected_tests_per_run": 4,
    "fresh_processes": len(pids) == 2 and None not in pids and len(set(pids)) == 2,
    "unity_test_pids": pids,
}
fd, tmp = tempfile.mkstemp(prefix="manifest-", suffix=".json", dir=os.path.dirname(path))
with os.fdopen(fd, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2, sort_keys=True)
    handle.write("\n")
os.replace(tmp, path)
PY
if (($? != 0)); then
  echo '{"verdict":"could_not_run","message":"could not finalize the run manifest"}'
  exit 2
fi

python3 - "$manifest" <<'PY'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
print(json.dumps({"verdict": data["validation"]["verdict"],
                  "runs": data["completed_runs"],
                  "fresh_processes": data["validation"]["fresh_processes"],
                  "manifest": sys.argv[1]}))
PY
exit "$final_exit"
