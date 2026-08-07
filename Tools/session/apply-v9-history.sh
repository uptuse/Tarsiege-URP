#!/bin/bash
# apply-v9-history.sh — protocol v9: D-2's clock estimator and missing-command policy.
#
# WHAT v9 CONTAINS, AND HOW LITTLE OF IT IS SURFACE. D-2 lands a client tick estimator with
# bounded slew, a named §C16 missing-command policy composed at the applier, a per-tick
# grant/spend instrument on the ingress budget, the send-cadence move off the wall clock,
# and a `delta` field on two trace events. FOUR SURFACE LINES come out of all of that:
#
#     enumdecl MissingCommandPolicy:byte
#     enumv MissingCommandPolicy.HoldLastInput=1
#     enumv MissingCommandPolicy.ZeroInput=2
#     const ClientTickEstimator.MaxSlewTicksPerUpdate=1
#
# plus SimulationProtocol.Version 8 -> 9, which is itself an atom (the v4 lesson) and is
# declared as one added and one removed, exactly as v8 declared it. 393 -> 397 lines.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# ***THIS IS A v7-SHAPE TRANSACTION: THE GOLDENS MUST NOT MOVE, AND THAT IS ASSERTED.***
#
# v8 was the first CHANGED-member bump and its script asserted the digest MOVED. v9 is the
# opposite case and getting it backwards would either void a correct transaction or, worse,
# pass a wrong one. Enum membership and a scalar const HAVE NO GOLDEN REPRESENTATION — a
# golden row is a byte vector a codec produced, and no codec encodes an enum declaration.
# Rows 3, 4 and 7 are the precedent. So:
#
#   * NOT ONE BYTE of protocol-vectors.tsv is written. The script does not open it for
#     writing at all; it takes its md5 before and after and refuses if they differ, which
#     is a stronger claim than "we did not intend to write it".
#   * The only file this transaction appends to is protocol-history.tsv, one row.
#   * Nit (c) is honoured in the form that is meaningful here: EVERY governed state-struct
#     source must be OLDER than the golden file. If one is newer, a governed struct moved
#     after the vectors were blessed and "byte-identical goldens" would be a claim about
#     stale bytes rather than an unchanged schema.
#
# THE AMENDED TEMPLATE, AS APPLIED HERE:
#
# (b) ALLOWED_PATHS matching is EXACT-LINE via `grep -qxF`, and 1b proves the matcher is
#     live rather than trusted. Every new .cs is listed WITH its .meta.
#
# (c) The staleness check covers EVERY governed source, and both governed lists are
#     asserted to be the same length so adding a struct to one cannot silently skip the
#     other.
#
# (d) THE STRUCTURAL STAMPING GUARD (the v6 incident). The sentinel appears exactly ONCE as
#     an executable value — the default assignment below — and the guard NEVER MENTIONS IT.
#     The guard tests the SHAPE of the value, so a naive global sed at stamping time cannot
#     rewrite the check along with the value, and an unstamped value still cannot pass.
#
# (e) THE NOTE IS A QUOTED HEREDOC (the row-7 eaten word). At v7 the note was a
#     double-quoted string containing a backtick pair, the shell ran it as command
#     substitution, and the row landed with a word missing. Inside a quoted heredoc nothing
#     expands at all — no backtick, no $, no backslash — so what a reviewer approved is
#     what lands. There are NO BACKTICKS IN ANY DOUBLE-QUOTED STRING in this script.
#
# (f) NEW AT v9 — THE C-D2-5 NEGATIVE. The review condition is that the surface diff is
#     EXACTLY four lines and that no other const lands under Assets/Scripts/Simulation. The
#     line count pins the total; step 4b pins the shape, by refusing any const or enum value
#     naming the two new types beyond the four declared.
#
# Freshness is git-scoped: it refuses to run (exit 2, no writes) unless the tree differs
# from the approved base commit ONLY in the reviewed file set.
# Usage: bash Tools/session/apply-v9-history.sh [--check]   (--check = verify only)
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
BASE_COMMIT="${TARSIEGE_V9_BASE:-__SET_AT_REVIEW__}"

# Row 8's golden digest. v9 does NOT move it; that INVARIANCE is asserted after.
EXPECT_GOLDEN_SHA="${TARSIEGE_V9_GOLDEN_SHA:-ec3e64fd5b35258278976011fb89d210a07202dc6e573bb1673c510e9a137088}"

