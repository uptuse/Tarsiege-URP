#!/bin/bash
# apply-v4-history.sh — protocol v4 history append (ADR-0007 identity constants).
#
# ADVERSARIALLY APPROVED 2026-08-05 (dynamic collider / scene-entity identity review;
# see ADR-0007 and the record in docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md).
# Everything else in the package is already applied agent-side: SceneAuthoredEntityIds
# (bit 49) and SimColliderIdSpace (bit 31 partition), Version 3→4, pin test 4. This
# script performs the ONE deny-listed act — appending the protocol-history row —
# computing the v4 fingerprint under YOUR hand at run time (the goldens are untouched by
# design: const membership has no golden representation, which the appended note
# records). The v3-era fingerprint is deliberately absent from this file: it was
# computed at Version = 3, and the Version const is itself a surface atom, so the true
# v4 fingerprint differs and may only come from the checker at run time.
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree
# differs from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v4-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"
BASE_COMMIT="${TARSIEGE_V4_BASE:-76e59d0}"
EXPECT_GOLDEN_SHA="${TARSIEGE_V4_GOLDEN_SHA:-7ec064c4b13009f4c582f72c9a00c57fb8037ceb85f358239be7e12f4ff24d4c}"

# Reviewed scope: the tree may differ from the base commit only in these paths.
# Extended 2026-08-05 by the coordinator with the accepted step-4-minimal set
# (committed 32193ca; wire surface proven unmoved, --print-surface diff empty).
ALLOWED_PATHS="Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Tools/session/apply-v4-history.sh
docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs
Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs.meta
Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs
Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs
Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs.meta
Tools/boundary/a2/reason-codes.tsv
Tools/boundary/a2/trace-events.tsv
Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs
Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs
Assets/Scripts/Runtime/Simulation/SimulationRuntimeBridges.cs
Assets/UniversalRenderPipelineGlobalSettings.asset
Tools/smoke-linux-server.sh
Tools/smoke-two-process.sh
docs/MULTIPLAYER_PARALLEL_BOARD.md
Assets/Screenshots/JetpackPhase4/phase4_left_carve.png
Assets/Screenshots/JetpackPhase4/phase4_right_carve.png"

void() { echo "{\"verdict\":\"void\",\"message\":\"$1\"}"; exit 2; }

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
grep -q "public const ushort Version = 4;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 4"
grep -q "public const ulong SceneAuthoredNamespace = 1UL << 49;" Assets/Scripts/Simulation/SceneAuthoredEntityIds.cs \
  || void "SceneAuthoredEntityIds lacks the bit-49 namespace const"
grep -q "public const uint LifecycleBit = 1U << 31;" Assets/Scripts/Simulation/SimColliderIdSpace.cs \
  || void "SimColliderIdSpace lacks the bit-31 partition const"
grep -q "public const uint ForgeMask = LifecycleBit - 1U;" Assets/Scripts/Simulation/SimColliderIdSpace.cs \
  || void "SimColliderIdSpace lacks the forge-authored mask const"
gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_GOLDEN_SHA" ] || void "goldens moved ($gold_sha); this bump must not touch them"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "3" ] || void "last history row is version '$last_ver', expected 3"

# 3. Compute the v4 fingerprint under the operator's hand.
fp4="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp4" in ????????????????) ;; *) void "could not compute the v4 fingerprint" ;; esac

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":4,\"surface_fingerprint\":\"$fp4\",\"golden_sha256\":\"$gold_sha\",\"note\":\"preconditions hold; run without --check to append\"}"
  exit 0
fi

printf '4\t%s\t%s\t%s\n' "$fp4" "$gold_sha" \
"Scene-entity and collider identity constants (ADR-0007), 2026-08-05. The scene-authored entity namespace (bit 49) and the collider-id space partition (bit 31) constants join the surface per ADR-0007; golden sha BYTE-IDENTICAL to rows 2-3 by design (const membership has no golden representation; no codec, message, or config layout moved); approval: standing user delegation + adversarial review APPROVE." >> "$HIST"

# 4. The gate must land all-green on A2-005 and A2-006.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":4,\"surface_fingerprint\":\"$fp4\",\"golden_sha256\":\"$gold_sha\",\"a2_005\":0,\"a2_006\":0,\"note\":\"ADR-0007 identity constants frozen at v4; every B2_D map §5 version slot shifts +1 again\"}"
