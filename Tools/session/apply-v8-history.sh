#!/bin/bash
# apply-v8-history.sh — protocol v8: the D-1 wire command.
#
# WHAT v8 CONTAINS. §C16's ingress payload becomes a real wire type: `PlayerCommand`
# (14 bytes, headerless, quantized integers only), `PlayerCommandPacket` (61 bytes,
# headered, §C2's current + previous 3 redundancy as four fixed slots), the
# `CommandButton` LEVEL enum, `PlayerCommandValidator.DedupWindowBits`, and
# `NetworkPlayerOwnership.SubmitInputRpc`'s signature going from TEN SCALARS to ONE
# STRUCT. Plus `SimulationProtocol.Version` 7 -> 8, which is itself a surface atom (the
# v4 lesson). THIRTY-SIX surface lines are added and TWO are removed; every one is
# enumerated below and the script refuses if the measured set differs by a single line.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# ***THIS IS THE FIRST CHANGED-MEMBER BUMP THIS PROJECT HAS DONE, AND THAT IS WHY THE
# GOLDEN STEP IS A REPLACE.***
#
# Every prior apply script APPENDED golden rows and REFUSED when the row already existed
# (apply-v5-history.sh:76, :100). That is the NEW-member path. D-1 changes an EXISTING
# message, and the golden lookup inside the checker is first-match-wins and stops:
#
#     awk -F'\t' -v t="$type" '$1 == t { print; exit }'
#
# So appending a second `SubmitInputRpc` row would leave the STALE first row as the one
# compared: the gate stays red, the new row is never read, and — before D-1 —
# `ProtocolMessageSchema` had NO duplicate-id guard, so the duplicate was not reported
# either. Silent. D-1 closes that in the checker itself (rule-6w fixture, proven red
# before the guard existed), and this script implements the same refusal at the point of
# writing, because a guard that lives only in one apply script protects only one bump.
#
# The REPLACE mechanism, in the order it runs:
#   * refuse if the SubmitInputRpc row is ABSENT      — this is a replace, not an append
#   * refuse if it appears MORE THAN ONCE             — the duplicate the checker now names
#   * RE-DERIVE `hex` and `inputs` from the checker's own --print-surface, never
#     transcribe. Both columns move together or the gate reports "the inputs column must
#     be the text that was hashed"
#   * rewrite the file with that row substituted IN PLACE, preserving row order and every
#     other byte
#   * assert the result differs from its pre-state in EXACTLY ONE line
#   * assert `golden_sha256` MOVED — inverting v7, where INVARIANCE was the assertion
#
# The two APPENDED state-struct rows (PlayerCommand, PlayerCommandPacket) come from
# `Pipeline.EmitProtocolGoldenVectors`, i.e. from the codecs themselves; this script
# re-checks each row's LENGTH against the checker's own struct-size table before writing.
# The post-append round-trip obligation is discharged by
# `Assets/Tests/EditMode/Simulation/D1CommandGoldenVectorTests.cs`, which IGNORES ITSELF
# BY NAME while the rows are staged and becomes live the moment they land.
# ─────────────────────────────────────────────────────────────────────────────────────
#
# THE AMENDED TEMPLATE, AS APPLIED HERE:
#
# (b) ALLOWED_PATHS matching is EXACT-LINE via `grep -qxF`. A stray `docs/FOO.md.orig`
#     cannot ride in on `docs/FOO.md`, and no `X.cs.meta` is admitted by `X.cs` — every
#     .meta is listed explicitly.
#
# (c) The staleness check covers EVERY governed source, not the first one. v8 APPENDS
#     vectors, so mtime is meaningful again: each governed struct source must be OLDER
#     than the emitted candidate, or the bytes being appended were produced from code
#     that has since moved. Both governed lists are asserted to be the same length, so
#     adding a struct to one cannot silently skip the other.
#
# (d) THE STRUCTURAL STAMPING GUARD (the v6 incident). The sentinel `__SET_AT_REVIEW__`
#     appears exactly ONCE as an executable value — the default assignment below — and
#     the guard NEVER MENTIONS IT. The guard tests the SHAPE of the value (a hex
#     commit-ish string of usable length that resolves to a real commit), so a naive
#     global `sed s/__SET_AT_REVIEW__/<sha>/g` at stamping time cannot rewrite the check
#     along with the value, and a value that was never stamped still cannot pass.
#
# (e) NEW AT v8 — THE EATEN WORD (row 7). The v7 run emitted `line 250: planned: command
#     not found`: the history note was a DOUBLE-QUOTED string containing a backtick pair,
#     which the shell executed as command substitution, and the row landed with a word
#     missing. Recorded in docs/proposed/phase-d-0/BUNDLE_RECORD.md. The fix here is
#     structural, not a warning: the note is written via a QUOTED HEREDOC ('EOF_NOTE'),
#     inside which nothing expands at all — no backtick, no $, no \. The note may
#     therefore contain any punctuation a reviewer approved, and what is reviewed is what
#     lands.
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree differs
# from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v8-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
CAND="Artifacts/protocol-goldens/state-vectors.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"

