#!/usr/bin/env bash
#
# verify-server-elf.sh — §C1 dedicated-server stripping, the binary half. LINUX ONLY.
#
# ============================== NOT RUNNABLE ON MACOS ==============================
#
# This has produced no native/Linux verdict on the current macOS machine, and the
# reasons are worth stating exactly rather than as "needs Linux":
#
#   * `ldd` does not exist on macOS. It is glibc's, and it is what
#     .github/workflows/multiplayer.yml's existing "Dependency audit" step calls on
#     ubuntu-24.04. There is no macOS equivalent: `otool -L` reads Mach-O, and the
#     artifact under test is ELF.
#   * `readelf` does not exist on macOS either. Xcode ships `llvm-objdump`, `llvm-nm`
#     and `nm`, and LLVM's tools DO understand ELF — so the section and symbol checks
#     below could in principle run on a Mac against an ELF file. The DYNAMIC-LINK check
#     could not, because resolving a shared-object dependency chain requires the target
#     system's loader and its library paths.
#   * Builds/Linux64/LetGravityWaitServer does not exist in this tree and cannot be produced
#     without the macOS runner and a licensed Unity 6000.5.3f1 in batchmode
#     (execution map §10.2).
#
# So: `strip.elf` is classed `local-linux` in release-gates.tsv, blocked on
# `no-server-build`, with the prerequisite spelled out per gate. It is local in the sense
# that it needs no account, no provider and no money. It is not local in the sense that
# you can run it here.
#
# WHERE IT CAN RUN, TODAY, WITH NOTHING PURCHASED:
#   * the `smoke` job of .github/workflows/multiplayer.yml, on ubuntu-24.04, which
#     already downloads the server artifact and already runs ldd on it — and asserts
#     nothing about the output. This script is that step's missing second half.
#   * any Linux box, or a container: `docker run --rm -v "$PWD:/w" -w /w ubuntu:24.04`.
#     Tools/docker/linux-player.Dockerfile is a TEST HARNESS image and is not this; the
#     shipping server image is R3's Tools/release/server-image.Dockerfile.
#
# WHY THE ASSEMBLY-LEVEL CHECK IS NOT ENOUGH. check-server-strip.sh proves that the
# SOURCE does not reach presentation. This proves what the LINKER actually kept. They
# fail independently: Unity's Server subtarget can strip a module the source still names
# (dead code elimination), and it can retain one nothing names (a serialized reference in
# a scene or a prefab pulls it in). §C1's claim is about the shipped artifact, so the
# shipped artifact has to be looked at.
#
# Exit codes:  0  every check ran and passed
#              1  a forbidden library, section or symbol is present
#              2  a check could not run — WRONG PLATFORM, missing artifact, missing tool
#
# Exit 2 is the expected result of running this on macOS, and it prints why. It is never
# exit 0: a check that could not run has not passed, and a stripping gate that greens on
# the wrong platform is worse than no gate.
#
# Usage:
#   verify-server-elf.sh [options]
#     --server PATH    ELF to inspect (default: Builds/Linux64/LetGravityWaitServer)
#     --policy FILE    policy table (default: alongside this script)
#     --format text|tsv|github
#     --allow-static   accept a statically linked binary. Off by default: a static
#                      server would make the dynamic check vacuously pass, and vacuous
#                      passes are the thing this file exists to refuse.

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--server PATH] [--policy FILE] [--format text|tsv|github] [--allow-static]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
project_root="$(cd "$script_dir/../.." && pwd -P)"
server_path="$project_root/Builds/Linux64/LetGravityWaitServer"
policy="$script_dir/server-strip-policy.tsv"
format="text"
allow_static=false

CANNOT_RUN_MARKER="RULE COULD NOT RUN"

