#!/usr/bin/env bash
#
# D-3 owner-prediction latency matrix.
#
# The discipline is copied from Tools/b1-latency-matrix.sh deliberately and in shape:
# manifest-first, output directory absent-or-empty, the preregistration hashed into every
# manifest before run 1, protocol version READ FROM SOURCE rather than written down, and
# the dirty-application-log gate UNLOOSENED (R27bis: "it is NOT to be loosened; the fix
# makes the log clean, the gate stays"). The copies are inline rather than factored for
# the reason divergence-two-process.sh:16-22 already records.
#
# The preregistration is docs/MULTIPLAYER_D3_PREREGISTRATION.md and it is FROZEN. Its §10
# declares the only two deviations from B1's harness, and both are implemented below and
# marked DEVIATION 1 / DEVIATION 2 at their sites.
#
# Exit codes: 0 pass · 1 measured failure · 2 cannot determine protocol version ·
#             64 bad usage · 66 missing input · 69 missing tool · 73 output dir not empty
# 2 is a failure, never a skip.

set -e
set -u
set -o pipefail

usage() {
  echo "usage: $0 [--app PATH] [--out PATH] [--repetitions N] [--protocol-version N] [--calibration-only|--debug]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
app_path="$project_root/Builds/Mac/Let Gravity Wait.app"
out_dir="$project_root/Artifacts/d-3-prediction-matrix"
repetitions=3
debug=false
calibration_only=false
protocol_version="${TARSIEGE_PROTOCOL_VERSION:-}"

while (($# > 0)); do
  case "$1" in
    --app) (($# >= 2)) || { usage; exit 64; }; app_path="$2"; shift 2 ;;
    --out) (($# >= 2)) || { usage; exit 64; }; out_dir="$2"; shift 2 ;;
    --repetitions) (($# >= 2)) || { usage; exit 64; }; repetitions="$2"; shift 2 ;;
    --calibration-only) calibration_only=true; shift ;;
    --protocol-version) (($# >= 2)) || { usage; exit 64; }; protocol_version="$2"; shift 2 ;;
    --debug) debug=true; repetitions=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

[[ "$repetitions" =~ ^[0-9]+$ ]] && ((repetitions > 0)) || {
  echo "invalid repetitions: $repetitions" >&2; exit 64;
}
if [[ "$debug" == true && "$calibration_only" == true ]]; then
  echo "--debug and --calibration-only are mutually exclusive" >&2
  exit 64
fi
if [[ "$app_path" != /* ]]; then app_path="$project_root/$app_path"; fi
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

# THE VERSION THE BINARIES WERE BUILT AT, read from the source const rather than written
# down, so the check cannot drift from the tree the way b1's `==1` literal did.
# awk rather than `sed … | head -1`: under `set -o pipefail` + `set -e`, head exiting
# after the first line SIGPIPEs sed and the whole script dies with 141, nondeterministically
# (it depends on whether sed drains the file before head closes the pipe). awk exits on its
# own and reads no pipe. NOTE FOR THE OWNER OF b1-latency-matrix.sh:43-50 -- it carries the
# identical `sed … | head -1` construct and the identical exposure. Reported, NOT fixed here:
# b1's harness is another lane's file and this matrix compares against its archived output.
if [[ -z "$protocol_version" ]]; then
  protocol_version="$(awk '
    /public[[:space:]]*const[[:space:]]*ushort[[:space:]]*Version[[:space:]]*=/ {
      if (match($0, /=[[:space:]]*[0-9]+/)) {
        value = substr($0, RSTART, RLENGTH)
        gsub(/[^0-9]/, "", value)
        print value
        exit
      }
    }' "$project_root/Assets/Scripts/Simulation/SimulationPrimitives.cs")"
fi
[[ "$protocol_version" =~ ^[0-9]+$ ]] || {
  echo "cannot determine the build protocol version (SimulationProtocol.Version); pass --protocol-version" >&2
  exit 2
}

player_dir="$app_path/Contents/MacOS"
[[ -d "$player_dir" ]] || { echo "player missing: $app_path" >&2; exit 66; }
player_bin="$(find "$player_dir" -maxdepth 1 -type f -perm -111 -print -quit)"
[[ -n "$player_bin" ]] || { echo "player executable missing under: $player_dir" >&2; exit 66; }
for command in jq shasum python3; do
  command -v "$command" >/dev/null 2>&1 || { echo "$command is required" >&2; exit 69; }
done

# ripgrep for the dirty-application-log gate. This Mac has no system rg, which is why
# the repo carries Tools/session/rg-shim.sh and why check-simulation-boundary.sh honors
# RG=<path>; the same convention is honored here. THE GATE IS NOT LOOSENED BY THIS --
# resolving the tool and weakening the check are different acts, and a missing tool
# still exits 69 rather than silently skipping the scan (exit 2/69 is a failure, never
# a skip).
rg_bin="${RG:-}"
if [[ -n "$rg_bin" && ! -x "$rg_bin" ]]; then
  rg_bin="$(command -v "$rg_bin" 2>/dev/null || true)"
fi
if [[ -z "$rg_bin" ]]; then
  rg_bin="$(command -v rg 2>/dev/null || true)"
fi
if [[ -z "$rg_bin" && -x "$project_root/Tools/session/rg-shim.sh" ]]; then
  rg_bin="$project_root/Tools/session/rg-shim.sh"
fi
[[ -n "$rg_bin" && -x "$rg_bin" ]] || {
  echo "ripgrep is required for the dirty-application-log gate (set RG=<path>)" >&2
  exit 69
}

if [[ -e "$out_dir" ]] && [[ -n "$(find "$out_dir" -mindepth 1 -maxdepth 1 -print -quit 2>/dev/null)" ]]; then
  echo "output directory must be absent or empty: $out_dir" >&2
  exit 73
fi

prereg="$project_root/docs/MULTIPLAYER_D3_PREREGISTRATION.md"
[[ -f "$prereg" ]] || { echo "D-3 preregistration missing: $prereg" >&2; exit 66; }
analyzer="$script_dir/analyze-d3-prediction.py"
[[ -f "$analyzer" ]] || { echo "analyzer missing: $analyzer" >&2; exit 66; }

mkdir -p "$out_dir/runs"

executable_sha="$(shasum -a 256 "$player_bin" | awk '{print $1}')"
prereg_sha="$(shasum -a 256 "$prereg" | awk '{print $1}')"
commit="$(git -C "$project_root" rev-parse --short=12 HEAD)"
dirty=false
git -C "$project_root" diff --quiet --ignore-submodules -- &&
  git -C "$project_root" diff --cached --quiet --ignore-submodules -- || dirty=true
dirty_count="$(git -C "$project_root" status --porcelain --ignore-submodules | wc -l | tr -d ' ')"
unity_version="$(awk '/^m_EditorVersion:/ {print $2; exit}' "$project_root/ProjectSettings/ProjectVersion.txt")"

# D-3b's zero-atom pledge is part of this run's provenance (FINGERPRINT_LEDGER row 6).
# A matrix whose surface moved measured a different program than the one the ledger names.
# NO `exit` IN THIS awk. An awk that exits on the first match closes the pipe while
# check-simulation-boundary.sh is still writing; under `set -o pipefail` + `set -e` the
# SIGPIPE takes the whole script down with 141, and it does so nondeterministically -- it
# depends on whether the producer happened to finish first. Found by a refusal-path probe,
# which is what refusal-path probes are for.
surface_fingerprint="$(RG="$rg_bin" \
  "$project_root/Tools/check-simulation-boundary.sh" --print-fingerprint 2>/dev/null |
  awk '$1=="surface_fingerprint" {print $2}')"
[[ -n "$surface_fingerprint" ]] || surface_fingerprint="unreadable"

started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
calibration_repetitions=3
if [[ "$debug" == true ]]; then calibration_repetitions=0; fi

jq -n \
  --arg status collecting --arg started_at "$started_at" --arg commit "$commit" \
  --argjson dirty "$dirty" --argjson dirty_count "$dirty_count" --arg unity "$unity_version" \
  --arg executable_sha256 "$executable_sha" --arg prereg_sha256 "$prereg_sha" \
  --arg prereg "docs/MULTIPLAYER_D3_PREREGISTRATION.md" \
  --arg surface_fingerprint "$surface_fingerprint" \
  --argjson protocol_version "$protocol_version" \
  --arg hardware "Apple Mac mini Mac16,10; Apple M4 10-core; 24 GB" \
  --arg os "macOS 26.5.2 (25F84)" --argjson repetitions "$repetitions" \
  --argjson debug "$debug" --argjson calibration_repetitions "$calibration_repetitions" \
  '{schema:1,status:$status,started_at:$started_at,commit:$commit,dirty:$dirty,
    dirty_count:$dirty_count,unity:$unity,executable_sha256:$executable_sha256,
    preregistration:$prereg,prereg_sha256:$prereg_sha256,
    surface_fingerprint:$surface_fingerprint,protocol_version:$protocol_version,
    hardware:$hardware,os:$os,repetitions:$repetitions,debug:$debug,
    calibration_repetitions:$calibration_repetitions,topology:"dedicated+2-standalone"}' \
  > "$out_dir/manifest.json"

server_pid=""
client1_pid=""
client2_pid=""

stop_pid() {
  local pid="$1"
  [[ -n "$pid" ]] && kill -0 "$pid" 2>/dev/null || return 0
  kill "$pid" 2>/dev/null || true
  local deadline=$((SECONDS + 4))
  while kill -0 "$pid" 2>/dev/null && ((SECONDS < deadline)); do sleep 0.1; done
  if kill -0 "$pid" 2>/dev/null; then kill -9 "$pid" 2>/dev/null || true; fi
  wait "$pid" 2>/dev/null || true
}

cleanup() {
  stop_pid "$client2_pid"
  stop_pid "$client1_pid"
  stop_pid "$server_pid"
}
trap cleanup EXIT INT TERM

wait_pid() {
  local pid="$1"
  local timeout="$2"
  local deadline=$((SECONDS + timeout))
  while kill -0 "$pid" 2>/dev/null; do
    if ((SECONDS >= deadline)); then stop_pid "$pid"; return 124; fi
    sleep 0.2
  done
  wait "$pid"
}

wait_event() {
  local trace="$1"
  local event="$2"
  local pid="$3"
  local timeout="$4"
  local deadline=$((SECONDS + timeout))
  while ((SECONDS < deadline)); do
    if [[ -s "$trace" ]] && LC_ALL=C grep -Fq "\"ev\":\"$event\"" "$trace"; then return 0; fi
    kill -0 "$pid" 2>/dev/null || return 1
    sleep 0.2
  done
  return 124
}

run_condition() {
  local condition="$1"
  local rtt="$2"
  local delay="$3"
  local jitter="$4"
  local loss="$5"
  local loss_interval="$6"
  local repetition="$7"
  local port="$8"
  local run_dir="$out_dir/runs/${condition}-$(printf '%02d' "$repetition")"
  mkdir -p "$run_dir"

  local server_trace="$run_dir/server.ndjson"
  local client1_trace="$run_dir/client-1.ndjson"
  local client2_trace="$run_dir/client-2.ndjson"
  local server_log="$run_dir/server.log"
  local client1_log="$run_dir/client-1.log"
  local client2_log="$run_dir/client-2.log"

  # The same course-combat scenario, tapes, spawn poses and collision isolation B1 runs.
  # A different scenario would make the predicted-vs-unpredicted comparison unavailable,
  # which is the whole reason this grid is B1's grid.
  "$player_bin" -batchmode -nographics -role=server -listen=0.0.0.0 -port="$port" \
    -b1Scenario=course-combat -tracePath="$server_trace" -autoQuitSeconds=105 \
    -logFile "$server_log" &
  server_pid=$!
  wait_event "$server_trace" server_started "$server_pid" 30 || {
    echo "$condition repetition $repetition: server readiness failed" >&2; return 1;
  }

  "$player_bin" -batchmode -nographics -role=client -address=127.0.0.1 -port="$port" \
    -b1Scenario=course-combat -b1ClientIndex=1 \
    -simDelayMs="$delay" -simJitterMs="$jitter" \
    -simLossPercent="$loss" -simLossInterval="$loss_interval" \
    -tracePath="$client1_trace" -autoQuitSeconds=75 -logFile "$client1_log" &
  client1_pid=$!
  wait_event "$client1_trace" client_connected "$client1_pid" 20 || {
    echo "$condition repetition $repetition: client 1 connection failed" >&2; return 1;
  }

  "$player_bin" -batchmode -nographics -role=client -address=127.0.0.1 -port="$port" \
    -b1Scenario=course-combat -b1ClientIndex=2 \
    -simDelayMs="$delay" -simJitterMs="$jitter" \
    -simLossPercent="$loss" -simLossInterval="$loss_interval" \
    -tracePath="$client2_trace" -autoQuitSeconds=75 -logFile "$client2_log" &
  client2_pid=$!
  wait_event "$client2_trace" client_connected "$client2_pid" 20 || {
    echo "$condition repetition $repetition: client 2 connection failed" >&2; return 1;
  }

  local client1_status=0 client2_status=0 server_status=0
  if wait_pid "$client1_pid" 100; then client1_status=0; else client1_status=$?; fi; client1_pid=""
  if wait_pid "$client2_pid" 100; then client2_status=0; else client2_status=$?; fi; client2_pid=""
  if wait_pid "$server_pid" 125; then server_status=0; else server_status=$?; fi; server_pid=""
  if ((server_status != 0 || client1_status != 0 || client2_status != 0)); then
    echo "$condition repetition $repetition: process exit server=$server_status c1=$client1_status c2=$client2_status" >&2
    return 1
  fi

  # THE PROTOCOL PIN, in b1's repaired two-assertion form and in b1's ORDER.
  #   (1) the three traces agree WITH EACH OTHER
  #   (2) every trace equals the version THE BINARIES WERE BUILT AT
  # (1) FIRST: an equals-the-build check placed ahead of it fires first and makes the
  # disagreement check unreachable, which is the dead `==1` pin's defect, not its fix.
  local seen_versions
  seen_versions="$(for trace in "$server_trace" "$client1_trace" "$client2_trace"; do
      jq -s -r 'map(select(.ev=="session_start"))[0].protocol_version // "absent"' "$trace"
    done | sort -u | tr '\n' ' ')"
  if [[ "$(echo "$seen_versions" | wc -w)" -ne 1 ]]; then
    echo "$condition repetition $repetition: protocol version disagreement across traces: $seen_versions" >&2; return 1
  fi
  for trace in "$server_trace" "$client1_trace" "$client2_trace"; do
    jq -s -e --argjson expected "$protocol_version" 'all(.[]; type=="object") and
      any(.[]; .ev=="session_start" and .trace_schema==1 and .protocol_version==$expected) and
      any(.[]; .ev=="session_end")' "$trace" >/dev/null || {
      echo "$condition repetition $repetition: invalid trace $trace (expected protocol_version $protocol_version, built from SimulationProtocol.Version)" >&2; return 1;
    }
  done

  # Two-client server evidence. IDENTICAL to b1's EXCEPT the phase-1/phase-2
  # command_accepted assertions -- see DEVIATION 2 below.
  jq -s -e '([.[]|select(.ev=="client_connected" and .cid!=0)]|length == 2) and
    any(.[];.ev=="b1_server_barrier_released" and .connected_clients==2) and
    ([.[]|select(.ev=="client_scenario_completed")]|length == 2)' "$server_trace" >/dev/null || {
    echo "$condition repetition $repetition: two-client server evidence missing" >&2; return 1;
  }
  for trace in "$client1_trace" "$client2_trace"; do
    jq -s -e 'any(.[];.ev=="b1_run_complete") and
      any(.[];.ev=="b1_task_start" and .task=="course") and
      any(.[];.ev=="b1_task_start" and .task=="combat")' "$trace" >/dev/null || {
      echo "$condition repetition $repetition: client scenario incomplete $trace" >&2; return 1;
    }
  done

  # THE DIRTY APPLICATION LOG GATE -- UNLOOSENED. R27bis, quoted in the preregistration:
  # "it is NOT to be loosened; the fix makes the log clean, the gate stays."
  if "$rg_bin" -n "NullReferenceException|InvalidOperationException|ArgumentException|Assertion failed" \
      "$server_log" "$client1_log" "$client2_log" >/dev/null; then
    echo "$condition repetition $repetition: dirty application log" >&2; return 1
  fi

  # DEVIATION 2 (preregistration §10). b1-latency-matrix.sh:227-234 FAILS a run with no
  # phase-1/phase-2 command_accepted. That gate protects B1's course and combat metrics,
  # which this matrix does not compute. For D-3 the same observation is THE PHENOMENON
  # UNDER MEASUREMENT (preregistration §9: impaired-150's shutout is a command-window
  # shutout, and OQ-4 ruled it product truth), so it is recorded as `shutout` and
  # ANALYZED. Every other B1 gate above is kept identically and unloosened.
  local integrity="collected"
  if ! jq -s -e 'any(.[];.ev=="command_accepted" and (.phase==1 or .phase==2))' \
      "$server_trace" >/dev/null; then
    integrity="shutout"
    echo "$condition repetition $repetition: COMMAND-WINDOW SHUTOUT (no phase-1/2 command accepted) - recorded and analyzed, per preregistration §9/§10" >&2
  fi

  local run_class="counted"
  [[ "$condition" == "calibration-0" ]] && run_class="calibration"
  [[ "$debug" == true ]] && run_class="debug"
  jq -n --arg condition "$condition" --arg run_class "$run_class" \
    --arg integrity "$integrity" \
    --argjson target_rtt_ms "$rtt" \
    --argjson delay_ms "$delay" --argjson jitter_ms "$jitter" \
    --argjson loss_percent "$loss" --argjson loss_interval "$loss_interval" \
    --argjson repetition "$repetition" --argjson port "$port" \
    '{schema:1,result:"collected",class:$run_class,integrity:$integrity,
      condition:$condition,target_rtt_ms:$target_rtt_ms,
      delay_ms:$delay_ms,jitter_ms:$jitter_ms,loss_percent:$loss_percent,
      loss_interval:$loss_interval,repetition:$repetition,port:$port}' > "$run_dir/run.json"
  echo "D-3 run collected: $condition repetition $repetition ($integrity)"
}

# B1's grid, unchanged (b1-latency-matrix.sh:261-274). Percentage and interval loss are
# mutually exclusive in Unity's simulator; interval stays 0 so the declared 2% is the
# loss actually applied.
conditions=(calibration-0 clean-20 impaired-20 clean-50 impaired-50 clean-100 impaired-100 clean-150 impaired-150)
rtts=(0 20 20 50 50 100 100 150 150)
delays=(0 10 10 25 25 50 50 75 75)
jitters=(0 0 2 0 5 0 10 0 15)
losses=(0 0 2 0 2 0 2 0 2)
intervals=(0 0 0 0 0 0 0 0 0)
if [[ "$debug" == true ]]; then
  conditions=(clean-20); rtts=(20); delays=(10); jitters=(0); losses=(0); intervals=(0)
elif [[ "$calibration_only" == true ]]; then
  conditions=(calibration-0); rtts=(0); delays=(0); jitters=(0); losses=(0); intervals=(0)
fi

finish_manifest() {
  local status="$1"
  local ended_at
  ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  jq --arg status "$status" --arg ended_at "$ended_at" \
    '.status=$status|.ended_at=$ended_at' "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
  mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
}

# DEVIATION 1 (preregistration §10). b1-latency-matrix.sh:282-290 exits 1 on the first
# failed repetition WITHOUT analyzing. This records the failure identically, then still
# analyzes what was collected, marks the matrix `partial`, and THEN exits 1. B1 was a
# pass/fail experiment where a failed condition had already decided the verdict; D-3
# declares no pass threshold, so eight conditions of data are not worth discarding to
# record one failure. The nonzero exit is unchanged.
analyze_and_exit_failed() {
  local failed_condition="$1"
  local failed_repetition="$2"
  local ended_at
  ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  jq --arg status failed --arg ended_at "$ended_at" --arg failed_condition "$failed_condition" \
    --argjson failed_repetition "$failed_repetition" --argjson partial true \
    '.status=$status|.ended_at=$ended_at|.failed_condition=$failed_condition|
     .failed_repetition=$failed_repetition|.partial=$partial' \
    "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
  mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
  if python3 "$analyzer" "$out_dir" >/dev/null 2>&1 || [[ -f "$out_dir/analysis.json" ]]; then
    jq --slurpfile result "$out_dir/analysis.json" '.analysis=$result[0]' \
      "$out_dir/manifest.json" > "$out_dir/manifest.tmp" 2>/dev/null &&
      mv "$out_dir/manifest.tmp" "$out_dir/manifest.json" || rm -f "$out_dir/manifest.tmp"
    echo "D-3 matrix PARTIAL: analyzed the collected runs; see $out_dir/analysis.json" >&2
  fi
  exit 1
}

run_number=0
for i in "${!conditions[@]}"; do
  for ((rep=1; rep<=repetitions; rep++)); do
    run_number=$((run_number + 1))
    port=$((8300 + run_number))
    run_condition "${conditions[$i]}" "${rtts[$i]}" "${delays[$i]}" \
      "${jitters[$i]}" "${losses[$i]}" "${intervals[$i]}" "$rep" "$port" ||
      analyze_and_exit_failed "${conditions[$i]}" "$rep"
  done
  # The calibration gate stands between the harness and the counted grid, exactly as
  # b1-latency-matrix.sh:292-302 does: it aborts BEFORE any counted condition launches.
  if [[ "$debug" == false && "${conditions[$i]}" == "calibration-0" ]]; then
    if ! python3 "$analyzer" --calibration-only "$out_dir"; then
      finish_manifest calibration_failed
      echo "D-3 calibration failed; counted conditions were not launched" >&2
      exit 1
    fi
  fi
done

if [[ "$calibration_only" == true ]]; then
  finish_manifest calibration_passed
  echo "D-3 calibration complete: $out_dir/calibration-analysis.json"
  exit 0
fi

analyzer_status=0
python3 "$analyzer" "$out_dir" >/dev/null || analyzer_status=$?
ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
verdict="$(jq -r '.verdict // "absent"' "$out_dir/analysis.json" 2>/dev/null || echo absent)"
final_status=failed
if [[ "$debug" == true ]]; then final_status=debug_completed
elif [[ "$verdict" == "measured" ]]; then final_status=passed
fi
jq --arg status "$final_status" --arg ended_at "$ended_at" --arg verdict "$verdict" \
  --slurpfile result "$out_dir/analysis.json" \
  '.status=$status|.ended_at=$ended_at|.verdict=$verdict|.analysis=$result[0]' \
  "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"

echo "D-3 prediction matrix complete (verdict: $verdict)"
echo "manifest: $out_dir/manifest.json"
echo "analysis: $out_dir/analysis.json"
[[ "$debug" == true || "$verdict" == "measured" ]]
