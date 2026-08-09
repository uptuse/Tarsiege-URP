#!/bin/bash
# apply-v10-history.sh — protocol v10: D-3a's owner-prediction MECHANISM.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# RUNBOOK — what the operator does, in order. This is the whole ceremony.
#
#   1.  bash Tools/session/apply-v10-history.sh --check
#         Verifies every precondition and WRITES NOTHING. Prints
#         {"verdict":"ready", ...} and exits 0, or {"verdict":"void", ...} and exits 2.
#
#   2.  bash Tools/session/apply-v10-history.sh
#         Performs the blessing. It bumps SimulationProtocol.Version 9 -> 10 and the one
#         test that pins it, appends THREE golden rows, appends history row 10, and
#         re-runs the A2 gate. Prints {"verdict":"frozen", ...} and exits 0.
#
#   3.  The post-append round-trip obligation. D3CorrectionGoldenVectorTests IGNORES
#       ITSELF BY NAME while the rows are staged and becomes live the moment they land,
#       so it must be run AFTER step 2 and its count asserted NONZERO — a filter that
#       matches nothing reports "0 failed", which is this project's canonical false
#       green. Through the Unity MCP (holding the editor lease):
#
#         run_tests  mode=EditMode
#                    test_filter=Tarsiege.Tests.Simulation.D3CorrectionGoldenVectorTests
#         get_test_job <id>     # assert total == 5, passed == 5, failed == 0, skipped == 0
#
#       FIVE is the number. A run reporting 0 or 5-skipped means the fixture is still
#       self-ignoring, which means the goldens did not land — that is a FAILURE of this
#       transaction, not a pass with an asterisk. Then a full EditMode run + reddiff, so
#       the verdict is SAME or IMPROVED against the ledger.
#
#   DONE looks like: A2-006 zero at v10 with A2-001/002/004/007/008 also zero and
#   A2-003/A2-005 unmoved from their pre-run values (see the A2-003/005 note below);
#   protocol-history.tsv row 10 present; D3CorrectionGoldenVectorTests 5/5 live green.
# ─────────────────────────────────────────────────────────────────────────────────────
#
# WHAT v10 CONTAINS. D-3a is a mechanism bundle: a quantizer, a prediction history, a
# reconciliation planner, a correction policy, and the §C16 server-to-owner correction
# payload. It predicts NOTHING — every type is constructed by tests and by nothing else,
# and the controller that would use them is D-3b's, whose FIRST test is the §C11
# host-never-predicts guard. SEVENTEEN surface lines came out of six milestones (M3's
# eleven, M5's six; M1, M2, M4 and MH measured BYTE-IDENTICAL), and this transaction adds
# the eighteenth by changing SimulationProtocol.Version in place, which is itself an atom
# (the v4 lesson). 397 -> 414 lines, and the line count does not move again here.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# ***THIS SCRIPT BUMPS THE VERSION ITSELF. NO PRIOR APPLY SCRIPT DID.***
#
# v4 through v9 were handed a tree in which SimulationProtocol.Version had ALREADY been
# bumped by the implementing milestone, and their job was to assert it and append. D-3's
# ledger rule 4 forbids that: "Only M6 appends history. No milestone bumps
# SimulationProtocol.Version." So the bump is part of the blessing, and two consequences
# follow that a reader coming from v8/v9 will otherwise get wrong:
#
#   * THERE ARE TWO FINGERPRINTS, not one. EXPECT_PRE_FP is the reviewed tree at
#     Version=9 and EXPECT_POST_FP is what it prints after the bump. Both are pinned.
#     A script with one fingerprint constant cannot tell "the bump worked" from "the
#     tree moved", and those are opposite verdicts.
#   * THE PIN TEST MOVES WITH IT. TarsiegeProtocol.Version is an alias of
#     SimulationProtocol.Version, and TarsiegeProtocolTests asserts the literal. Bumping
#     the const without the test manufactures a guaranteed new red immediately after the
#     blessing, which reddiff would then have to be argued with. Two files, two
#     one-line edits, each pinned by content hash before and diff-counted after.
#
# The rollback is therefore real rather than notional: every write is staged against a
# backup and ANY post-condition failure restores all four files before voiding.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# ***THE GOLDEN STEP IS AN APPEND THAT IMPLEMENTS THE REPLACE PATTERN ANYWAY.***
#
# Message id 5 is NEW, so its ProtocolMessageSchema row does not exist yet and appending
# it is correct TODAY. It is written through D-1's replace-in-place machinery all the
# same — first-match-wins lookup, duplicate-id guard, substitute-if-present — because:
#
#   * the checker's golden lookup is first-match-wins and stops
#     (awk '$1 == m { print; exit }'), so a second row for one member is unreadable;
#   * a second run of THIS script, or a hand-edited row, would otherwise duplicate
#     silently; and
#   * a guard that lives only in the bump that needed it protects only that bump (the
#     v8 lesson, fixture rule-6w-message-golden-row-duplicate).
#
# The two OwnerCorrection state vectors are plain appends and are refused if either id
# already exists. Both are 85 bytes and both are LENGTH-CHECKED against the checker's own
# OwnerCorrectionCodec.ByteSize surface const before anything is written.
#
# ─────────────────────────────────────────────────────────────────────────────────────
# THE AMENDED TEMPLATE (charter §3, BUNDLE_PLAN §7.3 [C-D3-9]), AS APPLIED HERE:
#
# (a) THE FRESHNESS PIN IS CONTENT HASHES, not only a commit. The primary worktree
#     carries ~1050 dirty paths of the user's own weapon/art work, so "the tree differs
#     from the base commit only in the reviewed set" cannot be stated over the whole
#     tree without enumerating a thousand unreviewed files — which is not review, it is
#     laundering with extra lines. Instead:
#       * git status --porcelain is SCOPED to the governed subtrees (GOVERNED_SCOPE) and
#         matched EXACT-LINE against ALLOWED_PATHS. Anything else in that scope voids.
#       * EVERY governed input is pinned by SHA-256 (PINNED, below). That is a stronger
#         claim than any git scoping: it does not care what is committed, only that the
#         twenty files that produce the surface are byte-for-byte what was reviewed.
#       * The surface fingerprint, its line count, the golden digest and the A2-006
#         finding count are all pinned on top.
#     Nothing outside the governed scope is claimed about, and the script says so rather
#     than pretending to have reviewed the user's uncommitted art.
#
# (b) ALLOWED_PATHS matching is EXACT-LINE via grep -qxF, and step 1b proves the matcher
#     is live rather than trusted by feeding it a strict-substring sibling.
#
# (c) mtime covers EVERY governed source AND the five a2 TSVs M5 touched. v10 APPENDS
#     vectors, so mtime is meaningful: each input must be OLDER than the emitted
#     candidate, or the bytes about to be blessed were produced by code that has since
#     moved. The governed struct list and its source list are asserted to be the same
#     length, so adding a struct to one cannot silently skip the other.
#
# (d) THE STRUCTURAL STAMPING GUARD (the v6 incident). The base-commit value is checked
#     by SHAPE — a hex commit-ish string of usable length that resolves to a real commit
#     — and the guard NEVER MENTIONS the sentinel, so a naive global sed at stamping time
#     cannot rewrite the check along with the value.
#
# (e) THE NOTE AND THE APPENDED ROWS ARE QUOTED HEREDOCS. Nothing inside expands — no
#     backtick, no $, no backslash — which is the structural fix for the row-7 eaten word
#     (a backtick pair inside a double-quoted printf ran as command substitution and a
#     word vanished from a frozen, append-only row). The two golden vectors are IN THIS
#     SCRIPT as reviewed text and are additionally asserted BYTE-IDENTICAL to the emitted
#     candidate, so neither a transcription error nor a regenerated candidate can pass.
#     THERE ARE NO BACKTICKS IN ANY DOUBLE-QUOTED STRING IN THIS SCRIPT.
#
# (f) NEW AT v10 — A2-003 AND A2-005 ARE INHERITED RED AND THIS SCRIPT WILL NOT PRETEND
#     OTHERWISE. The reviewed post-state is "all eight rules zero", and six of them are.
#     A2-003 (1) and A2-005 (3) are red in the reviewed tree from the user's uncommitted
#     weapon work — Player.prefab is modified, SpinfusorBE.asset is deleted from
#     Resources and untracked under _Archive — and none of it is D-3's. Demanding zero
#     there would make this transaction fail for a reason it did not cause and cannot
#     fix; declaring it "all green" would be a false green. So their counts are MEASURED
#     BEFORE the write and required to be UNCHANGED after, and both numbers are printed
#     in the verdict. If the user's work lands first and they go to zero, set
#     TARSIEGE_V10_REQUIRE_ALL_ZERO=1 and the script demands all eight at zero instead.
#
# Usage: bash Tools/session/apply-v10-history.sh [--check]   (--check = verify only)
# Exit:  0 pass · 1 fail · 2 void / could-not-run · 64 bad usage
set -u

