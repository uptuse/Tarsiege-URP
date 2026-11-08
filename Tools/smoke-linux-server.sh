#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--server PATH] [--client PATH] [--out PATH] [--port PORT] [--seconds N] [--pcap]" >&2
  echo "       $0 --self-test    prove the execution-environment gate red before trusting green" >&2
}

run_self_test="false"

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
server_path="$project_root/Builds/Linux64/LetGravityWaitServer"
client_path="$project_root/Builds/Linux64Client/LetGravityWaitClient"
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
    --self-test)
      run_self_test="true"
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

# --- self-test -----------------------------------------------------------------------
# Proves the execution-environment gate WIRING, not just the classifier. A correct
# classifier wired into the wrong branch still ships the D-10 defect, so this drives the
# real script through a planted `docker` that reports a chosen /proc/cpuinfo, and asserts
# the exact exit code and recorded verdict for each case.
#
# The planted server start always fails fast (the fake `docker inspect` returns non-zero,
# so wait_for_event returns immediately), which is how a case that is EXPECTED to pass the
# gate is distinguished: it reaches the server-readiness failure instead of stopping at the
# gate. Exit code alone is not enough -- a laundering refusal also exits 1 -- so every case
# asserts the recorded exec-environment verdict too.
self_test() {
  local sandbox rc fails=0 report
  sandbox="$(mktemp -d)"
  # shellcheck disable=SC2064
  trap "rm -rf '$sandbox'" RETURN

  mkdir -p "$sandbox/bin" "$sandbox/game"
  printf '#!/bin/sh\nexit 0\n' > "$sandbox/game/LetGravityWaitServer"
  printf '#!/bin/sh\nexit 0\n' > "$sandbox/game/LetGravityWaitClient"
  chmod +x "$sandbox/game/LetGravityWaitServer" "$sandbox/game/LetGravityWaitClient"

  cat > "$sandbox/bin/docker" <<'FAKE'
#!/usr/bin/env bash
# Planted docker. Serves the fixture cpuinfo, then refuses everything else so the run
# stops immediately after the execution-environment gate has had its say.
case "$1" in
  info|version) exit 0 ;;
  image) exit 0 ;;
  network) exit 0 ;;
  rm) exit 0 ;;
  run)
    for arg in "$@"; do
      if [ "$arg" = "/proc/cpuinfo" ]; then cat "$TARSIEGE_SELFTEST_CPUINFO"; exit 0; fi
    done
    exit 0 ;;
  *) exit 1 ;;
esac
FAKE
  chmod +x "$sandbox/bin/docker"

  cat > "$sandbox/tcg.cpuinfo" <<'EOF'
processor	: 0
model name	: QEMU TCG CPU version 2.5+
cpu MHz		: 1000.000
EOF
  cat > "$sandbox/native.cpuinfo" <<'EOF'
processor	: 0
model name	: AMD EPYC 7763 64-Core Processor
cpu MHz		: 2445.406
EOF
  cat > "$sandbox/unknown.cpuinfo" <<'EOF'
processor	: 0
BogoMIPS	: 48.00
EOF

  # case: label, cpuinfo fixture, translated flag, expected exit, expected classifier
  # verdict, expected refusal-summary mode, expected refusal-summary CPU model
  local case_name cpuinfo translated want_rc want_verdict want_mode want_cpu
  local got_verdict got_summary_result got_mode got_cpu summary_report
  while IFS='|' read -r case_name cpuinfo translated want_rc want_verdict want_mode want_cpu; do
    [ -n "$case_name" ] || continue
    rm -rf "$sandbox/out"
    TARSIEGE_SELFTEST_CPUINFO="$sandbox/$cpuinfo" \
    TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY="$translated" \
    PATH="$sandbox/bin:$PATH" \
      "$SELF" --server "$sandbox/game/LetGravityWaitServer" \
              --client "$sandbox/game/LetGravityWaitClient" \
              --out "$sandbox/out" --seconds 1 >/dev/null 2>&1
    rc=$?
    report="$sandbox/out/exec-environment.json"
    got_verdict="none"
    if [[ -f "$report" ]]; then got_verdict="$(jq -r '.verdict // "none"' "$report")"; fi
    if ((rc != want_rc)) || [[ "$got_verdict" != "$want_verdict" ]]; then
      echo "FAIL $case_name: exit $rc (want $want_rc), verdict $got_verdict (want $want_verdict)" >&2
      fails=$((fails + 1))
    else
      echo "ok   $case_name: exit $rc, verdict $got_verdict"
    fi

    if [[ "$want_mode" != "-" ]]; then
      summary_report="$sandbox/out/summary.json"
      got_summary_result="none"
      got_mode="none"
      got_cpu="none"
      if [[ -f "$summary_report" ]]; then
        got_summary_result="$(jq -r '.result // "none"' "$summary_report")"
        got_mode="$(jq -r '.execution_mode // "none"' "$summary_report")"
        got_cpu="$(jq -r '.cpu_model // "none"' "$summary_report")"
      fi
      if [[ "$got_summary_result" != "could_not_run" || "$got_mode" != "$want_mode" ||
            "$got_cpu" != "$want_cpu" ]]; then
        echo "FAIL $case_name summary: result $got_summary_result, mode $got_mode, cpu $got_cpu" >&2
        fails=$((fails + 1))
      fi
    fi
  done <<'CASES'
