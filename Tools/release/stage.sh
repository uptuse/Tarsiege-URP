#!/usr/bin/env bash
set -u

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
if ! command -v python3 >/dev/null 2>&1; then
  echo "release staging unable: python3 not found" >&2
  exit 2
fi
PYTHONDONTWRITEBYTECODE=1 exec python3 "$script_dir/stage_release.py" "$@"