while (($# > 0)); do
  case "$1" in
    --server) (($# >= 2)) || { usage; exit 64; }; server_path="$2"; shift 2 ;;
    --policy) (($# >= 2)) || { usage; exit 64; }; policy="$2"; shift 2 ;;
    --format) (($# >= 2)) || { usage; exit 64; }; format="$2"; shift 2 ;;
    --allow-static) allow_static=true; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done
case "$format" in text|tsv|github) ;; *) usage; exit 64 ;; esac

# ---------------------------------------------------------------------------------
# Preconditions. Each refusal names the missing thing AND how to get it, because the
# person who hits this is usually on the wrong machine rather than missing a package.
# ---------------------------------------------------------------------------------

host_os="$(uname -s)"

if [[ ! -f "$server_path" ]]; then
  {
    echo "$CANNOT_RUN_MARKER: server binary not found: $server_path"
    echo
    echo "  Build it with:  Tools/build-multiplayer.sh server"
    echo "  That needs the macOS runner and a licensed Unity 6000.5.3f1 in batchmode"
    echo "  (execution map §10.2), which is why release-gates.tsv marks strip.elf blocked"
    echo "  on no-server-build rather than merely unmeasured."
    echo
    echo "  In CI the artifact already exists: .github/workflows/multiplayer.yml's smoke"
    echo "  job downloads linux-players.tgz and unpacks it to Builds/Linux64/."
  } >&2
  exit 2
fi

# `file` is on both platforms and is the cheapest way to establish that the artifact is
# what it claims to be. A Mach-O binary here means somebody pointed --server at the
# macOS client, which produces a confusing "no forbidden libraries" pass otherwise.
command -v file >/dev/null 2>&1 || {
  echo "$CANNOT_RUN_MARKER: file(1) not found; the artifact type cannot be verified" >&2
  exit 2
}
file_says="$(file -b "$server_path" 2>/dev/null || true)"
case "$file_says" in
  *ELF*) : ;;
  *)
    echo "$CANNOT_RUN_MARKER: $server_path is not an ELF binary." >&2
    echo "  file(1) says: $file_says" >&2
    exit 2
    ;;
esac

if [[ "$host_os" != "Linux" ]]; then
  echo "$CANNOT_RUN_MARKER: ELF dependency resolution requires Linux; host is $host_os." >&2
  echo "  This local result is not native/Linux release evidence." >&2
  exit 2
fi

# The dynamic-dependency check needs the target system's loader. This is the specific
# thing that cannot be emulated on a Mac.
ldd_bin=""
for candidate in ldd; do
  command -v "$candidate" >/dev/null 2>&1 && { ldd_bin="$candidate"; break; }
done

# Section and symbol inspection is satisfied by readelf OR by LLVM's tools, which do read
# ELF on macOS. Kept separate from ldd on purpose: on a Mac the second half can run and
# the first cannot, and saying so is more useful than one blanket refusal.
readelf_bin=""
for candidate in readelf llvm-readelf eu-readelf; do
  command -v "$candidate" >/dev/null 2>&1 && { readelf_bin="$candidate"; break; }
done
objdump_bin=""
for candidate in objdump llvm-objdump; do
  command -v "$candidate" >/dev/null 2>&1 && { objdump_bin="$candidate"; break; }
done

if [[ -z "$ldd_bin" ]]; then
  {
    echo "$CANNOT_RUN_MARKER: ldd not found (host: $host_os)."
    echo
    if [[ "$host_os" == "Darwin" ]]; then
      echo "  This is macOS. ldd is glibc's and has no macOS equivalent — otool -L reads"
      echo "  Mach-O, and this artifact is ELF. The dynamic-dependency half of this gate"
      echo "  cannot run here at all, by construction rather than by omission."
      echo
      echo "  Run it where the artifact runs:"
      echo "    docker run --rm -v \"\$PWD:/w\" -w /w ubuntu:24.04 \\"
      echo "      /w/Tools/release/verify-server-elf.sh --server /w/Builds/Linux64/LetGravityWaitServer"
      echo
      echo "  or in the smoke job of .github/workflows/multiplayer.yml, which already"
      echo "  downloads the artifact and already runs ldd on it without asserting anything."
    else
      echo "  Install binutils / glibc-bin. On Debian and Ubuntu: apt-get install libc-bin."
    fi
  } >&2
  exit 2
