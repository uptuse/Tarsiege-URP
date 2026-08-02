#!/usr/bin/env bash
#
# stage-proposals.sh — copy the .proposed candidates in this directory into a scratch
# tree with their real names, so they can be RUN without touching the repository.
#
# This is the only file here without a .proposed suffix, because it is the thing that
# lets you evaluate the ones that have it. It writes nothing inside the repository.
#
# Every candidate under docs/proposed/phase-efg-release/ is named for its target path on
# adoption. `<bundle>/<name>.proposed` becomes `<staging>/Tools/release/<name>`, except
# where a MAPPING line below says otherwise — the identity service belongs beside the
# registry service, not under Tools/release, because the two are separately deployable
# and a shared parent is a coupling nobody chose.
#
# Usage:
#   Tools/../docs/proposed/phase-efg-release/stage-proposals.sh [--out DIR] [--run]
#
#     --out DIR   staging root (default: a fresh mktemp -d, printed on exit)
#     --run       after staging, run every locally-provable check and the unit tests
#     --link      symlink the real Tools/ and docs/ into the staging tree, so a candidate
#                 that reads Tools/wire/schema/ or Assets/ sees the real thing
#
# Exit codes:  0  staged (and, with --run, every check that could run passed)
#              1  a staged check reported findings
#              2  staging itself failed, or a check could not run
#
# Conventions borrowed deliberately from Tools/build-multiplayer.sh: set -u, pipefail,
# exit 64 on a usage error, and no `set -e` — every failure is checked where it happens
# rather than aborting somewhere the message is unhelpful.

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--out DIR] [--run] [--link]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/../../.." && pwd -P)"
out_dir=""
do_run=false
do_link=false

