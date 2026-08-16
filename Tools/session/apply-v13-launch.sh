#!/bin/bash
# apply-v13-launch.sh — the protocol v13 LAUNCH BUMP, applied under the operator's hand.
#
# THE REVIEW THIS SCRIPT PERFORMS
# -------------------------------
# Preregistration: docs/proposed/V13_LAUNCH_BUMP_PREREGISTRATION.md — written BEFORE the
# deny-listed half existed, enumerating every surface line, every byte cost, every pin that
# moves, and everything deliberately left out. Read it first; this script is its executable half.
#
# Two atoms, both launch-critical:
#   1. ACTION-PULSE CHANNEL. CommandButton gains Pack=8, Grenade=16, Mine=32, Interact=64 and
#      DefinedMask widens 7 -> 127, so a client on a DEDICATED SERVER can finally toggle a pack,
#      throw a grenade, drop a mine and use a station. Costs ZERO wire bytes — the four levels
#      are bits of the existing one-byte Buttons field.
#   2. QUANTIZED AIM PITCH. AvatarBaselineFull and AvatarStateDelta gain `short PitchUnits` in
#      the command's own 1/256-degree units, so remote proxies stop aiming at the horizon.
#      +2 bytes per replicated snapshot; the field goes ON THE WIRE and nothing consumes it yet.
#
# WHAT THIS SCRIPT DOES THAT AN AGENT CANNOT
# ------------------------------------------
#   - installs Tools/boundary/a2/golden/protocol-vectors.tsv   (deny-listed)
#   - appends Tools/boundary/a2/protocol-history.tsv row 13    (deny-listed)
# Everything else rides Artifacts/v13/v13-launch-bump.patch, which this script applies first so
# the whole transaction is one act. RUNNING THIS IS THE BLESSING.
#
# THE FRESHNESS PIN IS THE WHOLE MECHANISM
# ----------------------------------------
# Before writing anything it re-derives the world and compares it to constants baked in at review
# time: HEAD, the v12 surface fingerprint, the protocol version, the frozen golden digest, the
# last row of both histories, and a sha-256 on EVERY file it touches or reads. If ANY of them
# moved, the reviewed tree is not the tree in front of you: it prints {"verdict":"void"} and
# exits 2 WITHOUT WRITING. A moved pin is not a warning to override — it means the review must be
# redone. `--print-pins` re-derives every constant so re-baking is mechanical and reviewable.
#
#   bash Tools/session/apply-v13-launch.sh --check        # verify only; writes nothing
#   bash Tools/session/apply-v13-launch.sh --print-pins   # re-derive the constants; writes nothing
#   bash Tools/session/apply-v13-launch.sh                # apply
#
# Exit: 0 pass · 1 fail (post-verify failed; writes rolled back) · 2 void/could-not-run · 64 usage.
set -u

if [ -L "$0" ]; then
    echo '{"verdict":"refused","message":"symlinked operator entrypoint"}' >&2
    exit 2
fi

ROOT="$(cd "$(dirname "$0")/../.." 2>/dev/null && pwd)" || ROOT=""
if [ -z "$ROOT" ] || [ "$ROOT" = "/" ] || [ ! -d "$ROOT/.git" ] || [ ! -d "$ROOT/Tools/boundary/a2" ]; then
    echo '{"verdict":"refused","message":"exact live repository root not found"}' >&2
    exit 2
fi
cd "$ROOT" || exit 2

if [ "$#" -gt 1 ]; then
    echo '{"verdict":"usage","message":"apply-v13-launch.sh [--check|--print-pins]"}' >&2
    exit 64
fi
MODE="${1:-}"
case "$MODE" in
    ''|--check|--print-pins) ;;
    *) echo '{"verdict":"usage","message":"unknown argument"}' >&2; exit 64 ;;
esac

CHECKER="Tools/check-simulation-boundary.sh"
WIRE="Tools/wire/schema.py"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
REG_HIST="Tools/wire/schema/registry-history.tsv"
PATCH="Artifacts/v13/v13-launch-bump.patch"
NEW_GOLD="Artifacts/v13/golden/protocol-vectors.tsv"
VER_SRC="Assets/Scripts/Simulation/SimulationPrimitives.cs"

