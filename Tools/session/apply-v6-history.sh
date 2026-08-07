#!/bin/bash
# apply-v6-history.sh — protocol v6: the C5 bundle freeze.
#
# WHAT v6 CONTAINS (and why it is one bump, not six): HealthState schema 2 with the C5
# death pair, ProjectileState + its codec, PackControllerState v4's count-prefixed
# projectile collection, ProjectileEventIdentity's three constants,
# SplashTargetSet.DefaultCapacity, and the milestone-0 layout-clause widening that put six
# governed structs' whole field lists into the surface. Ruling R17 deferred A2-006 for the
# length of the bundle so these landed as ONE ritual instead of six permanent
# protocol-history rows; docs/proposed/phase-c5/FINGERPRINT_LEDGER.md entries 1-10 are the
# price that deferral was granted at, and entry 10 enumerates the exact four findings this
# script must clear.
#
# ADVERSARIALLY APPROVED: see the C5 record in
# docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md. Everything else in the package is
# already applied agent-side: SimulationProtocol.Version 5->6, the TarsiegeProtocolTests pin,
# the B2_D §5 renumber note (+1 again), and the whole C5 bundle itself.
#
# THIS SCRIPT DIFFERS FROM v5 IN ONE IMPORTANT WAY: v5 appended ONE golden row, a message
# SIGNATURE the checker could print. v6 appends SIX STATE-STRUCT ROWS, and a state golden is
# a BYTE VECTOR — no shell tool can compute one, only the codec can. So the bytes are
# produced by Pipeline.EmitProtocolGoldenVectors (which runs the real
# HealthStateCodec/ProjectileStateCodec/PackControllerStateCodec) into Artifacts, and this
# script re-derives each struct's EXPECTED LENGTH from the checker's own surface print and
# refuses any row whose length disagrees. Nothing here is transcribed: a golden somebody
# typed is a golden nobody verified.
#
# THE THING THE FINGERPRINT CANNOT SHOW, and the reason the note below says it in words:
# C5 milestone 6 moved hitscan weapon spread from UnityEngine.Random to
# RngStream.WeaponSpread. DeterministicRng.AlgorithmVersion is UNCHANGED at 1 — the
# algorithm did not move, only which stream a decision draws from — so no surface atom
# records it, and a v5 peer and a v6 peer compute different combat outcomes. The history
# note is the only place a reader can learn that.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# FOR THE NEXT SCRIPT AUTHOR (v7+). Two defects the v6 freeze review found in the shape
# below. They are recorded here rather than patched into this file BECAUSE THIS SCRIPT HAS
# ALREADY RUN: editing a spent transaction's logic would falsify the record of what was
# actually executed under the operator's hand. Copy the CORRECTED forms, not the ones
# further down.
#
# (b) ALLOWED_PATHS matching must be EXACT-LINE, not substring. The idiom below is
#         case "$ALLOWED_PATHS" in *"$f"*) ;; *) extra="$extra $f" ;; esac
#     which admits any changed path that happens to be a SUBSTRING of an allowed one — a
#     stray `docs/FOO.md.orig` slips through on the strength of `docs/FOO.md`, and every
#     `X.cs.meta` is admitted by `X.cs` whether or not the author thought about it. That
#     leniency was load-bearing by accident in v6 (see the .meta note below); relying on an
#     accident is how the next transaction launders a file nobody reviewed. Use:
#
#         if ! printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "$f"; then
#           extra="$extra $f"
#         fi
#
#     and then list every `.meta` EXPLICITLY, which v6 already does.
#
# (c) The staleness check must cover EVERY governed source, not the first one. Below it is
#         [ "$VECTORS" -nt "Assets/Scripts/Simulation/HealthState.cs" ]
#     which proves the vectors are newer than ONE struct. A change to ProjectileState.cs
#     after the last generator run leaves stale bytes that still pass, because the length
#     check only catches a size change — a same-width field reorder sails through. Use:
#
#         for src in $GOVERNED_SOURCES; do
#           [ "$VECTORS" -nt "$src" ] || void "$VECTORS is older than $src — regenerate it"
#         done
#
#     with GOVERNED_SOURCES listing one source file per struct in GOVERNED, and assert the
#     two lists have the same length so adding a struct to one cannot silently skip the
#     other. Better still, have the generator stamp the tree sha it ran against into the
#     vectors header and compare that instead of mtimes, which a checkout can reorder.
# ─────────────────────────────────────────────────────────────────────────────────────
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree differs
# from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v6-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
VECTORS="Artifacts/protocol-goldens/state-vectors.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"

