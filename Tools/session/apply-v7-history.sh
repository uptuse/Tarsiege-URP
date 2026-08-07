#!/bin/bash
# apply-v7-history.sh — protocol v7: the D-0 diagnostics registry.
#
# WHAT v7 CONTAINS, and it is one thing: the `SimDiagnosticCode` enum
# (Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs), §C13's machine-readable
# vocabulary for every rejection, correction and cancel. 28 members at protocol-visible
# numbers 0..27, plus the `SimulationProtocol.Version` constant moving 6 -> 7 — which is
# itself a surface atom, the v4 lesson. THIRTY surface lines change in total and they are
# enumerated below; the script refuses if the measured set differs by one line.
#
# WHAT v7 DELIBERATELY DOES NOT CONTAIN: golden vectors. Enum MEMBERSHIP has no golden
# representation — a golden row is a byte vector produced by a codec, and no codec encodes
# an enum declaration — so `golden_sha256` is BYTE-IDENTICAL across this bump, exactly as at
# rows 3 (SimulationContentKind widening) and 4 (ADR-0007 identity constants). That is a
# claim this script PROVES rather than asserts: the golden digest is pinned before the
# append and re-checked after it, and any movement voids the transaction. The post-append
# round-trip obligation from the amended template is therefore vacuous here BY MEASUREMENT,
# not by assumption — there is no appended vector to round-trip.
#
# ADVERSARIALLY APPROVED: see the D-0 record in
# docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md. Everything else in the bundle is
# already applied agent-side: SimulationProtocol.Version 6->7, the TarsiegeProtocolTests pin
# 6->7, the two reason-codes.tsv rows, and the refusal-site rewiring.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# THE AMENDED TEMPLATE, AS APPLIED HERE (the v6 freeze review's nits, recorded at the top
# of Tools/session/apply-v6-history.sh):
#
# (b) ALLOWED_PATHS matching is EXACT-LINE via `grep -qxF`, not the substring `case`
#     idiom v6 used. A stray `docs/FOO.md.orig` no longer rides in on `docs/FOO.md`, and
#     no `X.cs.meta` is admitted by `X.cs` — every .meta is listed explicitly below.
#
# (c) The staleness check must cover EVERY governed source, not the first one. v7 appends
#     no vectors, so there are no bytes to go stale; the honest analogue, implemented
#     below, is stronger than an mtime: the transaction proves the goldens are UNTOUCHED
#     (digest pinned before and after) AND that no governed struct source moved in the
#     reviewed diff at all. Both governed lists are asserted to be the same length, so
#     adding a struct to one cannot silently skip the other.
#
# (d) NEW, and the reason this file's pin is shaped the way it is. THE v6 STAMPING
#     INCIDENT: the sentinel `__SET_AT_REVIEW__` appeared TWICE in that script — once as
#     the default value, once inside the `case` that checked for it — so a naive global
#     `sed s/__SET_AT_REVIEW__/<sha>/g` at stamping time rewrote the CHECK along with the
#     value and destroyed the very guard it was protecting. The fix here is structural
#     rather than a warning comment: the guard NEVER MENTIONS THE SENTINEL. It tests the
#     SHAPE of the value — a hex commit-ish string of usable length that resolves to a
#     real commit — so the sentinel's only executable occurrence is the default
#     assignment, and the two occurrences above are prose. Stamp it globally, stamp it
#     once, or stamp it with something that is not a commit id: the guard is untouched
#     either way, and a value that was never stamped still cannot pass. VERIFIED, not
#     asserted: a copy stamped with `sed s/__SET_AT_REVIEW__/<sha>/g` has a byte-identical
#     guard block, and still voids on a non-commit base.
# ─────────────────────────────────────────────────────────────────────────────────────
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree differs
# from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v7-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"

# The base commit is stamped at review time. An unset base VOIDS rather than defaulting to
# HEAD, because "diff against whatever is checked out" is not a freshness pin at all.
BASE_COMMIT="${TARSIEGE_V7_BASE:-__SET_AT_REVIEW__}"

# The PRE-state golden digest — row 6's, and row 7 ships the SAME one.
EXPECT_GOLDEN_SHA="${TARSIEGE_V7_GOLDEN_SHA:-aa7a81e2360d8ad017482b55f8689f5853063573d304d1c3e63e4b1a9b97ddb0}"

