#!/usr/bin/env bash

# One uninterrupted multi-hour session, not N short smoke sessions.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
exec python3 "$script_dir/orchestrate.py" soak "$@"
