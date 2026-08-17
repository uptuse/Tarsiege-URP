#!/usr/bin/env bash
# Bash 3.2 entry point for publishing the client zips on the live server's nginx.
# All logic lives in host_downloads.py (stdlib-only); this just dispatches.
#
# usage:
#   Tools/infra/host-downloads.sh push [--sha SHA] [--dry-run]
#   Tools/infra/host-downloads.sh urls [--sha SHA]
#   Tools/infra/host-downloads.sh list
#   Tools/infra/host-downloads.sh --self-test
#
# The zips come from Tools/release/package-clients.sh (Artifacts/dist/<sha>/) and
# land on the box under /downloads/<sha>/, served by the same nginx that fronts
# the registry -- Tools/infra/serve-downloads.md, cheapest option.
#
# exit: 0 pass · 1 fail (upload or verification failed) · 2 could-not-run
#       (no config, no zips, only one platform packaged, no public address)
#       · 64 bad usage.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"

if [ "$#" -eq 0 ]; then
  sed -n '2,18p' "$0" >&2
  exit 64
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo '{"verdict": "could-not-run", "reason": "python3 not found"}' >&2
  exit 2
fi

exec python3 "$script_dir/host_downloads.py" "$@"
