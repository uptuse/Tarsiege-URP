#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--app PATH] [--out PATH] [--port PORT] [--seconds N] [--delay-ms N] [--jitter-ms N] [--loss-percent N] [--loss-interval N] [--no-server]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
app_path="$project_root/Builds/Mac/Let Gravity Wait.app"
out_dir="$project_root/Artifacts/multiplayer-smoke"
port="7979"
seconds="10"
start_server="true"
delay_ms="0"
jitter_ms="0"
loss_percent="0"
loss_interval="0"

while (($# > 0)); do
  case "$1" in
    --app)
      (($# >= 2)) || { usage; exit 64; }
      app_path="$2"
      shift 2
      ;;
    --out)
      (($# >= 2)) || { usage; exit 64; }
      out_dir="$2"
      shift 2
      ;;
    --port)
      (($# >= 2)) || { usage; exit 64; }
      port="$2"
      shift 2
      ;;
    --seconds)
      (($# >= 2)) || { usage; exit 64; }
      seconds="$2"
      shift 2
      ;;
    --delay-ms)
      (($# >= 2)) || { usage; exit 64; }
      delay_ms="$2"
      shift 2
      ;;
    --jitter-ms)
      (($# >= 2)) || { usage; exit 64; }
      jitter_ms="$2"
      shift 2
      ;;
    --loss-percent)
      (($# >= 2)) || { usage; exit 64; }
      loss_percent="$2"
      shift 2
      ;;
    --loss-interval)
      (($# >= 2)) || { usage; exit 64; }
      loss_interval="$2"
      shift 2
      ;;
    --no-server)
      start_server="false"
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

[[ "$port" =~ ^[0-9]+$ ]] && ((port > 0 && port <= 65535)) || {
  echo "invalid port: $port" >&2
  exit 64
}
[[ "$seconds" =~ ^[0-9]+$ ]] && ((seconds > 0)) || {
  echo "invalid seconds: $seconds" >&2
  exit 64
}
for value_name in delay_ms jitter_ms loss_percent loss_interval; do
  value="${!value_name}"
  [[ "$value" =~ ^[0-9]+$ ]] || { echo "invalid $value_name: $value" >&2; exit 64; }
done
((delay_ms <= 5000 && jitter_ms <= 5000 && loss_percent <= 100 && loss_interval <= 1000000)) || {
  echo "network impairment value is outside the launch contract" >&2
  exit 64
}

if [[ "$app_path" != /* ]]; then app_path="$project_root/$app_path"; fi
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

macos_dir="$app_path/Contents/MacOS"
if [[ ! -d "$macos_dir" ]]; then
  echo "development client app not found: $app_path" >&2
  exit 66
fi

player_bin="$(find "$macos_dir" -maxdepth 1 -type f -perm -111 -print -quit)"
if [[ -z "$player_bin" ]]; then
  echo "player executable not found under: $macos_dir" >&2
  exit 66
fi

if ! command -v jq >/dev/null 2>&1; then
  echo "jq is required to validate NDJSON traces" >&2
  exit 69
fi

# The trace's protocol_version is asserted against the SOURCE OF TRUTH, not a literal.
# It was pinned at 1 here, which silently stopped being true at v2 and turned this gate
# into "the trace says 1" — a check that fails every correct run and passes none.
protocol_source="$project_root/Assets/Scripts/Simulation/SimulationPrimitives.cs"
expected_protocol="$(awk -F'=' '/public const ushort Version *=/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$protocol_source")"
[[ "$expected_protocol" =~ ^[0-9]+$ ]] || {
  echo "could not read SimulationProtocol.Version from $protocol_source" >&2
  exit 69
}

mkdir -p "$out_dir"
server_trace="$out_dir/server.ndjson"
client_trace="$out_dir/client.ndjson"
server_log="$out_dir/server.log"
client_log="$out_dir/client.log"
summary="$out_dir/summary.json"
rm -f "$server_trace" "$client_trace" "$server_log" "$client_log" "$summary"
server_pid=""
client_pid=""

stop_pid() {
  local pid="$1"
  if [[ -z "$pid" ]] || ! kill -0 "$pid" 2>/dev/null; then return; fi

  kill "$pid" 2>/dev/null || true
  local deadline=$((SECONDS + 3))
  while kill -0 "$pid" 2>/dev/null && ((SECONDS < deadline)); do sleep 0.1; done
  if kill -0 "$pid" 2>/dev/null; then kill -9 "$pid" 2>/dev/null || true; fi
  wait "$pid" 2>/dev/null || true
}

cleanup() {
  stop_pid "$client_pid"
  stop_pid "$server_pid"
}
trap cleanup EXIT INT TERM

wait_with_timeout() {
  local pid="$1"
  local timeout="$2"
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

wait_for_event() {
  local trace="$1"
  local event_name="$2"
  local pid="$3"
  local timeout="$4"
  local deadline=$((SECONDS + timeout))
  while ((SECONDS < deadline)); do
    # Do not repeatedly parse a file while the recorder is appending to it. A read can land on
    # the final partial line, and a high-rate writer can starve readiness forever even though the
    # complete event is already present. Full JSON validation still runs after both processes exit.
    if [[ -s "$trace" ]] && LC_ALL=C grep -Fq "\"ev\":\"$event_name\"" "$trace"; then
      return 0
    fi
    if ! kill -0 "$pid" 2>/dev/null; then return 1; fi
    sleep 0.2
  done
  return 124
}

if [[ "$start_server" == "true" ]]; then
  "$player_bin" -batchmode -nographics \
    -role=server -address=127.0.0.1 -listen=0.0.0.0 -port="$port" \
    -tracePath="$server_trace" -autoQuitSeconds="$((seconds + 15))" \
    -logFile "$server_log" &
  server_pid=$!
  if ! wait_for_event "$server_trace" server_started "$server_pid" "$((seconds + 15))"; then
    echo "server did not become ready; inspect $server_log" >&2
    exit 1
  fi
fi

"$player_bin" -batchmode -nographics \
  -role=client -address=127.0.0.1 -port="$port" \
  -simDelayMs="$delay_ms" -simJitterMs="$jitter_ms" \
  -simLossPercent="$loss_percent" -simLossInterval="$loss_interval" \
  -tracePath="$client_trace" -autoQuitSeconds="$seconds" \
  -logFile "$client_log" &
client_pid=$!

wait_with_timeout "$client_pid" "$((seconds + 15))"
client_status=$?
client_pid=""

if [[ "$start_server" == "false" ]]; then
  if ((client_status != 2)); then
    echo "negative control expected client exit 2, got $client_status" >&2
    exit 1
  fi
  [[ -s "$client_trace" ]] || {
    echo "negative control failed without producing a client trace" >&2
    exit 1
  }
  jq -s -e --argjson pv "$expected_protocol" '
    any(.[]; .ev == "session_start" and .trace_schema == 1 and
        .protocol_version == $pv and .role == "client") and
    any(.[]; .ev == "session_end" and .reason == "client_never_connected") and
    (any(.[]; .ev == "session_state" and .state == "Connected") | not)
  ' "$client_trace" >/dev/null || {
    echo "negative control failed for an unrelated reason; inspect $client_log" >&2
    exit 1
  }
  echo "negative control passed: client exit=$client_status"
  exit 0
fi

wait_with_timeout "$server_pid" "$((seconds + 30))"
server_status=$?
server_pid=""

if ((client_status != 0 || server_status != 0)); then
  echo "process failure: server=$server_status client=$client_status" >&2
  exit 1
fi

for trace in "$server_trace" "$client_trace"; do
  [[ -s "$trace" ]] || { echo "missing trace: $trace" >&2; exit 1; }
  jq -s -e --argjson pv "$expected_protocol" 'all(.[]; type == "object")' "$trace" >/dev/null || {
    echo "invalid NDJSON: $trace" >&2
    exit 1
  }
  jq -s -e --argjson pv "$expected_protocol" 'any(.[]; .ev == "session_start" and .trace_schema == 1 and
    .protocol_version == $pv) and any(.[]; .ev == "session_end") and
    (any(.[]; .ev == "tick_overrun") | not)' \
    "$trace" >/dev/null || {
    echo "trace does not contain a complete session: $trace" >&2
    exit 1
  }
  jq -s -e --argjson pv "$expected_protocol" '
    def increasing:
      . as $a | all(range(1; length); $a[.] > $a[. - 1]);
    [.[] | select(.ev == "tick") | .sample] as $samples |
      ($samples | length) >= 30 and ($samples | increasing)
  ' "$trace" >/dev/null || {
    echo "insufficient or non-monotonic trace samples: $trace" >&2
    exit 1
  }
done


jq -s -e --argjson pv "$expected_protocol" '
  def increasing:
    . as $a | all(range(1; length); $a[.] > $a[. - 1]);
  [.[] | select(.ev == "tick") | .n] | increasing
' "$server_trace" >/dev/null || {
  echo "server network ticks are non-monotonic" >&2
  exit 1
}

jq -s -e --argjson pv "$expected_protocol" 'any(.[]; .ev == "server_started") and any(.[]; .ev == "client_connected")' \
  "$server_trace" >/dev/null || {
  echo "server never reported startup and client connection" >&2
  exit 1
}

jq -s -e --argjson pv "$expected_protocol" '
  any(.[]; .ev == "session_state" and .state == "Connected" and .role == "Client") and
  (any(.[]; .ev == "client_disconnected") | not)
' \
  "$client_trace" >/dev/null || {
  echo "client never reached Connected or disconnected before the planned shutdown" >&2
  exit 1
}

server_ticks="$(jq -s '[.[] | select(.ev == "tick")] | length' "$server_trace")"
client_ticks="$(jq -s '[.[] | select(.ev == "tick")] | length' "$client_trace")"
client_rtt_count="$(jq -s '[.[] | select(.ev == "net_metric")] | length' "$client_trace")"
client_rtt_average="$(jq -s '[.[] | select(.ev == "net_metric") | .rtt_ms] |
  if length == 0 then 0 else (add / length) end' "$client_trace")"
jq -n \
  --argjson schema 1 \
  --arg result "passed" \
  --argjson port "$port" \
  --argjson duration_seconds "$seconds" \
  --argjson delay_ms "$delay_ms" \
  --argjson jitter_ms "$jitter_ms" \
  --argjson loss_percent "$loss_percent" \
  --argjson loss_interval "$loss_interval" \
  --argjson server_ticks "$server_ticks" \
  --argjson client_ticks "$client_ticks" \
  --argjson client_rtt_samples "$client_rtt_count" \
  --argjson client_rtt_average_ms "$client_rtt_average" \
  '{schema:$schema, result:$result, port:$port, duration_seconds:$duration_seconds,
    impairment:{delay_ms:$delay_ms,jitter_ms:$jitter_ms,loss_percent:$loss_percent,
      loss_interval:$loss_interval}, server_ticks:$server_ticks, client_ticks:$client_ticks,
    client_rtt_samples:$client_rtt_samples, client_rtt_average_ms:$client_rtt_average_ms}' \
  > "$summary"

echo "two-process smoke passed"
echo "server trace: $server_trace"
echo "client trace: $client_trace"
echo "summary: $summary"
