#!/usr/bin/env bash

set -u
set -o pipefail

usage() {
  echo "usage: $0 [client|linux-client|server|all] [--unity PATH] [--build-root PATH]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/.." && pwd -P)"
target="all"
build_root="$project_root/Builds"
unity_editor="${UNITY_EDITOR:-}"

if (($# > 0)) && [[ "$1" != --* ]]; then
  target="$1"
  shift
fi

while (($# > 0)); do
  case "$1" in
    --unity)
      (($# >= 2)) || { usage; exit 64; }
      unity_editor="$2"
      shift 2
      ;;
    --build-root)
      (($# >= 2)) || { usage; exit 64; }
      build_root="$2"
      shift 2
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

case "$target" in client|linux-client|server|all) ;; *) usage; exit 64 ;; esac

if [[ "$build_root" != /* ]]; then build_root="$project_root/$build_root"; fi

if [[ -z "$unity_editor" ]]; then
  editor_version="$(awk '/^m_EditorVersion:/ { print $2; exit }' "$project_root/ProjectSettings/ProjectVersion.txt")"
  unity_editor="/Applications/Unity/Hub/Editor/$editor_version/Unity.app/Contents/MacOS/Unity"
fi

if [[ ! -x "$unity_editor" ]]; then
  echo "Unity Editor executable not found: $unity_editor" >&2
  echo "pass --unity PATH or set UNITY_EDITOR" >&2
  exit 69
fi

# Unity batch mode cannot share a project lock with an open Editor. Fail before
# creating partial build directories or truncating logs.
instance_json="$project_root/Library/EditorInstance.json"
open_pid=""
if [[ -f "$instance_json" ]]; then
  open_pid="$(awk -F': ' '/"process_id"/ { gsub(/[^0-9]/, "", $2); print $2; exit }' "$instance_json")"
  [[ -n "$open_pid" ]] && ! kill -0 "$open_pid" 2>/dev/null && open_pid=""
fi
if [[ -n "$open_pid" ]]; then
  echo "a Unity editor has this project open (pid $open_pid); close it before building" >&2
  exit 2
fi

lease_sh="$script_dir/session/lease.sh"
lease_owner="${TARSIEGE_LEASE_OWNER:-${USER:-unknown}-build}"
acquired_lease=0
if [[ -x "$lease_sh" ]]; then
  if "$lease_sh" ensure --owner "$lease_owner" --ttl 7500 >/dev/null; then
    acquired_lease=1
  else
    echo "editor lease is held by another owner" >&2
    "$lease_sh" status >&2 2>/dev/null || true
    exit 2
  fi
fi
release_lease() {
  if ((acquired_lease == 1)); then
    "$lease_sh" release --owner "$lease_owner" >/dev/null 2>&1 || true
  fi
}
trap release_lease EXIT

mkdir -p "$build_root/Logs" "$build_root/Mac" "$build_root/Linux64" "$build_root/Linux64Client"

run_build() {
  local method="$1"
  local output="$2"
  local log="$3"
  "$unity_editor" -batchmode -nographics \
    -projectPath "$project_root" \
    -executeMethod "$method" \
    -buildPath "$output" \
    -logFile "$log"
}

run_or_report() {
  local method="$1"
  local output="$2"
  local log="$3"
  run_build "$method" "$output" "$log"
  local status=$?
  if ((status != 0)); then
    echo "build failed: $method (exit $status)" >&2
    tail -n 60 "$log" >&2 2>/dev/null || true
  fi
  return "$status"
}

if [[ "$target" == "client" || "$target" == "all" ]]; then
  run_or_report \
    Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient \
    "$build_root/Mac/Let Gravity Wait.app" \
    "$build_root/Logs/mac-client.log" || exit $?
  [[ -d "$build_root/Mac/Let Gravity Wait.app" ]] || {
    echo "client build reported success but the app is missing" >&2
    exit 1
  }
fi

if [[ "$target" == "linux-client" || "$target" == "all" ]]; then
  run_or_report \
    Tarsiege.EditorBuild.PlayerBuilder.BuildLinuxClient \
    "$build_root/Linux64Client/LetGravityWaitClient" \
    "$build_root/Logs/linux-client.log" || exit $?
  [[ -x "$build_root/Linux64Client/LetGravityWaitClient" ]] || {
    echo "Linux client build reported success but the executable is missing" >&2
    exit 1
  }
fi

if [[ "$target" == "server" || "$target" == "all" ]]; then
  run_or_report \
    Tarsiege.EditorBuild.PlayerBuilder.BuildLinuxServer \
    "$build_root/Linux64/LetGravityWaitServer" \
    "$build_root/Logs/linux-server.log" || exit $?
  [[ -x "$build_root/Linux64/LetGravityWaitServer" ]] || {
    echo "server build reported success but the executable is missing" >&2
    exit 1
  }
fi

echo "multiplayer build complete: $build_root"
