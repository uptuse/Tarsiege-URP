#!/usr/bin/env bash
#
# Thin wrapper around Tools/qa/playable_gate.py. Adds nothing but convenience: the two
# shapes people actually run, and the house exit-code contract preserved verbatim.
#
#   playable-gate.sh local                 # start a local server, dial it, full check
#   playable-gate.sh remote HOST [PORT]    # dial a running server (placement unassertable)
#   playable-gate.sh self-test             # golden + every planted-red fixture
#
# Exit 0 pass · 1 fail · 2 could-not-run (a failure, never a skip) · 64 bad usage.

set -u

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/../.." && pwd -P)"
gate="$script_dir/playable_gate.py"

usage() {
  sed -n '3,11p' "$0" | sed 's/^# \{0,1\}//' >&2
}

[ -f "$gate" ] || { echo "missing: $gate" >&2; exit 2; }

mode="${1:-}"
shift 2>/dev/null || true

case "$mode" in
  local)
    exec python3 "$gate" --local --port "${1:-7979}" \
      --out "$project_root/Artifacts/playable-gate/local" \
      --json "$project_root/Artifacts/playable-gate/local/verdict.json" "$@"
    ;;
  remote)
    host="${1:-}"
    [ -n "$host" ] || { usage; exit 64; }
    port="${2:-7979}"
    exec python3 "$gate" --host "$host" --port "$port" \
      --out "$project_root/Artifacts/playable-gate/remote" \
      --json "$project_root/Artifacts/playable-gate/remote/verdict.json"
    ;;
  self-test)
    exec python3 "$gate" --self-test
    ;;
  -h|--help|"")
    usage
    [ -z "$mode" ] && exit 64
    exit 0
    ;;
  *)
    echo "unknown mode: $mode" >&2
    usage
    exit 64
    ;;
esac