# ─── constants baked in at review time ────────────────────────────────────────────────────────
EXPECT_PRE_HEAD="3beaa7324c4f218f64c3b3f67fee907876cf24ab" # the commit whose tree the review covers; re-baked via --print-pins after the audio-fix commit
EXPECT_PRE_VERSION=12
EXPECT_PRE_FP="1520346cb6c3708c"
EXPECT_PRE_LINES=451
EXPECT_PRE_GOLD_SHA="a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98"
EXPECT_PRE_HIST_SHA="a68abb3477a30d76140a7a03a72f6739e9a24532447a6bee6ff829730ecc04e0"
EXPECT_PRE_E1_FP="18c56576ac53447d"

EXPECT_POST_VERSION=13
EXPECT_POST_FP="26a657a1d2156a84"
EXPECT_POST_LINES=457
EXPECT_POST_GOLD_SHA="053eee324b3d3ad4e60b19d9e7c029d8f008021528fbee18573084ed3e5452bf"
EXPECT_POST_E1_FP="d362ef83e641d6c5"

EXPECT_PATCH_SHA="e603c0a4290a8d38dcdba2a22b5196ce59b3113ff91c6ec8126f295cc421d5cc"

# Byte-for-byte pins on every file the patch rewrites, plus the two gates and the two frozen
# registries this transaction reads. A file that moved is a file the reviewer did not see.
PINNED="0f0c0f36d7feecf2dd874185e818762e2693ace1fecb0fa6f963c485debfec50  Assets/Scripts/Editor/Build/ProtocolGoldenVectors.cs
1423bea1816bfd6b8a1073bc564111c625a5ab2f8472d134820b83ed2f0a043d  Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
54874ed1024ecc627b989d0675ca40732685f586e882bf61fc9c489e842d4dec  Assets/Scripts/Networking/Players/PlayerCommandIngress.cs
3ee92758cfdc82b1ce2f3c5ab2ff9aa9dea306b7620c6dc6c63e9541741bb1b6  Assets/Scripts/Runtime/Movement/PlayerAvatar.cs
26cc9eabd4e52f529bfd72f4162ee88404b514c5042b35813efac7a1b0f7a851  Assets/Scripts/Runtime/Simulation/SimulationRuntimeBridges.cs
d87c70494993901376630c4dbaafc4a3da9c124cbd1fa142bed2d06a0e0993ff  Assets/Scripts/Simulation/AvatarBaselineState.cs
6a90fc9fc36128e0603514e264b0be204160e8cf69d1980bfc72e71160587fec  Assets/Scripts/Simulation/MissingCommandPolicy.cs
9cf6634e3f2a14e1e1c614e58a2bbdeeef74a378ee0f4cb4f81249a9a7329113  Assets/Scripts/Simulation/PlayerCommand.cs
3f4f59468e9244285cced467bb0cbc1a222bb3a629ac26301eba918cd003b009  Assets/Scripts/Simulation/SimCommandQueue.cs
33679d33c9c2d40e4c25cfb536847338020bc84aad7981286511ce453c64cab3  Assets/Scripts/Simulation/SimulationPrimitives.cs
49e3895940a6b4361be0cddda97187982213f75c1d5b6e57cfd1ace67c578ace  Assets/Tests/EditMode/Networking/D3bOwnerCorrectionSendTests.cs
799df3d334e6aa53a5dafb20f1504c76d965f4de5ce3773b356166d2cf4a8b33  Assets/Tests/EditMode/Networking/RuntimeCandidateAttestationTests.cs
0a06721462f56d7439c67f80976a333567b98e41c407d87a7ac6f82943e65841  Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
4c7b7dd7cd191ed7ef806203255cfd3db8f1c7a5968cca31b874d2dc786c3e33  Assets/Tests/EditMode/Simulation/D2SlewCompositionTests.cs
b57c27e89d60052af17773cec2012d710bd9c971baee76cd4ae4dbec5cb3a6fd  Assets/Tests/EditMode/Simulation/D6BaselineCodecTests.cs
bc0a7ffb9edf9310e7ccff770f9c95d54c6cbb554cd962109b1b15b141b080e0  Assets/Tests/EditMode/Simulation/D6GoldenVectorRoundTripTests.cs
719650143b21d8296aefeb1076559e1b7bef869d5e46fd12581239bf3d507b96  Assets/Tests/EditMode/Simulation/MissingCommandResolverTests.cs
121b8f36697c8183a4731bdca4d447a5ff8c7c85bea76914a3454bd5e42b1d8d  Assets/Tests/EditMode/Simulation/PhaseC1SimulationHostTests.cs
c7ed9493edbbff4b6431544e2fc39855b84c9239c755d8fa0a4b29e3090e1cc8  Assets/Tests/EditMode/Simulation/PlayerCommandCodecTests.cs
c3980bc19844a44f9cc4bd54c1f9d9e3eee483b67278bfe1059afbde41d9e060  Assets/Tests/EditMode/Simulation/PlayerCommandTotalityTests.cs
1ab59b0603940a003e5b04c6d3bc38443662122858447d893564c407f89ceb68  Assets/Tests/EditMode/Simulation/SimCommandQueueTickDrainTests.cs
101ee39acb05ae72ee8b10442de4adb8ca76920eaaf830d5272edc57fa6d191d  Tools/boundary/a2/codec-sizes.tsv
51b1400d743bcb02ce90b4ae8b1683a771b9dacf3093600f565f1654d00c08fe  Tools/boundary/a2/protocol-messages.tsv
2a6e446eb81192d307e1c42b7eb37a3fc1a4477593275e6a7f2c7771e5727c38  Tools/wire/schema/fields.tsv
e0dc0ff6ab8bc1bea231d776e864ed48318e981d53f2acdffbc12d396856917c  Tools/wire/schema/messages.tsv
c27562528b5cdfb14eaf27794e0c8fbf07794698498baa7b3d5ef2dbf93ce9cd  Tools/wire/schema/quantization.tsv
a179836c7cf18f55b537520e763854824068e04c384b823f72809c770062dbec  Tools/wire/schema/registry-history.tsv
c5d66a7ec39b1260a6405a752cb2ca0e9fbeb1e0144f429019d0901ed41a3efb  Tools/wire/schema/types.tsv
39ed34bc92e2e5964d85c6689a67b5b9cfd6b280de1e7008d2e555886cb9e9a2  Tools/wire/schema/vectors.tsv
a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98  Tools/boundary/a2/golden/protocol-vectors.tsv
a68abb3477a30d76140a7a03a72f6739e9a24532447a6bee6ff829730ecc04e0  Tools/boundary/a2/protocol-history.tsv
39841bb879037eea672c6c0bee56d22a9767d80ff648d318b5ec63f8a51dee06  Tools/check-simulation-boundary.sh
ae149eb0c6240233d8f4b59ee0a2dcfb2f7d7a8190382c6b33ad293199b55480  Tools/wire/schema.py
053eee324b3d3ad4e60b19d9e7c029d8f008021528fbee18573084ed3e5452bf  Artifacts/v13/golden/protocol-vectors.tsv"

