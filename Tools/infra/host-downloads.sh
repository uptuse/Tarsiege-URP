#!/usr/bin/env bash
# Bash 3.2 entry point for publishing the client zips where players can get them.
# All logic lives in host_downloads.py (stdlib-only); this just dispatches.
#
# usage:
#   Tools/infra/host-downloads.sh push [--sha SHA] [--bucket NAME] [--dry-run]
#   Tools/infra/host-downloads.sh urls [--sha SHA]
#   Tools/infra/host-downloads.sh list
#   Tools/infra/host-downloads.sh push --on-server        # the old, F5-warned path
#   Tools/infra/host-downloads.sh --self-test
#
# The zips come from Tools/release/package-clients.sh (Artifacts/dist/<sha>/) and
# go, by default, to a Cloud Storage bucket (DOWNLOADS_BUCKET in live.env, or one
# derived from PROJECT_ID). --on-server puts them back on the game VM's nginx,
# which shares a network card with the match: ~1 GB per player, on the same link
# the game needs. See F5 in docs/proposed/PLAN_PRESSURE_TEST.md.
#
# exit: 0 pass · 1 fail (upload or verification failed) · 2 could-not-run
#       (no config, no zips, only one platform packaged, no usable destination)
#       · 64 bad usage.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"

if [ "$#" -eq 0 ]; then
  sed -n '2,20p' "$0" >&2
  exit 64
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo '{"verdict": "could-not-run", "reason": "python3 not found"}' >&2
  exit 2
fi

exec python3 "$script_dir/host_downloads.py" "$@"
