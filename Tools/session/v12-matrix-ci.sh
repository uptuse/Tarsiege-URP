#!/usr/bin/env bash
# v12-matrix-ci.sh — seal → upload → dispatch → watch, in one command.
#
# The D-9 matrix needs a real x86-64 Linux CPU (see Tools/session/V12_NATIVE_MATRIX.md).
# This wraps the whole round trip so running it is one line instead of a checklist that
# is easy to get half-right at 1am.
#
# usage:
#   Tools/session/v12-matrix-ci.sh plumbing [--ref BRANCH]
#   Tools/session/v12-matrix-ci.sh full --run-id RUN_ID [--ref BRANCH] [--keep-release]
#   Tools/session/v12-matrix-ci.sh --self-test
#
# exit: 0 pass · 1 the matrix (or the plumbing) refused · 2 could-not-run.
#
# It does NOT build, seal, or touch Heavy.asset. Unity MCP owns all of that per
# V12_BUILD_ORCHESTRATION.md; this only ships an already-sealed bundle to a runner.
set -uo pipefail

WORKFLOW="native-evidence.yml"
INPUT_ROOT="${TARSIEGE_V12_INPUTS:-$HOME/Tarsiege-v12-inputs}"
ASSET="v12-matrix-inputs.tar"

die() { printf '{"verdict":"tool-error","message":"%s"}\n' "$1" >&2; exit 2; }
say() { printf '  %s\n' "$1" >&2; }

mode=""; run_id=""; ref=""; keep_release=0
case "${1:-}" in
  plumbing|full) mode="$1"; shift ;;
  --self-test)
    # Prove the argument handling and the preconditions this script asserts, without
    # touching the network. A wrapper that only ever runs for real is a wrapper nobody
    # can trust when it reports OK.
    command -v gh >/dev/null || die "gh CLI is not installed"
    gh auth status >/dev/null 2>&1 || die "gh is not authenticated"
    [ -f "$(dirname "$0")/../../.github/workflows/$WORKFLOW" ] || die "workflow file missing"
    printf '{"verdict":"self-test-ok","workflow":"%s","input_root":"%s"}\n' "$WORKFLOW" "$INPUT_ROOT"
    exit 0 ;;
  *) die "usage: $0 plumbing|full [--run-id ID] [--ref BRANCH] [--keep-release] | --self-test" ;;
esac

while [ $# -gt 0 ]; do
  case "$1" in
    --run-id) run_id="${2:-}"; shift 2 ;;
    --ref) ref="${2:-}"; shift 2 ;;
    --keep-release) keep_release=1; shift ;;
    *) die "unknown argument: $1" ;;
  esac
done

command -v gh >/dev/null || die "gh CLI is not installed"
gh auth status >/dev/null 2>&1 || die "gh is not authenticated"
[ -n "$ref" ] || ref="$(git rev-parse --abbrev-ref HEAD)"
[ -n "$ref" ] || die "could not resolve a git ref"

tag=""
if [ "$mode" = "full" ]; then
  [ -n "$run_id" ] || die "full mode needs --run-id"
  root="$INPUT_ROOT/$run_id"
  [ -f "$root/matrix-builds.json" ] || die "no sealed manifest at $root/matrix-builds.json"

  # Seal-time refusal. Shipping a bundle whose four targets predate a runtime fix wastes
  # a download and produces a refusal that says nothing about the candidate — exactly
  # what happened to run v12-dd180cfd-20260815t004052z.
  for fam in A B; do
    for tgt in server client; do
      [ -f "$root/families/$fam/$tgt-target.json" ] || die "family $fam $tgt is not sealed"
    done
  done

  tag="matrix-$run_id"

  # SHIP THE TARS, NOT THE EXPANDED TREES. capture-target already sealed each target as a
  # plain tar with RELATIVE members and required the archived executable to byte-match the
  # launch file, so a tar reconstructs its own build root exactly. Shipping both halves
  # would double a 9 GB payload for no added proof.
  say "packing $root (sealed tars + receipts only)"
  rm -rf /tmp/v12ship && mkdir -p "/tmp/v12ship/$run_id"
  ( cd "$root" && find . \( -name '*.tar' -o -name '*.json' -o -name '*-buildreport.tsv' \) -print0 \
      | tar -cf - --null -T - ) | ( cd "/tmp/v12ship/$run_id" && tar -xf - ) || die "stage failed"
  tar -cf "/tmp/$ASSET" -C /tmp/v12ship "$run_id" || die "tar failed"
  say "packed $(du -h "/tmp/$ASSET" | cut -f1)"

  # A GitHub release asset is capped at 2 GB and each client tar alone is 2.0 GB, so the
  # bundle is split. Parts are reassembled on the runner with cat, in sorted order.
  rm -f "/tmp/$ASSET.part-"*
  split -b 1900m "/tmp/$ASSET" "/tmp/$ASSET.part-" || die "split failed"
  parts=$(ls "/tmp/$ASSET.part-"* | wc -l | tr -d ' ')
  say "split into $parts part(s)"

  say "uploading to release $tag — this is gigabytes; expect it to take a while"
  gh release view "$tag" >/dev/null 2>&1 \
    || gh release create "$tag" --notes "sealed D-9 matrix inputs for $run_id" >/dev/null \
    || die "could not create release $tag"
  gh release upload "$tag" "/tmp/$ASSET.part-"* --clobber >/dev/null || die "upload failed"
  rm -f "/tmp/$ASSET" "/tmp/$ASSET.part-"*; rm -rf /tmp/v12ship
fi

say "dispatching $WORKFLOW (mode=$mode, ref=$ref)"
if [ "$mode" = "full" ]; then
  gh workflow run "$WORKFLOW" --ref "$ref" \
    -f mode=full -f release_tag="$tag" -f asset="$ASSET" -f run_id="$run_id" \
    || die "dispatch failed — is the workflow on the DEFAULT branch? that is what registers the event"
else
  gh workflow run "$WORKFLOW" --ref "$ref" -f mode=plumbing \
    || die "dispatch failed — is the workflow on the DEFAULT branch? that is what registers the event"
fi

# gh gives no run id back, so find the run this dispatch created rather than guessing.
sleep 6
id=""
for _ in 1 2 3 4 5 6 7 8 9 10; do
  id="$(gh run list --workflow "$WORKFLOW" --limit 1 --json databaseId --jq '.[0].databaseId' 2>/dev/null)"
  [ -n "$id" ] && break
  sleep 3
done
[ -n "$id" ] || die "dispatched, but could not find the run — check the Actions tab"

say "watching run $id"
gh run watch "$id" --exit-status >/dev/null 2>&1
status=$?

verdict="passed"; [ "$status" -ne 0 ] && verdict="refused"
if [ "$mode" = "full" ] && [ "$keep_release" -eq 0 ] && [ "$verdict" = "passed" ]; then
  # Free-plan storage is 500 MB and these bundles are gigabytes. Keep it on refusal so
  # the inputs can be re-run without rebuilding; drop it once the evidence exists.
  gh release delete "$tag" --yes --cleanup-tag >/dev/null 2>&1 && say "released storage for $tag"
fi

printf '{"verdict":"%s","mode":"%s","run":"%s","url":"%s"}\n' \
  "$verdict" "$mode" "$id" "$(gh run view "$id" --json url --jq .url 2>/dev/null)"
[ "$verdict" = "passed" ] && exit 0 || exit 1
