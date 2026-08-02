#!/usr/bin/env bash

# Bash 3.2 wrapper; all validation and process accounting live in orchestrate.py.
set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
exec python3 "$script_dir/orchestrate.py" scale "$@"