# The base commit is stamped at review time. An unset base VOIDS rather than defaulting to
# HEAD, because "diff against whatever is checked out" is not a freshness pin at all.
BASE_COMMIT="${TARSIEGE_V8_BASE:-__SET_AT_REVIEW__}"

# The PRE-state golden digest — row 7's. v8 MOVES it; that movement is asserted after.
EXPECT_PRE_GOLDEN_SHA="${TARSIEGE_V8_PRE_GOLDEN_SHA:-aa7a81e2360d8ad017482b55f8689f5853063573d304d1c3e63e4b1a9b97ddb0}"

# The surface fingerprint OF THE REVIEWED TREE — already including Version 7->8.
EXPECT_PRE_FP="${TARSIEGE_V8_PRE_FP:-d9a40d1cf64bea87}"

# Total canonical surface lines the reviewed tree prints. 359 at v7; +36 -2 = 393.
EXPECT_SURFACE_LINES=393
EXPECT_ATOMS_ADDED=36
EXPECT_ATOMS_REMOVED=2

# The message row being REPLACED, and the two struct rows being APPENDED.
MSG_MEMBER="NetworkPlayerOwnership.SubmitInputRpc"
APPEND_IDS="command-default command-extremes commandpacket-single commandpacket-full"

# The governed state structs and their sources, one row each. Asserted to be the same
# length (nit c) so a struct added to one list cannot silently skip the other.
GOVERNED="PlayerMovementState HealthState PackControllerState ProjectileState PlayerCommand PlayerCommandPacket"
GOVERNED_SOURCES="Assets/Scripts/Simulation/PlayerMovementState.cs
Assets/Scripts/Simulation/HealthState.cs
Assets/Scripts/Simulation/PackControllerState.cs
Assets/Scripts/Simulation/ProjectileState.cs
Assets/Scripts/Simulation/PlayerCommand.cs
Assets/Scripts/Simulation/PlayerCommand.cs"

