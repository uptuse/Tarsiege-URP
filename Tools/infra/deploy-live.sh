#!/usr/bin/env bash
# Bash 3.2 entry point for the LIVE Let Gravity Wait community server.
# All logic lives in deploy_live.py (stdlib-only); this just dispatches.
#
# This is the automation of docs/SERVER_OPS_RUNBOOK.md. It is NOT gcp-vm.sh --
# that one makes a throwaway 32-vCPU load-test box and deletes it the same day.
#
# usage:
#   Tools/infra/deploy-live.sh create|provision|push|install|status|update|logs|delete [--dry-run]
#   Tools/infra/deploy-live.sh health                       # is the server up? (503 = no)
#   Tools/infra/deploy-live.sh render [--print server-unit|registry-unit|nginx|logrotate|
#                                              watchdog-script|watchdog-unit|watchdog-timer]
#   Tools/infra/deploy-live.sh udp-probe --host H --port 7979
#   Tools/infra/deploy-live.sh --self-test
#
# first time, in order:
#   cp Tools/infra/live.env.example Tools/infra/live.env   # fill in the owner decisions
#   Tools/infra/deploy-live.sh create --dry-run            # read it before you run it
#   Tools/infra/deploy-live.sh create
#   # paste the printed IP into live.env (PUBLIC_ADDRESS, REGISTRY_URL)
#   Tools/infra/deploy-live.sh provision
#   Tools/infra/deploy-live.sh push
#   Tools/infra/deploy-live.sh install
#   Tools/infra/deploy-live.sh status
#
# exit: 0 pass · 1 fail (a live command exited non-zero, or a probe came back
#       negative) · 2 could-not-run (bad config, poisoned value, missing template
#       placeholder) · 64 bad usage.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"

if [ "$#" -eq 0 ]; then
  sed -n '2,28p' "$0" >&2
  exit 64
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo '{"verdict": "could-not-run", "reason": "python3 not found"}' >&2
  exit 2
fi

exec python3 "$script_dir/deploy_live.py" "$@"