# Files this transaction must create; a leftover copy means a previous run was interrupted.
MUST_BE_ABSENT="Assets/Tests/EditMode/Networking/V13LaunchBumpTests.cs
Assets/Tests/EditMode/Networking/V13LaunchBumpTests.cs.meta"

sha() { shasum -a 256 "$1" 2>/dev/null | awk '{print $1}'; }
void() { printf '{"verdict":"void","message":"%s"}\n' "$1"; exit 2; }

surface_fp() {
    RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null > "$1" || return 1
    shasum -a 256 "$1" | awk '{print substr($1,1,16)}'
}

# ─── --print-pins: re-derive everything, write nothing ────────────────────────────────────────
if [ "$MODE" = "--print-pins" ]; then
    _s="$(mktemp)"
    fp="$(surface_fp "$_s")" || void "surface printer refused"
    printf 'EXPECT_HEAD=%s\n' "$(git rev-parse HEAD 2>/dev/null)"
    printf 'EXPECT_FP=%s\n' "$fp"
    printf 'EXPECT_LINES=%s\n' "$(wc -l < "$_s" | tr -d ' ')"
    printf 'EXPECT_VERSION=%s\n' \
        "$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="protocol_version"{print $2}')"
    printf 'EXPECT_GOLD_SHA=%s\n' "$(sha "$GOLD")"
    printf 'EXPECT_HIST_SHA=%s\n' "$(sha "$HIST")"
    printf 'EXPECT_E1_FP=%s\n' "$(python3 "$WIRE" --print-fingerprint 2>/dev/null)"
    printf 'EXPECT_PATCH_SHA=%s\n' "$(sha "$PATCH")"
    printf 'EXPECT_NEW_GOLD_SHA=%s\n' "$(sha "$NEW_GOLD")"
    rm -f "$_s"
    exit 0