ROOT="$(cd "$(dirname "$0")/../.." 2>/dev/null && pwd)" || ROOT=""
if [ -z "$ROOT" ] || [ ! -d "$ROOT/Tools/boundary/a2" ]; then
    echo '{"verdict":"tool-error","message":"repo root not found"}'
    exit 2
fi
cd "$ROOT" || { echo '{"verdict":"tool-error","message":"cannot enter repo root"}'; exit 2; }

# ---------------------------------------------------------------- usage, first and hard
if [ "$#" -gt 1 ]; then
    echo '{"verdict":"usage","message":"too many arguments; usage: apply-v10-history.sh [--check]"}' >&2
    exit 64
fi
CHECK_ONLY="${1:-}"
case "$CHECK_ONLY" in
    ''|--check) ;;
    *) printf '{"verdict":"usage","message":"unknown argument [%s]; usage: apply-v10-history.sh [--check]"}\n' "$CHECK_ONLY" >&2
       exit 64 ;;
esac

CHECKER="Tools/check-simulation-boundary.sh"
HIST="Tools/boundary/a2/protocol-history.tsv"
GOLD="Tools/boundary/a2/golden/protocol-vectors.tsv"
CAND="Artifacts/protocol-goldens/state-vectors.tsv"
VER_SRC="Assets/Scripts/Simulation/SimulationPrimitives.cs"
PIN_TEST="Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs"
RG_BIN="${RG:-Tools/session/rg-shim.sh}"
REQUIRE_ALL_ZERO="${TARSIEGE_V10_REQUIRE_ALL_ZERO:-0}"

# The base commit is stamped at review time. An unset base VOIDS rather than defaulting
# to HEAD, because "diff against whatever is checked out" is not a freshness pin at all.
BASE_COMMIT="${TARSIEGE_V10_BASE:-844d7df}"

# ---------------------------------------------------------------------- the pinned state
#
# PRE: the reviewed tree, still at Version = 9.
EXPECT_PRE_FP="${TARSIEGE_V10_PRE_FP:-18c84e9edc19dcb7}"
EXPECT_PRE_LINES=414
EXPECT_PRE_GOLDEN_SHA="ec3e64fd5b35258278976011fb89d210a07202dc6e573bb1673c510e9a137088"
# The exact number of A2-006 findings the reviewed tree prints. Three, and this script
# clears all three. A fourth means something else is wrong and the review did not see it.
EXPECT_PRE_A2_006=3

# POST: measured by applying these exact edits to a disposable copy of the governed
# inputs and running the checker against it with --root. Not predicted — measured.
EXPECT_POST_FP="c84c03cf571ad49e"
EXPECT_POST_LINES=414
EXPECT_POST_GOLDEN_SHA="44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7"

# Row 9's fingerprint. The transaction refuses if the tree still prints it, because that
# would mean the D-3 atoms are not in this tree at all.
EXPECT_ROW9_FP="647e6a6d9e040bfd"

EXPECT_ATOMS_ADDED=18
EXPECT_ATOMS_REMOVED=1

MSG_MEMBER="NetworkPlayerOwnership.OwnerCorrectionRpc"
APPEND_IDS="correction-default correction-extremes"
GOLDEN_TYPE="OwnerCorrection"
GOLDEN_BYTES=85

# ------------------------------------------------------------------- the freshness pin
#
# SHA-256 of every governed input, taken at review time. This is the pin: the commit
# check below is a coarse sanity net, but THESE twenty hashes are what make "the tree is
# still what the reviewer approved" a measurement rather than a hope. Two of these files
# are edited BY this script, and their PRE hashes are what make the edit land on the
# reviewed text rather than on something that moved underneath it.
PINNED="3136fe01dc9ad72f8e0b43cb3e400e47a2235b8fffe0aa7a38e8664557a88e2f	Assets/Scripts/Simulation/SimulationPrimitives.cs
906dc2d2116c44adcf87fc6ef5a65fd6a282229a2f3191f910c6f1493b32cadb	Assets/Scripts/Simulation/PlayerMovementState.cs
29fe45d285e472362706d853f576e669676a0053332f16afaec041982bf5edeb	Assets/Scripts/Simulation/HealthState.cs
5d9de48511b63b904d73023002edf0371e16ed2f85524ed8a3dd003701411902	Assets/Scripts/Simulation/PackControllerState.cs
838075424a7af6b601ab8e93dffb68a0fa25275bf02a5e76d681747988cdac8b	Assets/Scripts/Simulation/ProjectileState.cs
9cf6634e3f2a14e1e1c614e58a2bbdeeef74a378ee0f4cb4f81249a9a7329113	Assets/Scripts/Simulation/PlayerCommand.cs
796e53cea866ee918f6f6cd7cb4d5c98a39c67113d600cb5ccfac6f26150e8f2	Assets/Scripts/Simulation/OwnerCorrection.cs
eaf8f22ebcee02e6b4522ec14da83dfcb7cef4319465b3690ae11a3964931671	Assets/Scripts/Networking/Players/OwnerCorrectionMessage.cs
66fad3789b8f2e215722d0401fdc6a982a0d1c4aeb65e61575bf2579214341bd	Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
fdfa2e6daa2df2b414642b2fff2fe00ca7d13e155fdacf27187620bf8ffe1b3f	Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
f8022adb963765e6d69bb36b00b41c2c5d3e8f4eec5223fee928c3dc2dbbf9f7	Assets/Tests/EditMode/Simulation/D3CorrectionGoldenVectorTests.cs
392a2c53af2317cb8bf544d08759d159947ff448845aa77e246cc278ac5389a7	Tools/boundary/a2/config.tsv
0757b305643b42a7d6168d3c83a4a9b850565ead45ea0311b6c62d59c3e74812	Tools/boundary/a2/codec-sizes.tsv
95588e6b3564c08f555233248e5a905d1336be68fb8c83006bff83507beedeec	Tools/boundary/a2/protocol-messages.tsv
d9cf3abf4b7787c343175c716a021f3c6a80ce20f3c1234260ec46cc24d45791	Tools/boundary/a2/trace-events.tsv
ffcd6f10ee9eea70cd1b169c6fb063e48956c7684897b01bc2edc133cb205559	Tools/boundary/a2/bandwidth-budget.tsv
ec3e64fd5b35258278976011fb89d210a07202dc6e573bb1673c510e9a137088	Tools/boundary/a2/golden/protocol-vectors.tsv
8bc089e798d0c7c2d910c24f23f2207c73127c64e47c356f61296c538f238bd3	Tools/boundary/a2/protocol-history.tsv
d193245376413b887ffe7852d4ea1e8b31acc9b995beb4d35fd2147438393996	Artifacts/protocol-goldens/state-vectors.tsv
7b21184ea395b405bfc0e91da552d666df24c855e5aca88d2ed16fc55f0d7388	Tools/check-simulation-boundary.sh"

