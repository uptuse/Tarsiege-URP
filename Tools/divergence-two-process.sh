#!/usr/bin/env bash
#
# divergence-two-process.sh — §C10 contract 2, the separate-process shadow simulation.
# C6 Part B, ridden with D-3 as MH.
#
# Runs the golden course in TWO SEPARATE PROCESSES from ONE build artifact, with no network
# between them, and hands both records to Tools/analyze-divergence.py. The output is a
# number: first differing tick, first differing COMPONENT, `attached` disagreement rate per
# ski-minute, and the position/velocity delta envelopes.
#
# THERE IS NO PASS THRESHOLD. §C10 is explicit that bit-identical cross-process replay is not
# a contract this design offers or needs; two processes may well agree and nothing may depend
# on it. This script fails only when the harness itself is void — a missing build, a process
# that died, a dirty log, or two runs that did not start from the same tick-0 aggregate.
#
# WHAT IT REUSES. The launch, teardown and log-gating conventions come from
# Tools/smoke-two-process.sh (built player, `find`-resolved binary, bounded waits, stop_pid)
# and Tools/b1-latency-matrix.sh (manifest with commit + dirty + executable sha256, the
# dirty-application-log gate, the refuse-a-non-empty-output-directory rule, and reading the
# protocol version out of the source rather than pinning a literal). There is no shared shell
# library in this repo and inventing one mid-task would touch three passing gates, so the
# helpers are duplicated inline exactly as those two scripts duplicate them from each other.
#
# usage: divergence-two-process.sh [--app PATH] [--out PATH] [--ticks N] [--keep-going]
#
# Exit codes: 0 measured · 1 void or a failed run · 2 could not determine the protocol
#             version · 64 bad usage · 66 missing player · 69 missing tool · 73 output
#             directory is not empty.

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--app PATH] [--out PATH] [--ticks N]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
app_path="$project_root/Builds/mac/Let Gravity Wait.app"
out_dir="$project_root/Artifacts/divergence"
ticks="3600"
process_timeout=600