emulated-host-under-native-gate|tcg.cpuinfo|false|2|could_not_run|emulated|QEMU TCG CPU version 2.5+
emulated-host-declared-translated|tcg.cpuinfo|true|1|pass|-|-
native-host-under-native-gate|native.cpuinfo|false|1|pass|-|-
native-host-declared-translated|native.cpuinfo|true|1|fail|-|-
unknown-host-under-native-gate|unknown.cpuinfo|false|2|could_not_run|unknown|unknown
CASES

  # Missing build artifacts are a K5 capability failure, not a product result. This case
  # stops before Docker and proves the legacy EX_NOINPUT exit cannot regress back in.
  TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY=false \
  PATH="$sandbox/bin:$PATH" \
    "$SELF" --server "$sandbox/game/LetGravityWaitServer" \
            --client "$sandbox/game/does-not-exist" \
            --out "$sandbox/out-missing-build" --seconds 1 >/dev/null 2>&1
  rc=$?
  if ((rc != 2)); then
    echo "FAIL missing-build-is-could-not-run: exit $rc (want 2)" >&2
    fails=$((fails + 1))
  else
    echo "ok   missing-build-is-could-not-run: exit $rc"
  fi

  if ((fails > 0)); then
    echo "{\"verdict\":\"fail\",\"failed_cases\":$fails}"
    return 1
  fi
  echo '{"verdict":"pass","cases":6}'
  return 0
}

SELF="$(cd "$(dirname "$0")" && pwd -P)/$(basename "$0")"
if [[ "$run_self_test" == "true" ]]; then
  self_test
  exit $?
fi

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

[[ -x "$server_path" ]] || { echo "Linux server is missing: $server_path" >&2; exit 2; }
[[ -x "$client_path" ]] || { echo "Linux client is missing: $client_path" >&2; exit 2; }
command -v docker >/dev/null 2>&1 || { echo "docker is required" >&2; exit 2; }
command -v jq >/dev/null 2>&1 || { echo "jq is required" >&2; exit 2; }
docker info >/dev/null 2>&1 || { echo "Docker runtime is not running" >&2; exit 2; }

# Resolve tool images before the timed server starts. A cold runner may spend minutes
# downloading netshoot; doing that after server startup would consume the watchdog and
# turn a successful server boot into a misleading connection failure.
docker image inspect "$server_image" >/dev/null 2>&1 ||
  docker pull --platform linux/amd64 "$server_image" >/dev/null || {
    echo "could not resolve Linux server image: $server_image" >&2
    exit 2
  }
docker image inspect "$player_image" >/dev/null 2>&1 ||
  docker build --platform linux/amd64 -t "$player_image" \
    -f "$script_dir/docker/linux-player.Dockerfile" "$script_dir/docker" || {
      echo "could not resolve Linux player image: $player_image" >&2
      exit 2
    }
if [[ "$capture_packets" == "true" ]]; then
  docker image inspect "$capture_image" >/dev/null 2>&1 ||
    docker pull --platform linux/amd64 "$capture_image" >/dev/null || {
      echo "could not resolve packet-capture image: $capture_image" >&2
      exit 2
    }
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
  exit 2
}

mkdir -p "$out_dir" || { echo "could not create output directory: $out_dir" >&2; exit 2; }
server_trace="$out_dir/server.ndjson"
client_trace="$out_dir/client.ndjson"
server_log="$out_dir/server.log"
client_log="$out_dir/client.log"
summary="$out_dir/summary.json"
pcap="$out_dir/server.pcap"
rm -f "$server_trace" "$client_trace" "$server_log" "$client_log" "$summary" "$pcap" || {
  echo "could not prepare output directory: $out_dir" >&2
  exit 2
}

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

# --- execution-environment gate ------------------------------------------------------
# The zero-`tick_overrun` rule further down is a NATIVE cadence gate. Applied to an
# emulated host it reports emulation stalls as a product cadence failure, which is
# exactly what invalidated the D-10 K5 soak: a Colima `arch: x86_64` VM on Apple Silicon
# runs under QEMU TCG software emulation, and the guest kernel and dockerd inside it
# honestly report x86_64 -- so a host/platform architecture comparison does NOT catch it.
# Only the guest CPU model gives it away.
#
# docs/MULTIPLAYER_A1_RUNBOOK.md already said QEMU cadence must not be treated as native
# performance. That was enforced by an operator remembering to export an environment
# variable, and forgetting it produced a false product failure. This probes instead.
#
# The probe runs BEFORE the timed server starts, so an environment that cannot carry the
# measurement costs one container start rather than ten 30-second sessions.
exec_env_tool="$script_dir/exec-environment.py"
command -v python3 >/dev/null 2>&1 || { echo "python3 is required" >&2; exit 2; }
[[ -f "$exec_env_tool" ]] || {
  echo "missing execution-environment gate: $exec_env_tool" >&2
  exit 2
}