# The surface fingerprint OF THE REVIEWED TREE — already including Version 8->9.
EXPECT_PRE_FP="${TARSIEGE_V9_PRE_FP:-647e6a6d9e040bfd}"

# Row 8's fingerprint. The transaction refuses if the tree still prints it, because that
# would mean the D-2 atoms are not in the tree at all.
EXPECT_ROW8_FP="d9a40d1cf64bea87"

# Total canonical surface lines the reviewed tree prints. 393 at v8; +5 -1 = 397.
EXPECT_SURFACE_LINES=397
EXPECT_ATOMS_ADDED=5
EXPECT_ATOMS_REMOVED=1

# The governed state structs and their sources, one row each. Asserted to be the same
# length (nit c) so a struct added to one list cannot silently skip the other. v9 writes no
# vectors, so the meaningful staleness question is whether any governed struct moved SINCE
# the vectors were blessed — if one did, "byte-identical goldens" is a claim about stale
# bytes rather than about an unchanged schema.
GOVERNED="PlayerMovementState HealthState PackControllerState ProjectileState PlayerCommand PlayerCommandPacket"
GOVERNED_SOURCES="Assets/Scripts/Simulation/PlayerMovementState.cs
Assets/Scripts/Simulation/HealthState.cs
Assets/Scripts/Simulation/PackControllerState.cs
Assets/Scripts/Simulation/ProjectileState.cs
Assets/Scripts/Simulation/PlayerCommand.cs
Assets/Scripts/Simulation/PlayerCommand.cs"

# Reviewed scope: the tree may differ from the base commit only in these paths. Every NEW
# .cs is listed WITH its .meta — Unity writes the pair, and under exact-line matching the
# .meta is not admitted by its .cs.
ALLOWED_PATHS="Assets/Scripts/Simulation/SimClockSync.cs
Assets/Scripts/Simulation/SimClockSync.cs.meta
Assets/Scripts/Simulation/MissingCommandPolicy.cs
Assets/Scripts/Simulation/MissingCommandPolicy.cs.meta
Assets/Scripts/Simulation/SimCommandQueue.cs
Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Scripts/Simulation/PlayerCommandValidator.cs
Assets/Scripts/Networking/Players/PlayerCommandIngress.cs
Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
Assets/Scripts/Runtime/Simulation/SimulationRuntimeBridges.cs
Assets/Scripts/Runtime/Simulation/SimulationHostBootstrap.cs
Assets/Tests/EditMode/Simulation/ClientTickEstimatorTests.cs
Assets/Tests/EditMode/Simulation/ClientTickEstimatorTests.cs.meta
Assets/Tests/EditMode/Simulation/MissingCommandResolverTests.cs
Assets/Tests/EditMode/Simulation/MissingCommandResolverTests.cs.meta
Assets/Tests/EditMode/Simulation/D2SlewCompositionTests.cs
Assets/Tests/EditMode/Simulation/D2SlewCompositionTests.cs.meta
Assets/Tests/EditMode/Simulation/SimCommandQueueTickDrainTests.cs
Assets/Tests/EditMode/Simulation/SimulationDiagnosticCodeTests.cs
Assets/Tests/EditMode/Simulation/PhaseC1SimulationHostTests.cs
Assets/Tests/EditMode/Networking/CommandBudgetInstrumentTests.cs
Assets/Tests/EditMode/Networking/CommandBudgetInstrumentTests.cs.meta
Assets/Tests/EditMode/Networking/CommandIngressDisciplineTests.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Assets/Tests/PlayMode/PhaseC1SimulationHostPlayModeTests.cs
Tools/boundary/a2/reason-codes.tsv
Tools/boundary/a2/trace-events.tsv
Tools/session/apply-v9-history.sh
docs/POSTURE.md
docs/STATUS.generated.md
docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md
docs/proposed/phase-d-2/BUNDLE_PLAN.md
docs/proposed/phase-d-2/BUNDLE_RECORD.md
docs/proposed/phase-d-2/README.md
docs/proposed/phase-d-2/MissingCommandPolicy.cs.proposed
docs/proposed/phase-d-2/SimClockSync.cs.proposed"