while (($# > 0)); do
  case "$1" in
    --out)  (($# >= 2)) || { usage; exit 64; }; out_dir="$2"; shift 2 ;;
    --run)  do_run=true; shift ;;
    --link) do_link=true; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

if [[ -z "$out_dir" ]]; then
  out_dir="$(mktemp -d "${TMPDIR:-/tmp}/tarsiege-efg-staging.XXXXXX")" || exit 2
fi
if [[ "$out_dir" != /* ]]; then out_dir="$PWD/$out_dir"; fi

# Refuse to stage inside the repository. The whole point is that these candidates are not
# adopted; staging them into Tools/ by accident is the one outcome that would make that
# false, and a --out typo is exactly how it would happen.
case "$out_dir" in
  "$project_root"|"$project_root"/*)
    echo "refusing to stage inside the repository: $out_dir" >&2
    echo "these candidates are deliberately not adopted; stage them elsewhere" >&2
    exit 2
    ;;
esac

mkdir -p "$out_dir/Tools/release" "$out_dir/Tools/services/identity" \
         "$out_dir/Tools/scale" "$out_dir/docs" || exit 2

# MAPPING — source subdirectory to staged destination.
stage_to() {
  case "$1" in
    R4-registry-identity/identity) echo "Tools/services/identity" ;;
    R5-bandwidth-scale)            echo "Tools/scale" ;;
    *)                             echo "Tools/release" ;;
  esac
}

staged=0
while IFS= read -r src; do
  rel="${src#"$script_dir"/}"
  sub="$(dirname "$rel")"
  base="$(basename "$src" .proposed)"
  case "$base" in
    *.md) dest_dir="$out_dir/docs" ;;
    *)    dest_dir="$out_dir/$(stage_to "$sub")" ;;
  esac
  mkdir -p "$dest_dir" || exit 2
  cp "$src" "$dest_dir/$base" || exit 2
  case "$base" in *.sh|*.py) chmod +x "$dest_dir/$base" ;; esac
  staged=$((staged + 1))
done < <(find "$script_dir" -name '*.proposed' -type f | sort)

# Non-.proposed docs (runbooks, the README, the scope statements) are ordinary files and
# are copied as-is so runbook_lint.py can read them where it expects them.
while IFS= read -r src; do
  cp "$src" "$out_dir/docs/$(basename "$src")" || exit 2
done < <(find "$script_dir" -name '*.md' -type f | sort)

if [[ "$do_link" == true ]]; then
  # A candidate that reads the real wire registry, the real asmdefs or the real
  # boundary tables needs them present. Symlinks, not copies: a copy would go stale
  # inside one run, and a stale input is the failure mode every one of these tools is
  # built to refuse.
  for real in Tools/wire Tools/boundary Tools/evidence Tools/services/registry \
              Assets ProjectSettings Packages; do
    if [[ -e "$project_root/$real" ]]; then
      mkdir -p "$out_dir/$(dirname "$real")"
      ln -sfn "$project_root/$real" "$out_dir/$real" || exit 2
    fi
  done
fi

echo "staged $staged candidate(s) into: $out_dir"

if [[ "$do_run" != true ]]; then
  exit 0
fi

echo
echo "== unit tests =================================================================="
test_status=0
if compgen -G "$out_dir/Tools/release/test_*.py" >/dev/null; then
  ( cd "$out_dir/Tools/release" \
    && python3 -m unittest discover -s . -t . -p 'test_*.py' -v ) || test_status=1
fi
if compgen -G "$out_dir/Tools/services/identity/test_*.py" >/dev/null; then
  ( cd "$out_dir/Tools/services" \
    && python3 -m unittest discover -s . -t . -p 'test_*.py' -v ) || test_status=1
fi

echo
echo "== locally-provable checks against the real tree ==============================="
echo "   (these read the repository and write nothing into it)"
check_status=0
run_check() {
  local label="$1"; shift
  echo
  echo "-- $label"
  "$@"
  local rc=$?
  case "$rc" in
    0) echo "   -> pass (exit 0)" ;;
    1) echo "   -> FINDINGS (exit 1)"; check_status=1 ;;
    *) echo "   -> COULD NOT RUN (exit $rc)"; check_status=2 ;;
  esac
  return 0
}

run_check "gate ledger closure" \
  python3 "$out_dir/Tools/release/gate_ledger.py" \
    --ledger "$out_dir/Tools/release/release-gates.tsv" --summary

if [[ -x "$out_dir/Tools/release/check-server-strip.sh" ]]; then
  run_check "dedicated-server stripping (assemblies + symbols)" \
    "$out_dir/Tools/release/check-server-strip.sh" \
      --root "$project_root" \
      --policy "$out_dir/Tools/release/server-strip-policy.tsv"
fi

if [[ -x "$out_dir/Tools/release/version-gate.sh" ]]; then
  run_check "version compatibility gate (dry, against the recorded fleet)" \
    "$out_dir/Tools/release/version-gate.sh" \
      --root "$project_root" \
      --fleet "$out_dir/Tools/release/fleet-versions.tsv" --dry-run
fi

if [[ -f "$out_dir/Tools/release/artifact_hygiene.py" ]]; then
  run_check "artifact hygiene (tree scan)" \
    python3 "$out_dir/Tools/release/artifact_hygiene.py" --tree --root "$project_root"
fi

if [[ -f "$out_dir/Tools/release/runbook_lint.py" ]]; then
  run_check "runbook lint" \
    python3 "$out_dir/Tools/release/runbook_lint.py" \
      --runbooks "$out_dir/docs" \
      --ledger "$out_dir/Tools/release/release-gates.tsv" \
      --root "$project_root"
fi

if [[ -f "$out_dir/Tools/release/phase_g_audit.py" ]]; then
  run_check "Phase G audit (ship verdict)" \
    python3 "$out_dir/Tools/release/phase_g_audit.py" \
      --ledger "$out_dir/Tools/release/release-gates.tsv" --ship
fi

echo
if ((test_status != 0)); then
  echo "unit tests FAILED"
  exit 1
fi
case "$check_status" in
  0) echo "every staged check passed"; exit 0 ;;
  1) echo "staged checks reported findings (exit 1) — read them; several are SUPPOSED to"
     echo "fail against the current tree, and the README says which"
     exit 1 ;;
  *) echo "a staged check could not run (exit 2)"; exit 2 ;;
esac
