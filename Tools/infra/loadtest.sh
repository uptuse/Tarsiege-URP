#!/usr/bin/env bash
# Bash 3.2 entry point for the L2 c08->c16->c64 engineering load-test ladder.
# All logic lives in loadtest_ladder.py (stdlib-only); this just dispatches.
# Meant to run ON the GCP VM against a pushed build, but --dry-run/--self-test
# work anywhere with no network.
#
# usage:
#   Tools/infra/loadtest.sh --build-dir <dir> [--rtt 50|100] [--rungs c08,c16,c64]
#                            [--seconds N] [--repetitions N] [--keep-going]
#                            [--out DIR] [--dry-run]
#   Tools/infra/loadtest.sh --self-test
#
# exit: 0 every attempted cell passed · 1 a cell failed · 2 could-not-run.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
if ! command -v python3 >/dev/null 2>&1; then
  echo '{"verdict": "could-not-run", "reason": "python3 not found"}' >&2
  exit 2
fi
exec python3 "$script_dir/loadtest_ladder.py" "$@"