fi

# ─── 1. THE FRESHNESS PIN. Nothing is written above this line or below it until it passes. ────
head_now="$(git rev-parse HEAD 2>/dev/null)" || void "not a git worktree"
[ "$head_now" = "$EXPECT_PRE_HEAD" ] || \
    void "HEAD is $head_now, the review was against $EXPECT_PRE_HEAD — re-review, then re-bake with --print-pins"

while read -r expected path; do
    [ -n "$path" ] || continue
    [ -f "$path" ] || void "missing pinned input: $path"
    [ -L "$path" ] && void "pinned input is a symlink: $path"
    actual="$(sha "$path")"
    [ "$actual" = "$expected" ] || void "pinned input moved: $path"
done <<EOF_PINNED
$PINNED
EOF_PINNED

while read -r path; do
    [ -n "$path" ] || continue
    [ -e "$path" ] && void "the transaction must create $path, and it already exists — a previous run was interrupted; restore from git and re-review"
done <<EOF_ABSENT
$MUST_BE_ABSENT
EOF_ABSENT

[ "$(sha "$PATCH")" = "$EXPECT_PATCH_SHA" ] || void "the reviewed patch digest moved"

grep -qxF '        public const ushort Version = 12;' "$VER_SRC" || \
    void "SimulationProtocol.Version is not exactly 12"

pre_surface="$(mktemp)"
pre_fp="$(surface_fp "$pre_surface")" || void "surface printer refused"
pre_lines="$(wc -l < "$pre_surface" | tr -d ' ')"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] || void "pre-bump surface fingerprint is $pre_fp, expected $EXPECT_PRE_FP"
[ "$pre_lines" = "$EXPECT_PRE_LINES" ] || void "pre-bump surface line count is $pre_lines, expected $EXPECT_PRE_LINES"

pre_version="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="protocol_version"{print $2}')"
[ "$pre_version" = "$EXPECT_PRE_VERSION" ] || void "the gate reads protocol version $pre_version, expected $EXPECT_PRE_VERSION"

last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "12" ] || void "the last protocol-history row is version '$last_ver', expected 12"
[ "$(awk -F'\t' '$1==13{n++} END{print n+0}' "$HIST")" = 0 ] || void "protocol-history row 13 already exists"
[ "$(awk -F'\t' '$1==13{n++} END{print n+0}' "$REG_HIST")" = 0 ] || void "registry-history row 13 already exists"

pre_e1="$(python3 "$WIRE" --print-fingerprint 2>/dev/null)" || void "the E1 registry refused to fingerprint"
[ "$pre_e1" = "$EXPECT_PRE_E1_FP" ] || void "pre-bump E1 registry fingerprint is $pre_e1, expected $EXPECT_PRE_E1_FP"

git apply --check "$PATCH" 2>/dev/null || void "the reviewed patch does not apply to this tree"

if [ "$MODE" = "--check" ]; then
    printf '{"verdict":"ready","head":"%s","pre_version":%s,"pre_surface":"%s","pre_lines":%s,"pre_golden_sha":"%s","pre_e1":"%s","patch":"%s","will_write":{"version":%s,"surface":"%s","lines":%s,"golden_sha":"%s","e1":"%s"},"note":"every pin holds and the patch applies; run without --check to bless v13"}\n' \
        "$head_now" "$pre_version" "$pre_fp" "$pre_lines" "$EXPECT_PRE_GOLD_SHA" "$pre_e1" \
        "$EXPECT_PATCH_SHA" "$EXPECT_POST_VERSION" "$EXPECT_POST_FP" "$EXPECT_POST_LINES" \
        "$EXPECT_POST_GOLD_SHA" "$EXPECT_POST_E1_FP"
    rm -f "$pre_surface"
    exit 0
