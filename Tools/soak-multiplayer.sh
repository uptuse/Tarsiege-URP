#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--iterations N] [--seconds N] [--out PATH] [--pcap-last]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
iterations=10
seconds=30
out_dir="$project_root/Artifacts/multiplayer-soak"
pcap_last=false

while (($# > 0)); do
  case "$1" in
    --iterations) (($# >= 2)) || { usage; exit 64; }; iterations="$2"; shift 2 ;;
    --seconds) (($# >= 2)) || { usage; exit 64; }; seconds="$2"; shift 2 ;;
    --out) (($# >= 2)) || { usage; exit 64; }; out_dir="$2"; shift 2 ;;
    --pcap-last) pcap_last=true; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

[[ "$iterations" =~ ^[0-9]+$ ]] && ((iterations > 0)) || {
  echo "invalid iterations: $iterations" >&2; exit 64;
}
[[ "$seconds" =~ ^[0-9]+$ ]] && ((seconds > 0)) || {
  echo "invalid seconds: $seconds" >&2; exit 64;
}
if [[ "$out_dir" != /* ]]; then out_dir="$project_root/$out_dir"; fi

command -v jq >/dev/null 2>&1 || { echo "jq is required" >&2; exit 2; }
mkdir -p "$out_dir" || { echo "could not create output directory: $out_dir" >&2; exit 2; }
started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
completed=0
for ((i = 1; i <= iterations; i++)); do
  run_dir="$out_dir/run-$(printf '%03d' "$i")"
  args=(--out "$run_dir" --seconds "$seconds")
  if [[ "$pcap_last" == true && "$i" -eq "$iterations" ]]; then args+=(--pcap); fi
  # Status is captured directly rather than via `if ! cmd`, because `!` would replace the
  # real exit code with a plain 0/1 and collapse could-not-run into failed.
  "$script_dir/smoke-linux-server.sh" "${args[@]}"
  status=$?
  if ((status != 0)); then
    # Exit 2 is could-not-run, not a product failure: the environment could not carry the
    # measurement, so the soak made no statement about the game. Reporting that as
    # `failed` is what turned an emulated-host D-10 soak into an apparent cadence defect.
    # Still a failure -- never a skip -- and the exit code is propagated unchanged.
    if ((status == 2)); then result="could_not_run"; else result="failed"; fi
    execution_mode="unknown"
    if [[ -f "$run_dir/exec-environment.json" ]]; then
      execution_mode="$(jq -r '.execution_mode // "unknown"' "$run_dir/exec-environment.json")"
    fi
    jq -n --arg result "$result" --argjson completed "$completed" --argjson requested "$iterations" \
      --arg started_at "$started_at" --arg failed_run "$run_dir" \
      --argjson exit_code "$status" --arg execution_mode "$execution_mode" \
      '{schema:1,result:$result,started_at:$started_at,requested:$requested,
        completed:$completed,failed_run:$failed_run,exit_code:$exit_code,
        execution_mode:$execution_mode}' > "$out_dir/summary.json"
    exit "$status"
  fi
  completed=$i
done

ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
# A passing soak states where it passed. Without this, a green summary is unfalsifiable:
# nothing in it distinguishes native hardware from a functional-only translated run.
execution_mode="unknown"
if [[ -f "$run_dir/exec-environment.json" ]]; then
  execution_mode="$(jq -r '.execution_mode // "unknown"' "$run_dir/exec-environment.json")"
fi
jq -n --arg result passed --argjson completed "$completed" --argjson requested "$iterations" \
  --argjson seconds_per_run "$seconds" --arg started_at "$started_at" --arg ended_at "$ended_at" \
  --arg execution_mode "$execution_mode" \
  '{schema:1,result:$result,started_at:$started_at,ended_at:$ended_at,
    requested:$requested,completed:$completed,seconds_per_run:$seconds_per_run,
    execution_mode:$execution_mode}' \
  > "$out_dir/summary.json"

echo "multiplayer soak passed: $completed runs"
echo "summary: $out_dir/summary.json"
