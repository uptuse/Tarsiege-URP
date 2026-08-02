#!/bin/sh
# Run the evidence-lane suite. Portable Python 3, standard library only, no Unity.
#
# Exit 0 = every test passed and the shipped registries validate.
#
# Two things worth knowing before reading a green result:
#
#   * The reproduction tests against Artifacts/multiplayer-b1-final-20260801-r7 SKIP
#     when that artifact is absent — it is untracked, so a fresh clone has no copy.
#     `--require-archive` turns that skip into a failure, which is what CI should use
#     on a runner that restores the artifact. The committed fixture under
#     fixtures/b1-mini/ exercises the same extraction either way, so a skip narrows
#     the evidence rather than removing it.
#   * The registries are validated by the suite AND by registry.py's own entry point,
#     which is what Tools/check-simulation-boundary.sh will call once A2-010/A2-011
#     land. Running both keeps the library and the gate honest about agreeing.

set -eu

here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
root=$(CDPATH= cd -- "$here/../.." && pwd)
archive="$root/Artifacts/multiplayer-b1-final-20260801-r7"
require_archive=false

for arg in "$@"; do
    case "$arg" in
        --require-archive) require_archive=true ;;
        *) printf 'usage: %s [--require-archive]\n' "$0" >&2; exit 64 ;;
    esac
done

if [ "$require_archive" = true ] && [ ! -d "$archive" ]; then
    printf 'run-tests: --require-archive was given, but the archived B1 matrix is absent\n' >&2
    printf '  expected: %s\n' "$archive" >&2
    exit 1
fi

if [ ! -d "$archive" ]; then
    printf 'run-tests: note — %s is absent; the B1 reproduction tests will skip.\n' \
        "Artifacts/multiplayer-b1-final-20260801-r7" >&2
fi

python3 -m unittest discover \
    --start-directory "$here" --top-level-directory "$here" --pattern 'test_*.py'

python3 "$here/registry.py" --root "$root"