# THE ATOMS. Every surface line this bump ADDS, pre-declared at authoring time and measured
# after. The script refuses on any difference in either direction: a missing atom means the
# reviewed change is not the change in the tree, and an extra one means something rode in
# unreviewed.
#
# NOTE THE SHAPE. MissingCommandPolicy's members are PLAIN INTEGERS. Written as shifts the
# scanner prints the text unnormalised and A2-004's duplicate-value check goes blind to a
# future collision — the hazard D-1 hit with CommandButton, recorded in its bundle record.
EXPECT_ATOMS="const ClientTickEstimator.MaxSlewTicksPerUpdate=1
const SimulationProtocol.Version=9
enumdecl MissingCommandPolicy:byte
enumv MissingCommandPolicy.HoldLastInput=1
enumv MissingCommandPolicy.ZeroInput=2"

# Every surface line this bump REMOVES. One, and it is a change-in-place.
EXPECT_REMOVED="const SimulationProtocol.Version=8"

void() { echo "{\"verdict\":\"void\",\"message\":\"$1\"}"; exit 2; }

# 0. The pin must have been stamped. SHAPE check, not a literal comparison — see nit (d).
case "$BASE_COMMIT" in
  *[!0-9a-f]*) void "BASE_COMMIT is not a hex commit id — stamp TARSIEGE_V9_BASE (or the constant) with the reviewed commit and re-review" ;;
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
if printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "Tools/boundary/a2/trace-events.tsv.orig"; then
  void "the ALLOWED_PATHS matcher is not exact-line — a .orig sibling was admitted"
fi

# 2. State preconditions.
grep -q "public const ushort Version = 9;" Assets/Scripts/Simulation/SimulationPrimitives.cs \
  || void "SimulationProtocol.Version is not 9"
grep -q "Is.EqualTo(9)" Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs \
  || void "the protocol pin test still expects a version other than 9"
grep -q "public enum MissingCommandPolicy : byte" Assets/Scripts/Simulation/MissingCommandPolicy.cs \
  || void "MissingCommandPolicy is not declared where this transaction expects it"
grep -q "public sealed class ClientTickEstimator" Assets/Scripts/Simulation/SimClockSync.cs \
  || void "ClientTickEstimator is not declared where this transaction expects it"

# C-D2-6: the bridge this bundle deletes must actually be gone. A v9 that lands the policy
# beside the wall-clock timeout ships two missing-command policies with different triggers.
# The guard tests for the DECLARATION and the LATCH ASSIGNMENT, not for the name. The
# deletion is recorded in a comment that names both, exactly as this project records every
# deletion, and a guard that could not tell a comment from a declaration would refuse the
# very change it exists to verify — the same failure mode as a stamping guard that mentions
# its own sentinel.
if grep -q "const double CommandTimeoutSeconds" Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs; then
  void "the 250 ms wall-clock timeout constant is still declared — C-D2-6 requires the bridge deleted in the change that lands the resolver"
fi
if grep -q "_serverCommandTimedOut =" Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs; then
  void "the wall-clock timeout latch is still assigned — C-D2-6 requires the bridge deleted, not wrapped"
fi
if grep -q 'RecordEvidence("command_timeout"' Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs; then
  void "the retired command_timeout event is still written; registry.py turns a retired event appearing in a trace into a failure"
fi
awk -F'\t' '$1 == "command_timeout" && $6 != "retired" { exit 1 }' "Tools/boundary/a2/trace-events.tsv" \
  || void "command_timeout is not marked retired in trace-events.tsv"
awk -F'\t' '$1 == "command_missing" && $5 != "emitted" { exit 1 }' "Tools/boundary/a2/reason-codes.tsv" \
  || void "the command_missing reason code is not marked emitted"

last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "8" ] || void "last history row is version '$last_ver', expected 8"

gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
[ "$gold_sha" = "$EXPECT_GOLDEN_SHA" ] \
  || void "the goldens have moved ($gold_sha); v9 adds no vector and must start AND END at row 8's digest"

pre_fp="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
[ "$pre_fp" = "$EXPECT_ROW8_FP" ] \
  && void "the surface still prints row 8's fingerprint — the D-2 atoms are not in this tree"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] \
  || void "surface fingerprint is $pre_fp, not the reviewed $EXPECT_PRE_FP — the tree moved"

# 3. Nit (c): EVERY governed source, against the golden file this transaction leaves alone.
n_gov=0; for _s in $GOVERNED; do n_gov=$((n_gov + 1)); done
n_src="$(printf '%s\n' "$GOVERNED_SOURCES" | grep -c .)"
[ "$n_gov" -eq "$n_src" ] \
  || void "the governed struct list ($n_gov) and its source list ($n_src) disagree"