if [[ "$translated_functional_only" == "true" ]]; then
  required_mode="emulated"
else
  required_mode="native"
fi

cpuinfo_probe="$out_dir/exec-environment.cpuinfo"
exec_env_report="$out_dir/exec-environment.json"

write_environment_refusal_summary() {
  local execution_mode="unknown"
  local cpu_model="unknown"
  if [[ -f "$exec_env_report" ]]; then
    execution_mode="$(jq -r '.execution_mode // "unknown"' "$exec_env_report")"
    cpu_model="$(jq -r '.cpu_model // "unknown"' "$exec_env_report")"
  fi
  jq -n \
    --arg result "could_not_run" \
    --arg execution_mode "$execution_mode" \
    --arg cpu_model "$cpu_model" \
    '{schema:1,result:$result,execution_mode:$execution_mode,cpu_model:$cpu_model}' \
    > "$summary"
}

if ! docker run --rm --platform linux/amd64 "$server_image" cat /proc/cpuinfo \
     > "$cpuinfo_probe" 2>/dev/null; then
  echo "could not probe the container execution environment" >&2
  write_environment_refusal_summary
  exit 2
fi

python3 "$exec_env_tool" --cpuinfo "$cpuinfo_probe" --require "$required_mode" \
  > "$exec_env_report"
exec_env_status=$?
if ((exec_env_status != 0)); then
  cat "$exec_env_report" >&2
  if ((exec_env_status == 2)); then
    write_environment_refusal_summary
    echo "refusing to run: this environment cannot carry a $required_mode cadence gate." >&2
    echo "re-run on native x86-64, or declare the environment with" >&2
    echo "TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY=true for functional-only evidence." >&2
  fi
  exit "$exec_env_status"
fi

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

docker network create "$network" >/dev/null || {
  echo "could not create Docker network: $network" >&2
  exit 2
}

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

# Re-assert the execution mode from the players' OWN logs now that they exist. Unity
# writes the guest CPU model as line 1 of every player log, so an archived run carries
# its own proof of where it ran and cannot be relabelled after the fact. A disagreement
# with the pre-run probe means the artifact is mislabelled: that is an integrity failure
# (exit 1), distinct from an environment that simply cannot carry the gate (exit 2).
python3 "$exec_env_tool" --cpuinfo "$cpuinfo_probe" \
  --player-log "$server_log" --player-log "$client_log" \
  --require "$required_mode" > "$exec_env_report"
exec_env_status=$?
if ((exec_env_status != 0)); then
  cat "$exec_env_report" >&2
  echo "execution-environment evidence did not hold after the run" >&2
  exit "$exec_env_status"
fi

if [[ "$translated_functional_only" == "false" ]]; then
  for trace in "$server_trace" "$client_trace"; do
    jq -s -e --argjson pv "$expected_protocol" '(any(.[]; .ev == "tick_overrun") | not)' "$trace" >/dev/null || {
      # Reached only on an environment verified native above, so this now means what it
      # says. The rule itself is unchanged: any overrun on native hardware refuses.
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
# Carried into the summary so every archived run states where it ran. A cadence reading
# is only interpretable against the hardware that produced it.
execution_mode="$(jq -r '.execution_mode' "$exec_env_report")"
cpu_model="$(jq -r '.cpu_model // "unknown"' "$exec_env_report")"
jq -n \
  --arg server_platform "linux/amd64" \
  --arg client_platform "linux/amd64" \
  --argjson port "$port" \
  --argjson duration_seconds "$seconds" \
  --argjson server_ticks "$server_ticks" \
  --argjson client_ticks "$client_ticks" \
  --argjson translated_functional_only "$translated_functional_only" \
  --arg execution_mode "$execution_mode" \
  --arg cpu_model "$cpu_model" \
  --argjson server_tick_overruns "$server_overruns" \
  --argjson client_tick_overruns "$client_overruns" \
  --argjson pcap_bytes "$pcap_bytes" \
  '{schema:1, result:"passed", server_platform:$server_platform,
    client_platform:$client_platform, port:$port, duration_seconds:$duration_seconds,
    translated_functional_only:$translated_functional_only,
    execution_mode:$execution_mode, cpu_model:$cpu_model,
    server_ticks:$server_ticks, client_ticks:$client_ticks,
    server_tick_overruns:$server_tick_overruns,
    client_tick_overruns:$client_tick_overruns, pcap_bytes:$pcap_bytes}' \
  > "$summary"

echo "Linux dedicated-server smoke passed"
echo "summary: $summary"