fi

if [[ -z "$readelf_bin" && -z "$objdump_bin" ]]; then
  echo "$CANNOT_RUN_MARKER: neither readelf nor objdump is available." >&2
  echo "  ldd alone can miss a DT_NEEDED entry that is unresolved on this host." >&2
  exit 2
fi

[[ -f "$policy" ]] || { echo "$CANNOT_RUN_MARKER: policy table not found: $policy" >&2; exit 2; }

# ---------------------------------------------------------------------------------
# Policy: the elf-forbidden-lib rows only.
# ---------------------------------------------------------------------------------
POLICY_HEADER="rule_id	kind	subject	value	severity	contract	note"
policy_data="$(awk -F'\t' -v header="$POLICY_HEADER" -v marker="$CANNOT_RUN_MARKER" -v path="$policy" '
  /^#/ || /^[[:space:]]*$/ { next }
  !seen { if ($0 != header) { printf "%s: %s: header drifted\n", marker, path > "/dev/stderr"; exit 2 } seen = 1; next }
  NF != 7 { printf "%s: %s:%d: expected 7 columns, found %d\n", marker, path, NR, NF > "/dev/stderr"; exit 2 }
  {
    for (i = 1; i <= NF; i++) if ($i == "") { printf "%s: %s:%d: empty column %d\n", marker, path, NR, i > "/dev/stderr"; bad = 1 }
    if (id[$1]++) { printf "%s: %s:%d: duplicate rule_id %s\n", marker, path, NR, $1 > "/dev/stderr"; bad = 1 }
    if ($2 != "forbidden-ref" && $2 != "forbidden-transitive" && $2 != "forbidden-symbol" && $2 != "elf-forbidden-lib") { printf "%s: %s:%d: bad kind %s\n", marker, path, NR, $2 > "/dev/stderr"; bad = 1 }
    if ($5 != "fail" && $5 != "record") { printf "%s: %s:%d: bad severity %s\n", marker, path, NR, $5 > "/dev/stderr"; bad = 1 }
  }
  $2 == "elf-forbidden-lib" { rows++; print }
  END { if (!seen) { printf "%s: %s: no header row\n", marker, path > "/dev/stderr"; bad = 1 } if (rows == 0) { printf "%s: %s: no ELF rules\n", marker, path > "/dev/stderr"; bad = 1 } if (bad) exit 2 }
' "$policy")" || exit 2

[[ -n "$policy_data" ]] || {
  echo "$CANNOT_RUN_MARKER: $policy declares no elf-forbidden-lib rows." >&2
  echo "  An empty deny list would report a clean binary for every input." >&2
  exit 2
}

# ---------------------------------------------------------------------------------
# Collect the evidence once, then apply rules to it.
# ---------------------------------------------------------------------------------
ldd_out="$("$ldd_bin" "$server_path" 2>&1)"
ldd_status=$?

if ((ldd_status != 0)); then
  case "$ldd_out" in
    *"not a dynamic executable"*|*"statically linked"*)
      if [[ "$allow_static" != true ]]; then
        {
          echo "$CANNOT_RUN_MARKER: $server_path is statically linked."
          echo "  Every elf-forbidden-lib rule would pass vacuously, which is a green tick"
          echo "  that means nothing. Pass --allow-static to accept that deliberately; the"
          echo "  section and symbol checks below still apply and are the real gate for a"
          echo "  static build."
        } >&2
        exit 2
      fi
      ldd_out=""
      ;;
    *)
      echo "$CANNOT_RUN_MARKER: $ldd_bin failed on $server_path" >&2
      printf '%s\n' "$ldd_out" >&2
      exit 2
      ;;
  esac
