#!/usr/bin/env bash
# Bash 3.2 entry point for the R3 candidate-versus-fleet gate.
set -u

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
if ! command -v python3 >/dev/null 2>&1; then
  echo "RULE COULD NOT RUN: python3 not found" >&2
  exit 2
fi
PYTHONDONTWRITEBYTECODE=1 exec python3 "$script_dir/version_gate.py" "$@"
