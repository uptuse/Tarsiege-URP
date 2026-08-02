#!/bin/bash
# apply-c4-freeze.sh — the C2+C3+C4 protocol freeze, as one verified transaction.
#
# ADVERSARIALLY APPROVED 2026-08-02 (see the freeze record in
# docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md). The reviewer executed this
# exact transaction on a scratch tree and pinned the expected outcome; this script
# refuses to run if the tree has moved since that review (exit 2, verdict "void").
#
# Running this script IS the human blessing: it writes the two deny-listed files
# (Tools/boundary/a2/golden/protocol-vectors.tsv, Tools/boundary/a2/protocol-history.tsv)
# that agents are mechanically blocked from touching. bash 3.2 compatible; JSON verdict.
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK="Tools/check-simulation-boundary.sh"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
HIST="Tools/boundary/a2/protocol-history.tsv"
PRIM="Assets/Scripts/Simulation/SimulationPrimitives.cs"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"

EXPECT_PRE_FP="ee01f77932ea6949"
EXPECT_PRE_SHA="23451cf385691f511b725b203fe4f62fcea6d33bebb1a43c3007a1541011f610"
EXPECT_POST_FP="0f0d3f1204c9fd4e"
EXPECT_POST_SHA="7ec064c4b13009f4c582f72c9a00c57fb8037ceb85f358239be7e12f4ff24d4c"
OLD_ROW="SimulationConfig	SimulationConfigLayout	c7ba221535d2a906	simconfig|SimulationConfig|1:-:ushort:ProtocolVersion|2:-:ushort:TickRate|3:-:byte:MovementSubsteps|4:-:ulong:MatchSeed|5:-:ContentHash256:ContentHash"
NEW_ROW="SimulationConfig	SimulationConfigLayout	6b86c1a414fac313	simconfig|SimulationConfig|1:-:ushort:ProtocolVersion|2:-:ushort:TickRate|3:-:byte:MovementSubsteps|4:-:ulong:MatchSeed|5:-:ContentHash256:ContentHash|6:-:ushort:DistanceQuantumMillimetres"

fp() { RG="$RG_BIN" "$CHECK" --print-fingerprint 2>/dev/null | awk -v k="$1" '$1==k{print $2}'; }

# 1. Freshness: the tree must still be exactly what the reviewer approved.
pre_fp="$(fp surface_fingerprint)"; pre_sha="$(fp golden_sha256)"; pre_ver="$(fp protocol_version)"
if [ "$pre_ver" != "1" ] || [ "$pre_fp" != "$EXPECT_PRE_FP" ] || [ "$pre_sha" != "$EXPECT_PRE_SHA" ]; then
  echo "{\"verdict\":\"void\",\"message\":\"surface moved since the adversarial review (version=$pre_ver fp=$pre_fp sha=$pre_sha); re-review before freezing\"}"
  exit 2
fi
if ! grep -q "public const ushort Version = 1;" "$PRIM"; then
  echo '{"verdict":"void","message":"SimulationProtocol.Version is not 1; tree inconsistent"}'
  exit 2
fi

# 2. The three coordinated edits.
python3 - "$PRIM" "$GOLD" "$OLD_ROW" "$NEW_ROW" <<'EOF' || { echo '{"verdict":"tool-error","message":"edit failed; tree may be partially modified — restore from git"}'; exit 2; }
import sys
prim, gold, old_row, new_row = sys.argv[1:5]
src = open(prim, encoding="utf-8").read()
needle = "public const ushort Version = 1;"
assert src.count(needle) == 1, "Version const not found exactly once"
open(prim, "w", encoding="utf-8").write(src.replace(needle, "public const ushort Version = 2;"))
g = open(gold, encoding="utf-8").read()
assert g.count(old_row) == 1, "golden SimulationConfigLayout row not found exactly once"
open(gold, "w", encoding="utf-8").write(g.replace(old_row, new_row))
EOF

# 3. Recompute and require the reviewer's pinned outcome.
post_fp="$(fp surface_fingerprint)"
post_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
if [ "$post_fp" != "$EXPECT_POST_FP" ] || [ "$post_sha" != "$EXPECT_POST_SHA" ]; then
  echo "{\"verdict\":\"void\",\"message\":\"post-edit values (fp=$post_fp sha=$post_sha) differ from the reviewed outcome; restore from git and re-review\"}"
  exit 2
fi

printf '2\t%s\t%s\t%s\n' "$post_fp" "$post_sha" \
"C2+C3+C4 freeze, 2026-08-02. Clears both deferred A2-006 findings. Surface adds committed events with tagged ActionStreamId (partially delivering what B2_D map §5 reserved for D-4), the five committed event payload codecs, SimulationSpawnedEntityIds, PackControllerState v3 (102 bytes, deployable identity), SimTickScope commit window; SimulationConfig layout 6b86c1a414fac313 (6th field DistanceQuantumMillimetres). Approval: user delegation (in chat, 2026-08-02) + adversarial review APPROVE; beautiful-lovelace restatement SUPERSEDED; vehicle rows 7002/7003 accepted for freeze, Phase F revisits. NOTE: every B2_D map §5 version slot shifts +1, and its §6.3 SimulationConfig lane-free premise is obsolete since the second restatement." >> "$HIST"

# 4. Gate must land at A2-006 == 0 (A2-005 x2 remains until manifest closure).
out="$(RG="$RG_BIN" "$CHECK" 2>&1)"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
if [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"A2-006 still reports $a2006 finding(s) after the transaction — investigate before trusting the freeze\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":2,\"surface_fingerprint\":\"$post_fp\",\"golden_sha256\":\"$post_sha\",\"a2_006\":0,\"a2_005_remaining\":\"$a2005\",\"note\":\"run EditMode+PlayMode suites and reddiff next; then manifest closure (acceptance queue 2)\"}"