# The governed state structs and their sources, one row each. Asserted to be the same
# length (nit c) so a struct added to one list cannot silently skip the other.
GOVERNED="PlayerMovementState HealthState PackControllerState ProjectileState PlayerCommand PlayerCommandPacket OwnerCorrection"
GOVERNED_SOURCES="Assets/Scripts/Simulation/PlayerMovementState.cs
Assets/Scripts/Simulation/HealthState.cs
Assets/Scripts/Simulation/PackControllerState.cs
Assets/Scripts/Simulation/ProjectileState.cs
Assets/Scripts/Simulation/PlayerCommand.cs
Assets/Scripts/Simulation/PlayerCommand.cs
Assets/Scripts/Simulation/OwnerCorrection.cs"

# Everything whose mtime must precede the emitted candidate: the governed struct sources
# above, the two Networking files that produce the message surface, and the FIVE a2 TSVs
# M5 touched. A TSV newer than the candidate means the declared shape moved after the
# bytes were produced, which is the same defect as a source that moved.
MTIME_SOURCES="Assets/Scripts/Networking/Players/OwnerCorrectionMessage.cs
Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs
Tools/boundary/a2/config.tsv
Tools/boundary/a2/codec-sizes.tsv
Tools/boundary/a2/protocol-messages.tsv
Tools/boundary/a2/trace-events.tsv
Tools/boundary/a2/bandwidth-budget.tsv"

# The subtrees this transaction claims about. git status is scoped to exactly these, and
# the user's uncommitted art work lives entirely outside them (measured at review time:
# the scope was CLEAN apart from this script).
GOVERNED_SCOPE="Assets/Scripts/Simulation
Assets/Scripts/Networking
Assets/Tests/EditMode/Simulation
Assets/Tests/EditMode/Networking
Tools/boundary
Tools/session
Tools/check-simulation-boundary.sh"

# Within that scope, only these paths may differ from the base commit. EXACT-LINE.
ALLOWED_PATHS="Assets/Scripts/Simulation/SimulationPrimitives.cs
Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs
Tools/boundary/a2/golden/protocol-vectors.tsv
Tools/boundary/a2/protocol-history.tsv
Tools/session/apply-v10-history.sh"

# THE ATOMS. Every surface line this bump ADDS, pre-declared at authoring time and
# measured after, in BOTH directions: a missing atom means the reviewed change is not the
# change in the tree, and an extra one means something rode in unreviewed.
#
# NOTE THE SHAPE the ledger's shorthand gets wrong: CorrectionBudgets' three consts are
# FLOATS and print as 2.0f / 1.0f / 2.0f, not as 2 / 1 / 2. These are the measured lines.
#
# Seventeen of the eighteen were landed by M3 and M5 and are already in the tree; the
# eighteenth is the Version const this script itself writes, which is why it is checked
# only AFTER the bump.
EXPECT_ATOMS_PRE="const CorrectionBudgets.FrozenHardCorrectionMetres=2.0f
const CorrectionBudgets.HardSnapsPerTenPlayerMinutesCeiling=1.0f
const CorrectionBudgets.SoftCorrectionsPerSecondCeiling=2.0f
const CorrectionThresholds.CurrentSchemaVersion=1
const OwnerCorrection.CurrentSchemaVersion=1
const OwnerCorrectionCodec.ByteSize=85
enumdecl CorrectionKind:byte
enumv CorrectionKind.HardSnap=3
enumv CorrectionKind.None=1
enumv CorrectionKind.SoftBlend=2
enumv SimDiagnosticCode.CorrectionSequenceMismatch=28
enumv SimDiagnosticCode.PredictionHistoryOverflow=30
enumv SimDiagnosticCode.RollbackHistoryExhausted=29
field OwnerCorrection[1] SimFieldClass.SimState uint AuthoritativeTick
field OwnerCorrection[2] SimFieldClass.SimState ushort LastAcceptedSequence
field OwnerCorrection[3] SimFieldClass.SimState PlayerMovementState MovementState
msg id=5 max=192 rpc|NetworkPlayerOwnership.OwnerCorrectionRpc|sendto=Owner|delivery=Reliable|params=OwnerCorrectionMessage schema=95faff30eb71c74f"

# The eighteenth atom, and the one line this bump removes. Both concern the same const,
# because a change-in-place is one addition and one removal (the v4 lesson).
ATOM_VERSION_NEW="const SimulationProtocol.Version=10"
EXPECT_REMOVED="const SimulationProtocol.Version=9"

# --------------------------------------------------------------------------- machinery
BACKUP=""
void() {
    rollback
    # The message is flattened to one line: several of these lists are multi-line, and a
    # raw newline inside a JSON string makes the verdict unparseable by the tooling that
    # is supposed to read it. The precedent scripts emitted invalid JSON here.
    printf '{"verdict":"void","message":"%s"}\n' "$(printf '%s' "$1" | tr '\n' ';' | sed 's/;  */; /g; s/; $//')"
    exit 2
}
fail() {
    # A fail does NOT roll back: past the writes, the tree is the evidence. The backup
    # directory is named so the operator can restore from it by hand if they choose.
    printf '{"verdict":"fail","message":"%s","rollback_copies":"%s"}\n' "$1" "$BACKUP"
    exit 1
}
rollback() {
    if [ -n "$BACKUP" ] && [ -d "$BACKUP" ]; then
        [ -f "$BACKUP/version.cs" ]  && cp "$BACKUP/version.cs"  "$VER_SRC"
        [ -f "$BACKUP/pintest.cs" ]  && cp "$BACKUP/pintest.cs"  "$PIN_TEST"
        [ -f "$BACKUP/goldens.tsv" ] && cp "$BACKUP/goldens.tsv" "$GOLD"
        [ -f "$BACKUP/history.tsv" ] && cp "$BACKUP/history.tsv" "$HIST"
        rm -rf "$BACKUP"
        BACKUP=""
    fi
}
sha_of() { shasum -a 256 "$1" 2>/dev/null | awk '{ print $1 }'; }

# Read one rule's finding count out of the gate's SUMMARY TABLE. The naive idiom the
# earlier apply scripts used (awk '/^  A2-005 /{print $(NF-1)}') also matches every
# FINDING line for that rule, because a finding is printed with the same two-space
# indent — so the moment a rule is non-zero the "count" becomes several lines and every
# arithmetic comparison downstream aborts with "integer expression expected". v10 is the
# first bump run against a tree with inherited non-zero rules, so it is the first that
# would have hit it. Match the table row by SHAPE (a numeric count and a status word)
# and stop at the first hit.
rule_count() {
    printf '%s\n' "$1" | awk -v r="  $2 " '
        index($0, r) == 1 && $(NF-1) ~ /^[0-9]+$/ && $NF ~ /^(OK|FAIL|UNABLE|OK\/SKIP|SKIP)$/ {
            print $(NF-1); exit
        }'
}

# 0. The pin must have been stamped. SHAPE check, not a literal comparison — see nit (d).
case "$BASE_COMMIT" in
  *[!0-9a-f]*) void "BASE_COMMIT is not a hex commit id — stamp TARSIEGE_V10_BASE (or the constant) with the reviewed commit and re-review" ;;
