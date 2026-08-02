#!/usr/bin/env bash

set -u
set -o pipefail

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
export PYTHONDONTWRITEBYTECODE=1
exec python3 -m unittest discover -s "$script_dir" -p 'test_*.py' -v