# The base commit is stamped at review time. It is deliberately NOT a guess: an unset base
# voids rather than defaulting to HEAD, because "diff against whatever is checked out" is
# not a freshness pin at all.
BASE_COMMIT="${TARSIEGE_V6_BASE:-63e4c89}"

# The PRE-state golden sha: the digest row 5 shipped (rows 2-4 shipped 7ec064c4...; row 5 introduced this one).
EXPECT_PRE_GOLDEN_SHA="${TARSIEGE_V6_PRE_GOLDEN_SHA:-29e73d5afc344cec30a24b103c93088abe226e1ecd45affb9a0d9d00c3068643}"
# The surface fingerprint OF THE REVIEWED TREE — which already includes the Version 5->6
# bump, because SimulationProtocol.Version is itself a const in Assets/Scripts/Simulation and
# therefore a surface atom (the v4 lesson, recorded in B2_D EXECUTION_MAP SC5: "any change
# that adds a constant to the Simulation assembly spends a version"). Ledger entries 7-10
# measured 802b27a191419ace at Version 5; bumping the const alone moved it to the value
# below, and that is the number the history row will carry.
EXPECT_PRE_FP="${TARSIEGE_V6_PRE_FP:-f6927221b994d563}"

# The governed structs this append pins, and nothing else. A seventh struct appearing in
# the vectors file is an unreviewed golden and voids the transaction.
GOVERNED="HealthState ProjectileState PackControllerState"

# Reviewed scope: the tree may differ from the base commit only in these paths. The
# screenshot pair and the URP global settings asset are listed because Unity rewrites them
# on almost every editor session — known churn, reviewed as noise, not as content (the v5
# lesson: omitting them voided a correct transaction). Every NEW .cs is listed WITH its
# .meta — Unity writes the pair, and a --check run voided on exactly that omission before
# this line existed, which is the pin doing its job rather than a formality.
ALLOWED_PATHS="Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Scripts/Runtime/Core/Health.cs
Assets/Scripts/Runtime/Core/DamageInfo.cs
Assets/Scripts/Runtime/Presentation/CommittedEventHandlers.cs
Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs
Assets/Scripts/Runtime/Simulation/SimulationDamageEgress.cs
Assets/Scripts/Runtime/Simulation/SimulationDamageEgress.cs.meta
Assets/Scripts/Runtime/Simulation/DamageEgressSystems.cs
Assets/Scripts/Runtime/Simulation/DamageEgressSystems.cs.meta
Assets/Scripts/Runtime/Simulation/AvatarGameplaySystem.cs
Assets/Scripts/Runtime/Weapons/HitscanWeaponDef.cs
Assets/Scripts/Runtime/Weapons/BeamWeaponDef.cs
Assets/Scripts/Runtime/Weapons/WeaponHitOrdering.cs
Assets/Scripts/Runtime/Weapons/WeaponHitOrdering.cs.meta
Assets/Scripts/Runtime/Weapons/WeaponController.cs
Assets/Scripts/Runtime/Weapons/FireContext.cs
Assets/Scripts/SimulationUnity/SimColliderRegistry.cs
Assets/Scripts/Editor/Build/ProtocolGoldenVectors.cs
Assets/Scripts/Editor/Build/ProtocolGoldenVectors.cs.meta
Assets/Scripts/Editor/Build/PipelineSteps.cs
Assets/Scripts/Editor/Build/Pipeline.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Assets/Tests/EditMode/Simulation/C5HealthDeathTests.cs
Assets/Tests/EditMode/Simulation/C5WeaponDeterminismTests.cs
Assets/Tests/EditMode/Simulation/C5WeaponDeterminismTests.cs.meta
Assets/Tests/PlayMode/C5ProjectilePlayModeTests.cs
Assets/Tests/PlayMode/C4ShippingSceneBindPlayModeTests.cs
Assets/Tests/PlayMode/C4ProductionLifecyclePlayModeTests.cs
Tools/forge-graph.tsv
Tools/session/apply-v6-history.sh
docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
docs/STATUS.generated.md
docs/proposed/phase-c5/FINGERPRINT_LEDGER.md
Assets/Screenshots/JetpackPhase4/phase4_left_carve.png
Assets/Screenshots/JetpackPhase4/phase4_right_carve.png
Assets/UniversalRenderPipelineGlobalSettings.asset"

