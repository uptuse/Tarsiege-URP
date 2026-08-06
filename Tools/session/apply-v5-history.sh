#!/bin/bash
# apply-v5-history.sh — protocol v5: demo-scoped health replication.
#
# ADVERSARIALLY APPROVED 2026-08-05 (frontier ruling R8–R11; see the record in
# docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md). Everything else in the
# package is already applied agent-side: the NetworkVariable, Health.ApplyReplicated,
# protocol-messages.tsv row 4, Version 4→5, pin test 5, B2_D §5 renumber.
#
# THIS SCRIPT DIFFERS FROM v3/v4 IN ONE IMPORTANT WAY: the goldens MOVE. A message has
# golden representation, so the vectors gain one ProtocolMessageSchema row. That row is
# computed from the checker's own message-surface output at run time and never
# transcribed — a golden somebody typed is a golden nobody verified. The fingerprint and
# the new golden sha are likewise computed under YOUR hand; neither appears in this file.
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree
# differs from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v5-history.sh [--check]   (--check = verify only)
set -u
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"repo root not found"}'; exit 2; }

CHECK_ONLY="${1:-}"
CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
MSGS="Tools/boundary/a2/protocol-messages.tsv"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"
BASE_COMMIT="${TARSIEGE_V5_BASE:-cf6d9c4}"
# The PRE-state golden sha: rows 2, 3 and 4 all shipped with this digest. If the goldens
# have already moved, someone edited them ahead of this script and the transaction is void.
EXPECT_PRE_GOLDEN_SHA="${TARSIEGE_V5_PRE_GOLDEN_SHA:-7ec064c4b13009f4c582f72c9a00c57fb8037ceb85f358239be7e12f4ff24d4c}"
MEMBER="NetworkPlayerOwnership._replicatedHealth"

# Reviewed scope: the tree may differ from the base commit only in these paths.
# The screenshot pair and the URP global settings asset are listed because Unity rewrites
# them on almost every editor session — known churn, reviewed as noise, not as content.
ALLOWED_PATHS="Assets/Scripts/Core/Health.cs
Assets/Scripts/Runtime/Core/Health.cs
Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Tools/boundary/a2/protocol-messages.tsv
Tools/session/apply-v5-history.sh
Tools/playtest/sessions/20260806.jsonl
docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
docs/MULTIPLAYER_PARALLEL_BOARD.md
docs/HOWTO_PLAY_WITH_FRIENDS.md
Assets/Screenshots/JetpackPhase4/phase4_left_carve.png
Assets/Screenshots/JetpackPhase4/phase4_right_carve.png
Assets/UniversalRenderPipelineGlobalSettings.asset"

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
grep -q "public const ushort Version = 5;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 5"
grep -q "NetworkVariable<float> _replicatedHealth" \
  Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs \
  || void "the replicated-health NetworkVariable is not declared"
grep -q "public void ApplyReplicated" Assets/Scripts/Runtime/Core/Health.cs \
  || void "Health.ApplyReplicated is missing"
grep -q "	$MEMBER	" "$MSGS" || void "protocol-messages.tsv has no row for $MEMBER"
grep -q "$MEMBER" "$GOLD" && void "the goldens already carry $MEMBER; this script appends it"
gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_PRE_GOLDEN_SHA" ] \
  || void "goldens already moved ($gold_sha); this transaction expects the v2-v4 digest"
last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "4" ] || void "last history row is version '$last_ver', expected 4"

# 3. Derive the golden row from the checker's OWN message surface. Never transcribed:
#    the fingerprint and the canonical signature both come from the tool that will later
#    verify them, so a typo cannot become a blessed golden.
surface_line="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null \
  | awk -v m="$MEMBER" '$0 ~ m && /netvar\|/ {print; exit}')"
[ -n "$surface_line" ] || void "could not read $MEMBER from the checker's message surface"
sig="$(printf '%s\n' "$surface_line" | grep -o 'netvar|[^ ]*')"
[ -n "$sig" ] || void "could not extract the canonical wire signature for $MEMBER"
fp="$(grep -v '^#' "$MSGS" | awk -F'\t' -v m="$MEMBER" '$2==m{print $5; exit}')"
case "$fp" in ????????????????) ;; *) void "schema fingerprint for $MEMBER is not 16 hex" ;; esac

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":5,\"golden_row_member\":\"$MEMBER\",\"schema_fingerprint\":\"$fp\",\"pre_golden_sha256\":\"$gold_sha\",\"note\":\"preconditions hold; run without --check to append the golden row and the history row\"}"
  exit 0
fi

# 4. Append the golden row, THEN recompute the digest it shipped with.
printf '%s\tProtocolMessageSchema\t%s\t%s\n' "$MEMBER" "$fp" "$sig" >> "$GOLD"
new_gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"

# 5. Compute the v5 fingerprint under the operator's hand.
fp5="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp5" in ????????????????) ;; *) void "could not compute the v5 fingerprint" ;; esac

printf '5\t%s\t%s\t%s\n' "$fp5" "$new_gold_sha" \
"Demo-scoped health replication, 2026-08-05. NetworkPlayerOwnership._replicatedHealth — a server-write, everyone-read NetworkVariable<float> — joins the message surface so a client learns the server revived it; without it a networked death was permanent. UNLIKE rows 3 and 4 the golden sha MOVES: a message has golden representation, and the vectors gain one ProtocolMessageSchema row for this member. It is a §C6 PRESENTATION FEED only — the client displays the server's answer and nothing in the simulation reads it, which the asmdef ladder enforces rather than merely asserts. maxHealth is deliberately NOT replicated (armor content, already agreed through the content manifest); energy is excluded. Superseded and DELETED by D-6's baseline/state channel, and that deletion is its own version bump. Approval: standing user delegation + adversarial review APPROVE (demo path)." >> "$HIST"

# 6. The gate must land all-green on A2-005 and A2-006.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":5,\"surface_fingerprint\":\"$fp5\",\"golden_sha256\":\"$new_gold_sha\",\"a2_005\":0,\"a2_006\":0,\"note\":\"health replication frozen at v5; D-6 inherits its deletion and a slot for it\"}"