# Reviewed scope: the tree may differ from the base commit only in these paths. Every NEW
# .cs is listed WITH its .meta — Unity writes the pair, and under exact-line matching the
# .meta is no longer admitted by its .cs.
ALLOWED_PATHS="Assets/Scripts/Simulation/PlayerCommand.cs
Assets/Scripts/Simulation/PlayerCommand.cs.meta
Assets/Scripts/Simulation/PlayerCommandValidator.cs
Assets/Scripts/Simulation/PlayerCommandValidator.cs.meta
Assets/Scripts/Simulation/SimCommandQueue.cs
Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Scripts/Networking/Players/PlayerCommandPacketMessage.cs
Assets/Scripts/Networking/Players/PlayerCommandPacketMessage.cs.meta
Assets/Scripts/Networking/Players/PlayerCommandIngress.cs
Assets/Scripts/Networking/Players/PlayerCommandIngress.cs.meta
Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
Assets/Scripts/Networking/Evidence/B1ScenarioCoordinator.cs
Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs
Assets/Scripts/Runtime/Simulation/SimulationRuntimeBridges.cs
Assets/Scripts/Editor/Build/ProtocolGoldenVectors.cs
Assets/Tests/EditMode/Simulation/PlayerCommandCodecTests.cs
Assets/Tests/EditMode/Simulation/PlayerCommandCodecTests.cs.meta
Assets/Tests/EditMode/Simulation/PlayerCommandValidatorTests.cs
Assets/Tests/EditMode/Simulation/PlayerCommandValidatorTests.cs.meta
Assets/Tests/EditMode/Simulation/PlayerCommandFuzzTests.cs
Assets/Tests/EditMode/Simulation/PlayerCommandFuzzTests.cs.meta
Assets/Tests/EditMode/Simulation/PlayerCommandTotalityTests.cs
Assets/Tests/EditMode/Simulation/PlayerCommandTotalityTests.cs.meta
Assets/Tests/EditMode/Simulation/SimCommandQueueTickDrainTests.cs
Assets/Tests/EditMode/Simulation/SimCommandQueueTickDrainTests.cs.meta
Assets/Tests/EditMode/Simulation/D1CommandGoldenVectorTests.cs
Assets/Tests/EditMode/Simulation/D1CommandGoldenVectorTests.cs.meta
Assets/Tests/EditMode/Simulation/PhaseC1SimulationHostTests.cs
Assets/Tests/EditMode/Networking/CommandIngressDisciplineTests.cs
Assets/Tests/EditMode/Networking/CommandIngressDisciplineTests.cs.meta
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Assets/Tests/EditMode/Simulation/SimulationDiagnosticCodeTests.cs
Tools/check-simulation-boundary.sh
Tools/boundary/a2/codec-sizes.tsv
Tools/boundary/a2/config.tsv
Tools/boundary/a2/protocol-messages.tsv
Tools/boundary/a2/bandwidth-budget.tsv
Tools/boundary/a2/reason-codes.tsv
Tools/boundary/a2/trace-events.tsv
Tools/boundary/a2/fixtures/rule-6w-message-golden-row-duplicate/EXPECT
Tools/boundary/a2/fixtures/rule-6w-message-golden-row-duplicate/Tools/boundary/a2/golden/protocol-vectors.tsv
Tools/session/apply-v8-history.sh
docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
docs/POSTURE.md
docs/STATUS.generated.md
docs/proposed/phase-d-pre/CHARTER.md
docs/proposed/phase-d-1/BUNDLE_PLAN.md
docs/proposed/phase-d-1/BUNDLE_RECORD.md
Assets/Screenshots/JetpackPhase4/phase4_left_carve.png
Assets/Screenshots/JetpackPhase4/phase4_right_carve.png"

# THE ATOMS. Every surface line this bump ADDS, pre-declared at authoring time and
# measured after. The script refuses on any difference in either direction: a missing atom
# means the reviewed change is not the change in the tree, and an extra one means
# something rode in unreviewed.
#
# NOTE THE TWO SHAPES A REVIEWER WOULD OTHERWISE GET WRONG:
#   * `ComponentName` prints EMPTY-VALUED (`const X.ComponentName=`), because strip-cs.awk
#     blanks string literals before the scanner reads them. Verified against the live
#     surface, not assumed.
#   * `CommandButton` members are PLAIN INTEGERS. The scanner prints the TEXT after `=`
#     and only normalises a plain integer, so `1 << 0` / `Jet | Ski | Fire` would make
#     A2-004's duplicate-value check blind to a future `= 7` collision.
#
# `MissingCommandPolicy` is DELIBERATELY ABSENT — it is D-2's, and if it appears here the
# measured set differs and this transaction voids. Map §5's sixth annotation records that
# D-2 therefore acquires a protocol dependency and stops being lane-free.
EXPECT_ATOMS="const PlayerCommand.CurrentSchemaVersion=1
const PlayerCommand.MaxPitchUnits=22784
const PlayerCommand.MaxWeaponSlot=8
const PlayerCommand.MoveUnit=127
const PlayerCommand.PitchDegreesPerUnit=0.00390625f
const PlayerCommand.YawDegreesPerUnit=0.0054931640625f
const PlayerCommandCodec.ByteSize=14
const PlayerCommandCodec.ComponentName=
const PlayerCommandPacket.MaxCommands=4
const PlayerCommandPacketCodec.ByteSize=61
const PlayerCommandPacketCodec.ComponentName=
const PlayerCommandPacketCodec.FirstSlotOffset=5
const PlayerCommandValidator.DedupWindowBits=64
const SimulationProtocol.Version=8
enumdecl CommandButton:byte
enumv CommandButton.DefinedMask=7
enumv CommandButton.Fire=4
enumv CommandButton.Jet=1
enumv CommandButton.None=0
enumv CommandButton.Ski=2
field PlayerCommand[1] SimFieldClass.SimState uint Tick
field PlayerCommand[2] SimFieldClass.SimState ushort Sequence
field PlayerCommand[3] SimFieldClass.SimState sbyte MoveX
field PlayerCommand[4] SimFieldClass.SimState sbyte MoveY
field PlayerCommand[5] SimFieldClass.SimState ushort Yaw
field PlayerCommand[6] SimFieldClass.SimState short Pitch
field PlayerCommand[7] SimFieldClass.SimState CommandButton Buttons
field PlayerCommand[8] SimFieldClass.SimState byte WeaponSlot
field PlayerCommandPacket[1] SimFieldClass.SimState byte Count
field PlayerCommandPacket[2] SimFieldClass.SimState byte ScenarioPhase
field PlayerCommandPacket[3] SimFieldClass.SimState byte ScenarioClientIndex
field PlayerCommandPacket[4] SimFieldClass.SimState PlayerCommand C0
field PlayerCommandPacket[5] SimFieldClass.SimState PlayerCommand C1
field PlayerCommandPacket[6] SimFieldClass.SimState PlayerCommand C2
field PlayerCommandPacket[7] SimFieldClass.SimState PlayerCommand C3
msg id=1 max=128 rpc|NetworkPlayerOwnership.SubmitInputRpc|sendto=Server|delivery=Unreliable|params=PlayerCommandPacketMessage;RpcParams schema=248647f8e35ea5e6"