esac
[ ${#BASE_COMMIT} -ge 7 ] || void "BASE_COMMIT '$BASE_COMMIT' is too short to identify a commit"
git rev-parse --verify "$BASE_COMMIT^{commit}" >/dev/null 2>&1 \
  || void "base commit $BASE_COMMIT does not exist in this repository"

# 1. Scope freshness. git status --porcelain over the GOVERNED SCOPE ONLY, matched
#    EXACT-LINE against ALLOWED_PATHS. The rest of the worktree is the user's and this
#    transaction makes no claim about it — see nit (a).
scope_args=""
while IFS= read -r p; do
    [ -z "$p" ] && continue
    scope_args="$scope_args $p"
done <<EOF_SCOPE
$GOVERNED_SCOPE
EOF_SCOPE

# shellcheck disable=SC2086
porcelain="$(git status --porcelain -- $scope_args 2>/dev/null)" \
  || void "cannot enumerate the governed scope with git status"

extra=""
while IFS= read -r line; do
    [ -z "$line" ] && continue
    p="$(printf '%s' "$line" | cut -c4-)"
    case "$p" in
        '"'*) void "a path in the governed scope needed quoting, which this matcher cannot compare exact-line: $p" ;;
        *' -> '*) void "a rename inside the governed scope is unreviewed: $p" ;;
    esac
    if ! printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "$p"; then
        extra="$extra $p"
    fi
done <<EOF_PORCELAIN
$porcelain
EOF_PORCELAIN
[ -z "$extra" ] || void "unreviewed changes in the governed scope:$extra — re-review before appending"

# 1b. Prove the exact-line matcher is LIVE rather than trusted. A path that is a strict
#     SUBSTRING of an allowed one must be rejected.
if printf '%s\n' "$ALLOWED_PATHS" | grep -qxF -- "Tools/boundary/a2/protocol-history.tsv.orig"; then
    void "the ALLOWED_PATHS matcher is not exact-line — a .orig sibling was admitted"
fi

# 1c. THE CONTENT PIN. Twenty files, byte-for-byte. This is the real freshness pin.
moved=""
while IFS= read -r prow; do
    [ -z "$prow" ] && continue
    want="$(printf '%s' "$prow" | cut -f1)"
    path="$(printf '%s' "$prow" | cut -f2)"
    [ -f "$path" ] || void "a governed input is missing: $path"
    got="$(sha_of "$path")"
    [ -n "$got" ] || void "cannot hash $path"
    if [ "$got" != "$want" ]; then
        moved="$moved
  $path ($got, reviewed $want)"
    fi
done <<EOF_PINNED
$PINNED
EOF_PINNED
[ -z "$moved" ] || void "governed inputs have MOVED since review — this tree is not the reviewed tree:$moved"

# 2. State preconditions.
grep -q "public const ushort Version = 9;" "$VER_SRC" \
  || void "SimulationProtocol.Version is not 9 in $VER_SRC — either the bump already happened (this transaction has already run) or the const moved"
grep -q "public const ushort Version = 10;" "$VER_SRC" \
  && void "SimulationProtocol.Version is ALREADY 10 — this transaction has already run; restore from git and re-review before running it again"
[ "$(grep -c "public const ushort Version = 9;" "$VER_SRC")" -eq 1 ] \
  || void "the Version const appears more than once in $VER_SRC; an in-place bump would be ambiguous"
[ "$(grep -c "Is.EqualTo(9)" "$PIN_TEST")" -eq 1 ] \
  || void "the protocol pin test does not carry exactly one Is.EqualTo(9); an in-place bump would be ambiguous"
grep -q "OwnerCorrectionCodec" Assets/Scripts/Simulation/OwnerCorrection.cs \
  || void "OwnerCorrectionCodec is not declared where this transaction expects it"
grep -q "OwnerCorrectionRpc" Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs \
  || void "OwnerCorrectionRpc is not declared where this transaction expects it — there would be no message 5 to bless"
grep -q "SkipUntilTheOperatorHasAppended" Assets/Tests/EditMode/Simulation/D3CorrectionGoldenVectorTests.cs \
  || void "the post-append round-trip fixture is not where this transaction expects it — there would be nothing to un-ignore"

last_ver="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$last_ver" = "9" ] || void "last history row is version '$last_ver', expected 9"

gold_sha="$(sha_of "$GOLD")"
[ "$gold_sha" = "$EXPECT_PRE_GOLDEN_SHA" ] \
  || void "the goldens have already moved ($gold_sha); v10 must start from row 9's digest"

pre_fp="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
[ "$pre_fp" = "$EXPECT_ROW9_FP" ] \
  && void "the surface still prints row 9's fingerprint — the D-3 atoms are not in this tree"
[ "$pre_fp" = "$EXPECT_PRE_FP" ] \
  || void "surface fingerprint is $pre_fp, not the reviewed $EXPECT_PRE_FP — the tree moved"

# 3. Nit (c): EVERY governed source and the five a2 TSVs, against the emitted candidate.
[ -f "$CAND" ] || void "the emitted candidate $CAND is missing — run Pipeline.EmitProtocolGoldenVectors"
n_gov=0; for _s in $GOVERNED; do n_gov=$((n_gov + 1)); done
n_src="$(printf '%s\n' "$GOVERNED_SOURCES" | grep -c .)"
[ "$n_gov" -eq "$n_src" ] \
  || void "the governed struct list ($n_gov) and its source list ($n_src) disagree"
stale=""
while IFS= read -r src; do
    [ -z "$src" ] && continue
    [ -f "$src" ] || void "governed source missing: $src"
    if [ "$src" -nt "$CAND" ]; then stale="$stale $src"; fi
done <<EOF_SRC
$GOVERNED_SOURCES
$MTIME_SOURCES
EOF_SRC
[ -z "$stale" ] || void "these inputs are NEWER than the emitted candidate $CAND, so the bytes about to be blessed were produced by declarations that have since moved:$stale — re-run Pipeline.EmitProtocolGoldenVectors and re-review"

# 4. Re-derive the surface and compare, in BOTH directions, to the pre-declared lists.
surface="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null)"
[ -n "$surface" ] || void "could not read the checker's surface print"

surface_lines="$(printf '%s\n' "$surface" | grep -c .)"
[ "$surface_lines" -eq "$EXPECT_PRE_LINES" ] \
  || void "the surface has $surface_lines lines, not the reviewed $EXPECT_PRE_LINES"

missing=""
while IFS= read -r atom; do
    [ -z "$atom" ] && continue
    printf '%s\n' "$surface" | grep -qxF -- "$atom" || missing="$missing
  $atom"
done <<EOF_ATOMS
$EXPECT_ATOMS_PRE
EOF_ATOMS
[ -z "$missing" ] || void "declared atoms are absent from the measured surface:$missing"

printf '%s\n' "$surface" | grep -qxF -- "$EXPECT_REMOVED" \
  || void "the surface does not carry [$EXPECT_REMOVED] — the version const is not where this transaction expects it"
if printf '%s\n' "$surface" | grep -qxF -- "$ATOM_VERSION_NEW"; then
    void "the surface ALREADY carries [$ATOM_VERSION_NEW] — this transaction has already run"
fi

n_pre="$(printf '%s\n' "$EXPECT_ATOMS_PRE" | grep -c .)"
[ $((n_pre + 1)) -eq "$EXPECT_ATOMS_ADDED" ] \
  || void "the declared added-atom list has $n_pre landed lines plus the version bump, which is not $EXPECT_ATOMS_ADDED"
[ "$(printf '%s\n' "$EXPECT_REMOVED" | grep -c .)" -eq "$EXPECT_ATOMS_REMOVED" ] \
  || void "the declared removed-atom list is not $EXPECT_ATOMS_REMOVED line(s)"