fi

# ─── 2. Apply, scoped to the reviewed files and nothing else. ─────────────────────────────────
backup="$(mktemp -d)"
cp "$GOLD" "$backup/golden" || void "could not stage a golden backup"
cp "$HIST" "$backup/history" || void "could not stage a history backup"
patch_applied=0
committed=0

rollback() {
    [ "$committed" = 1 ] && return
    cp "$backup/golden" "$GOLD" 2>/dev/null
    cp "$backup/history" "$HIST" 2>/dev/null
    [ "$patch_applied" = 1 ] && git apply -R "$PATCH" 2>/dev/null
    echo '{"verdict":"rolled-back","message":"a v13 postcondition failed; the goldens, the history and the patch were all reverted"}' >&2
}
trap rollback EXIT INT TERM

git apply "$PATCH" || { echo '{"verdict":"fail","message":"git apply failed after passing --check"}' >&2; exit 1; }
patch_applied=1

cp "$NEW_GOLD" "$GOLD" || { echo '{"verdict":"fail","message":"golden install failed"}' >&2; exit 1; }

# The A2 history row. Appended, never rewritten — a tree validator cannot tell the difference,
# which is exactly why the policy is append-only and stated in the file's own header.
{
printf '13\t%s\t%s\t%s\n' "$EXPECT_POST_FP" "$EXPECT_POST_GOLD_SHA" \
"v13 launch action channel and replicated aim pitch, 2026-08-16. SURFACE: SIX lines added, NINE changed in place, NONE removed, 451 -> 457. Added: CommandButton Pack=8, Grenade=16, Mine=32 and Interact=64, plus a short PitchUnits field on AvatarBaselineFull (index 12) and AvatarStateDelta (index 7). Changed in place: CommandButton.DefinedMask 7 -> 127, with bit 7 left UNDEFINED on purpose so ValidateFields' reject-not-mask branch stays reachable and the codec fuzz gate stays non-vacuous; AvatarBaselineFullCodec.ByteSize 667 -> 669 and AvatarStateDeltaCodec.MaxByteSize 652 -> 654, the two bytes being quantized aim pitch in PlayerCommand's own 1/256-degree units (MaxPitchUnits, +-89 degrees) rather than a second float or a second convention; the five field indices those two insertions push down; and SimulationProtocol.Version 12 -> 13. ATOM 1 COSTS ZERO WIRE BYTES: PlayerCommandCodec.ByteSize stays 14 and PlayerCommandPacketCodec.ByteSize stays 61, because the four action levels are bits of the existing Buttons byte. Before this bump no client on a dedicated server could toggle a pack, throw a grenade, drop a mine or use a station -- those four actions were bound only to a local device pulse. ATOM 2 COSTS 2 BYTES per full baseline and per state delta; nothing consumes the field yet, by design. NGO ConnectionData keeps its exact 34-byte layout and only the little-endian version VALUE moves, so a v12 peer is refused at approval with ProtocolVersionMismatch rather than misparsing. GOLDENS: five codec-emitted rows change -- command-extremes (buttons 0x07 -> 0x7f) and the four baseline/delta vectors; the two movement, seven message-schema, one config-layout and one approval-payload rows are byte-identical. The E1 declarative registry reproduces all five independently (registry-history row 13, d362ef83e641d6c5). Pre surface 1520346cb6c3708c at v12; frozen surface 26a657a1d2156a84 at v13. Preregistration: docs/proposed/V13_LAUNCH_BUMP_PREREGISTRATION.md. Applied only by Tools/session/apply-v13-launch.sh under the operator hand."
} >> "$HIST" || { echo '{"verdict":"fail","message":"history append failed"}' >&2; exit 1; }