void() { echo "{\"verdict\":\"void\",\"message\":\"$1\"}"; exit 2; }

# 0. The pin must have been stamped.
case "$BASE_COMMIT" in
  __SET_AT_REVIEW__) void "BASE_COMMIT was never stamped — set TARSIEGE_V6_BASE to the reviewed commit, or edit the constant and re-review" ;;
esac
git rev-parse --verify "$BASE_COMMIT^{commit}" >/dev/null 2>&1 \
  || void "base commit $BASE_COMMIT does not exist in this repository"

# 1. Scope freshness: nothing outside the reviewed set may have moved.
changed="$(git diff --name-only "$BASE_COMMIT" 2>/dev/null; git ls-files --others --exclude-standard)"
[ -n "$changed" ] || void "cannot enumerate changes vs $BASE_COMMIT"
extra=""
while IFS= read -r f; do
  [ -z "$f" ] && continue
  case "$ALLOWED_PATHS" in *"$f"*) ;; *) extra="$extra $f" ;; esac
done <<EOF_CHANGED
$changed
EOF_CHANGED
[ -z "$extra" ] || void "unreviewed changes present:$extra — re-review before appending"

# 2. State preconditions.
grep -q "public const ushort Version = 6;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 6"
grep -q "Is.EqualTo(6)" Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs \
  || void "the protocol pin test still expects a version other than 6"
grep -q "AlgorithmVersion = 1" Assets/Scripts/Simulation/DeterministicRng.cs \
  || void "DeterministicRng.AlgorithmVersion is not 1 — the note below claims it is unchanged"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "5" ] || void "last history row is version '$last_ver', expected 5"
gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_PRE_GOLDEN_SHA" ] \
  || void "goldens already moved ($gold_sha); this transaction expects the v2-v5 digest"
pre_fp="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] \
  || void "surface fingerprint is $pre_fp, not the reviewed $EXPECT_PRE_FP — the tree moved"
for st in $GOVERNED; do
  grep -q "	$st	" "$GOLD" && void "the goldens already carry a $st row; this script appends it"
done

# 3. The vectors must exist, and must come from the codecs.
[ -f "$VECTORS" ] || void "$VECTORS is missing — run: Tools/unity-batch.sh EmitProtocolGoldenVectors"
[ "$VECTORS" -nt "Assets/Scripts/Simulation/HealthState.cs" ] \
  || void "$VECTORS is older than HealthState.cs — regenerate it against this tree"

# 4. Derive each struct's EXPECTED byte length from the checker's OWN surface print, and
#    refuse any row that disagrees. This is the whole reason the vectors are trustworthy:
#    the tool that will later verify the goldens is the tool that sizes them now.
surface="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null)"
[ -n "$surface" ] || void "could not read the checker's surface print"

rows=0
pending=""
while IFS=$'\t' read -r id type hex desc; do
  case "$id" in ''|'#'*) continue ;; esac
  case " $GOVERNED " in *" $type "*) ;; *) void "vectors file carries an unreviewed struct '$type'" ;; esac
  case "$hex" in ''|*[!0-9a-f]*) void "$id: the vector is not lowercase hex" ;; esac
  len=${#hex}
  [ $((len % 2)) -eq 0 ] || void "$id: odd number of hex digits"
  size="$(printf '%s\n' "$surface" | awk -F= -v c="const ${type}Codec.ByteSize" '$1==c{print $2; exit}')"
  case "$size" in ''|*[!0-9]*) void "$type's codec ByteSize is not an integer literal in the surface; the length cannot be checked" ;; esac
  [ $((len / 2)) -eq "$size" ] \
    || void "$id: the vector is $((len / 2)) bytes but ${type}Codec.ByteSize is $size"
  rows=$((rows + 1))
  pending="$pending$id	$type	$hex	$desc
"
done < "$VECTORS"

[ "$rows" -ge 6 ] || void "expected at least six golden rows (two per governed struct), found $rows"
for st in $GOVERNED; do
  printf '%s' "$pending" | grep -q "	$st	" || void "no golden row for governed struct $st"