while IFS= read -r src; do
  [ -z "$src" ] && continue
  [ -f "$src" ] || void "governed source missing: $src"
  if [ "$src" -nt "$GOLD" ]; then
    void "$src is NEWER than $GOLD — a governed state struct moved after the vectors were blessed, so 'byte-identical goldens' would be a claim about stale bytes; re-run Pipeline.EmitProtocolGoldenVectors and re-review"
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

n_added="$(printf '%s\n' "$EXPECT_ATOMS" | grep -c .)"
n_removed="$(printf '%s\n' "$EXPECT_REMOVED" | grep -c .)"
[ "$n_added" -eq "$EXPECT_ATOMS_ADDED" ] \
  || void "the declared added-atom list has $n_added lines, not $EXPECT_ATOMS_ADDED"
[ "$n_removed" -eq "$EXPECT_ATOMS_REMOVED" ] \
  || void "the declared removed-atom list has $n_removed lines, not $EXPECT_ATOMS_REMOVED"

# 4b. THE C-D2-5 NEGATIVE, per nit (f). Exactly three MissingCommandPolicy lines and exactly
#     one ClientTickEstimator line may exist. A tuning value promoted to a const inside
#     either type would satisfy the count check above only by displacing something else, so
#     it is refused by name here instead of by arithmetic.
n_policy="$(printf '%s\n' "$surface" | grep -c "MissingCommandPolicy")"
[ "$n_policy" -eq 3 ] \
  || void "the surface carries $n_policy MissingCommandPolicy lines, not the reviewed 3 — a member or a const was added"
n_estimator="$(printf '%s\n' "$surface" | grep -c "ClientTickEstimator")"
[ "$n_estimator" -eq 1 ] \
  || void "the surface carries $n_estimator ClientTickEstimator lines, not the reviewed 1 — MaxSlewTicksPerUpdate is the ONLY const this type may declare (C-D2-5)"
if printf '%s\n' "$surface" | grep -q "MaxHeldRepeatTicks"; then
  void "MaxHeldRepeatTicks reached the surface — Q4 rules it a CONSTRUCTOR ARGUMENT, because a const would make re-tuning a bounded hold cost a protocol version"
fi
if printf '%s\n' "$surface" | grep -q "MissingCommandResolver"; then
  void "MissingCommandResolver contributed a surface atom — it must contribute none"
fi

if [ "$CHECK_ONLY" = "--check" ]; then
  echo "{\"verdict\":\"ready\",\"protocol_version\":9,\"base_commit\":\"$BASE_COMMIT\",\"golden_rows_appended\":0,\"golden_rows_replaced\":0,\"surface_atoms_added\":$EXPECT_ATOMS_ADDED,\"surface_atoms_removed\":$EXPECT_ATOMS_REMOVED,\"golden_sha256\":\"$gold_sha\",\"surface_fingerprint\":\"$pre_fp\",\"note\":\"preconditions hold; run without --check to append ONE history row. This is a v7-shape transaction: enum membership and a scalar const have no golden representation, so protocol-vectors.tsv is not written at all and its invariance is asserted by md5 before and after.\"}"
  exit 0
fi

# 5. THE TRANSACTION. One appended history row, and nothing else on disk.
GOLD_MD5_PRE="$(md5 -q "$GOLD" 2>/dev/null || md5sum "$GOLD" | awk '{print $1}')"

fp9="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp9" in ????????????????) ;; *) void "could not compute the v9 fingerprint" ;; esac
[ "$fp9" = "$EXPECT_PRE_FP" ] || void "the fingerprint moved between check and append ($fp9)"

