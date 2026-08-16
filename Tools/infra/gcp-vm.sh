#!/usr/bin/env bash
# Bash 3.2 entry point for the GCP load-test VM lifecycle.
# All logic lives in gcp_vm.py (stdlib-only); this just dispatches.
#
# usage:
#   Tools/infra/gcp-vm.sh create|provision|push|run|fetch|delete|status [--dry-run] [...]
#   Tools/infra/gcp-vm.sh cost-estimate [--machine-type NAME] [--hours N]
#   Tools/infra/gcp-vm.sh --self-test
#
# exit: 0 pass · 1 fail (a live command exited non-zero) · 2 could-not-run.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
if ! command -v python3 >/dev/null 2>&1; then
  echo '{"verdict": "could-not-run", "reason": "python3 not found"}' >&2
  exit 2
fi
exec python3 "$script_dir/gcp_vm.py" "$@"
