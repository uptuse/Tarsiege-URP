#!/usr/bin/env bash

set -e
set -u
set -o pipefail

usage() {
  echo "usage: $0 [--app PATH] [--out PATH] [--repetitions N] [--protocol-version N] [--calibration-only|--debug]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
app_path="$project_root/Builds/Mac/Let Gravity Wait.app"
out_dir="$project_root/Artifacts/multiplayer-b1"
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

# THE VERSION THE BINARIES WERE BUILT AT. Read from the source const rather than written
# down, so the check cannot drift from the tree the way the `==1` literal did. An explicit
# --protocol-version (or TARSIEGE_PROTOCOL_VERSION) overrides, for fixtures and for
# re-analysing an archived matrix whose binaries predate this tree.
if [[ -z "$protocol_version" ]]; then
  protocol_version="$(sed -n 's/.*public[[:space:]]*const[[:space:]]*ushort[[:space:]]*Version[[:space:]]*=[[:space:]]*\([0-9][0-9]*\)[[:space:]]*;.*/\1/p' \
    "$project_root/Assets/Scripts/Simulation/SimulationPrimitives.cs" | head -1)"
fi
[[ "$protocol_version" =~ ^[0-9]+$ ]] || {
  echo "cannot determine the build protocol version (SimulationProtocol.Version); pass --protocol-version" >&2
  exit 2
}

player_dir="$app_path/Contents/MacOS"
[[ -d "$player_dir" ]] || { echo "development player missing: $app_path" >&2; exit 66; }
player_bin="$(find "$player_dir" -maxdepth 1 -type f -perm -111 -print -quit)"
[[ -n "$player_bin" ]] || { echo "player executable missing under: $player_dir" >&2; exit 66; }
for command in jq shasum python3 rg; do
  command -v "$command" >/dev/null 2>&1 || { echo "$command is required" >&2; exit 69; }
done

if [[ -e "$out_dir" ]] && [[ -n "$(find "$out_dir" -mindepth 1 -maxdepth 1 -print -quit 2>/dev/null)" ]]; then
  echo "output directory must be absent or empty: $out_dir" >&2
  exit 73
fi
mkdir -p "$out_dir/runs"

prereg="$project_root/docs/MULTIPLAYER_B1_PREREGISTRATION.md"
[[ -f "$prereg" ]] || { echo "B1 preregistration missing: $prereg" >&2; exit 66; }
executable_sha="$(shasum -a 256 "$player_bin" | awk '{print $1}')"
prereg_sha="$(shasum -a 256 "$prereg" | awk '{print $1}')"
commit="$(git -C "$project_root" rev-parse --short=12 HEAD)"
dirty=false
git -C "$project_root" diff --quiet --ignore-submodules -- &&
  git -C "$project_root" diff --cached --quiet --ignore-submodules -- || dirty=true
unity_version="$(awk '/^m_EditorVersion:/ {print $2; exit}' "$project_root/ProjectSettings/ProjectVersion.txt")"
started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
calibration_repetitions=3
if [[ "$debug" == true ]]; then calibration_repetitions=0; fi

jq -n \
  --arg status collecting --arg started_at "$started_at" --arg commit "$commit" \
  --argjson dirty "$dirty" --arg unity "$unity_version" \
  --arg executable_sha256 "$executable_sha" --arg prereg_sha256 "$prereg_sha" \
  --arg hardware "Apple Mac mini Mac16,10; Apple M4 10-core; 24 GB" \
  --arg os "macOS 26.5.2 (25F84)" --argjson repetitions "$repetitions" \
  --argjson debug "$debug" --argjson calibration_repetitions "$calibration_repetitions" \
  '{schema:1,status:$status,started_at:$started_at,commit:$commit,dirty:$dirty,
    unity:$unity,executable_sha256:$executable_sha256,prereg_sha256:$prereg_sha256,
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

  # THE PROTOCOL PIN, REPAIRED (D-2.5, ruled). It read `.protocol_version==1` — a literal
  # frozen when the protocol WAS 1 — so it had rejected every trace since v2 while looking
  # like a working gate. That is a DEAD CHECK, not a gate, and the repair is not to
  # wildcard it: a check that never fails is the same defect as one that always does. Two
  # assertions replace it, and they fail differently on purpose.
  #
  #   (1) every trace equals the version THE BINARIES WERE BUILT AT
  #   (2) the three traces agree WITH EACH OTHER
  #
  # (2) is not implied by (1) in any useful way: it names a server/client disagreement,
  # which is a run measuring two protocols whose numbers describe neither.
  # (1) AGREEMENT FIRST — see the ordering note in analyze-b1.py: an equals-the-build
  #     check placed ahead of this one fires first and makes THIS one unreachable.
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
  jq -s -e '([.[]|select(.ev=="client_connected" and .cid!=0)]|length == 2) and
    any(.[];.ev=="b1_server_barrier_released" and .connected_clients==2) and
    ([.[]|select(.ev=="client_scenario_completed")]|length == 2) and
    any(.[];.ev=="command_accepted" and .cid==1 and .phase==1) and
    any(.[];.ev=="command_accepted" and .cid==2 and .phase==1) and
    any(.[];.ev=="command_accepted" and .phase==2)' "$server_trace" >/dev/null || {
    echo "$condition repetition $repetition: two-client server evidence missing" >&2; return 1;
  }
  for trace in "$client1_trace" "$client2_trace"; do
    jq -s -e 'any(.[];.ev=="b1_run_complete") and
      any(.[];.ev=="b1_task_start" and .task=="course") and
      any(.[];.ev=="b1_task_start" and .task=="combat")' "$trace" >/dev/null || {
      echo "$condition repetition $repetition: client scenario incomplete $trace" >&2; return 1;
    }
  done
  if rg -n "NullReferenceException|InvalidOperationException|ArgumentException|Assertion failed" \
      "$server_log" "$client1_log" "$client2_log" >/dev/null; then
    echo "$condition repetition $repetition: dirty application log" >&2; return 1
  fi

  local run_class="counted"
  [[ "$condition" == "calibration-0" ]] && run_class="calibration"
  [[ "$debug" == true ]] && run_class="debug"
  jq -n --arg condition "$condition" --arg run_class "$run_class" \
    --argjson target_rtt_ms "$rtt" \
    --argjson delay_ms "$delay" --argjson jitter_ms "$jitter" \
    --argjson loss_percent "$loss" --argjson loss_interval "$loss_interval" \
    --argjson repetition "$repetition" --argjson port "$port" \
    '{schema:1,result:"collected",class:$run_class,condition:$condition,target_rtt_ms:$target_rtt_ms,
      delay_ms:$delay_ms,jitter_ms:$jitter_ms,loss_percent:$loss_percent,
      loss_interval:$loss_interval,repetition:$repetition,port:$port}' > "$run_dir/run.json"
  echo "B1 run collected: $condition repetition $repetition"
}