# THE NOTE, VIA A QUOTED HEREDOC. Nothing inside expands — the structural fix for the row-7
# eaten word.
NOTE_FILE="$(mktemp)"
cat > "$NOTE_FILE" <<'EOF_NOTE'
D-2 clock estimator and missing-command policy, 2026-08-07. SURFACE: FOUR LINES ADDED plus the version change-in-place, and the smallness is the point — enumdecl MissingCommandPolicy : byte with HoldLastInput=1 and ZeroInput=2 (PLAIN INTEGERS, because the A2 scanner only normalises a plain integer and a shift would make A2-004's duplicate-value check blind to a future collision), const ClientTickEstimator.MaxSlewTicksPerUpdate=1, and SimulationProtocol.Version 8->9 which is itself an atom (the v4 lesson). 393 -> 397 lines. GOLDENS DO NOT MOVE, AND THIS ROW ASSERTS IT: enum membership and a scalar const have no golden representation, because a golden row is a byte vector a codec produced and no codec encodes an enum declaration (rows 3, 4 and 7 are the precedent). protocol-vectors.tsv is not opened for writing by the script that appended this row, and its md5 is taken before and after. golden_sha256 is therefore byte-identical to row 8's, which INVERTS v8's assertion — v8 was the first CHANGED-member bump and asserted the digest MOVED, and getting the direction backwards would either void a correct transaction or pass a wrong one. WHAT IS NOT AN ATOM, and it is most of the bundle: MissingCommandResolver contributes nothing because its two tuning values are CONSTRUCTOR ARGUMENTS (Q4 rules MaxHeldRepeatTicks PROPOSED-UNMEASURED and refuses to promote it, since a const would make re-tuning a bounded hold cost a protocol version); the send-cadence move from Time.realtimeSinceStartupAsDouble to NetworkTickSystem.Tick is Networking-assembly code and changes no message shape; the delta field on command_accepted and command_rejected is a per-event TRACE-SCHEMA bump, not a protocol atom; and re-tuning CommandAcceptanceWindow after D-2's measurement will spend ZERO atoms, which is the payoff D-1 bought by keeping those values off SimulationConfig. THE MEASUREMENT THAT REDIRECTED THIS BUNDLE: D-1 handed D-2 two numbers from Artifacts/d-1-b1-switch/runs/clean-20-01, 456 command_future read as accumulating clock drift and 786 command_byte_limit read as a byte-budget shortfall. Review condition C-D2-1 required the second to be localized BY DATA before anything was tuned. Doing that showed BOTH numbers are one event: the server's simulation host latched fatal on commit.victim_unresolved at t=48.7126s, the authoritative tick STOPPED, the acceptance window froze while the client's stamp kept advancing (first command_future at 48.8626, which is the ninth tick past the freeze at FutureTicks=8 inclusive), and PlayerCommandIngress.GrantThrough stopped granting because elapsed is zero forever while spends continued at 60 x 61 bytes -- predicting bucket exhaustion 1.1191 s later at 49.8318 against an observed first command_byte_limit at 49.8376, a residual of 0.35 ticks. The client's own stamp is FLAT to plus or minus 0.5 ticks across 55 seconds, so there is no drift in this evidence at all. CONSEQUENCES, all recorded in docs/proposed/phase-d-2/BUNDLE_PLAN.md: the byte budget does NOT move, because the derivation says 8192 B/s against a 3660 B/s steady state was never the constraint and a ceiling raise without a derivation is refused; the proposal's claim that MaxSlewTicksPerUpdate=1 was argued from data is WITHDRAWN and the const is PROPOSED-UNMEASURED again, argued from the §C2 window geometry alone; and the estimator's acceptance criterion was re-preregistered, because a criterion expressed as a fraction of 456 would be satisfied by a run that changed nothing. THE DEFECT IS FIXED WHERE IT LIVES, and it is not a number: a tick source that REGRESSES is now re-seeded rather than poisoning the grant marker forever, and a tick source that FREEZES is counted and reported through the new command_budget trace event before the bucket can empty, so the next reader is handed the authority's state instead of a rejection count attributed to the client. THE MISSING-COMMAND POLICY composes at the APPLIER, which is the only site knowing both which entities exist (a roster bounded by registration, not by traffic) and which of them the drain served this tick; teaching the queue that roster would put an unbounded per-entity map inside a bounded ring. The fill enters NEITHER the validator NOR the queue (condition C-D2-4): it is applier-local synthesis at apply time, so no sequence a trace could mistake for a client's is ever minted, and offering it to the validator would be refused as a duplicate WITH CERTAINTY because it carries the last accepted sequence -- which is exactly the defect that killed D-1's timeout fabricator. Held input repeats LEVELS, so ButtonEdges.Pressed of a repeated level is zero by arithmetic and §C16's "pressed edges are never synthesized and never repeated" is discharged by the representation rather than by a masking step. RETIRED HERE AND NOWHERE ELSE: the command_timeout trace event, whose 250 ms wall-clock trigger was the last wall-clock acceptance decision in the ingress path and circular for the reason §C16 gives. Its successor is the command_missing event, carrying the policy arm applied and the RUN LENGTH in ticks -- the run and not the hold, because the hold saturates at its bound and reporting it would truncate every observed distribution at MaxHeldRepeatTicks and make the bound look self-confirming. The consumer-side ClearExternalInput bridge is DELETED in this same change, because two missing-command policies with different triggers is worse than either alone. Also corrected: the command_future reason code read `planned` while D-1's traces carried 456 of them, and a registry that under-reports what it emits is the same defect as one that over-reports it. THE ESTIMATOR NEVER RESTAMPS a queued or sent command (condition C-D2-2) -- it moves only the next send, because the client history ring is keyed by the stamps actually sent and D-3's reconciliation replays them; the guarantee is structural, since the type's whole state is three scalars and no member of its public surface accepts or returns a command type. Q5 IS RULED: NGO's tick is a metronome, never a clock. Sends are SCHEDULED off NetworkTickSystem.Tick and stamps come from ClientTickEstimator, so the estimator is first-class rather than a thin adapter -- taking the stamp from NGO would make every server-side acceptance decision a function of a third party's sync quality, with no bound this project declares and no diagnostic when it moves. REPORTED, NOT FIXED: commit.victim_unresolved latches the simulation host on a B1 combat kill (Runtime/Presentation/CommittedEventHandlers.cs and CommitAdapterSystem.cs). It is a C5-era presentation defect, its repair is a disposition question in the same territory as the charter's phantom-kill-feed eviction mechanism, and fixing it drive-by would be an unreviewed answer to a design question that has an owner. It is named in D-2's bundle record because it invalidates D-2's own primary evidence source and will invalidate D-3's. SLOT: this consumes the B2_D EXECUTION_MAP §5 D-2 slot at 8->9, per map §5's sixth annotation, which recorded that MissingCommandPolicy alone makes D-2 version-spending and that "lane-free by design" was dead. Approval: standing user delegation + adversarial review APPROVE WITH CONDITIONS, conditions C-D2-1 through C-D2-7 folded into docs/proposed/phase-d-2/BUNDLE_PLAN.md §0 before implementation.
EOF_NOTE

{ printf '9\t%s\t%s\t' "$fp9" "$gold_sha"; cat "$NOTE_FILE"; } >> "$HIST"
rm -f "$NOTE_FILE"

# 6. THE INVARIANCE PROOF. Not "we did not intend to write it" — measured.
GOLD_MD5_POST="$(md5 -q "$GOLD" 2>/dev/null || md5sum "$GOLD" | awk '{print $1}')"
if [ "$GOLD_MD5_PRE" != "$GOLD_MD5_POST" ]; then
  void "protocol-vectors.tsv CHANGED during a transaction that must not write it ($GOLD_MD5_PRE -> $GOLD_MD5_POST) — restore it from git and re-review"
fi
post_gold_sha="$(shasum -a 256 "$GOLD" | awk '{print $1}')"
if [ "$post_gold_sha" != "$EXPECT_GOLDEN_SHA" ]; then
  void "golden_sha256 moved to $post_gold_sha — v9 adds no vector, so ANY movement means something else wrote this file"
fi

# 7. Post-verify. The gate must land all-green now that the history row matches the surface.
out="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2005="$(printf '%s\n' "$out" | awk '/^  A2-005 /{print $(NF-1)}')"
a2006="$(printf '%s\n' "$out" | awk '/^  A2-006 /{print $(NF-1)}')"
a2007="$(printf '%s\n' "$out" | awk '/^  A2-007 /{print $(NF-1)}')"
if [ "$a2005" != "0" ] || [ "$a2006" != "0" ] || [ "$a2007" != "0" ]; then
  echo "{\"verdict\":\"fail\",\"message\":\"post-append gate: A2-005=$a2005 A2-006=$a2006 A2-007=$a2007 — investigate\"}"
  exit 1
fi
echo "{\"verdict\":\"frozen\",\"protocol_version\":9,\"surface_fingerprint\":\"$fp9\",\"golden_sha256\":\"$post_gold_sha\",\"golden_rows_appended\":0,\"golden_rows_replaced\":0,\"surface_atoms_added\":$EXPECT_ATOMS_ADDED,\"surface_atoms_removed\":$EXPECT_ATOMS_REMOVED,\"a2_005\":0,\"a2_006\":0,\"a2_007\":0,\"note\":\"D-2 frozen at v9; golden_sha256 is BYTE-IDENTICAL to row 8's, which this transaction asserted by md5 before and after rather than assumed — inverting v8, where movement was the assertion\"}"
