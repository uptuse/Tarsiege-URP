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

mkdir -p "$out_dir"
started_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
completed=0
for ((i = 1; i <= iterations; i++)); do
  run_dir="$out_dir/run-$(printf '%03d' "$i")"
  args=(--out "$run_dir" --seconds "$seconds")
  if [[ "$pcap_last" == true && "$i" -eq "$iterations" ]]; then args+=(--pcap); fi
  "$script_dir/smoke-linux-server.sh" "${args[@]}" || {
    jq -n --arg result failed --argjson completed "$completed" --argjson requested "$iterations" \
      --arg started_at "$started_at" --arg failed_run "$run_dir" \
      '{schema:1,result:$result,started_at:$started_at,requested:$requested,
        completed:$completed,failed_run:$failed_run}' > "$out_dir/summary.json"
    exit 1
  }
  completed=$i
done

ended_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
jq -n --arg result passed --argjson completed "$completed" --argjson requested "$iterations" \
  --argjson seconds_per_run "$seconds" --arg started_at "$started_at" --arg ended_at "$ended_at" \
  '{schema:1,result:$result,started_at:$started_at,ended_at:$ended_at,
    requested:$requested,completed:$completed,seconds_per_run:$seconds_per_run}' \
  > "$out_dir/summary.json"

echo "multiplayer soak passed: $completed runs"
echo "summary: $out_dir/summary.json"
