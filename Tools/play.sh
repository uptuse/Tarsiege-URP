#!/usr/bin/env bash
# Launch the built macOS client with the developer gates ON.
#
# Why this exists: the gun feel-test harness, the perf readout and everything else
# behind DevHud only appear when the player is started with -devhud (or with
# TARSIEGE_DEV_HUD=1). Double-clicking Tarsiege.app satisfies neither, so the whole
# harness is silently absent — which has already been reported once as "the gun forge
# has completely disappeared". The flag is not discoverable from the app; this script
# is where it lives.
#
# Usage:
#   Tools/play.sh                 # dev gates on
#   Tools/play.sh -perfhud        # extra args are passed through to the player
#   TARSIEGE_PLAY_BRIDGE=1 Tools/play.sh
#
# Exit: 0 launched · 2 could-not-run (no build present).
set -euo pipefail

project_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# Two builders, two output paths: PlayerBuilder writes Builds/Mac, while the MCP
# manage_build tool writes Builds/StandaloneOSX and ignores the path it is given.
# Launching the stale one silently shows yesterday's work, so take the newer binary
# rather than trusting either location.
app="$project_root/Builds/Mac/Tarsiege.app"
alt="$project_root/Builds/StandaloneOSX/Tarsiege.app"
if [[ -x "$alt/Contents/MacOS/Tarsiege" ]] &&
   { [[ ! -x "$app/Contents/MacOS/Tarsiege" ]] ||
     [[ "$alt/Contents/MacOS/Tarsiege" -nt "$app/Contents/MacOS/Tarsiege" ]]; }; then
  app="$alt"
fi

if [[ ! -d "$app" ]]; then
  echo "{\"verdict\": \"tool-error\", \"message\": \"no build at $app — run Tools/unity-batch.sh Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient first\"}"
  exit 2
fi

# Newer than every script and Resources asset? Only a hint: a stale build is a real
# and repeated source of "my change did nothing", but it is not this script's job to
# refuse. Report and continue.
newer="$(find "$project_root/Assets/Scripts" "$project_root/Assets/Resources" \
           -type f -newer "$app/Contents/MacOS/Tarsiege" 2>/dev/null | grep -v '\.meta$' | head -1 || true)"
[[ -n "$newer" ]] && echo "note: build is older than $(basename "$newer") — consider rebuilding" >&2

open "$app" --args -devhud "$@"
echo "{\"verdict\": \"launched\", \"app\": \"$app\", \"args\": \"-devhud $*\"}"