while (($# > 0)); do
  case "$1" in
    --app)
      (($# >= 2)) || { usage; exit 64; }
      app_path="$2"; shift 2 ;;
    --out)
      (($# >= 2)) || { usage; exit 64; }
      out_dir="$2"; shift 2 ;;
    --ticks)
      (($# >= 2)) || { usage; exit 64; }
      ticks="$2"; shift 2 ;;
    --timeout)
      (($# >= 2)) || { usage; exit 64; }
      process_timeout="$2"; shift 2 ;;
    -h|--help)
      usage; exit 0 ;;
    *)
      echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

[[ "$ticks" =~ ^[0-9]+$ ]] && ((ticks > 0)) || { echo "invalid --ticks: $ticks" >&2; exit 64; }
[[ "$process_timeout" =~ ^[0-9]+$ ]] && ((process_timeout > 0)) || {
  echo "invalid --timeout: $process_timeout" >&2; exit 64; }

if [[ "$app_path" != /* ]]; then app_path="$project_root/$app_path"; fi
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

for tool in python3 shasum; do
  command -v "$tool" >/dev/null 2>&1 || {
    echo "$tool is required" >&2
    exit 69
  }
done

macos_dir="$app_path/Contents/MacOS"
[[ -d "$macos_dir" ]] || { echo "player app not found: $app_path" >&2; exit 66; }
player_bin="$(find "$macos_dir" -maxdepth 1 -type f -perm -111 -print -quit)"
[[ -n "$player_bin" ]] || { echo "player executable not found under: $macos_dir" >&2; exit 66; }

# THE OUTPUT DIRECTORY MUST BE ABSENT OR EMPTY. state0.bin is refused by the writer if it
# already exists, and a leftover trace from a previous run would silently be compared against
# a fresh one — two different experiments reported as one.
if [[ -e "$out_dir" ]]; then
  if [[ ! -d "$out_dir" ]] || [[ -n "$(ls -A "$out_dir" 2>/dev/null)" ]]; then
    echo "output directory is not empty: $out_dir" >&2
    echo "  a divergence run owns its output directory; move it aside rather than merging runs" >&2
    exit 73
  fi
fi
mkdir -p "$out_dir"

# The protocol version comes from the SOURCE OF TRUTH, never a literal. Pinning it here is
# how smoke-two-process.sh silently stopped checking anything at v2.
protocol_source="$project_root/Assets/Scripts/Simulation/SimulationPrimitives.cs"
expected_protocol="$(awk -F'=' '/public const ushort Version *=/ { gsub(/[^0-9]/, "", $2); print $2; exit }' \
  "$protocol_source" 2>/dev/null)"
[[ "$expected_protocol" =~ ^[0-9]+$ ]] || {
  echo "could not read SimulationProtocol.Version from $protocol_source" >&2
  exit 2
}

trace_a="$out_dir/process-a.ndjson"
trace_b="$out_dir/process-b.ndjson"
log_a="$out_dir/process-a.log"
log_b="$out_dir/process-b.log"
state0="$out_dir/state0.bin"
report="$out_dir/report.md"
analysis="$out_dir/analysis.json"
manifest="$out_dir/manifest.json"

running_pid=""

stop_pid() {
  local pid="$1"
  if [[ -z "$pid" ]] || ! kill -0 "$pid" 2>/dev/null; then return; fi
  kill "$pid" 2>/dev/null || true
  local deadline=$((SECONDS + 3))
  while kill -0 "$pid" 2>/dev/null && ((SECONDS < deadline)); do sleep 0.1; done
  if kill -0 "$pid" 2>/dev/null; then kill -9 "$pid" 2>/dev/null || true; fi
  wait "$pid" 2>/dev/null || true
}

cleanup() { stop_pid "$running_pid"; }
trap cleanup EXIT INT TERM

wait_with_timeout() {
  local pid="$1" timeout="$2"
  local deadline=$((SECONDS + timeout))
  while kill -0 "$pid" 2>/dev/null; do
    if ((SECONDS >= deadline)); then
      stop_pid "$pid"
      return 124
    fi
    sleep 0.2
  done
  wait "$pid"
}

run_process() {
  local label="$1" trace="$2" log="$3"
  "$player_bin" -batchmode -nographics \
    -divergenceOut="$trace" -divergenceState0="$state0" \
    -divergenceProcess="$label" -divergenceTicks="$ticks" \
    -logFile "$log" &
  running_pid=$!
  wait_with_timeout "$running_pid" "$process_timeout"
  local status=$?
  running_pid=""
  return $status
}

# THE TWO PROCESSES ARE ORDERED, NOT RACED. The leader captures its tick-0 aggregate before
# its first tick and publishes it after finishing; the follower waits for that file and
# restores it before its own first tick. Both therefore advance from a byte-identical
# aggregate — §4.2 calls this "the part that is usually wrong", because a run that trusts two
# spawns to agree measures the spawn allocator instead of the motor. Ordering them costs one
# run's wall time and makes a leader failure diagnosable instead of a mysterious timeout.
echo "divergence: process a (leader), $ticks ticks"
run_process "a" "$trace_a" "$log_a"
status_a=$?
if ((status_a != 0)); then
  echo "process a exited $status_a; inspect $log_a" >&2
  exit 1
fi
[[ -s "$state0" ]] || { echo "process a produced no state0 blob" >&2; exit 1; }

echo "divergence: process b (follower), restoring $(basename "$state0")"
run_process "b" "$trace_b" "$log_b"
status_b=$?
if ((status_b != 0)); then
  echo "process b exited $status_b; inspect $log_b" >&2
  exit 1
fi

# A DIRTY APPLICATION LOG CONTAMINATES THE MEASUREMENT (§C9: "no build counts as evidence"
# unless the console prerequisite passes). Same pattern and same patterns as
# b1-latency-matrix.sh.
dirty_hits="$(grep -E -n "NullReferenceException|InvalidOperationException|ArgumentException|Assertion failed" \
  "$log_a" "$log_b" 2>/dev/null | head -20)"
if [[ -n "$dirty_hits" ]]; then
  echo "dirty application log — the run is not evidence:" >&2
  echo "$dirty_hits" >&2
  exit 1
fi

for trace in "$trace_a" "$trace_b"; do
  [[ -s "$trace" ]] || { echo "missing trace: $trace" >&2; exit 1; }
done

# Both traces must agree with each other FIRST, then with the source. The order is
# load-bearing: two binaries that agree with each other but not with the tree are a stale
# build, and that is a different diagnosis from two binaries that disagree.
traced_a="$(awk -F'"protocol_version":' '/div_run_start/ { split($2, p, ","); gsub(/[^0-9]/, "", p[1]); print p[1]; exit }' "$trace_a")"
traced_b="$(awk -F'"protocol_version":' '/div_run_start/ { split($2, p, ","); gsub(/[^0-9]/, "", p[1]); print p[1]; exit }' "$trace_b")"
if [[ "$traced_a" != "$traced_b" ]]; then
  echo "the two processes report different protocol versions ($traced_a vs $traced_b)" >&2
  exit 1
fi
if [[ "$traced_a" != "$expected_protocol" ]]; then
  echo "the player was built at protocol $traced_a but the tree is at $expected_protocol" >&2
  echo "  rebuild before measuring; a stale binary measures a tree that no longer exists" >&2
  exit 1
fi

executable_sha="$(shasum -a 256 "$player_bin" | awk '{print $1}')"
commit="$(cd "$project_root" && git rev-parse --short HEAD 2>/dev/null || echo unknown)"
dirty="false"
if ! (cd "$project_root" && git diff --quiet 2>/dev/null && git diff --cached --quiet 2>/dev/null); then
  dirty="true"
fi

python3 "$script_dir/analyze-divergence.py" "$trace_a" "$trace_b" \
  --report "$report" --json "$analysis" >/dev/null
analysis_status=$?

python3 - "$manifest" "$commit" "$dirty" "$executable_sha" "$expected_protocol" "$ticks" \
  "$player_bin" "$analysis" <<'PY'
import json, os, platform, sys
manifest, commit, dirty, sha, protocol, ticks, player, analysis = sys.argv[1:9]
verdict = "unknown"
if os.path.isfile(analysis):
    with open(analysis) as handle:
        verdict = json.load(handle).get("verdict", "unknown")
with open(manifest, "w") as handle:
    json.dump({
        "schema": 1,
        "harness": "divergence-two-process",
        "commit": commit,
        "dirty": dirty == "true",
        "executable_sha256": sha,
        "executable": player,
        "protocol_version": int(protocol),
        "ticks": int(ticks),
        "processes": 2,
        "network_between_processes": False,
        "os": platform.platform(),
        "verdict": verdict,
    }, handle, indent=2, sort_keys=True)
    handle.write("\n")
PY

echo "report:   $report"
echo "analysis: $analysis"
echo "manifest: $manifest"
exit $analysis_status