# The surface fingerprint OF THE REVIEWED TREE — which already includes Version 6->7,
# because SimulationProtocol.Version is a const in Assets/Scripts/Simulation and therefore
# a surface atom. v6 measured f6927221b994d563; the enum plus the version const move it to:
EXPECT_PRE_FP="${TARSIEGE_V7_PRE_FP:-6690025b2c7d4058}"

# Total canonical surface lines the reviewed tree prints, and the count of them that belong
# to the new enum. 330 lines at v6; +29 for the enum (1 declaration + 28 members), with the
# version const changing in place rather than being added.
EXPECT_SURFACE_LINES=359
EXPECT_ENUM_LINES=29

# The governed state structs and their sources, one row each. Asserted to be the same
# length (nit c) so a struct added to one list cannot silently skip the other.
GOVERNED="PlayerMovementState HealthState PackControllerState ProjectileState"
GOVERNED_SOURCES="Assets/Scripts/Simulation/PlayerMovementState.cs
Assets/Scripts/Simulation/HealthState.cs
Assets/Scripts/Simulation/PackControllerState.cs
Assets/Scripts/Simulation/ProjectileState.cs"

# Reviewed scope: the tree may differ from the base commit only in these paths. Every NEW
# .cs is listed WITH its .meta — Unity writes the pair, and under exact-line matching the
# .meta is no longer admitted by its .cs. The screenshot pair and the URP global settings
# asset are known editor churn, reviewed as noise (the v5 lesson: omitting them voided a
# correct transaction).
ALLOWED_PATHS="Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs
Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs.meta
Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs
Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
Assets/Tests/EditMode/Simulation/SimulationDiagnosticCodeTests.cs
Assets/Tests/EditMode/Simulation/SimulationDiagnosticCodeTests.cs.meta
Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Tools/boundary/a2/reason-codes.tsv
Tools/session/apply-v7-history.sh
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
docs/POSTURE.md
docs/STATUS.generated.md
docs/proposed/phase-d-0/BUNDLE_RECORD.md
Assets/Screenshots/JetpackPhase4/phase4_left_carve.png
Assets/Screenshots/JetpackPhase4/phase4_right_carve.png
Assets/UniversalRenderPipelineGlobalSettings.asset"

# THE ATOMS. Every surface line this bump adds, pre-declared at authoring time. The script
# measures the tree's own surface print and refuses on any difference, in either direction:
# a missing atom means the reviewed change is not the change in the tree, and an extra one
# means something rode in unreviewed.
EXPECT_ATOMS="enumdecl SimDiagnosticCode:ushort
enumv SimDiagnosticCode.AttachmentThreshold=13
enumv SimDiagnosticCode.BaselineInvalid=20
enumv SimDiagnosticCode.BaselineMissing=19
enumv SimDiagnosticCode.BaselineRecoveryRateExceeded=21
enumv SimDiagnosticCode.CommandByteLimit=6
enumv SimDiagnosticCode.CommandDuplicate=2
enumv SimDiagnosticCode.CommandFuture=4
enumv SimDiagnosticCode.CommandMissing=1
enumv SimDiagnosticCode.CommandNonFinite=9
enumv SimDiagnosticCode.CommandQueueOverflow=27
enumv SimDiagnosticCode.CommandRangeInvalid=7
enumv SimDiagnosticCode.CommandRateExcessive=5
enumv SimDiagnosticCode.CommandSenderMismatch=8
enumv SimDiagnosticCode.CommandStale=3
enumv SimDiagnosticCode.ContentHashMismatch=14
enumv SimDiagnosticCode.DespawnOrderingViolation=26
enumv SimDiagnosticCode.EventDuplicateSuppressed=18
enumv SimDiagnosticCode.LateJoinNotReady=25
enumv SimDiagnosticCode.None=0
enumv SimDiagnosticCode.PositionThreshold=11
enumv SimDiagnosticCode.PredictedArtifactCancelled=17
enumv SimDiagnosticCode.PredictedArtifactMergeTimeout=16
enumv SimDiagnosticCode.ProtocolVersionMismatch=15
enumv SimDiagnosticCode.RelevanceTransition=22
enumv SimDiagnosticCode.RollbackDepthExceeded=24
enumv SimDiagnosticCode.ServerTickOverrun=23
enumv SimDiagnosticCode.StateHashMismatchByComponent=10
enumv SimDiagnosticCode.VelocityThreshold=12"

