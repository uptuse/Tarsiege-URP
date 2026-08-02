#!/usr/bin/env bash
# bisect/run.sh — `git bisect run` adapter for any Tarsiege verdict tool.
#
# Every wave-1/2 tool speaks exit 0 pass · 1 fail · 2 could-not-run. git
# bisect wants 0 good · 1-124 bad · 125 skip; this adapter maps 2→125 so a
# commit where the oracle cannot run is SKIPPED instead of blamed.
#
#   git bisect start <bad> <good>
#   git bisect run Tools/bisect/run.sh python3 Tools/testledger/reddiff.py --mode EditMode
#   git bisect run Tools/bisect/run.sh Tools/unity-batch.sh RunSmoke
#
# SAFETY: bisect checks out commits — never run it in the primary worktree
# while it carries uncommitted work. This adapter refuses on a dirty tree;
# use a dedicated worktree (git worktree add ../Tarsiege-bisect <bad>).
#
# exit: oracle's 0/1 passed through · 125 for oracle exit 2 · 2 usage/refusal
# (outside bisect, 2 keeps the "could-not-run = failure" convention).

set -u
set -o pipefail

if (($# < 1)); then
  echo "usage: Tools/bisect/run.sh <oracle command...>" >&2
  exit 2
fi

if [[ -n "$(git status --porcelain 2>/dev/null | grep -v '^??')" ]]; then
  echo "{\"verdict\":\"refused\",\"message\":\"working tree has modified files; bisect would clobber them — use a dedicated worktree\"}"
  exit 2
fi

"$@"
oracle_exit=$?

case "$oracle_exit" in
  0) exit 0 ;;
  2) echo "bisect-adapter: oracle could not run (exit 2) -> skip (125)" >&2
     exit 125 ;;
  *) exit 1 ;;
esac
