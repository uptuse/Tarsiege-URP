#!/usr/bin/env bash
#
# package-clients.sh — turn Builds/ into the two zips you actually hand to people.
#
# WHAT IT MAKES
#   Artifacts/dist/<sha>/Let-Gravity-Wait-Mac.zip       from Builds/Mac/Let Gravity Wait.app
#   Artifacts/dist/<sha>/Let-Gravity-Wait-Windows.zip   from Builds/Windows64/
#   Both carry a BUILD_INFO.txt beside the game, holding the commit, the commit date,
#   the packaging date and the protocol version parsed out of the source tree.
#
# WHY IT REFUSES SO MUCH
#   A Let Gravity Wait client and the server it dials compare a content hash and a protocol
#   version at the door (Networking/Bootstrap/ConnectionApprovalGate.cs — a 34-byte
#   approval payload). A client built from a different tree than the server is refused,
#   by design, with `content_hash_mismatch` or `protocol_version_mismatch`. So a zip is
#   only useful if you can say WHICH tree it came from, and you cannot say that about a
#   tree with uncommitted source changes in it. Hence:
#
#     * missing Builds/Mac/Let Gravity Wait.app or Builds/Windows64/  -> exit 2
#     * uncommitted or untracked files under Assets/Scripts   -> exit 2
#     * both platforms are required, always                   -> no --only flag
#
#   That last one is deliberate. The single most likely go-live mistake is shipping a
#   freshly built Mac zip alongside last week's Windows zip; a flag that made it easy
#   would be a flag that made that mistake easy.
#
#   The dirty check covers Assets/Scripts, not the whole tree, because that is what
#   feeds the content hash. Art, prefabs and docs being dirty does not change what the
#   approval gate compares. This is a narrow honesty check, not a clean-tree check.
#
# MACOS BUNDLES
#   Never `zip -r` a .app. Finder's Compress and plain zip both mangle bundles (symlinks
#   in Contents/Frameworks, resource forks, the executable bit). `ditto -c -k
#   --sequesterRsrc --keepParent` is the only correct way, and this script uses it.
#
# EXIT CODES
#   0  both zips written and verified
#   1  a zip was produced but did not verify (bundle or executable missing inside it)
#   2  could not run — missing build, dirty source tree, missing tool, unparseable version
#   64 bad usage
#
# USAGE
#   Tools/release/package-clients.sh [options]
#     --root DIR         repository root (default: the repo this script lives in)
#     --builds-dir DIR   where the players are (default: <root>/Builds)
#     --out-dir DIR      where the zips go (default: <root>/Artifacts/dist/<sha>)
#     --primitives FILE  source of the protocol version
#                        (default: <root>/Assets/Scripts/Simulation/SimulationPrimitives.cs)
#     --force            overwrite an existing output directory for this sha
#     --self-test        run offline fixtures, including planted failures, and exit
#
# Output is one JSON object on stdout with a top-level "verdict"; refusals also print a
# human sentence on stderr.

set -u
set -o pipefail

TOOL="package-clients.sh"

usage() {
  echo "usage: $0 [--root DIR] [--builds-dir DIR] [--out-dir DIR] [--primitives FILE]" >&2
  echo "          [--force] [--self-test]" >&2
}

# ---------------------------------------------------------------------------------
# JSON emission. Small enough to hand-roll; no python dependency for the happy path.
# ---------------------------------------------------------------------------------
json_escape() {
  printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/	/\\t/g'
}

bail() {
  # bail <exit-code> <verdict> <reason>
  local code="$1" verdict="$2" reason="$3"
  echo "$TOOL: $verdict: $reason" >&2
  printf '{\n  "verdict": "%s",\n  "tool": "%s",\n  "reason": "%s"\n}\n' \
    "$verdict" "$TOOL" "$(json_escape "$reason")"
  exit "$code"
}

cannot_run() { bail 2 "could-not-run" "$1"; }
fail()       { bail 1 "fail" "$1"; }