# Every surface line this bump REMOVES. Both are changes-in-place, and both are the same
# two atoms a reader would expect to see move.
EXPECT_REMOVED="const SimulationProtocol.Version=7
msg id=1 max=96 rpc|NetworkPlayerOwnership.SubmitInputRpc|sendto=Server|delivery=Unreliable|params=uint;float;float;bool;bool;bool;float;float;byte;byte;RpcParams schema=94cd79c6278db95d"

void() { echo "{\"verdict\":\"void\",\"message\":\"$1\"}"; exit 2; }

# 0. The pin must have been stamped. SHAPE check, not a literal comparison — see nit (d).
case "$BASE_COMMIT" in
  *[!0-9a-f]*) void "BASE_COMMIT is not a hex commit id — stamp TARSIEGE_V8_BASE (or the constant) with the reviewed commit and re-review" ;;
esac
[ ${#BASE_COMMIT} -ge 7 ] || void "BASE_COMMIT '$BASE_COMMIT' is too short to identify a commit"
git rev-parse --verify "$BASE_COMMIT^{commit}" >/dev/null 2>&1 \
  || void "base commit $BASE_COMMIT does not exist in this repository"

# 1. Scope freshness: nothing outside the reviewed set may have moved. EXACT-LINE (nit b).
changed="$(git diff --name-only "$BASE_COMMIT" 2>/dev/null; git ls-files --others --exclude-standard)"
[ -n "$changed" ] || void "cannot enumerate changes vs $BASE_COMMIT"
extra=""
while IFS= read -r f; do
  [ -z "$f" ] && continue
  if ! printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "$f"; then
    extra="$extra $f"
  fi
done <<EOF_CHANGED
$changed
EOF_CHANGED
[ -z "$extra" ] || void "unreviewed changes present:$extra — re-review before appending"

# 1b. Prove the exact-line matcher is live rather than trusted. A path that is a strict
#     SUBSTRING of an allowed one must be rejected.
if printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "Tools/boundary/a2/codec-sizes.tsv.orig"; then
  void "the ALLOWED_PATHS matcher is not exact-line — a .orig sibling was admitted"
fi

# 2. State preconditions.
grep -q "public const ushort Version = 8;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 8"
grep -q "Is.EqualTo(8)" Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs \
  || void "the protocol pin test still expects a version other than 8"
grep -q "readonly struct PlayerCommand : IEquatable<PlayerCommand>" Assets/Scripts/Simulation/PlayerCommand.cs \
  || void "PlayerCommand is not declared where this transaction expects it"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "7" ] || void "last history row is version '$last_ver', expected 7"

gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_PRE_GOLDEN_SHA" ] \
  || void "the goldens have already moved ($gold_sha); v8 must start from row 7's digest"

pre_fp="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] \
  || void "surface fingerprint is $pre_fp, not the reviewed $EXPECT_PRE_FP — the tree moved"

# 3. Nit (c): EVERY governed source, and v8 appends vectors so mtime is meaningful.
[ -f "$CAND" ] || void "the emitted candidate $CAND is missing — run Pipeline.EmitProtocolGoldenVectors"
n_gov=0; for _s in $GOVERNED; do n_gov=$((n_gov + 1)); done
n_src="$(printf '%s\n' "$GOVERNED_SOURCES" | grep -c .)"
[ "$n_gov" -eq "$n_src" ] \
  || void "the governed struct list ($n_gov) and its source list ($n_src) disagree"
while IFS= read -r src; do
  [ -z "$src" ] && continue
  [ -f "$src" ] || void "governed source missing: $src"
  if [ "$src" -nt "$CAND" ]; then
    void "$src is NEWER than the emitted candidate $CAND — the bytes about to be appended were produced by code that has since moved; re-run Pipeline.EmitProtocolGoldenVectors"
  fi
done <<EOF_SRC
$GOVERNED_SOURCES
EOF_SRC

# 4. Re-derive the atoms from the checker's OWN surface print and compare, in BOTH
#    directions, to the pre-declared lists.
surface="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null)"
[ -n "$surface" ] || void "could not read the checker's surface print"

surface_lines="$(printf '%s\n' "$surface" | grep -c .)"
[ "$surface_lines" -eq "$EXPECT_SURFACE_LINES" ] \
  || void "the surface has $surface_lines lines, not the reviewed $EXPECT_SURFACE_LINES"

missing=""
while IFS= read -r atom; do
  [ -z "$atom" ] && continue
  printf '%s\n' "$surface" | grep -qxF -- "$atom" || missing="$missing
  $atom"
done <<EOF_ATOMS
$EXPECT_ATOMS
EOF_ATOMS
[ -z "$missing" ] || void "declared atoms are absent from the measured surface:$missing"

present=""
while IFS= read -r atom; do
  [ -z "$atom" ] && continue
  if printf '%s\n' "$surface" | grep -qxF -- "$atom"; then present="$present
  $atom"; fi
done <<EOF_GONE
$EXPECT_REMOVED
EOF_GONE
[ -z "$present" ] || void "atoms declared REMOVED are still on the surface:$present"

# The v8-specific negative: D-2's enum must not have ridden in.
if printf '%s\n' "$surface" | grep -q "MissingCommandPolicy"; then
  void "MissingCommandPolicy is on the surface — it is D-2's and must not spend D-1's atoms (BUNDLE_PLAN §0 condition C5)"
fi

n_added="$(printf '%s\n' "$EXPECT_ATOMS" | grep -c .)"
n_removed="$(printf '%s\n' "$EXPECT_REMOVED" | grep -c .)"
[ "$n_added" -eq "$EXPECT_ATOMS_ADDED" ] \
  || void "the declared added-atom list has $n_added lines, not $EXPECT_ATOMS_ADDED"
[ "$n_removed" -eq "$EXPECT_ATOMS_REMOVED" ] \
  || void "the declared removed-atom list has $n_removed lines, not $EXPECT_ATOMS_REMOVED"

# 5. THE GOLDEN-REPLACE PRECONDITIONS. Absent = this is not a replace. More than one =
#    the duplicate the checker now names, and a duplicate must never be created here.
msg_rows="$(awk -F'\t' -v m="$MSG_MEMBER" '$1 == m && $2 == "ProtocolMessageSchema" { n++ } END { print n + 0 }' "$GOLD")"
[ "$msg_rows" -ne 0 ] || void "$MSG_MEMBER has NO ProtocolMessageSchema golden row — v8 REPLACES a row, it does not create one"
[ "$msg_rows" -eq 1 ] || void "$MSG_MEMBER already has $msg_rows ProtocolMessageSchema golden rows — the append-blind trap has already been sprung; restore from git and re-review"

# Re-derive both columns from --print-surface. NEVER transcribed: the gate recomputes the
# fingerprint from the declaration and both columns must move together, or it reports
# "the inputs column must be the text that was hashed".
msg_line="$(printf '%s\n' "$surface" | grep "^msg id=1 " | head -1)"
[ -n "$msg_line" ] || void "the surface does not carry a msg id=1 line"
new_inputs="$(printf '%s' "$msg_line" | sed 's/^msg id=[0-9]* max=[0-9]* //; s/ schema=[0-9a-f]*$//')"
new_hex="$(printf '%s' "$msg_line" | sed 's/^.* schema=//')"
case "$new_hex" in ????????????????) ;; *) void "could not re-derive the message schema fingerprint from the surface" ;; esac
case "$new_inputs" in
  rpc\|"$MSG_MEMBER"\|*) ;;
  *) void "the re-derived inputs column does not describe $MSG_MEMBER: [$new_inputs]" ;;