# ─── 3. Post-verify. Anything short of the reviewed post-state rolls the whole thing back. ────
post_surface="$(mktemp)"
post_fp="$(surface_fp "$post_surface")" || exit 1
post_lines="$(wc -l < "$post_surface" | tr -d ' ')"
[ "$post_fp" = "$EXPECT_POST_FP" ] || { echo "{\"verdict\":\"fail\",\"message\":\"post surface $post_fp != $EXPECT_POST_FP\"}" >&2; exit 1; }
[ "$post_lines" = "$EXPECT_POST_LINES" ] || { echo "{\"verdict\":\"fail\",\"message\":\"post surface lines $post_lines != $EXPECT_POST_LINES\"}" >&2; exit 1; }
[ "$(sha "$GOLD")" = "$EXPECT_POST_GOLD_SHA" ] || { echo '{"verdict":"fail","message":"installed golden digest is not the reviewed one"}' >&2; exit 1; }
grep -qxF '        public const ushort Version = 13;' "$VER_SRC" || { echo '{"verdict":"fail","message":"SimulationProtocol.Version is not 13 after the patch"}' >&2; exit 1; }

post_gate="$(mktemp)"
RG="$RG_BIN" "$CHECKER" > "$post_gate" 2>&1
for rule in A2-001 A2-002 A2-004 A2-006 A2-007 A2-008 A2-009; do
    count="$(awk -v r="$rule" '$1==r{print $(NF-1);exit}' "$post_gate")"
    [ "$count" = "0" ] || { echo "{\"verdict\":\"fail\",\"message\":\"post-bump $rule has $count finding(s)\"}" >&2; exit 1; }
done
# A2-003 and A2-005 are NOT asserted zero here, and the reason is recorded rather than assumed:
# at review time the shared tree carried another lane's network-prefab rows whose prefabs had not
# been re-forged, so A2-003 stood at 5 BEFORE this transaction and is not this transaction's to
# clear. Their counts are reported below so a reader sees them rather than losing them.
a2_003="$(awk '$1=="A2-003"{print $(NF-1);exit}' "$post_gate")"
a2_005="$(awk '$1=="A2-005"{print $(NF-1);exit}' "$post_gate")"

python3 - "$REG_HIST" <<'PY' || { echo '{"verdict":"fail","message":"registry-history row 13 append failed"}' >&2; exit 1; }
from pathlib import Path
import sys
p = Path(sys.argv[1])
t = p.read_text(encoding="utf-8")
rows = [l for l in t.splitlines() if l.startswith("13\t")]
assert len(rows) == 1, "the patch must carry exactly one registry-history row 13"
assert rows[0].split("\t")[1] == "d362ef83e641d6c5", "registry-history row 13 fingerprint moved"
PY

post_e1="$(python3 "$WIRE" --print-fingerprint 2>/dev/null)" || { echo '{"verdict":"fail","message":"E1 registry refused to fingerprint"}' >&2; exit 1; }
[ "$post_e1" = "$EXPECT_POST_E1_FP" ] || { echo "{\"verdict\":\"fail\",\"message\":\"post E1 fingerprint $post_e1 != $EXPECT_POST_E1_FP\"}" >&2; exit 1; }
python3 "$WIRE" --json > /dev/null 2>&1 || { echo '{"verdict":"fail","message":"the E1 gate is not clean after the transaction"}' >&2; exit 1; }

committed=1
trap - EXIT INT TERM
rm -f "$pre_surface" "$post_surface" "$post_gate"
printf '{"verdict":"frozen","version":13,"surface":"%s","lines":%s,"golden_sha":"%s","e1":"%s","a2_006":0,"a2_003_preexisting":%s,"a2_005_preexisting":%s,"next":"re-run the affected forges, then a full EditMode+PlayMode run: the six golden-blocked tests (D1CommandGoldenVectorTests.TheExtremesCommandCarriesEveryBoundaryField and five D6GoldenVectorRoundTripTests) must go GREEN, and reddiff must read SAME or IMPROVED"}\n' \
    "$post_fp" "$post_lines" "$EXPECT_POST_GOLD_SHA" "$post_e1" "$a2_003" "$a2_005"