# 4b. The D-3 negatives. D-3a is MECHANISM ONLY: the controller and its consts are D-3b's,
#     and OQ-6 fixed the diagnostic set at three, so a fourth would be an unreviewed atom.
if printf '%s\n' "$surface" | grep -q "OwnerPredictionController"; then
    void "OwnerPredictionController reached the surface — activation is D-3b's bundle [C-D3-7], and D-3a must spend no atom on it"
fi
if printf '%s\n' "$surface" | grep -q "CorrectionPayloadInvalid"; then
    void "CorrectionPayloadInvalid is on the surface — OQ-6 REFUSED it; the malformed-payload path reuses CommandRangeInvalid"
fi
n_corrkind="$(printf '%s\n' "$surface" | grep -c "CorrectionKind")"
[ "$n_corrkind" -eq 4 ] \
  || void "the surface carries $n_corrkind CorrectionKind lines, not the reviewed 4 — a member or a const was added"
n_ownercorr="$(printf '%s\n' "$surface" | grep -c "OwnerCorrection")"
[ "$n_ownercorr" -eq 6 ] \
  || void "the surface carries $n_ownercorr OwnerCorrection lines, not the reviewed 6"

# 5. THE GATE'S OWN VERDICT, BEFORE. Exactly three A2-006 findings, and this transaction
#    clears exactly those three. A fourth is a surprise and a surprise voids.
gate_pre="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2_006_pre="$(rule_count "$gate_pre" "A2-006")"
a2_003_pre="$(rule_count "$gate_pre" "A2-003")"
a2_005_pre="$(rule_count "$gate_pre" "A2-005")"
case "$a2_006_pre" in ''|*[!0-9]*) void "could not read the A2-006 finding count from the gate" ;; esac
case "$a2_003_pre" in ''|*[!0-9]*) void "could not read the A2-003 finding count from the gate" ;; esac
case "$a2_005_pre" in ''|*[!0-9]*) void "could not read the A2-005 finding count from the gate" ;; esac
[ "$a2_006_pre" -eq "$EXPECT_PRE_A2_006" ] \
  || void "A2-006 prints $a2_006_pre findings, not the reviewed $EXPECT_PRE_A2_006 — the reviewed three are the version, the OwnerCorrection vector row and the OwnerCorrectionRpc schema row; anything else was not reviewed"
if [ "$REQUIRE_ALL_ZERO" = "1" ]; then
    { [ "$a2_003_pre" -eq 0 ] && [ "$a2_005_pre" -eq 0 ]; } \
      || void "TARSIEGE_V10_REQUIRE_ALL_ZERO=1 but A2-003=$a2_003_pre A2-005=$a2_005_pre before the run — the inherited user-WIP findings have not been cleared"
fi

# 6. THE ROWS BEING WRITTEN, as reviewed text (nit e), cross-checked against the emitted
#    candidate. Neither a transcription error nor a regenerated candidate can pass.
GOLD_ROW_FILE="$(mktemp)" || void "cannot create a temp file"
cat > "$GOLD_ROW_FILE" <<'EOF_GOLD_ROWS'
correction-default	OwnerCorrection	01000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000	Default construction: schema header 1, tick 0, sequence 0, and a zeroed movement state. Proves the zero state is 85 bytes — 2 of header ahead of 83 of payload — and not an empty buffer, and that the header is written even when every field is zero.
correction-extremes	OwnerCorrection	0100fefffffffeff00509cc4c76bc6434260e5bb00289cc40040c643a69bc4bb000083c2000000000000834200000000c3f51cc1000080becb04fb711f0100000000803f0000003e0000803e0000003f000000001f	Every field at a boundary a wrap-blind, sign-blind or nesting-blind encoder loses: tick one below the uint wrap, sequence one below the ushort wrap, and a movement state with NEGATIVE components in all four vectors, a SimulationTick well past 32 bits, the legal extremes of the two clamped scalars (DiveRamp 1, LastLandingQuality 0 — opposite ends, so a swapped pair is visible), and ALL FIVE flag bits set in the single shared packed byte.
EOF_GOLD_ROWS

n_rows="$(grep -c . "$GOLD_ROW_FILE")"
if [ "$n_rows" -ne 2 ]; then rm -f "$GOLD_ROW_FILE"; void "the reviewed golden heredoc carries $n_rows rows, not 2"; fi