esac

# The four appended state-struct rows, taken from the emitted candidate and LENGTH-checked
# against the checker's own literal size consts before anything is written.
append_rows=""
for id in $APPEND_IDS; do
  row="$(awk -F'\t' -v i="$id" '$1 == i { print; exit }' "$CAND")"
  [ -n "$row" ] || void "the emitted candidate has no row '$id' — re-run Pipeline.EmitProtocolGoldenVectors"
  rtype="$(printf '%s' "$row" | cut -f2)"
  rhex="$(printf '%s' "$row" | cut -f3)"
  case "$rhex" in ''|*[!0-9a-f]*) void "$id: the emitted vector is not lowercase hex" ;; esac
  [ $(( ${#rhex} % 2 )) -eq 0 ] || void "$id: odd number of hex digits"
  rlen=$(( ${#rhex} / 2 ))
  case "$rtype" in
    PlayerCommand)       want=14 ;;
    PlayerCommandPacket) want=61 ;;
    *) void "$id: unexpected golden type '$rtype'" ;;
  esac
  [ "$rlen" -eq "$want" ] || void "$id: the emitted vector is $rlen bytes but $rtype is $want"
  if awk -F'\t' -v i="$id" '$1 == i { f = 1 } END { exit f ? 0 : 1 }' "$GOLD"; then
    void "$id already has a golden row — v8 APPENDS these four; a pre-existing row means this transaction has already run"
  fi
  append_rows="$append_rows$row
"
done

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":8,\"base_commit\":\"$BASE_COMMIT\",\"golden_rows_appended\":4,\"golden_rows_replaced\":1,\"surface_atoms_added\":$EXPECT_ATOMS_ADDED,\"surface_atoms_removed\":$EXPECT_ATOMS_REMOVED,\"pre_golden_sha256\":\"$gold_sha\",\"pre_surface_fingerprint\":\"$pre_fp\",\"replace_target\":\"$MSG_MEMBER\",\"replace_hex\":\"$new_hex\",\"note\":\"preconditions hold; run without --check to REPLACE the SubmitInputRpc schema row in place, APPEND four state-struct vectors, and append the history row. This is the first CHANGED-member bump: the golden step is a replace, and golden_sha256 MUST move.\"}"
  exit 0
fi

# 6. THE TRANSACTION. Golden file first, atomically via a temp file, then the history row.
GOLD_PRE="$(mktemp)"; cp "$GOLD" "$GOLD_PRE"
GOLD_TMP="$(mktemp)"

awk -F'\t' -v m="$MSG_MEMBER" -v hex="$new_hex" -v inputs="$new_inputs" '
    BEGIN { OFS = "\t"; replaced = 0 }
    $1 == m && $2 == "ProtocolMessageSchema" { print $1, $2, hex, inputs; replaced++; next }
    { print }
    END { if (replaced != 1) exit 3 }
' "$GOLD_PRE" > "$GOLD_TMP" || { rm -f "$GOLD_TMP"; void "the in-place replacement did not substitute exactly one row"; }

printf '%s' "$append_rows" >> "$GOLD_TMP"

# EXACTLY ONE LINE MAY DIFFER FROM THE PRE-STATE, plus the four appended ones. Asserted on
# the file, not assumed from the awk.
changed_lines="$(diff "$GOLD_PRE" "$GOLD_TMP" | grep -c '^<')"
added_lines="$(diff "$GOLD_PRE" "$GOLD_TMP" | grep -c '^>')"
if [ "$changed_lines" -ne 1 ] || [ "$added_lines" -ne 5 ]; then
  rm -f "$GOLD_TMP"
  void "the golden rewrite changed $changed_lines line(s) and added $added_lines — expected exactly 1 replaced and 5 written (1 replacement + 4 appends)"
fi

cp "$GOLD_TMP" "$GOLD"
rm -f "$GOLD_TMP"

post_gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
if [ "$post_gold_sha" = "$EXPECT_PRE_GOLDEN_SHA" ]; then
  cp "$GOLD_PRE" "$GOLD"; rm -f "$GOLD_PRE"
  void "golden_sha256 did NOT move — v8 changes a message schema and appends four vectors, so invariance means the write did not happen (this inverts v7, where invariance was the assertion)"
fi
rm -f "$GOLD_PRE"

# 7. Append the history row. The fingerprint is computed HERE, under the operator's hand.
fp8="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp8" in ????????????????) ;; *) void "could not compute the v8 fingerprint" ;; esac
[ "$fp8" = "$EXPECT_PRE_FP" ] || void "the fingerprint moved between check and append ($fp8)"

# THE NOTE, VIA A QUOTED HEREDOC. Nothing inside expands — this is the structural fix for
# the row-7 eaten word, where a backtick pair inside a double-quoted printf ran as command
# substitution and a word vanished from a frozen, append-only row.
NOTE_FILE="$(mktemp)"
cat > "$NOTE_FILE" <<'EOF_NOTE'
D-1 command ingress, 2026-08-06. SURFACE: the §C16 wire command becomes a real type. THIRTY-SIX lines added, TWO removed, and every one is enumerated in the script that appended this row. Added: PlayerCommand's eight `field` lines (Tick uint, Sequence ushort, MoveX/MoveY sbyte, Yaw ushort, Pitch short, Buttons CommandButton, WeaponSlot byte) and PlayerCommandPacket's seven (Count, ScenarioPhase, ScenarioClientIndex, C0..C3); six `enumv`/`enumdecl` lines for CommandButton : byte (None=0, Jet=1, Ski=2, Fire=4, DefinedMask=7 — PLAIN INTEGERS, because the A2 scanner only normalises a plain integer and `1 << 0` would make A2-004's duplicate-value check blind to a future `= 7` collision); thirteen consts — PlayerCommand.CurrentSchemaVersion=1, MoveUnit=127, YawDegreesPerUnit=0.0054931640625f, PitchDegreesPerUnit=0.00390625f, MaxPitchUnits=22784, MaxWeaponSlot=8, PlayerCommandCodec.{ByteSize=14, ComponentName}, PlayerCommandPacket.MaxCommands=4, PlayerCommandPacketCodec.{ByteSize=61, FirstSlotOffset=5, ComponentName}, PlayerCommandValidator.DedupWindowBits=64; and SimulationProtocol.Version 7->8, itself an atom (the v4 lesson). Removed: the two changed-in-place predecessors, Version=7 and message 1's old signature. QUANTIZATION IS EXACT BY CONSTRUCTION: pitch was redefined from 1/364 degrees to 1/256 degrees precisely so both quantization consts could be EXACT DECIMAL LITERALS (2^-8 and 45*2^-13) — an expression-valued const pins the ARITHMETIC and not the ANSWER, which is the defect WeaponControllerStateCodec.ByteSize still carries. THE MESSAGE: SubmitInputRpc goes from ten scalars to ONE STRUCT, PlayerCommandPacketMessage, 61 bytes on the wire (2 schema header + Count + two B1 scenario bytes + 4 x 14-byte command slots, §C2's current + previous 3 redundancy as FIXED slots with required zero-fill, so there is no length field a hostile client can inflate and a partially-occupied packet has exactly one canonical encoding). max_size_bytes 96->128, schema 94cd79c6278db95d->248647f8e35ea5e6. GOLDENS MOVE, AND BY TWO MECHANISMS AT ONCE: four state-struct vectors are APPENDED (command-default, command-extremes, commandpacket-single, commandpacket-full — produced by the codecs themselves via Pipeline.EmitProtocolGoldenVectors, never transcribed) and the SubmitInputRpc ProtocolMessageSchema row is REPLACED IN PLACE. That replacement is the first CHANGED-member bump this project has done, and it is why the script implements a refuse-absent / refuse-duplicate / re-derive-both-columns / substitute-in-place / assert-exactly-one-line-differs mechanism, inverting v7's invariance assertion. The golden lookup is first-match-wins, so an APPEND here would have left the stale row as the one compared and nothing would have said why: D-1 therefore also gives check-simulation-boundary.sh the ProtocolMessageSchema duplicate-id guard that SimulationConfigLayout already had, with fixture rule-6w-message-golden-row-duplicate proven RED against the guardless checker first. ALSO IN v8, none of it a new atom: the drain became TICK-KEYED (at most one command per entity per its stamped tick; future-tick commands stay queued; same-tick duplicates are keep-last WITH A CODE) — the pre-D-1 drain collapsed four redundant copies to the last one, counted the discards as applied and reported nothing, which is the one outcome §C13 exists to prevent, and the obvious repair (apply all four in tick order) is batch replay and would have made §C2's redundancy an input multiplier. The 250 ms timeout stopped FABRICATING a command that reused the last sequence — under the new validator that fabrication would be rejected as a duplicate forever — and now zeroes the consumer directly until D-2's MissingCommandPolicy lands. duplicate_or_out_of_order is RETIRED here and nowhere else, which is the exact condition its own registry row states; command_duplicate, command_stale, command_rate_excessive, command_byte_limit and command_queue_overflow flip planted-to-emitted; non_finite becomes UNREACHABLE (every wire field is an integer) and stays registered on purpose, so a fuzz gate must not read the registry as "every code is reachable". R24's client mirror LOST ITS ONE-SLOT TRUNCATION and kept ApplyLoadout: weapon-switch intent on the wire falsified the truncation and nothing else, because a switch is a choice among an already-fixed kit — the surviving trigger is narrowed to loadout selection, per charter amendment R26. THE GAP D-1 CANNOT CLOSE, named rather than left to be found: the client learns what it ASKED FOR, not what the server GRANTED; that needs authoritative weapon state on the baseline/state channel, i.e. D-6. MissingCommandPolicy is DELIBERATELY NOT HERE — it is D-2's, it has no consumer in D-1, and map §5's sixth annotation records that D-2 therefore acquires a protocol dependency and stops being lane-free. PROPOSED-UNMEASURED and marked as such in the code: MaxWeaponSlot=8 (the kit is three; 8 is headroom) and FutureTicks=8 (no archived trace contains the distribution of commandTick-serverTick, because commands carried no tick before this bundle — D-1 is what makes it measurable and D-2 must produce it). SLOT: this consumes the B2_D EXECUTION_MAP §5 D-1 slot at 7->8, per that section's FIFTH annotation, corroborated by the ledger (row 7 carries version 7). Approval: standing user delegation + adversarial review APPROVE WITH CONDITIONS, conditions C1-C7 folded into docs/proposed/phase-d-1/BUNDLE_PLAN.md §0 before implementation.
EOF_NOTE

{ printf '8\t%s\t%s\t' "$fp8" "$post_gold_sha"; cat "$NOTE_FILE"; } >> "$HIST"
rm -f "$NOTE_FILE"

# 8. Post-verify. The gate must land all-green now that the goldens match the surface.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
a2007="$(printf '%s\n' "$out" | awk '/^  A2-007 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ] || [ "$a2007" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 A2-007=$a2007 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":8,\"surface_fingerprint\":\"$fp8\",\"golden_sha256\":\"$post_gold_sha\",\"golden_rows_appended\":4,\"golden_rows_replaced\":1,\"surface_atoms_added\":$EXPECT_ATOMS_ADDED,\"surface_atoms_removed\":$EXPECT_ATOMS_REMOVED,\"a2_005\":0,\"a2_006\":0,\"a2_007\":0,\"note\":\"D-1 frozen at v8; golden_sha256 MOVED, which this transaction asserted rather than assumed — the first CHANGED-member bump, so the message row was replaced in place and four state-struct vectors appended\"}"