void() { echo "{\"verdict\":\"void\",\"message\":\"$1\"}"; exit 2; }

# 0. The pin must have been stamped. SHAPE check, not a literal comparison — see nit (d):
#    the sentinel appears exactly once in this file (the default above), so a naive global
#    replace at stamping time cannot rewrite this guard along with it.
case "$BASE_COMMIT" in
  *[!0-9a-f]*) void "BASE_COMMIT is not a hex commit id — stamp TARSIEGE_V7_BASE (or the constant) with the reviewed commit and re-review" ;;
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
#     SUBSTRING of an allowed one must be rejected; under v6's `case` idiom it was not.
if printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "Tools/boundary/a2/reason-codes.tsv.orig"; then
  void "the ALLOWED_PATHS matcher is not exact-line — a .orig sibling was admitted"
fi

# 2. State preconditions.
grep -q "public const ushort Version = 7;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 7"
grep -q "Is.EqualTo(7)" Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs \
  || void "the protocol pin test still expects a version other than 7"
grep -q "enum SimDiagnosticCode : ushort" Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs \
  || void "SimDiagnosticCode is not declared where this transaction expects it"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "6" ] || void "last history row is version '$last_ver', expected 6"

gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_GOLDEN_SHA" ] \
  || void "goldens already moved ($gold_sha); v7 ships row 6's digest unchanged"

pre_fp="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] \
  || void "surface fingerprint is $pre_fp, not the reviewed $EXPECT_PRE_FP — the tree moved"

# 3. Nit (c), in the form v7's shape allows. No vectors are appended, so nothing can be
#    stale; what CAN be wrong is a governed struct having moved without its golden moving,
#    and that is checked directly against the reviewed diff rather than against mtimes.
n_gov=0; for _s in $GOVERNED; do n_gov=$((n_gov + 1)); done
n_src="$(printf '%s\n' "$GOVERNED_SOURCES" | grep -c .)"
[ "$n_gov" -eq "$n_src" ] \
  || void "the governed struct list ($n_gov) and its source list ($n_src) disagree"
while IFS= read -r src; do
  [ -z "$src" ] && continue
  [ -f "$src" ] || void "governed source missing: $src"
  if printf '%s\n' "$changed" | grep -qxF -- "$src"; then
    void "$src changed in the reviewed diff, but v7 appends no golden vectors — a state struct moved without its goldens"
  fi
done <<EOF_SRC
$GOVERNED_SOURCES
EOF_SRC

# 4. Re-derive the atoms from the checker's OWN surface print and compare to the
#    pre-declared list. This is v7's analogue of v6's byte-length re-derivation: the tool
#    that will later verify the surface is the tool that enumerates it now.
surface="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null)"
[ -n "$surface" ] || void "could not read the checker's surface print"

surface_lines="$(printf '%s\n' "$surface" | grep -c .)"
[ "$surface_lines" -eq "$EXPECT_SURFACE_LINES" ] \
  || void "the surface has $surface_lines lines, not the reviewed $EXPECT_SURFACE_LINES"

measured="$(printf '%s\n' "$surface" | grep 'SimDiagnosticCode' | LC_ALL=C sort)"
measured_lines="$(printf '%s\n' "$measured" | grep -c .)"
[ "$measured_lines" -eq "$EXPECT_ENUM_LINES" ] \
  || void "the tree prints $measured_lines SimDiagnosticCode atoms, not the reviewed $EXPECT_ENUM_LINES"
expected="$(printf '%s\n' "$EXPECT_ATOMS" | LC_ALL=C sort)"
[ "$measured" = "$expected" ] \
  || void "the measured atom set differs from the reviewed one — re-review before appending"

printf '%s\n' "$surface" | grep -qxF -- "const SimulationProtocol.Version=7" \
  || void "the surface does not carry Version=7"

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":7,\"base_commit\":\"$BASE_COMMIT\",\"golden_rows_appended\":0,\"surface_atoms_added\":$EXPECT_ENUM_LINES,\"golden_sha256\":\"$gold_sha\",\"pre_surface_fingerprint\":\"$pre_fp\",\"note\":\"preconditions hold; run without --check to append the history row. NO goldens are appended: enum membership has no golden representation (rows 3 and 4 precedent).\"}"
  exit 0
fi