for id in $APPEND_IDS; do
    reviewed="$(awk -F'\t' -v i="$id" '$1 == i { print; exit }' "$GOLD_ROW_FILE")"
    emitted="$(awk -F'\t' -v i="$id" '$1 == i { print; exit }' "$CAND")"
    if [ -z "$reviewed" ]; then rm -f "$GOLD_ROW_FILE"; void "the reviewed heredoc has no row '$id'"; fi
    if [ -z "$emitted" ]; then rm -f "$GOLD_ROW_FILE"; void "the emitted candidate has no row '$id' — re-run Pipeline.EmitProtocolGoldenVectors"; fi
    if [ "$reviewed" != "$emitted" ]; then
        rm -f "$GOLD_ROW_FILE"
        void "row '$id' in this script is not byte-identical to the emitted candidate — either the script was transcribed by hand or the candidate was regenerated; re-review"
    fi
    rtype="$(printf '%s' "$reviewed" | cut -f2)"
    rhex="$(printf '%s' "$reviewed" | cut -f3)"
    [ "$rtype" = "$GOLDEN_TYPE" ] || { rm -f "$GOLD_ROW_FILE"; void "$id: golden type is '$rtype', not $GOLDEN_TYPE"; }
    case "$rhex" in ''|*[!0-9a-f]*) rm -f "$GOLD_ROW_FILE"; void "$id: the vector is not lowercase hex" ;; esac
    [ $(( ${#rhex} % 2 )) -eq 0 ] || { rm -f "$GOLD_ROW_FILE"; void "$id: odd number of hex digits"; }
    [ $(( ${#rhex} / 2 )) -eq "$GOLDEN_BYTES" ] \
      || { rm -f "$GOLD_ROW_FILE"; void "$id: the vector is $(( ${#rhex} / 2 )) bytes but $GOLDEN_TYPE is $GOLDEN_BYTES"; }
    if awk -F'\t' -v i="$id" '$1 == i { f = 1 } END { exit f ? 0 : 1 }' "$GOLD"; then
        rm -f "$GOLD_ROW_FILE"
        void "$id already has a golden row — v10 APPENDS these two; a pre-existing row means this transaction has already run"
    fi
done

# The byte size is checked against the checker's OWN surface const, not against a number
# repeated here: 85 appears in this script only as the reviewed expectation, and the
# surface has to agree with it.
printf '%s\n' "$surface" | grep -qxF -- "const OwnerCorrectionCodec.ByteSize=$GOLDEN_BYTES" \
  || { rm -f "$GOLD_ROW_FILE"; void "the surface does not declare OwnerCorrectionCodec.ByteSize=$GOLDEN_BYTES"; }

# 7. THE MESSAGE ROW. New today, written through the D-1 REPLACE machinery anyway.
msg_rows="$(awk -F'\t' -v m="$MSG_MEMBER" '$1 == m && $2 == "ProtocolMessageSchema" { n++ } END { print n + 0 }' "$GOLD")"
[ "$msg_rows" -le 1 ] \
  || { rm -f "$GOLD_ROW_FILE"; void "$MSG_MEMBER already has $msg_rows ProtocolMessageSchema golden rows — the append-blind trap has been sprung; restore from git and re-review"; }

msg_line="$(printf '%s\n' "$surface" | grep "^msg id=5 " | head -1)"
[ -n "$msg_line" ] || { rm -f "$GOLD_ROW_FILE"; void "the surface does not carry a msg id=5 line"; }
new_inputs="$(printf '%s' "$msg_line" | sed 's/^msg id=[0-9]* max=[0-9]* //; s/ schema=[0-9a-f]*$//')"
new_hex="$(printf '%s' "$msg_line" | sed 's/^.* schema=//')"
case "$new_hex" in ????????????????) ;; *) rm -f "$GOLD_ROW_FILE"; void "could not re-derive the message schema fingerprint from the surface" ;; esac
case "$new_inputs" in
  rpc\|"$MSG_MEMBER"\|*) ;;
  *) rm -f "$GOLD_ROW_FILE"; void "the re-derived inputs column does not describe $MSG_MEMBER: [$new_inputs]" ;;
esac

if [ "$CHECK_ONLY" = "--check" ]; then
    rm -f "$GOLD_ROW_FILE"
    printf '{"verdict":"ready","protocol_version":10,"base_commit":"%s","version_bumped_by_this_script":true,"golden_rows_appended":3,"golden_rows_replaced":%s,"surface_atoms_added":%s,"surface_atoms_removed":%s,"pre_surface_fingerprint":"%s","expected_post_surface_fingerprint":"%s","pre_golden_sha256":"%s","expected_post_golden_sha256":"%s","a2_006_pre":%s,"a2_003_pre":%s,"a2_005_pre":%s,"message_row":"%s","message_schema":"%s","note":"preconditions hold; run without --check to bump SimulationProtocol.Version 9 to 10 and its pin test, append two OwnerCorrection state vectors and the OwnerCorrectionRpc schema row, and append history row 10. A2-003 and A2-005 are INHERITED user-WIP red and are required to be UNCHANGED, not zero."}\n' \
        "$BASE_COMMIT" "$msg_rows" "$EXPECT_ATOMS_ADDED" "$EXPECT_ATOMS_REMOVED" \
        "$pre_fp" "$EXPECT_POST_FP" "$gold_sha" "$EXPECT_POST_GOLDEN_SHA" \
        "$a2_006_pre" "$a2_003_pre" "$a2_005_pre" "$MSG_MEMBER" "$new_hex"
    exit 0
fi

# ═══════════════════════════════════════════════════════════════════ THE TRANSACTION ══
BACKUP="$(mktemp -d "${TMPDIR:-/tmp}/v10bless.XXXXXX")" || { rm -f "$GOLD_ROW_FILE"; void "cannot create the rollback directory"; }
cp "$VER_SRC"  "$BACKUP/version.cs"  || void "cannot back up $VER_SRC"
cp "$PIN_TEST" "$BACKUP/pintest.cs"  || void "cannot back up $PIN_TEST"
cp "$GOLD"     "$BACKUP/goldens.tsv" || void "cannot back up $GOLD"
cp "$HIST"     "$BACKUP/history.tsv" || void "cannot back up $HIST"

# 8. THE VERSION BUMP, in place, one line per file, diff-counted after.
VER_TMP="$(mktemp)"; PIN_TMP="$(mktemp)"
sed 's/public const ushort Version = 9;/public const ushort Version = 10;/' "$BACKUP/version.cs" > "$VER_TMP" \
  || { rm -f "$VER_TMP" "$PIN_TMP" "$GOLD_ROW_FILE"; void "the version substitution failed"; }
sed 's/Is\.EqualTo(9)/Is.EqualTo(10)/' "$BACKUP/pintest.cs" > "$PIN_TMP" \
  || { rm -f "$VER_TMP" "$PIN_TMP" "$GOLD_ROW_FILE"; void "the pin-test substitution failed"; }

v_changed="$(diff "$BACKUP/version.cs" "$VER_TMP" | grep -c '^<')"
p_changed="$(diff "$BACKUP/pintest.cs" "$PIN_TMP" | grep -c '^<')"
if [ "$v_changed" -ne 1 ] || [ "$p_changed" -ne 1 ]; then
    rm -f "$VER_TMP" "$PIN_TMP" "$GOLD_ROW_FILE"
    void "the version bump changed $v_changed line(s) in $VER_SRC and $p_changed in $PIN_TEST — expected exactly one each"
fi
cp "$VER_TMP" "$VER_SRC"; cp "$PIN_TMP" "$PIN_TEST"; rm -f "$VER_TMP" "$PIN_TMP"

# 9. The surface must now print the eighteenth atom, must have LOST the removed one, and
#    must land on the measured post fingerprint. Anything else and everything goes back.
post_surface="$(RG="$RG_BIN" "$CHECKER" --print-surface 2>/dev/null)"
[ -n "$post_surface" ] || { rm -f "$GOLD_ROW_FILE"; void "the checker refused to print a surface after the bump"; }
printf '%s\n' "$post_surface" | grep -qxF -- "$ATOM_VERSION_NEW" \
  || { rm -f "$GOLD_ROW_FILE"; void "the surface does not carry [$ATOM_VERSION_NEW] after the bump"; }
if printf '%s\n' "$post_surface" | grep -qxF -- "$EXPECT_REMOVED"; then
    rm -f "$GOLD_ROW_FILE"
    void "the surface still carries [$EXPECT_REMOVED] after the bump"
fi
post_lines="$(printf '%s\n' "$post_surface" | grep -c .)"
[ "$post_lines" -eq "$EXPECT_POST_LINES" ] \
  || { rm -f "$GOLD_ROW_FILE"; void "the post-bump surface has $post_lines lines, not the reviewed $EXPECT_POST_LINES"; }

fp10="$(RG="$RG_BIN" "$CHECKER" --print-fingerprint 2>/dev/null | awk '$1=="surface_fingerprint"{print $2}')"
case "$fp10" in ????????????????) ;; *) rm -f "$GOLD_ROW_FILE"; void "could not compute the v10 fingerprint" ;; esac
[ "$fp10" = "$EXPECT_POST_FP" ] \
  || { rm -f "$GOLD_ROW_FILE"; void "the post-bump fingerprint is $fp10, not the measured $EXPECT_POST_FP — the bump did not produce the reviewed surface"; }

# 10. THE GOLDEN WRITE. Two appends, and the message row through replace-or-append.
GOLD_TMP="$(mktemp)"
if [ "$msg_rows" -eq 1 ]; then
    awk -F'\t' -v m="$MSG_MEMBER" -v hex="$new_hex" -v inputs="$new_inputs" '
        BEGIN { OFS = "\t"; replaced = 0 }
        $1 == m && $2 == "ProtocolMessageSchema" { print $1, $2, hex, inputs; replaced++; next }
        { print }
        END { if (replaced != 1) exit 3 }
    ' "$BACKUP/goldens.tsv" > "$GOLD_TMP" \
      || { rm -f "$GOLD_TMP" "$GOLD_ROW_FILE"; void "the in-place replacement did not substitute exactly one row"; }
    cat "$GOLD_ROW_FILE" >> "$GOLD_TMP"
    want_removed=1; want_added=3
else
    cp "$BACKUP/goldens.tsv" "$GOLD_TMP"
    cat "$GOLD_ROW_FILE" >> "$GOLD_TMP"
    printf '%s\t%s\t%s\t%s\n' "$MSG_MEMBER" "ProtocolMessageSchema" "$new_hex" "$new_inputs" >> "$GOLD_TMP"
    want_removed=0; want_added=3
fi
rm -f "$GOLD_ROW_FILE"

g_removed="$(diff "$BACKUP/goldens.tsv" "$GOLD_TMP" | grep -c '^<')"
g_added="$(diff "$BACKUP/goldens.tsv" "$GOLD_TMP" | grep -c '^>')"
if [ "$g_removed" -ne "$want_removed" ] || [ "$g_added" -ne "$want_added" ]; then
    rm -f "$GOLD_TMP"
    void "the golden write removed $g_removed line(s) and added $g_added — expected $want_removed and $want_added"
fi

# The duplicate-id guard, re-asserted on the RESULT rather than on the intent.
dupes="$(awk -F'\t' '$2 == "ProtocolMessageSchema" { n[$1]++ } END { for (k in n) if (n[k] > 1) printf "%s ", k }' "$GOLD_TMP")"
if [ -n "$dupes" ]; then
    rm -f "$GOLD_TMP"
    void "the written goldens carry duplicate ProtocolMessageSchema rows for: $dupes — one message, one schema; the lookup is first-match-wins"
fi
dupes="$(awk -F'\t' 'NF >= 3 && $1 !~ /^#/ { n[$1]++ } END { for (k in n) if (n[k] > 1) printf "%s ", k }' "$GOLD_TMP")"
if [ -n "$dupes" ]; then
    rm -f "$GOLD_TMP"
    void "the written goldens carry duplicate ids: $dupes"
fi

cp "$GOLD_TMP" "$GOLD"; rm -f "$GOLD_TMP"

post_gold_sha="$(sha_of "$GOLD")"
[ "$post_gold_sha" != "$EXPECT_PRE_GOLDEN_SHA" ] \
  || void "golden_sha256 did NOT move — v10 appends three rows, so invariance means the write did not happen"
[ "$post_gold_sha" = "$EXPECT_POST_GOLDEN_SHA" ] \
  || void "golden_sha256 is $post_gold_sha, not the measured $EXPECT_POST_GOLDEN_SHA — the appended bytes are not the reviewed bytes"

# 11. THE HISTORY ROW. The note is a QUOTED heredoc: nothing inside expands, so what a
#     reviewer approved is what lands.
NOTE_FILE="$(mktemp)"
cat > "$NOTE_FILE" <<'EOF_NOTE'
D-3a owner-prediction MECHANISM, 2026-08-08. SURFACE: SEVENTEEN lines added across six milestones plus SimulationProtocol.Version 9->10 changing in place, which is itself an atom (the v4 lesson) — EIGHTEEN added, ONE removed, 397 -> 414 lines, 647e6a6d9e040bfd -> 18c84e9edc19dcb7 at Version 9 and 18c84e9edc19dcb7 -> c84c03cf571ad49e once the version moves. Every line is enumerated in the script that appended this row. FROM M3: enumdecl CorrectionKind : byte with None=1, SoftBlend=2, HardSnap=3; const CorrectionThresholds.CurrentSchemaVersion=1; const CorrectionBudgets.FrozenHardCorrectionMetres=2.0f, SoftCorrectionsPerSecondCeiling=2.0f, HardSnapsPerTenPlayerMinutesCeiling=1.0f; and THREE appended SimDiagnosticCode members, N=3 against OQ-6's cap of 6 — CorrectionSequenceMismatch=28 (the client's tick-to-sequence mapping disagrees with the correction's LastAcceptedSequence: fix command accounting, NOT a latency condition), RollbackHistoryExhausted=29 (the correction names a tick the 128-tick history no longer holds: GROW THE HISTORY), PredictionHistoryOverflow=30 (an un-acked prediction was overwritten). Twenty-nine is OQ-5's split and the split is its whole content: RollbackDepthExceeded=24 keeps "deeper than the window, reduce correction latency" and 29 takes "older than history, grow the history" — one code for both was one counter for two opposite remediations. NO SYNONYM WAS APPENDED: RollbackDepthExceeded, AttachmentThreshold, PositionThreshold, VelocityThreshold, CommandFuture, CommandRangeInvalid and StateHashMismatchByComponent are all REUSED, and BaselineMissing was dropped from D-3's vocabulary entirely because the baseline vocabulary belongs to D-6. FROM M5: const OwnerCorrection.CurrentSchemaVersion=1; const OwnerCorrectionCodec.ByteSize=85 as a LITERAL (an expression pins the arithmetic and not the answer, and the packed-size cross-check is shell arithmetic that silently stops governing a struct whose size const is an expression — the HealthState lesson); the three OwnerCorrection field lines (uint AuthoritativeTick, ushort LastAcceptedSequence, PlayerMovementState MovementState); and message id 5, NetworkPlayerOwnership.OwnerCorrectionRpc, sendto=Owner, delivery=Reliable, params=OwnerCorrectionMessage, max 192, schema 95faff30eb71c74f. MAX 192 IS AN ARITHMETIC CORRECTION MADE BEFORE LANDING: the pre-declared 128 cannot hold 85 payload plus the 48-byte rpc_framing_allowance_bytes = 133, and A2-007 fires on the declared number by design; 192 leaves headroom under the 1200 ceiling. GOLDENS MOVE, by two mechanisms: two OwnerCorrection state vectors are APPENDED (correction-default and correction-extremes, both 85 bytes, produced by the codec itself via Pipeline.EmitProtocolGoldenVectors and then DECODED INDEPENDENTLY IN PYTHON rather than through the codec that wrote them) and the OwnerCorrectionRpc ProtocolMessageSchema row is written through D-1's replace-in-place machinery even though message 5 is NEW and today's write is an append — first-match-wins lookup, duplicate-id guard, substitute-if-present — because a guard that lives only in the bump that needed it protects only that bump. THE POST-APPEND ROUND-TRIP OBLIGATION is D3CorrectionGoldenVectorTests, five tests that IGNORE THEMSELVES BY NAME while the rows are staged and become live the moment they land; it exists because a v6 golden turned out to be unreadable after it had been blessed, and Ignored-is-visible where a zero-count filter is not. WHAT IS NOT AN ATOM, and it is most of the bundle: M1's PredicateQuantizer, OwnerPredictionHistory, ReconciliationPlan and ReconciliationPlanner measured BYTE-IDENTICAL to the seed; M2's FutureTicks retune 8 -> 12 measured byte-identical because CommandAcceptanceWindow.Default is a static property and not a const declaration, and 12 is the first value STRICTLY ABOVE the observed max of 11 across two independent B1 matrices, re-verified at the new value because SpanTicks 21 -> 25 must stay under DedupWindowBits = 64; M4's F17 pair, R27 §2(c) deferred-removal ordering, frontier self-confirmation and the vehicle registration door measured byte-identical across a change that moved governed removal to a new DespawnExecutionSystem at stage 11; and MH's divergence harness measured byte-identical PRE AND POST, dodging the zero-atom trap twice (GoldenCourse uses static properties, and DivergenceState0's codec lives in Networking/Evidence because its five consts would have been five atoms). D-3 IS TWO BUNDLES AND THIS ROW FREEZES ONLY THE FIRST. D-3a PREDICTS NOTHING: every type here is constructed by tests and by nothing else, OwnerCorrectionRpc's body APPLIES NOTHING (it records correction_received and returns), and no live code path invokes it. D-3b is activation — OwnerPredictionController, the §C3 stage hook, the preregistered live matrix — and ITS FIRST TEST IS THE §C11 HOST-NEVER-PREDICTS GUARD, not its last: once a controller exists, a host that predicts double-simulates on top of its own authority, and the window between "the controller compiles" and "the role gate exists" is exactly the window in which a host build silently becomes its own client. THE EVIDENCE PRECONDITION IS DISCHARGED, AND IT IS A NUMBER RATHER THAN A THRESHOLD: MH measured 3600 ticks across two processes with ZERO divergence — no differing tick, no differing component, attached disagreement 0.000 per ski-minute over 0.371 ski-minutes, position and velocity deltas p50/p95/max all 0, ExactStateHash 3600 of 3600 — and the result document's first line states that cross-process agreement is not a guarantee (§C10). No pass threshold is claimed. Two false greens were caught while the harness was being built and both are recorded: 2314 of 3600 ticks were free-fall agreeing about nothing until GoldenCourse.RampWidthFor fixed the course, and PhysX turned out to be collider-scale-sensitive, so "a longer ramp is the same hill" moved from asserted to measured. WHAT B2-2's DISCHARGE SAVED: roughly NINE surface lines. The pre-B2-2 shape of this bundle carried an AttachmentMitigation selector — an enum, three members, two consts and three fields — that D-3 could not choose between, and the experiment answered with quantum ZERO, so the selector was DELETED rather than kept "for later". Enum members are permanent once archived, so shipping a selector whose only admissible value is do-nothing would have frozen a decision that had already been made. RULINGS FOLDED AT LANDING, none of which moves an atom: the proposal's CorrectionPayloadInvalid diagnostic is REFUSED (OQ-6 fixed the set at three) and the malformed-payload path REUSES CommandRangeInvalid, already the planner's malformed-input code; the proposal prose's Unreliable-delivery argument LOSES to the pre-declared Reliable, because the atom row is the reviewed decision and D-3b may revisit it with measurement; the proposal's TryDeserialize 2-byte header-offset defect was CORRECTED at landing rather than golden-frozen, which is the exact failure class the round-trip test exists for, and the header layout is now read by named bytes (schema at 0, tick at 2, sequence at 6, movement at 8) because a reader and a writer sharing the same mistake still round-trip; and CorrectionPolicy's escalating ladder is authoritative over ReconciliationPlanner's refusals — ESCALATE, NEVER STRAND — with Refuse reserved for malformed input and an echo distinguished from a genuinely-older correction by a last-applied-correction-tick parameter, since without it a client either snaps on every §C2 redundant restatement or silently ignores a real correction it can no longer replay. THE VERSION BUMP WAS PERFORMED BY THE APPLY SCRIPT, not by a milestone — D-3's ledger rule 4 says only M6 appends history and no milestone bumps the version, so this is the first bump in this repository where the const and its pin test moved under the operator's hand rather than being asserted as already-moved. NOT CLAIMED BY THIS ROW: A2-003 and A2-005 were RED when it was appended, one and three findings, both from uncommitted user weapon work (a modified Player.prefab, SpinfusorBE.asset deleted from Resources and untracked under _Archive); the appending script measured them before and after and required them UNCHANGED rather than zero, because demanding zero would fail this transaction for a defect it did not cause and declaring them green would be a false green. OWED AND REPORTED, NOT FIXED: Tools/forge-graph.tsv line 39, where EmitProtocolGoldenVectors' input globs omit PlayerCommand.cs (D-1's gap) and now OwnerCorrection.cs, so a codec change that does not touch ProtocolGoldenVectors.cs silently skips the step — a false pass that one cell fixes. SLOT: this consumes the B2_D EXECUTION_MAP §5 D-3 slot at 9->10. Approval: standing user delegation + adversarial review APPROVE WITH CONDITIONS, conditions C-D3-1 through C-D3-9 folded into docs/proposed/phase-d-prediction/BUNDLE_PLAN.md §0 before implementation, with the four rulings above recorded in the ledger before M5 landed.
EOF_NOTE

n_note="$(grep -c . "$NOTE_FILE")"
if [ "$n_note" -ne 1 ]; then
    rm -f "$NOTE_FILE"
    void "the history note is $n_note lines — a history row is ONE tab-separated line"
fi

{ printf '10\t%s\t%s\t' "$fp10" "$post_gold_sha"; cat "$NOTE_FILE"; } >> "$HIST"
rm -f "$NOTE_FILE"

h_added="$(diff "$BACKUP/history.tsv" "$HIST" | grep -c '^>')"
h_removed="$(diff "$BACKUP/history.tsv" "$HIST" | grep -c '^<')"
if [ "$h_added" -ne 1 ] || [ "$h_removed" -ne 0 ]; then
    void "the history write added $h_added line(s) and removed $h_removed — expected exactly one appended row"
fi
new_last="$(grep -v '^#' "$HIST" | awk -F'\t' 'NF>=3{v=$1} END{print v}')"
[ "$new_last" = "10" ] || void "the last history row is version '$new_last' after the append, not 10"

# 12. POST-VERIFY. The gate is the authority, and it is re-run in full.
gate_post="$(RG="$RG_BIN" "$CHECKER" 2>&1)"
a2_001="$(rule_count "$gate_post" "A2-001")"
a2_002="$(rule_count "$gate_post" "A2-002")"
a2_003="$(rule_count "$gate_post" "A2-003")"
a2_004="$(rule_count "$gate_post" "A2-004")"
a2_005="$(rule_count "$gate_post" "A2-005")"
a2_006="$(rule_count "$gate_post" "A2-006")"
a2_007="$(rule_count "$gate_post" "A2-007")"
a2_008="$(rule_count "$gate_post" "A2-008")"
for c in "$a2_001" "$a2_002" "$a2_003" "$a2_004" "$a2_005" "$a2_006" "$a2_007" "$a2_008"; do
    case "$c" in ''|*[!0-9]*) fail "could not read every rule's finding count from the post-append gate" ;; esac
done

bad=""
[ "$a2_001" -eq 0 ] || bad="$bad A2-001=$a2_001"
[ "$a2_002" -eq 0 ] || bad="$bad A2-002=$a2_002"
[ "$a2_004" -eq 0 ] || bad="$bad A2-004=$a2_004"
[ "$a2_006" -eq 0 ] || bad="$bad A2-006=$a2_006"
[ "$a2_007" -eq 0 ] || bad="$bad A2-007=$a2_007"
[ "$a2_008" -eq 0 ] || bad="$bad A2-008=$a2_008"
if [ "$REQUIRE_ALL_ZERO" = "1" ]; then
    [ "$a2_003" -eq 0 ] || bad="$bad A2-003=$a2_003"
    [ "$a2_005" -eq 0 ] || bad="$bad A2-005=$a2_005"
else
    [ "$a2_003" -eq "$a2_003_pre" ] || bad="$bad A2-003=$a2_003(was $a2_003_pre)"
    [ "$a2_005" -eq "$a2_005_pre" ] || bad="$bad A2-005=$a2_005(was $a2_005_pre)"
fi
if [ -n "$bad" ]; then
    fail "post-append gate:$bad — the writes are ON DISK and were NOT rolled back; investigate, then restore the four files from git and re-review"
fi

# The rollback set is released only here: past this point the transaction stands.
rm -rf "$BACKUP"; BACKUP=""

printf '{"verdict":"frozen","protocol_version":10,"surface_fingerprint":"%s","surface_lines":%s,"golden_sha256":"%s","golden_rows_appended":3,"golden_rows_replaced":%s,"surface_atoms_added":%s,"surface_atoms_removed":%s,"a2_001":%s,"a2_002":%s,"a2_003":%s,"a2_004":%s,"a2_005":%s,"a2_006":%s,"a2_007":%s,"a2_008":%s,"a2_003_pre":%s,"a2_005_pre":%s,"next":"run EditMode filter Tarsiege.Tests.Simulation.D3CorrectionGoldenVectorTests and ASSERT total==5 passed==5 — the fixture un-ignores itself now that the rows are blessed, and a zero-count run is this project canonical false green","note":"D-3a frozen at v10. The version const and its pin test were bumped BY THIS SCRIPT, which no prior apply script did. A2-003 and A2-005 are INHERITED user-WIP red and were required to be UNCHANGED, not zero; both numbers are reported above."}\n' \
    "$fp10" "$post_lines" "$post_gold_sha" "$want_removed" \
    "$EXPECT_ATOMS_ADDED" "$EXPECT_ATOMS_REMOVED" \
    "$a2_001" "$a2_002" "$a2_003" "$a2_004" "$a2_005" "$a2_006" "$a2_007" "$a2_008" \
    "$a2_003_pre" "$a2_005_pre"
exit 0
