#!/usr/bin/env bash
# Read-only verification of the isolated proposal. Tests create and remove their own
# temporary modeled-v11 trees; no test points the proposed apply script at the repo.
set -eu

here="$(cd "$(dirname "$0")" && pwd -P)"
repo="$(cd "$here/../../.." && pwd -P)"
cd "$repo"
export PYTHONDONTWRITEBYTECODE=1

python3 -m unittest discover \
  -s docs/proposed/phase-d9-approval-v12/tests \
  -p 'test_*.py' -v
