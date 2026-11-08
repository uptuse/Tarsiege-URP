#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--app PATH] [--out PATH] [--port PORT] [--seconds N]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
app_path="$project_root/Builds/Mac-D6/Let Gravity Wait.app"
out_dir="$project_root/Artifacts/d6-three-process-smoke"
port="17980"
seconds="15"

while (($# > 0)); do
  case "$1" in
    --app) (($# >= 2)) || { usage; exit 64; }; app_path="$2"; shift 2 ;;
    --out) (($# >= 2)) || { usage; exit 64; }; out_dir="$2"; shift 2 ;;
    --port) (($# >= 2)) || { usage; exit 64; }; port="$2"; shift 2 ;;
    --seconds) (($# >= 2)) || { usage; exit 64; }; seconds="$2"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

[[ "$port" =~ ^[0-9]+$ ]] && ((port > 0 && port <= 65535)) || {
  echo "invalid port: $port" >&2; exit 64;
}
[[ "$seconds" =~ ^[0-9]+$ ]] && ((seconds >= 8)) || {
  echo "seconds must be an integer of at least 8" >&2; exit 64;
}
if [[ "$app_path" != /* ]]; then app_path="$project_root/$app_path"; fi
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

macos_dir="$app_path/Contents/MacOS"
player_bin="$(find "$macos_dir" -maxdepth 1 -type f -perm -111 -print -quit 2>/dev/null)"
[[ -n "$player_bin" ]] || { echo "player executable not found under $macos_dir" >&2; exit 66; }
command -v jq >/dev/null 2>&1 || { echo "jq is required" >&2; exit 69; }

mkdir -p "$out_dir"
server_trace="$out_dir/server.ndjson"
client1_trace="$out_dir/client1.ndjson"
client2_trace="$out_dir/client2.ndjson"
server_log="$out_dir/server.log"
client1_log="$out_dir/client1.log"
client2_log="$out_dir/client2.log"
summary="$out_dir/summary.json"
rm -f "$server_trace" "$client1_trace" "$client2_trace" \
  "$server_log" "$client1_log" "$client2_log" "$summary"

server_pid=""
client1_pid=""
client2_pid=""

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
  stop_pid "$client2_pid"
  stop_pid "$client1_pid"
  stop_pid "$server_pid"
}
trap cleanup EXIT INT TERM

wait_with_timeout() {
  local pid="$1"
  local timeout="$2"
  local deadline=$((SECONDS + timeout))
  while kill -0 "$pid" 2>/dev/null; do
    if ((SECONDS >= deadline)); then stop_pid "$pid"; return 124; fi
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
    if [[ -s "$trace" ]] && LC_ALL=C grep -Fq "\"ev\":\"$event_name\"" "$trace"; then
      return 0
    fi
    if ! kill -0 "$pid" 2>/dev/null; then return 1; fi
    sleep 0.2
  done
  return 124
}

"$player_bin" -batchmode -nographics \
  -role=server -address=127.0.0.1 -listen=0.0.0.0 -port="$port" \
  -tracePath="$server_trace" -autoQuitSeconds="$((seconds + 15))" \
  -logFile "$server_log" &
server_pid=$!
wait_for_event "$server_trace" server_started "$server_pid" "$((seconds + 15))" || {
  echo "server did not become ready; inspect $server_log" >&2; exit 1;
}

"$player_bin" -batchmode -nographics \
  -role=client -address=127.0.0.1 -port="$port" \
  -tracePath="$client1_trace" -autoQuitSeconds="$seconds" \
  -logFile "$client1_log" &
client1_pid=$!

"$player_bin" -batchmode -nographics \
  -role=client -address=127.0.0.1 -port="$port" \
  -tracePath="$client2_trace" -autoQuitSeconds="$seconds" \
  -logFile "$client2_log" &
client2_pid=$!

wait_with_timeout "$client1_pid" "$((seconds + 20))"; client1_status=$?; client1_pid=""
wait_with_timeout "$client2_pid" "$((seconds + 20))"; client2_status=$?; client2_pid=""
wait_with_timeout "$server_pid" "$((seconds + 35))"; server_status=$?; server_pid=""

if ((server_status != 0 || client1_status != 0 || client2_status != 0)); then
  echo "process failure: server=$server_status client1=$client1_status client2=$client2_status" >&2
  exit 1
fi

for trace in "$server_trace" "$client1_trace" "$client2_trace"; do
  [[ -s "$trace" ]] || { echo "missing trace: $trace" >&2; exit 1; }
  jq -s -e 'all(.[]; type == "object") and
    any(.[]; .ev == "session_start") and any(.[]; .ev == "session_end") and
    ([.[] | select(.ev == "tick")] | length >= 30) and
    (any(.[]; .ev == "tick_overrun") | not)' "$trace" >/dev/null || {
    echo "incomplete or invalid trace: $trace" >&2; exit 1;
  }
done

jq -s -e '([.[] | select(.ev == "client_connected")] | length) == 2 and
  (any(.[]; .ev == "baseline_rejected") | not)' "$server_trace" >/dev/null || {
  echo "server did not retain two clean client sessions" >&2; exit 1;
}

for trace in "$client1_trace" "$client2_trace"; do
  jq -s -e '
    any(.[]; .ev == "baseline_received" and .full == true) and
    any(.[]; .ev == "baseline_received" and .full == false) and
    any(.[]; .ev == "baseline_applied" and .full == true and .owner == true) and
    any(.[]; .ev == "baseline_applied" and .full == true and .owner == false and
      .remote_writer == true) and
    any(.[]; .ev == "baseline_applied" and .full == false and .owner == false and
      .remote_writer == true) and
    (any(.[]; .ev == "baseline_rejected") | not)
  ' "$trace" >/dev/null || {
    echo "D6 owner/remote baseline proof failed: $trace" >&2; exit 1;
  }
done

jq -n \
  --arg result passed \
  --argjson port "$port" \
  --argjson duration_seconds "$seconds" \
  --argjson server_ticks "$(jq -s '[.[]|select(.ev=="tick")]|length' "$server_trace")" \
  --argjson client1_ticks "$(jq -s '[.[]|select(.ev=="tick")]|length' "$client1_trace")" \
  --argjson client2_ticks "$(jq -s '[.[]|select(.ev=="tick")]|length' "$client2_trace")" \
  --argjson client1_baselines "$(jq -s '[.[]|select(.ev=="baseline_applied")]|length' "$client1_trace")" \
  --argjson client2_baselines "$(jq -s '[.[]|select(.ev=="baseline_applied")]|length' "$client2_trace")" \
  '{schema: 1, $result, $port, $duration_seconds, $server_ticks, $client1_ticks,
    $client2_ticks, $client1_baselines, $client2_baselines}' | tee "$summary"

echo "D6 three-process smoke passed: $summary"
