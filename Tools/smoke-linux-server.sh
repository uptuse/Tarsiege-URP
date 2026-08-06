#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--server PATH] [--client PATH] [--out PATH] [--port PORT] [--seconds N] [--pcap]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
server_path="$project_root/Builds/Linux64/TarsiegeServer"
client_path="$project_root/Builds/Linux64Client/TarsiegeClient"
out_dir="$project_root/Artifacts/multiplayer-linux-smoke"
port="7979"
seconds="10"
client_startup_timeout="${TARSIEGE_CLIENT_STARTUP_TIMEOUT:-120}"
translated_functional_only="${TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY:-false}"
capture_packets="false"
server_image="${TARSIEGE_LINUX_IMAGE:-ubuntu:24.04}"
player_image="${TARSIEGE_LINUX_PLAYER_IMAGE:-tarsiege-linux-player:6000.5}"
capture_image="${TARSIEGE_PCAP_IMAGE:-nicolaka/netshoot:latest}"

while (($# > 0)); do
  case "$1" in
    --server)
      (($# >= 2)) || { usage; exit 64; }
      server_path="$2"
      shift 2
      ;;
    --client)
      (($# >= 2)) || { usage; exit 64; }
      client_path="$2"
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
    --pcap)
      capture_packets="true"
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
[[ "$client_startup_timeout" =~ ^[0-9]+$ ]] && ((client_startup_timeout > 0)) || {
  echo "invalid TARSIEGE_CLIENT_STARTUP_TIMEOUT: $client_startup_timeout" >&2
  exit 64
}
[[ "$translated_functional_only" == "true" || "$translated_functional_only" == "false" ]] || {
  echo "TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY must be true or false" >&2
  exit 64
}

if [[ "$server_path" != /* ]]; then server_path="$project_root/$server_path"; fi
if [[ "$client_path" != /* ]]; then client_path="$project_root/$client_path"; fi
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

[[ -x "$server_path" ]] || { echo "Linux server is missing: $server_path" >&2; exit 66; }
[[ -x "$client_path" ]] || { echo "Linux client is missing: $client_path" >&2; exit 66; }
command -v docker >/dev/null 2>&1 || { echo "docker is required" >&2; exit 69; }
command -v jq >/dev/null 2>&1 || { echo "jq is required" >&2; exit 69; }
docker info >/dev/null 2>&1 || { echo "Docker runtime is not running" >&2; exit 69; }

# Resolve tool images before the timed server starts. A cold runner may spend minutes
# downloading netshoot; doing that after server startup would consume the watchdog and
# turn a successful server boot into a misleading connection failure.
docker image inspect "$server_image" >/dev/null 2>&1 || docker pull --platform linux/amd64 "$server_image" >/dev/null
docker image inspect "$player_image" >/dev/null 2>&1 ||
  docker build --platform linux/amd64 -t "$player_image" \
    -f "$script_dir/docker/linux-player.Dockerfile" "$script_dir/docker"
if [[ "$capture_packets" == "true" ]]; then
  docker image inspect "$capture_image" >/dev/null 2>&1 ||
    docker pull --platform linux/amd64 "$capture_image" >/dev/null
fi

server_dir="$(cd "$(dirname "$server_path")" && pwd -P)"
server_name="$(basename "$server_path")"
client_dir="$(cd "$(dirname "$client_path")" && pwd -P)"
client_name="$(basename "$client_path")"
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
pcap="$out_dir/server.pcap"
rm -f "$server_trace" "$client_trace" "$server_log" "$client_log" "$summary" "$pcap"

container="tarsiege-a1-$PPID-$$"
client_container="$container-client"
capture_container="$container-pcap"
network="$container-net"

cleanup() {
  docker rm -f "$capture_container" >/dev/null 2>&1 || true
  docker rm -f "$client_container" >/dev/null 2>&1 || true
  docker rm -f "$container" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
}
trap cleanup EXIT INT TERM

wait_for_event() {
  local trace="$1"
  local event_name="$2"
  local timeout="$3"
  local container_trace="/out/$(basename "$trace")"
  local deadline=$((SECONDS + timeout))
  while ((SECONDS < deadline)); do
    # Read inside the container. Translated Docker bind mounts can delay visibility of appended
    # bytes on the host for tens of seconds, even though the server already flushed its event.
    # Full host-side JSON validation still runs after both processes exit.
    if docker exec "$container" grep -Fq "\"ev\":\"$event_name\"" "$container_trace" \
      >/dev/null 2>&1; then
      return 0
    fi
    if ! docker inspect "$container" >/dev/null 2>&1; then return 1; fi
    sleep 0.2
  done
  return 124
}

docker network create "$network" >/dev/null

docker run --platform linux/amd64 --name "$container" -d \
  --network "$network" --network-alias server \
  -v "$server_dir:/game:ro" \
  -v "$out_dir:/out" \
  -w /game \
  "$server_image" \
  "./$server_name" -batchmode -nographics \
  -listen=0.0.0.0 -port="$port" \
  -tracePath=/out/server.ndjson \
  -autoQuitSeconds="$((seconds + client_startup_timeout + 20))" \
  -logFile /out/server.log >/dev/null

if ! wait_for_event "$server_trace" server_started "$((seconds + 30))"; then
  echo "Linux server did not become ready; inspect $server_log" >&2
  docker logs "$container" >&2 2>/dev/null || true
  exit 1
fi

if [[ "$capture_packets" == "true" ]]; then
  docker run --platform linux/amd64 --name "$capture_container" --rm -d \
    --network "container:$container" \
    --cap-add NET_ADMIN --cap-add NET_RAW \
    -v "$out_dir:/out" \
    "$capture_image" \
    tcpdump -i any -U -w /out/server.pcap "udp port $port" >/dev/null
fi

docker run --platform linux/amd64 --name "$client_container" -d \
  --network "$network" \
  -v "$client_dir:/game:ro" \
  -v "$out_dir:/out" \
  -w /game \
  "$player_image" \
  sh -c 'Xvfb :99 -screen 0 640x480x24 -nolisten tcp >/tmp/xvfb.log 2>&1 &
    export DISPLAY=:99; sleep 2; exec "$@"' sh "./$client_name" -batchmode \
  -screen-fullscreen 0 -screen-width 640 -screen-height 480 \
  -role=client -address=server -port="$port" \
  -tracePath=/out/client.ndjson -autoQuitSeconds="$seconds" \
  -logFile /out/client.log >/dev/null

deadline=$((SECONDS + seconds + client_startup_timeout))
while [[ "$(docker inspect -f '{{.State.Running}}' "$client_container" 2>/dev/null)" == "true" ]] &&
      ((SECONDS < deadline)); do sleep 0.2; done
if [[ "$(docker inspect -f '{{.State.Running}}' "$client_container" 2>/dev/null)" == "true" ]]; then
  echo "Linux client watchdog expired" >&2
  exit 1
fi
client_status="$(docker wait "$client_container")"

if [[ "$capture_packets" == "true" ]]; then
  docker stop -t 2 "$capture_container" >/dev/null 2>&1 || true
fi

if ((client_status != 0)); then
  echo "process failure: Linux client=$client_status; inspect $client_log" >&2
  exit 1
fi

server_status="$(docker wait "$container")"

if ((client_status != 0 || server_status != 0)); then
  echo "process failure: Linux server=$server_status Linux client=$client_status" >&2
  exit 1
fi

for trace in "$server_trace" "$client_trace"; do
  [[ -s "$trace" ]] || { echo "missing trace: $trace" >&2; exit 1; }
  jq -s -e --argjson pv "$expected_protocol" '
    all(.[]; type == "object") and
    any(.[]; .ev == "session_start" and .trace_schema == 1 and .protocol_version == $pv) and
    any(.[]; .ev == "session_end") and
    ([.[] | select(.ev == "tick") | .sample] as $samples |
      ($samples | length) >= 30 and
      ($samples as $a | all(range(1; $a | length); $a[.] > $a[. - 1])))
  ' "$trace" >/dev/null || { echo "invalid or incomplete trace: $trace" >&2; exit 1; }
done

if [[ "$translated_functional_only" == "false" ]]; then
  for trace in "$server_trace" "$client_trace"; do
    jq -s -e --argjson pv "$expected_protocol" '(any(.[]; .ev == "tick_overrun") | not)' "$trace" >/dev/null || {
      echo "native Linux run reported a simulation tick overrun: $trace" >&2
      exit 1
    }
  done
fi

jq -s -e --argjson pv "$expected_protocol" '
  [.[] | select(.ev == "tick") | .n] as $ticks |
    ($ticks as $a | all(range(1; $a | length); $a[.] > $a[. - 1]))
' "$server_trace" >/dev/null || {
  echo "Linux server network ticks are non-monotonic" >&2
  exit 1
}

jq -s -e --argjson pv "$expected_protocol" 'any(.[]; .ev == "session_start" and .role_effective == "server") and
           any(.[]; .ev == "server_started") and
           any(.[]; .ev == "client_connected")' \
  "$server_trace" >/dev/null || { echo "Linux server connection evidence is missing" >&2; exit 1; }
jq -s -e --argjson pv "$expected_protocol" 'any(.[]; .ev == "session_state" and .state == "Connected" and .role == "Client")' \
  "$client_trace" >/dev/null || { echo "Linux client never connected" >&2; exit 1; }

if [[ "$capture_packets" == "true" ]] &&
   [[ ! -f "$pcap" || "$(wc -c < "$pcap" | tr -d '[:space:]')" -le 24 ]]; then
  echo "packet capture was requested but contains no packets" >&2
  exit 1
fi

server_ticks="$(jq -s '[.[] | select(.ev == "tick")] | length' "$server_trace")"
client_ticks="$(jq -s '[.[] | select(.ev == "tick")] | length' "$client_trace")"
server_overruns="$(jq -s '[.[] | select(.ev == "tick_overrun")] | length' "$server_trace")"
client_overruns="$(jq -s '[.[] | select(.ev == "tick_overrun")] | length' "$client_trace")"
pcap_bytes=0
if [[ -f "$pcap" ]]; then pcap_bytes="$(wc -c < "$pcap" | tr -d '[:space:]')"; fi
jq -n \
  --arg server_platform "linux/amd64" \
  --arg client_platform "linux/amd64" \
  --argjson port "$port" \
  --argjson duration_seconds "$seconds" \
  --argjson server_ticks "$server_ticks" \
  --argjson client_ticks "$client_ticks" \
  --argjson translated_functional_only "$translated_functional_only" \
  --argjson server_tick_overruns "$server_overruns" \
  --argjson client_tick_overruns "$client_overruns" \
  --argjson pcap_bytes "$pcap_bytes" \
  '{schema:1, result:"passed", server_platform:$server_platform,
    client_platform:$client_platform, port:$port, duration_seconds:$duration_seconds,
    translated_functional_only:$translated_functional_only,
    server_ticks:$server_ticks, client_ticks:$client_ticks,
    server_tick_overruns:$server_tick_overruns,
    client_tick_overruns:$client_tick_overruns, pcap_bytes:$pcap_bytes}' \
  > "$summary"

echo "Linux dedicated-server smoke passed"
echo "summary: $summary"
