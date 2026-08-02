#!/bin/sh
# rg-shim.sh — a real-argv0 ripgrep for tools that refuse to run without one.
#
# This Mac has no system ripgrep, but Claude Code's CLI multiplexes as rg when
# ARGV0=rg. check-simulation-boundary.sh (§C9 A2 gate) honors RG=<path>, so:
#
#   RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh
#
# Falls through to a PATH rg when the Claude binary is absent (e.g. CI, where
# the workflow installs real ripgrep and this shim is unnecessary).
CLAUDE_BIN="${CLAUDE_CODE_EXECPATH:-/Users/koshy/.local/bin/claude}"
if [ -x "$CLAUDE_BIN" ]; then
  exec env ARGV0=rg "$CLAUDE_BIN" "$@"
fi
exec rg "$@"