done

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":6,\"base_commit\":\"$BASE_COMMIT\",\"golden_rows\":$rows,\"governed_structs\":\"$GOVERNED\",\"pre_golden_sha256\":\"$gold_sha\",\"pre_surface_fingerprint\":\"$pre_fp\",\"note\":\"preconditions hold; run without --check to append the golden rows and the history row\"}"
  exit 0
fi

# 5. Append the golden rows, THEN recompute the digest they ship with.
printf '%s' "$pending" >> "$GOLD"
new_gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"

# 6. Compute the v6 fingerprint under the operator's hand.
fp6="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp6" in ????????????????) ;; *) void "could not compute the v6 fingerprint" ;; esac

printf '6\t%s\t%s\t%s\n' "$fp6" "$new_gold_sha" \
"C5 bundle freeze, 2026-08-06. Deterministic projectiles and the death split, landed as ONE bump under ruling R17's deferral rather than six permanent rows (ledger: docs/proposed/phase-c5/FINGERPRINT_LEDGER.md entries 1-10, one per milestone, each naming the atoms it spent). SURFACE: HealthState schema 1->2 with the C5 death pair (DeathTick, DespawnCommitTick), HealthStateCodec.ByteSize 11->27; ProjectileState + ProjectileStateCodec at 65 bytes; PackControllerState v4 with a count-prefixed, EntityId-ascending projectile collection, PackControllerStateCodec.ByteSize 367; ProjectileEventIdentity's LowMask/ProjectileSalt=4/RequestSalt=5; SplashTargetSet.DefaultCapacity; and the milestone-0 LAYOUT CLAUSE WIDENING, which put six governed structs' whole instance-field lists into the surface as coverage (no struct content changed by the widening itself). GOLDENS MOVE, and by more than v5: the vectors gain SIX state-struct rows, two each for HealthState, ProjectileState and PackControllerState, produced by the codecs themselves via Pipeline.EmitProtocolGoldenVectors and length-checked against the checker's own ByteSize surface — never transcribed. THE CHANGE THE FINGERPRINT CANNOT SHOW: hitscan weapon spread moved from UnityEngine.Random to RngStream.WeaponSpread, keyed on (matchSeed, shooterEntity, executingTick). Which stream a decision draws from changed; the ALGORITHM did not, so DeterministicRng.AlgorithmVersion is UNCHANGED AT 1 and no surface atom records the reassignment — a v5 peer and a v6 peer therefore compute different combat outcomes, and this sentence is the only record of it. RngStream.Ai does NOT yet carry flare seduction: Flare, MissileLock, HomingMissile and DeployableMine were not migrated with Projectile, and this row deliberately does not claim them (an append-only row that overclaims cannot be corrected). Also in v6: damage and death leave the tick through the C4 committed-event layer (DamageDealt, ObjectDestroyed) instead of static GameEvents raises, the hitscan/beam hit sort gained the SC6 tie-break (quantized distance, then StableColliderId), and SPLASH TARGET SELECTION AND ORDERING BECAME CANONICAL PER SC6 — quantized distance then stable collider id, select-then-sort under overflow — where v5 resolved in backend order; all behaviour, none of it a new atom beyond SplashTargetSet.DefaultCapacity. SUPERSESSIONS, per the v5 precedent: D-6's baseline/state channel still inherits the deletion of NetworkPlayerOwnership._replicatedHealth (v5's row), and that deletion is its own bump; every Phase D slot shifts +1 again (D-0 6->7 ... D-9 12->13, B2_D EXECUTION_MAP SC5). Approval: standing user delegation + adversarial review APPROVE (demo path)." >> "$HIST"

# 7. The gate must land all-green on A2-005 and A2-006. Entry 10 of the ledger enumerates
#    the exact four findings this append is supposed to clear; anything left is a surprise.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 — investigate; ledger entry 10 lists the four findings this append clears\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":6,\"surface_fingerprint\":\"$fp6\",\"golden_sha256\":\"$new_gold_sha\",\"golden_rows_appended\":$rows,\"a2_005\":0,\"a2_006\":0,\"note\":\"C5 frozen at v6; the RNG stream reassignment is recorded in the history note because no surface atom can carry it\"}"