conditions=(calibration-0 clean-20 impaired-20 clean-50 impaired-50 clean-100 impaired-100 clean-150 impaired-150)
rtts=(0 20 20 50 50 100 100 150 150)
delays=(0 10 10 25 25 50 50 75 75)
jitters=(0 0 2 0 5 0 10 0 15)
losses=(0 0 2 0 2 0 2 0 2)
# Unity's network simulator exposes percentage loss and interval loss as mutually
# exclusive modes.  A non-zero interval here would add a deterministic drop mode
# to the requested random percentage and materially exceed the declared 2% loss.
intervals=(0 0 0 0 0 0 0 0 0)
if [[ "$debug" == true ]]; then
  conditions=(clean-20); rtts=(20); delays=(10); jitters=(0); losses=(0); intervals=(0)
elif [[ "$calibration_only" == true ]]; then
  conditions=(calibration-0); rtts=(0); delays=(0); jitters=(0); losses=(0); intervals=(0)
fi

run_number=0
for i in "${!conditions[@]}"; do
  for ((rep=1; rep<=repetitions; rep++)); do
    run_number=$((run_number + 1))
    port=$((8100 + run_number))
    run_condition "${conditions[$i]}" "${rtts[$i]}" "${delays[$i]}" \
      "${jitters[$i]}" "${losses[$i]}" "${intervals[$i]}" "$rep" "$port" || {
      ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
      jq --arg status failed --arg ended_at "$ended_at" --arg failed_condition "${conditions[$i]}" \
        --argjson failed_repetition "$rep" \
        '.status=$status|.ended_at=$ended_at|.failed_condition=$failed_condition|
         .failed_repetition=$failed_repetition' "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
      mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
      exit 1
    }
  done
  if [[ "$debug" == false && "${conditions[$i]}" == "calibration-0" ]]; then
    if ! python3 "$script_dir/analyze-b1.py" --calibration-only "$out_dir"; then
      ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
      jq --arg status calibration_failed --arg ended_at "$ended_at" \
        '.status=$status|.ended_at=$ended_at' \
        "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
      mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
      echo "B1 calibration failed; counted conditions were not launched" >&2
      exit 1
    fi
  fi
done

if [[ "$calibration_only" == true ]]; then
  ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  jq --arg status calibration_passed --arg ended_at "$ended_at" \
    '.status=$status|.ended_at=$ended_at' \
    "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
  mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
  echo "B1 calibration complete: $out_dir/calibration-analysis.json"
  exit 0
fi

if ! python3 "$script_dir/analyze-b1.py" "$out_dir"; then
  ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  jq --arg status analyzer_failed --arg ended_at "$ended_at" \
    '.status=$status|.ended_at=$ended_at' "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
  mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"
  exit 1
fi
ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
analysis_pass="$(jq -r '.overall_pass == true' "$out_dir/analysis.json")"
final_status=failed
if [[ "$debug" == true ]]; then final_status=debug_completed
elif [[ "$analysis_pass" == true ]]; then final_status=passed
fi
jq --arg status "$final_status" --arg ended_at "$ended_at" --slurpfile result "$out_dir/analysis.json" \
  '.status=$status|.ended_at=$ended_at|.analysis=$result[0]' \
  "$out_dir/manifest.json" > "$out_dir/manifest.tmp"
mv "$out_dir/manifest.tmp" "$out_dir/manifest.json"

echo "B1 latency matrix complete"
echo "manifest: $out_dir/manifest.json"
[[ "$debug" == true || "$analysis_pass" == true ]]
