#!/bin/bash
# Let Gravity Wait Mission Control — double-click me.
#
# Starts the little program that gathers your dashboard's answers (if it is not
# already running) and opens the page in your browser. Safe to double-click as
# many times as you like; it will not start a second copy.
#
# You can drag this file to your Desktop — it works from anywhere, because it
# finds the project by following its own symlink/path back home. If you MOVE
# (rather than copy) it out of the project, set TARSIEGE_HOME first.
#
# To stop it: close the browser tab and run `pkill -f mission_control.py`, or
# just leave it — it costs nothing.
#
# bash 3.2 compatible (macOS ships 3.2). Exit: 0 ok · 2 could not run.

set -u

PORT="${TARSIEGE_MC_PORT:-8137}"
URL="http://127.0.0.1:${PORT}/"

# --- find the dashboard, following one level of symlink -----------------------
self="$0"
if [ -L "$self" ]; then
  target="$(readlink "$self")"
  case "$target" in
    /*) self="$target" ;;
    *)  self="$(dirname "$self")/$target" ;;
  esac
fi
here="$(cd "$(dirname "$self")" && pwd -P)"

if [ -n "${TARSIEGE_HOME:-}" ] && [ -f "$TARSIEGE_HOME/Tools/dashboard/mission_control.py" ]; then
  here="$TARSIEGE_HOME/Tools/dashboard"
fi

script="$here/mission_control.py"
if [ ! -f "$script" ]; then
  echo ""
  echo "  Couldn't find the dashboard program."
  echo "  Expected it at: $script"
  echo ""
  echo "  If you moved this launcher out of the Let Gravity Wait project, run this once:"
  echo "     export TARSIEGE_HOME=/path/to/Tarsiege-URP"
  echo ""
  read -r -p "  Press return to close." _ || true
  exit 2
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo ""
  echo "  This Mac has no python3, which the dashboard needs."
  echo "  Ask Claude to install it — one command, nothing to decide."
  echo ""
  read -r -p "  Press return to close." _ || true
  exit 2
fi

log_dir="$(cd "$here/../.." && pwd -P)/Artifacts/dashboard"
mkdir -p "$log_dir" 2>/dev/null || log_dir="/tmp"
log="$log_dir/mission-control.log"

# --- already running? ---------------------------------------------------------
already=0
if command -v curl >/dev/null 2>&1; then
  curl -s -o /dev/null -m 2 "${URL}healthz" && already=1
fi

if [ "$already" -eq 1 ]; then
  echo "  Mission Control is already running. Opening it."
else
  echo "  Starting Mission Control…"
  nohup python3 "$script" --port "$PORT" --no-browser >>"$log" 2>&1 &
  # Wait (up to ~10s) for it to answer before opening the browser, so the
  # owner never sees a "can't connect" page.
  i=0
  while [ "$i" -lt 40 ]; do
    if command -v curl >/dev/null 2>&1; then
      curl -s -o /dev/null -m 1 "${URL}healthz" && break
    else
      sleep 0.25
      break
    fi
    sleep 0.25
    i=$((i + 1))
  done
fi

open "$URL" 2>/dev/null || echo "  Open this in your browser: $URL"

echo ""
echo "  Let Gravity Wait Mission Control -> $URL"
echo "  It keeps running in the background; you can close this window."
echo "  (Notes for the curious live in $log)"
echo ""
exit 0