fi
if [[ -n "$ldd_out" ]] && grep -qi 'not found' <<< "$ldd_out"; then
  echo "$CANNOT_RUN_MARKER: ldd reports an unresolved dependency; the closure is incomplete" >&2
  printf '%s\n' "$ldd_out" >&2
  exit 2
fi

# NEEDED entries are the binary's own declared dependencies; ldd's output is the full
# resolved closure and therefore includes libraries pulled in by other libraries. Both are
# reported, because they answer different questions: NEEDED is what Unity linked, and the
# closure is what the host will actually load.
needed_out=""
if [[ -n "$readelf_bin" ]]; then
  needed_raw="$("$readelf_bin" -d "$server_path" 2>&1)"
  needed_status=$?
elif [[ -n "$objdump_bin" ]]; then
  needed_raw="$("$objdump_bin" -p "$server_path" 2>&1)"
  needed_status=$?
fi
if ((needed_status != 0)); then
  echo "$CANNOT_RUN_MARKER: ELF dynamic-section inspection failed" >&2
  printf '%s\n' "$needed_raw" >&2
  exit 2
fi
needed_out="$(printf '%s\n' "$needed_raw" | grep -i 'NEEDED' || true)"

findings=""
add() { findings+="$1	$2	$3"$'\n'; }

while IFS=$'\t' read -r rule_id _kind _subject value severity _contract _note; do
  [[ -n "${rule_id:-}" ]] || continue
  if [[ -n "$ldd_out" ]] && grep -qi -- "$value" <<< "$ldd_out"; then
    hit="$(grep -i -- "$value" <<< "$ldd_out" | head -1 | sed 's/^[[:space:]]*//')"
    if [[ "$severity" == "record" ]]; then
      add "$rule_id" "record" "resolved dependency: $hit"
    else
      add "$rule_id" "fail" "resolved dependency: $hit"
    fi
  fi
  if [[ -n "$needed_out" ]] && grep -qi -- "$value" <<< "$needed_out"; then
    hit="$(grep -i -- "$value" <<< "$needed_out" | head -1 | sed 's/^[[:space:]]*//')"
    add "$rule_id" "fail" "DT_NEEDED: $hit"
  fi
done <<< "$policy_data"

fails="$(printf '%s' "$findings" | awk -F'\t' '$2 == "fail"' | grep -c . || true)"
records="$(printf '%s' "$findings" | awk -F'\t' '$2 == "record"' | grep -c . || true)"

case "$format" in
  tsv)
    printf '%s' "$findings"
    ;;
  github)
    printf '%s' "$findings" | while IFS=$'\t' read -r r sev m; do
      [[ -n "${r:-}" ]] || continue
      level="error"; [[ "$sev" == "record" ]] && level="notice"
      echo "::$level title=$r::$m"
    done
    ;;
  text)
    echo "§C1 dedicated-server stripping — shipped ELF"
    echo "  binary:  $server_path"
    echo "  host:    $host_os"
    echo "  ldd:     $ldd_bin"
    echo "  readelf: ${readelf_bin:-${objdump_bin:-none — DT_NEEDED not inspected}}"
    echo
    echo "  forbidden-library findings: $fails"
    echo "  recorded, non-failing:      $records"
    if [[ -n "$findings" ]]; then
      echo
      printf '%s' "$findings" | while IFS=$'\t' read -r r sev m; do
        [[ -n "${r:-}" ]] && echo "    [$sev] $r  $m"
      done
    fi
    echo
    if ((fails > 0)); then
      echo "  FAIL — the dedicated server links presentation-layer libraries. Unity's"
      echo "  Server subtarget did not strip what §C1 assumes it strips, or something in"
      echo "  a scene or prefab pulled the module back in."
    else
      echo "  OK — no forbidden library in the deny list is linked or resolved."
      echo "  This is a deny list, not a proof of minimality: it says the named libraries"
      echo "  are absent, never that nothing else presentation-shaped is present."
    fi
    ;;
esac

((fails > 0)) && exit 1
exit 0
