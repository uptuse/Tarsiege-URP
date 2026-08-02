#!/bin/bash
# apply-v3-history.sh — protocol v3 history append (SimulationContentKind widening).
#
# ADVERSARIALLY APPROVED 2026-08-02 (manifest-closure review; see the record in
# docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md). Everything else in the
# package is already applied agent-side: enum Vehicle=9/TurretBarrel=10, Version 2→3,
# pin test 3, sources/manifest/ceiling/id_alloc migrations. This script performs the
# ONE deny-listed act — appending the protocol-history row — computing the v3
# fingerprint under YOUR hand at run time (the goldens are untouched by design:
# enum membership has no golden representation, which the appended note records).
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree
# differs from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v3-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"
BASE_COMMIT="${TARSIEGE_V3_BASE:-60b1aa1}"
EXPECT_GOLDEN_SHA="${TARSIEGE_V3_GOLDEN_SHA:-7ec064c4b13009f4c582f72c9a00c57fb8037ceb85f358239be7e12f4ff24d4c}"

# Reviewed scope: the tree may differ from the base commit only in these paths.
ALLOWED_PATHS="Assets/Scripts/Simulation/SimulationContent.cs
Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Tools/content/id_alloc.py
Tools/boundary/a2/content-sources.tsv
Tools/boundary/a2/content-manifest.tsv
Tools/boundary/a2/config.tsv
Tools/session/apply-v3-history.sh
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md"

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
grep -q "public const ushort Version = 3;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 3"
grep -q "Vehicle = 9," Assets/Scripts/Simulation/SimulationContent.cs \
  || void "SimulationContentKind lacks Vehicle = 9"
gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_GOLDEN_SHA" ] || void "goldens moved ($gold_sha); this bump must not touch them"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "2" ] || void "last history row is version '$last_ver', expected 2"

# 3. Compute the v3 fingerprint under the operator's hand.
fp3="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp3" in ????????????????) ;; *) void "could not compute the v3 fingerprint" ;; esac

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":3,\"surface_fingerprint\":\"$fp3\",\"golden_sha256\":\"$gold_sha\",\"note\":\"preconditions hold; run without --check to append\"}"
  exit 0
fi

printf '3\t%s\t%s\t%s\n' "$fp3" "$gold_sha" \
"SimulationContentKind widening (catalog #112 kind-migrate), 2026-08-02. Vehicle=9 and TurretBarrel=10 join the enum; the seven Unclassified manifest rows are reclassified, vehicle rows 4003/4004 added, unclassified ceiling ratcheted to 0. The golden sha is BYTE-IDENTICAL to row 2 by design: the moved surface atoms are two enum-member lines with no golden representation (no codec, message, or config layout changed) — this is a real §C8 content-kind change, not a ritual bump. Approval: standing user delegation + adversarial review APPROVE (manifest-closure package)." >> "$HIST"

# 4. The gate must land all-green on A2-005 and A2-006.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":3,\"surface_fingerprint\":\"$fp3\",\"golden_sha256\":\"$gold_sha\",\"a2_005\":0,\"a2_006\":0,\"note\":\"manifest closure complete; next: generated golden manifest + shipping-scene binding\"}"