# ---------------------------------------------------------------------------------
# Arguments
# ---------------------------------------------------------------------------------
script_dir="$(cd "$(dirname "$0")" && pwd -P)"
script_self="$script_dir/$(basename "$0")"

root=""
builds_dir=""
out_dir=""
primitives=""
force=false
self_test=false

while (($# > 0)); do
  case "$1" in
    --root)       (($# >= 2)) || { usage; exit 64; }; root="$2"; shift 2 ;;
    --builds-dir) (($# >= 2)) || { usage; exit 64; }; builds_dir="$2"; shift 2 ;;
    --out-dir)    (($# >= 2)) || { usage; exit 64; }; out_dir="$2"; shift 2 ;;
    --primitives) (($# >= 2)) || { usage; exit 64; }; primitives="$2"; shift 2 ;;
    --force)      force=true; shift ;;
    --self-test)  self_test=true; shift ;;
    -h|--help)    usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

if [ -z "$root" ]; then
  root="$(cd "$script_dir/../.." && pwd -P)"
fi

# ---------------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------------
sha256_of() {
  if command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "$1" | awk '{print $1}'
  elif command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | awk '{print $1}'
  else
    return 1
  fi
}

bytes_of() {
  # BSD and GNU stat disagree about everything except this fallback.
  wc -c < "$1" | tr -d ' '
}

# Parses `public const ushort Version = N;` and refuses on anything but exactly one hit.
# A second declaration, or none, means the shape of the file changed and this parse is
# no longer reading what it thinks it is reading — that is a refusal, not a guess.
parse_protocol_version() {
  local file="$1" hits count
  [ -f "$file" ] || return 2
  hits="$(grep -Eo 'const[[:space:]]+ushort[[:space:]]+Version[[:space:]]*=[[:space:]]*[0-9]+' "$file" || true)"
  [ -n "$hits" ] || return 2
  count="$(printf '%s\n' "$hits" | grep -c .)"
  [ "$count" -eq 1 ] || return 2
  printf '%s' "$hits" | grep -Eo '[0-9]+$'
}

# ---------------------------------------------------------------------------------
# The run
# ---------------------------------------------------------------------------------
run_package() {
  [ -d "$root" ] || cannot_run "root is not a directory: $root"

  [ -z "$builds_dir" ] && builds_dir="$root/Builds"
  [ -z "$primitives" ] && primitives="$root/Assets/Scripts/Simulation/SimulationPrimitives.cs"

  command -v git   >/dev/null 2>&1 || cannot_run "git not found"
  command -v ditto >/dev/null 2>&1 || cannot_run \
    "ditto not found — macOS .app bundles cannot be zipped correctly without it, and a plain zip of a bundle is a broken download, not a smaller one"
  command -v zip   >/dev/null 2>&1 || cannot_run "zip not found"
  command -v unzip >/dev/null 2>&1 || cannot_run "unzip not found (used to verify what was written)"
  sha256_of "$script_self" >/dev/null 2>&1 || cannot_run "neither shasum nor sha256sum found"

  # --- identity of the tree -------------------------------------------------------
  git -C "$root" rev-parse --is-inside-work-tree >/dev/null 2>&1 \
    || cannot_run "not a git work tree: $root — a package with no commit behind it cannot be matched to a server"

  local sha_full sha commit_date branch
  sha_full="$(git -C "$root" rev-parse HEAD 2>/dev/null)" \
    || cannot_run "cannot read HEAD (no commits yet?)"
  sha="$(git -C "$root" rev-parse --short=12 HEAD)"
  commit_date="$(git -C "$root" show -s --format=%cI HEAD)"
  branch="$(git -C "$root" rev-parse --abbrev-ref HEAD 2>/dev/null || echo detached)"

  # --- content-hash honesty -------------------------------------------------------
  local dirty
  dirty="$(git -C "$root" status --porcelain -- Assets/Scripts 2>/dev/null)"
  if [ -n "$dirty" ]; then
    local n first
    n="$(printf '%s\n' "$dirty" | grep -c .)"
    first="$(printf '%s\n' "$dirty" | head -3 | tr '\n' ';')"
    cannot_run "Assets/Scripts has $n uncommitted change(s); a package built from an uncommitted tree cannot be reproduced or matched to a server. Commit or stash first. [$first]"
  fi

  # --- protocol version -----------------------------------------------------------
  local protocol
  protocol="$(parse_protocol_version "$primitives")" || cannot_run \
    "cannot read exactly one 'const ushort Version = N' from $primitives"

  # --- inputs ---------------------------------------------------------------------
  local mac_app win_dir
  mac_app="$builds_dir/Mac/Let Gravity Wait.app"
  win_dir="$builds_dir/Windows64"

  [ -d "$mac_app" ] || cannot_run "missing macOS player: $mac_app (build it with PlayerBuilder.BuildMacClient)"
  [ -x "$mac_app/Contents/MacOS/Let Gravity Wait" ] || cannot_run \
    "$mac_app has no executable at Contents/MacOS/Let Gravity Wait — that is a mangled or partial bundle, not a build"
  [ -d "$win_dir" ] || cannot_run "missing Windows player: $win_dir (build it with PlayerBuilder.BuildWindowsClient)"
  [ -f "$win_dir/LetGravityWait.exe" ] || cannot_run "missing $win_dir/LetGravityWait.exe"

  # --- output ---------------------------------------------------------------------
  [ -z "$out_dir" ] && out_dir="$root/Artifacts/dist/$sha"
  if [ -e "$out_dir" ] && [ "$force" != true ]; then
    cannot_run "$out_dir already exists; re-packaging one commit from a different tree is exactly the confusion this tool exists to prevent. Pass --force if you mean it."
  fi
  rm -rf "$out_dir" 2>/dev/null || true
  mkdir -p "$out_dir" || cannot_run "cannot create $out_dir"

  local stage
  stage="$(mktemp -d 2>/dev/null)" || cannot_run "cannot create a staging directory"
  trap 'rm -rf "$stage"' EXIT

  local packaged_at
  packaged_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

  write_build_info() {
    # write_build_info <destination-file> <platform>
    cat > "$1" <<EOF
Let Gravity Wait — build information
====================================

platform          $2
commit            $sha_full
commit date       $commit_date
branch            $branch
protocol version  $protocol
packaged (UTC)    $packaged_at

Everyone in a match must run a build made from THIS commit. The server checks the
protocol version and a hash of the game content when you connect; a copy built from
any other commit is refused at the door rather than allowed to desync the match.

If you were refused with a version or content message, you have an old download.
Ask whoever runs the server for the current one.
EOF
  }

  # --- macOS ----------------------------------------------------------------------
  local mac_stage="$stage/Let-Gravity-Wait-Mac"
  mkdir -p "$mac_stage"
  # `ditto <src> <dst>` (no -c) is the bundle-safe copy; cp -R loses the resource
  # forks and extended attributes that make a bundle launchable.
  ditto "$mac_app" "$mac_stage/Let Gravity Wait.app" \
    || cannot_run "ditto failed copying $mac_app into the staging directory"
  write_build_info "$mac_stage/BUILD_INFO.txt" "macOS (Apple silicon + Intel universal player)"

  local mac_zip="$out_dir/Let-Gravity-Wait-Mac.zip"
  ditto -c -k --sequesterRsrc --keepParent "$mac_stage" "$mac_zip" \
    || cannot_run "ditto failed writing $mac_zip"

  # --- Windows --------------------------------------------------------------------
  local win_stage="$stage/Let-Gravity-Wait-Windows"
  mkdir -p "$win_stage"
  # /. copies the CONTENTS of Windows64, so the zip holds
  # Let-Gravity-Wait-Windows/LetGravityWait.exe rather than an extra Windows64 layer.
  cp -R "$win_dir/." "$win_stage/" \
    || cannot_run "cannot copy $win_dir into the staging directory"
  write_build_info "$win_stage/BUILD_INFO.txt" "Windows x86-64"

  local win_zip="$out_dir/Let-Gravity-Wait-Windows.zip"
  # -X drops macOS-only attributes that mean nothing on Windows and confuse its
  # built-in extractor; -q keeps this tool's stdout pure JSON.
  ( cd "$stage" && zip -q -r -X "$win_zip" "Let-Gravity-Wait-Windows" ) \
    || cannot_run "zip failed writing $win_zip"

  # --- verify what was actually written -------------------------------------------
  # A zip that exists is not a zip that works. These two greps are the difference
  # between "the command returned 0" and "the bundle survived".
  local mac_listing win_listing
  mac_listing="$(unzip -l "$mac_zip" 2>/dev/null)" || fail "cannot list $mac_zip"
  printf '%s' "$mac_listing" | grep -q 'Let-Gravity-Wait-Mac/Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait' \
    || fail "$mac_zip does not contain Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait — the bundle did not survive packaging"
  printf '%s' "$mac_listing" | grep -q 'Let-Gravity-Wait-Mac/BUILD_INFO.txt' \
    || fail "$mac_zip does not contain BUILD_INFO.txt"

  win_listing="$(unzip -l "$win_zip" 2>/dev/null)" || fail "cannot list $win_zip"
  printf '%s' "$win_listing" | grep -q 'Let-Gravity-Wait-Windows/LetGravityWait.exe' \
    || fail "$win_zip does not contain LetGravityWait.exe"
  printf '%s' "$win_listing" | grep -q 'Let-Gravity-Wait-Windows/BUILD_INFO.txt' \
    || fail "$win_zip does not contain BUILD_INFO.txt"

  # --- report ---------------------------------------------------------------------
  local mac_bytes win_bytes mac_sum win_sum
  mac_bytes="$(bytes_of "$mac_zip")"; win_bytes="$(bytes_of "$win_zip")"
  mac_sum="$(sha256_of "$mac_zip")";  win_sum="$(sha256_of "$win_zip")"

  cat <<EOF
{
  "verdict": "pass",
  "tool": "$TOOL",
  "commit": "$sha_full",
  "commit_short": "$sha",
  "commit_date": "$commit_date",
  "branch": "$(json_escape "$branch")",
  "protocol_version": $protocol,
  "packaged_at": "$packaged_at",
  "out_dir": "$(json_escape "$out_dir")",
  "packages": [
    {
      "name": "Let-Gravity-Wait-Mac.zip",
      "platform": "macos",
      "path": "$(json_escape "$mac_zip")",
      "bytes": $mac_bytes,
      "sha256": "$mac_sum"
    },
    {
      "name": "Let-Gravity-Wait-Windows.zip",
      "platform": "windows",
      "path": "$(json_escape "$win_zip")",
      "bytes": $win_bytes,
      "sha256": "$win_sum"
    }
  ]
}
EOF
  exit 0
}

# ---------------------------------------------------------------------------------
# Self-test: planted failures first, so green is worth something.
# Every fixture is a real throwaway git repository in a temp directory. Nothing here
# touches the working repository.
# ---------------------------------------------------------------------------------
run_self_test() {
  command -v git >/dev/null 2>&1 || cannot_run "self-test needs git"

  local base
  base="$(mktemp -d 2>/dev/null)" || cannot_run "cannot create a self-test directory"
  trap 'rm -rf "$base"' EXIT

  local passes=0 failures=0 lines=""

  note() {
    # note <name> <ok|BAD> <detail>
    lines="$lines  $2  $1 — $3"$'\n'
    if [ "$2" = "ok" ]; then passes=$((passes + 1)); else failures=$((failures + 1)); fi
  }

  make_fixture() {
    # make_fixture <name> <with-mac 0|1> <with-win 0|1> <good-version 0|1>
    local name="$1" with_mac="$2" with_win="$3" good_version="$4"
    local d="$base/$name"
    mkdir -p "$d/Assets/Scripts/Simulation"
    if [ "$good_version" = "1" ]; then
      cat > "$d/Assets/Scripts/Simulation/SimulationPrimitives.cs" <<'CS'
namespace Tarsiege.Simulation
{
    public static class SimulationProtocol
    {
        public const ushort Version = 99;
    }
}
CS
    else
      # Two declarations: the parse must refuse rather than pick one.
      cat > "$d/Assets/Scripts/Simulation/SimulationPrimitives.cs" <<'CS'
public static class A { public const ushort Version = 3; }
public static class B { public const ushort Version = 4; }
CS
    fi

    if [ "$with_mac" = "1" ]; then
      mkdir -p "$d/Builds/Mac/Let Gravity Wait.app/Contents/MacOS"
      mkdir -p "$d/Builds/Mac/Let Gravity Wait.app/Contents/Resources"
      printf '#!/bin/sh\necho let-gravity-wait\n' > "$d/Builds/Mac/Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait"
      chmod +x "$d/Builds/Mac/Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait"
      printf 'plist\n' > "$d/Builds/Mac/Let Gravity Wait.app/Contents/Info.plist"
    fi
    if [ "$with_win" = "1" ]; then
      mkdir -p "$d/Builds/Windows64/LetGravityWait_Data"
      printf 'MZ fake\n' > "$d/Builds/Windows64/LetGravityWait.exe"
      printf 'data\n' > "$d/Builds/Windows64/LetGravityWait_Data/level0"
    fi

    ( cd "$d" \
      && git init -q . \
      && printf '/Builds/\n/Artifacts/\n' > .gitignore \
      && git add -A \
      && git -c user.email=selftest@tarsiege -c user.name=selftest commit -q -m fixture \
    ) >/dev/null 2>&1 || return 1
    printf '%s' "$d"
  }

  expect() {
    # expect <name> <expected-exit> <root-dir> [extra args...]
    local name="$1" want="$2" dir="$3"; shift 3
    local out status
    out="$( "$script_self" --root "$dir" "$@" 2>/dev/null )"
    status=$?
    if [ "$status" -eq "$want" ]; then
      note "$name" "ok" "exit $status as expected"
    else
      note "$name" "BAD" "expected exit $want, got $status"
    fi
    printf '%s' "$out"
  }

  # 1. planted: no builds at all -> could-not-run
  local d
  d="$(make_fixture no-builds 0 0 1)" || cannot_run "self-test fixture creation failed"
  expect "planted: no builds" 2 "$d" >/dev/null

  # 2. planted: Mac only, Windows missing -> could-not-run (never a half-shipment)
  d="$(make_fixture mac-only 1 0 1)" || cannot_run "self-test fixture creation failed"
  expect "planted: Windows build missing" 2 "$d" >/dev/null

  # 3. planted: Windows only -> could-not-run
  d="$(make_fixture win-only 0 1 1)" || cannot_run "self-test fixture creation failed"
  expect "planted: macOS build missing" 2 "$d" >/dev/null

  # 4. planted: unparseable protocol version -> could-not-run
  d="$(make_fixture bad-version 1 1 0)" || cannot_run "self-test fixture creation failed"
  expect "planted: ambiguous protocol version" 2 "$d" >/dev/null

  # 5. planted: dirty Assets/Scripts -> could-not-run
  d="$(make_fixture dirty 1 1 1)" || cannot_run "self-test fixture creation failed"
  printf '// uncommitted\n' >> "$d/Assets/Scripts/Simulation/SimulationPrimitives.cs"
  expect "planted: dirty Assets/Scripts" 2 "$d" >/dev/null

  # 5b. planted: untracked file under Assets/Scripts -> could-not-run
  d="$(make_fixture untracked 1 1 1)" || cannot_run "self-test fixture creation failed"
  printf '// new\n' > "$d/Assets/Scripts/Simulation/Sneaky.cs"
  expect "planted: untracked Assets/Scripts file" 2 "$d" >/dev/null

  # 6. planted: mangled bundle (no executable inside the .app) -> could-not-run
  d="$(make_fixture mangled 1 1 1)" || cannot_run "self-test fixture creation failed"
  rm -f "$d/Builds/Mac/Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait"
  expect "planted: mangled .app bundle" 2 "$d" >/dev/null

  # 7. the green case
  d="$(make_fixture good 1 1 1)" || cannot_run "self-test fixture creation failed"
  local good_out
  good_out="$(expect "clean tree, both builds" 0 "$d")"

  if printf '%s' "$good_out" | grep -q '"verdict": "pass"'; then
    note "verdict is pass" "ok" "JSON carries verdict=pass"
  else
    note "verdict is pass" "BAD" "no pass verdict in output"
  fi
  if printf '%s' "$good_out" | grep -q '"protocol_version": 99'; then
    note "protocol version parsed" "ok" "read 99 out of the fixture source"
  else
    note "protocol version parsed" "BAD" "did not read the planted version"
  fi

  local gsha zips mac_zip
  gsha="$(git -C "$d" rev-parse --short=12 HEAD)"
  zips="$d/Artifacts/dist/$gsha"
  mac_zip="$zips/Let-Gravity-Wait-Mac.zip"
  if [ -f "$mac_zip" ] && [ -f "$zips/Let-Gravity-Wait-Windows.zip" ]; then
    note "both zips written" "ok" "$zips"
  else
    note "both zips written" "BAD" "expected two zips in $zips"
  fi
  # Capture before matching. `unzip … | grep -q` under `set -o pipefail` reports the
  # pipeline as failed: grep exits on the first hit, unzip takes SIGPIPE, and pipefail
  # surfaces unzip's death as the answer — so a SUCCESSFUL match reads as a failure.
  # This self-test found exactly that bug in itself on its first run; the packaging path
  # above avoids it the same way, by materialising the listing first.
  local listing info
  listing=""
  [ -f "$mac_zip" ] && listing="$(unzip -l "$mac_zip" 2>/dev/null || true)"
  if printf '%s' "$listing" | grep -q 'Let Gravity Wait.app/Contents/MacOS/Let Gravity Wait'; then
    note "bundle survived the zip" "ok" "executable present inside the archive"
  else
    note "bundle survived the zip" "BAD" "executable missing inside the archive"
  fi
  info=""
  [ -f "$mac_zip" ] && info="$(unzip -p "$mac_zip" 'Let-Gravity-Wait-Mac/BUILD_INFO.txt' 2>/dev/null || true)"
  if printf '%s' "$info" | grep -q 'protocol version  99'; then
    note "BUILD_INFO embedded" "ok" "commit + protocol version inside the zip"
  else
    note "BUILD_INFO embedded" "BAD" "BUILD_INFO.txt missing or wrong inside the zip"
  fi

  # 8. re-running the same sha must refuse without --force, and accept with it
  expect "re-package refuses without --force" 2 "$d" >/dev/null
  expect "re-package accepts --force" 0 "$d" --force >/dev/null

  local verdict code
  if [ "$failures" -eq 0 ]; then verdict="pass"; code=0; else verdict="fail"; code=1; fi

  printf '%s' "$lines" >&2
  printf '{\n  "verdict": "%s",\n  "tool": "%s",\n  "mode": "self-test",\n  "checks": %d,\n  "passed": %d,\n  "failed": %d\n}\n' \
    "$verdict" "$TOOL" "$((passes + failures))" "$passes" "$failures"
  exit "$code"
}

if [ "$self_test" = true ]; then
  run_self_test
fi
run_package