# 5. Append the history row. The fingerprint is computed HERE, under the operator's hand.
fp7="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp7" in ????????????????) ;; *) void "could not compute the v7 fingerprint" ;; esac
[ "$fp7" = "$EXPECT_PRE_FP" ] || void "the fingerprint moved between check and append ($fp7)"

printf '7\t%s\t%s\t%s\n' "$fp7" "$gold_sha" \
"D-0 diagnostics registry, 2026-08-06. SURFACE: one enum, SimDiagnosticCode : ushort, in Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs — §C13's machine-readable vocabulary for every rejection, correction and cancel, which every later D bundle's refusals consume. THIRTY surface lines move and they are enumerated in the script that appended this row: 1 enum declaration + 28 members (None=0; CommandMissing=1, CommandDuplicate=2, CommandStale=3, CommandFuture=4, CommandRateExcessive=5, CommandByteLimit=6, CommandRangeInvalid=7, CommandSenderMismatch=8, CommandNonFinite=9, StateHashMismatchByComponent=10, PositionThreshold=11, VelocityThreshold=12, AttachmentThreshold=13, ContentHashMismatch=14, ProtocolVersionMismatch=15, PredictedArtifactMergeTimeout=16, PredictedArtifactCancelled=17, EventDuplicateSuppressed=18, BaselineMissing=19, BaselineInvalid=20, BaselineRecoveryRateExceeded=21, RelevanceTransition=22, ServerTickOverrun=23, RollbackDepthExceeded=24, LateJoinNotReady=25, DespawnOrderingViolation=26, CommandQueueOverflow=27), plus SimulationProtocol.Version 6->7 changing in place because that const is itself an atom (the v4 lesson). The numbering is APPEND-ONLY and never renumbered, for the same reason SimStage is: an archived trace carries the number. None=0 is deliberate — default(SimDiagnosticCode) is 0 whether or not a member claims it, so an unnamed zero is only an unnamed zero, not an unreachable one; CommandQueueOverflow was appended at 27 rather than inserted beside its category, and is NOT the same diagnosis as CommandRateExcessive (a client that sent too much versus a server that fell behind draining, opposite remediations). GOLDENS DO NOT MOVE: golden_sha256 is byte-identical to row 6's, because enum membership has NO golden representation — a golden row is a byte vector a codec produced, and no codec encodes an enum declaration. Rows 3 and 4 are the precedent; the appending script pinned the digest before and after and voids on any movement, so this is measured rather than asserted. ALSO IN v7, none of it a new atom: the three already-emitted command refusals in Networking/Players/NetworkPlayerOwnership.cs (sender_mismatch, non_finite, range) and the protocol-version refusal in Networking/Bootstrap/ConnectionApprovalGate.cs now NAME the diagnostic and derive the wire string from it, instead of retyping the string beside it. THE REGISTERED STRING WINS on every disagreement between a member name and its §C13 code — every archived B1 trace carries the strings, so renaming one to match a C# member would silently reclassify history. reason-codes.tsv gains two `planned` rows for members that had no registered code (command_byte_limit, command_queue_overflow); duplicate_or_out_of_order is NOT retired here, because §C13's registry says it is retired by the change that SPLITS it into command_duplicate/command_stale, and that change is D-1. SLOT: this consumes the B2_D EXECUTION_MAP §5 D-0 slot at 6->7 — the figure this row itself enacts (Version 6->7, row 7). The map's FOURTH annotation briefly printed 7->8 by double-count; its FIFTH annotation (2026-08-06) is the governing correction and re-derives the figure from the ledger. The third annotation and row 6's note text were correct as written. Approval: standing user delegation + adversarial review APPROVE (demo path)." >> "$HIST"

# 6. Post-verify. The goldens must be untouched (this is the round-trip obligation's
#    answer for a bump that appends no vectors) and the gate must land all-green.
post_gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$post_gold_sha" = "$EXPECT_GOLDEN_SHA" ] \
  || void "the goldens moved during this transaction ($post_gold_sha) — restore from git and re-review"

out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":7,\"surface_fingerprint\":\"$fp7\",\"golden_sha256\":\"$post_gold_sha\",\"golden_rows_appended\":0,\"surface_atoms_added\":$EXPECT_ENUM_LINES,\"a2_005\":0,\"a2_006\":0,\"note\":\"D-0 frozen at v7; the goldens are byte-identical to row 6 by measurement, because enum membership has no golden representation\"}"
