#!/usr/bin/env bash
#
# check-simulation-boundary.sh — the §C9 guardrails that need no Unity and no Roslyn.
#
# docs/MULTIPLAYER_DESIGN.md §C9 says the guardrails "start as rg-based CI checks;
# graduate to Roslyn analyzers and a prefab/content validator." Tools/boundary is the
# Roslyn graduation of the first §C9 bullet — forbidden APIs across Runtime/** and
# Networking/**, ratcheted against a baseline of existing debt. Its README is straight
# about what is still missing:
#
#     "No prefab, ScriptableObject or protocol validation yet — §C9 also asks for
#      stable-ID and message-ID uniqueness, entity-policy presence and content-manifest
#      coverage. Those are asset-YAML checks and need no Unity either; this tool does
#      not do them yet."
#
# This is those checks, plus the boundary rules applied at zero tolerance to the new
# Tarsiege.Simulation assembly.
#
# ZERO TOLERANCE MEANS ZERO. Three things in the first cut of this gate looked like
# rules and were not, and all three are fixed here:
#
#   A2-003 compared network-prefabs.tsv against itself — every listed prefab had a row,
#          every cell named a real enum member, and nothing ever opened the prefab. It
#          now resolves the authoring script's GUID and reads the eight values the asset
#          actually serializes.
#   A2-003 still took the LISTING itself on trust: three tables agreed that Vehicle_R35
#          and Vehicle_Sparrow were network prefabs while neither prefab carried a
#          NetworkObject at all, because ForgeVehicles never added one and only the
#          player's forge path did. Netcode answers that by dropping the entry as an
#          "invalid network prefab" at startup, so the vehicles were unspawnable in
#          every session and the only trace was a soak log. A2-003 now also asserts the
#          component Netcode looks for is in the asset the list points at.
#   A2-002 exempted the eight unclassified fields that existed when it was written, in
#          an assembly where everything existed when it was written, and treated a
#          `readonly List<T>` as immutable because of a keyword that describes the
#          binding rather than the state. Neither is true any more; simfield-advice.tsv
#          supplies a suggested class and exempts nothing.
#   A2-006 left the message table out of the protocol surface, so an RPC could gain a
#          parameter or change its delivery without the version noticing. Messages are
#          in the surface, and each schema_fingerprint is derived from the declaration
#          rather than typed by hand.
#   A2-006 also left SimulationConfig out of it. §C8 freezes that struct at match start
#          and rejects a client whose hash differs, but the surface was "constants,
#          protocol-visible enums, PlayerMovementState, messages" and SimulationConfig
#          is none of those — so adding a §C8-relevant field to it moved no fingerprint
#          and needed no version bump, which is exactly where tuning values were being
#          parked to stay out of the protocol lane. Its instance fields are now
#          canonicalised in declaration order, and a field the scanner cannot read is a
#          refusal rather than a silently shorter surface.
#
#   A2-001  forbidden APIs and dependencies inside the simulation boundary
#   A2-002  every mutable simulation field carries a §C6 [SimField] classification
#   A2-003  every network-relevant prefab SERIALIZES a NetworkObject, a stable ID and a
#           full §C11 policy
#   A2-004  no duplicated stable ID, message ID or protocol-visible enum value
#   A2-005  every simulation-sensitive definition appears in the content inventory
#   A2-006  the protocol surface — constants, enums, movement layout, the §C8
#           SimulationConfig layout AND the network message schema — cannot change
#           without a version bump and new goldens
#   A2-007  every network message declares a nonzero maximum size and a delivery policy
#   A2-008  the evidence-log allowlist and count baseline are well formed, and applied
#   A2-009  every network prefab has a complete §C14 Definition-of-Done record
#
# FAIL-CLOSED. A rule that cannot run is not a rule that passed. A missing inventory, a
# malformed header, a wrong column count, an unresolvable GUID, a parameter type with
# no declared size, a missing rg — each is reported under the code of the rule it
# defeated, and the run exits 2. There is no path through this script where an absent
# input produces a green tick. The single exception is the evidence log, which is an
# artifact of a build rather than a file in the tree: absence prints SKIPPED, never OK,
# and --require-evidence turns absence into a failure.
#
# Exit codes:  0  every rule ran and passed
#              1  every rule ran; findings
#              2  a rule could not run (missing input, malformed data, missing tool)
#
# Usage:
#   Tools/check-simulation-boundary.sh [options]
#     --root DIR            analyse this tree instead of the repository (fixtures)
#     --format text|tsv|github
#     --evidence-log FILE   check FILE against the A2-008 allowlist and counts
#     --require-evidence    absence of an evidence log is a failure
#     --print-surface       print the canonical protocol surface (the A2-006 input)
#     --print-fingerprint   print protocol version, surface fingerprint, golden digest
#     --self-test           run the full fixture suite. rule-* trees plant a violation
#                           and must fire exactly the codes they declare; unable-* trees
#                           break an input and must exit 2 with a RULE COULD NOT RUN
#                           marker; then declaration-order assertions independently
#                           inspect the SimulationConfig surface and layout hash
#     --list-rules          one line per rule
#
# Portability: bash 3.2 (macOS system bash), POSIX awk, rg, Python 3 (A2-009), and
# either shasum or sha256sum. No jq, no bash-4 associative arrays, no GNU-only flags.

set -eu

SELF_DIR="$(cd "$(dirname "$0")" && pwd)"
SELF="$SELF_DIR/$(basename "$0")"
LIB_DIR="$SELF_DIR/boundary/a2/lib"
FIXTURE_DIR="$SELF_DIR/boundary/a2/fixtures"

ROOT="$(cd "$SELF_DIR/.." && pwd)"
FORMAT="text"
EVIDENCE_LOG=""
REQUIRE_EVIDENCE=0
MODE="check"

while [ $# -gt 0 ]; do
    case "$1" in
        --root)              ROOT="$(cd "$2" && pwd)"; shift 2 ;;
        --format)            FORMAT="$2"; shift 2 ;;
        --evidence-log)      EVIDENCE_LOG="$2"; shift 2 ;;
        --require-evidence)  REQUIRE_EVIDENCE=1; shift ;;
        --print-surface)     MODE="surface"; shift ;;
        --print-fingerprint) MODE="fingerprint"; shift ;;
        --self-test)         MODE="selftest"; shift ;;
        --list-rules)        MODE="rules"; shift ;;
        -h|--help)           sed -n '2,82p' "$SELF" | sed 's/^#\{0,1\} \{0,1\}//'; exit 0 ;;
        *) printf 'check-simulation-boundary: unknown argument: %s\n' "$1" >&2; exit 2 ;;
    esac
done

case "$FORMAT" in
    text|tsv|github) ;;
    *) printf 'check-simulation-boundary: unknown --format: %s\n' "$FORMAT" >&2; exit 2 ;;
esac

# ---------------------------------------------------------------------------- rules

ALL_RULES="A2-001 A2-002 A2-003 A2-004 A2-005 A2-006 A2-007 A2-008 A2-009"

rule_title() {
    case "$1" in
        A2-001) echo "Forbidden API or dependency in simulation code" ;;
        A2-002) echo "Unclassified mutable simulation field" ;;
        A2-003) echo "Network prefab without NetworkObject, stable ID or full entity policy" ;;
        A2-004) echo "Duplicated stable ID, message ID or enum value" ;;
        A2-005) echo "Simulation-sensitive content missing from the manifest" ;;
        A2-006) echo "Protocol surface changed without version and goldens" ;;
        A2-007) echo "Network message without max size or delivery policy" ;;
        A2-008) echo "Evidence-log allowlist and count baseline" ;;
        A2-009) echo "Missing or incomplete §C14 feature DoD record" ;;
        *)      echo "unknown rule" ;;
    esac
}

if [ "$MODE" = "rules" ]; then
    for r in $ALL_RULES; do printf '%s  %s\n' "$r" "$(rule_title "$r")"; done
    exit 0
fi

# ------------------------------------------------------------------ infrastructure

RG="${RG:-rg}"
PYTHON="${PYTHON:-python3}"
if ! command -v "$RG" >/dev/null 2>&1; then
    printf 'check-simulation-boundary: ripgrep (rg) not found.\n' >&2
    printf '  This gate is rg-based by design (§C9). Install ripgrep, or set RG=/path/to/rg.\n' >&2
    printf '  It will not fall back to grep: the regex dialects differ, and a silently weaker\n' >&2
    printf '  match is worse than no gate at all.\n' >&2
    exit 2
fi

if command -v shasum >/dev/null 2>&1; then
    sha256_of()    { shasum -a 256 "$1" | awk '{ print $1 }'; }
    sha256_stdin() { shasum -a 256    | awk '{ print $1 }'; }
elif command -v sha256sum >/dev/null 2>&1; then
    sha256_of()    { sha256sum "$1" | awk '{ print $1 }'; }
    sha256_stdin() { sha256sum    | awk '{ print $1 }'; }
else
    printf 'check-simulation-boundary: neither shasum nor sha256sum found.\n' >&2
    exit 2
fi

for f in strip-cs.awk scan-cs.awk scan-net.awk scan-prefab.awk; do
    if [ ! -f "$LIB_DIR/$f" ]; then
        printf 'check-simulation-boundary: missing parser %s\n' "$LIB_DIR/$f" >&2
        exit 2
    fi
done

WORK="$(mktemp -d "${TMPDIR:-/tmp}/a2boundary.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT INT TERM

FINDINGS="$WORK/findings.tsv"
UNABLE="$WORK/unable.txt"
RECORDS="$WORK/records.tsv"
NET_RECORDS="$WORK/net-records.tsv"
for f in findings.tsv unable.txt records.tsv net-records.tsv sim-files.txt \
         netprefabs.tsv manifest.tsv messages.tsv wire-members.tsv wire-fp.tsv \
         msg-surface.txt gold-msgs.tsv policy-fields.tsv \
         simcfg-surface.txt simcfg-fields.tsv simcfg-body.tsv gold-simcfg.tsv \
         expected-assets.tsv content-guids.tsv guid-index.tsv; do
    : > "$WORK/$f"
done

# emit CODE FILE LINE MESSAGE
emit() { printf '%s\t%s\t%s\t%s\n' "$1" "$2" "${3:-0}" "$4" >> "$FINDINGS"; }

# unable CODE FILE MESSAGE — the rule could not run: a finding AND exit 2.
unable() {
    emit "$1" "$2" 0 "RULE COULD NOT RUN: $3"
    printf '%s\n' "$1" >> "$UNABLE"
}

rule_unable() { grep -q "^$1\$" "$UNABLE" 2>/dev/null; }

rel() { printf '%s' "${1#$ROOT/}"; }

# rg_compiles PATTERN — false when rg rejects the regex (exit 2), so a pattern that
# can never match is reported instead of quietly allowlisting nothing.
rg_compiles() {
    _rc=0
    printf '' | "$RG" -e "$1" >/dev/null 2>&1 || _rc=$?
    [ "$_rc" -ne 2 ]
}

# --------------------------------------------------------------------- TSV helpers

tsv_data() { awk 'BEGIN { h = 0 } /^#/ { next } /^[ \t]*$/ { next } { if (!h) { h = 1; next } print }' "$1"; }
tsv_head() { awk '/^#/ { next } /^[ \t]*$/ { next } { print; exit }' "$1"; }

# require_tsv CODE PATH EXPECTED_HEADER COLUMNS
require_tsv() {
    _code="$1"; _path="$2"; _hdr="$3"; _cols="$4"
    if [ ! -f "$_path" ]; then
        unable "$_code" "$(rel "$_path")" "required inventory is missing"
        return 1
    fi
    _got="$(tsv_head "$_path")"
    if [ "$_got" != "$_hdr" ]; then
        unable "$_code" "$(rel "$_path")" \
            "header mismatch; expected [$(printf '%s' "$_hdr" | tr '\t' '|')] got [$(printf '%s' "$_got" | tr '\t' '|')]"
        return 1
    fi
    _bad="$(tsv_data "$_path" | awk -F'\t' -v want="$_cols" 'NF != want { printf "%d(%d cols) ", NR, NF }')"
    if [ -n "$_bad" ]; then
        unable "$_code" "$(rel "$_path")" "rows with the wrong column count: $_bad"
        return 1
    fi
    return 0
}

# ------------------------------------------------------------------------- config

A2="$ROOT/Tools/boundary/a2"
CFG="$A2/config.tsv"

if [ ! -f "$CFG" ]; then
    printf 'check-simulation-boundary: no config at %s\n' "$CFG" >&2
    printf '  (--root must name a tree that contains Tools/boundary/a2/)\n' >&2
    exit 2
fi
if [ "$(tsv_head "$CFG")" != "$(printf 'key\tvalue')" ]; then
    printf 'check-simulation-boundary: malformed header in %s\n' "$CFG" >&2
    exit 2
fi

CFGDATA="$WORK/config.tsv"
tsv_data "$CFG" > "$CFGDATA"

cfg() {
    _v="$(awk -F'\t' -v k="$1" '$1 == k { print $2; found = 1; exit } END { if (!found) exit 3 }' "$CFGDATA")" || {
        printf 'check-simulation-boundary: config key not set: %s\n' "$1" >&2
        exit 2
    }
    if [ -z "$_v" ]; then
        printf 'check-simulation-boundary: config key is empty: %s\n' "$1" >&2
        exit 2
    fi
    printf '%s' "$_v"
}

# cfg_opt KEY DEFAULT — a key that may be absent, for a setting added after the
# inventories were written. This is not a relaxation of the fail-closed rule: it is
# only used where the DEFAULT is itself fail-closed. protocol_config_type defaults to
# the type this repository declares, and a tree that does not declare it does not get a
# shorter surface — it gets `unable A2-006` and exit 2. Set the key in config.tsv to
# point the rule at a differently named type.
cfg_opt() {
    _v="$(awk -F'\t' -v k="$1" '$1 == k { print $2; found = 1; exit } END { if (!found) exit 3 }' "$CFGDATA")" || _v=""
    if [ -z "$_v" ]; then printf '%s' "$2"; else printf '%s' "$_v"; fi
}

SIM_ROOT="$ROOT/$(cfg sim_root)"
SIM_ASMDEF="$ROOT/$(cfg sim_asmdef)"
NET_PREFAB_LIST="$ROOT/$(cfg network_prefab_list)"
ENTITY_POLICY_SCRIPT="$(cfg entity_policy_authoring_script)"
ENTITY_POLICY_ID_FIELD="$(cfg entity_policy_id_field)"
# The script GUID Netcode's own NetworkObject.cs ships with. It lives in the package,
# not in Assets/, so there is no .meta in this tree to resolve it from — but it is a
# fixed, package-stamped GUID, and a wrong value here is fail-closed: every listed
# prefab would be reported as missing its NetworkObject rather than none of them.
NETWORK_OBJECT_SCRIPT_GUID="$(cfg_opt network_object_script_guid d5a57f767e5e46a458fc5d3c628d0cbb)"
CONTENT_SCRIPT_ROOT="$ROOT/$(cfg content_script_root)"
CONTENT_ASSET_ROOT="$ROOT/$(cfg content_asset_root)"
NET_CODE_ROOT="$ROOT/$(cfg net_code_root)"
UNCLASSIFIED_MAX="$(cfg unclassified_content_max)"
PROTOCOL_TYPE="$(cfg protocol_type)"
PROTOCOL_VERSION_CONST="$(cfg protocol_version_const)"
PROTOCOL_CONFIG_TYPE="$(cfg_opt protocol_config_type SimulationConfig)"
# The schema-version header a `header`-framed state codec writes before its fields.
# Read from source like every other number this rule uses, never hard-coded here.
STATE_HEADER_TYPE="$(cfg_opt state_header_type SimStateBytes)"
STATE_HEADER_CONST="$(cfg_opt state_header_const HeaderSize)"

# Governed state structs (R19). Repeatable rows, sorted by state-type name so the surface
# is stable under row insertion. A malformed row is a could-not-run, never a skip: a gate
# that quietly governs fewer structs than its table claims is worse than one that stops.
GOVERNED_STRUCTS="$WORK/state-structs.tsv"
awk -F'\t' '$1 == "state_struct" {
        if (NF < 5 || $2 == "" || $3 == "" || $4 == "" || $5 == "") { bad = bad sprintf("%s|", $0); next }
        if ($5 != "none" && $5 != "header") { bad = bad sprintf("%s|", $0); next }
        printf "%s\t%s\t%s\t%s\n", $2, $3, $4, $5
    }
    END { if (bad != "") { printf "MALFORMED\t%s\t\t\n", bad } }' "$CFGDATA" \
    | LC_ALL=C sort > "$GOVERNED_STRUCTS"

# A malformed or absent row is `unable A2-006`, not a hard exit: it must reach the same
# machinery every other broken A2-006 input reaches, so the run exits 2, the rule is
# reported as COULD NOT RUN rather than as a pass, and --print-surface REFUSES. A gate
# that governs fewer structs than its table claims, quietly, is the failure being avoided.
# NOTE the flag rather than `exit 0` inside the block: awk's `exit` runs END, and an
# END that exits overrides the status the block asked for. That gotcha silently turned
# this test into "always false" once, which the unable-13 fixture caught.
if awk -F'\t' '$1 == "MALFORMED" { bad = 1 } END { exit bad ? 0 : 1 }' "$GOVERNED_STRUCTS"; then
    unable A2-006 "$(rel "$A2/config.tsv")" \
        "a state_struct row is malformed; each needs five tab-separated columns (state_struct<TAB>state type<TAB>codec type<TAB>size const<TAB>framing), framing being 'none' or 'header'. The layout clause cannot be applied to a table it cannot read"
    : > "$GOVERNED_STRUCTS"
elif [ ! -s "$GOVERNED_STRUCTS" ]; then
    unable A2-006 "$(rel "$A2/config.tsv")" \
        "config.tsv declares no state_struct rows, so the layout clause would govern nothing and the surface would silently lose its state-struct section"
fi
# FIXED-CAPACITY ARRAY FIELDS (C5 milestone 5). codec-sizes.tsv is keyed by TYPE, and a
# type is not enough for an array: PackControllerState holds two `ulong[]` fields whose
# capture capacities differ (8 slots and 32), so one global `ulong[]` size would be wrong
# for at least one of them. Before this, a governed struct with any array field reported
# "no declared size in codec-sizes.tsv" and its packed-size cross-check could not run —
# which is the HealthState non-literal defect wearing a different hat, and it arrived the
# moment the first struct with an array joined the clause.
#
# DECLARED PER FIELD, NOT INFERRED FROM THE CAPACITY CONST. The rule could parse
# `MaxDeployedEntities * 8` out of the codec, but then the gate would be checking the
# codec against itself: the point of the arithmetic is that a human declares the wire
# width and the code is compared to it.
STATE_ARRAYS="$WORK/state-arrays.tsv"
awk -F'\t' '$1 == "state_array" {
        if (NF < 4 || $2 == "" || $3 == "" || $4 == "" || $4 ~ /[^0-9]/) {
            bad = bad sprintf("%s|", $0); next
        }
        printf "%s\t%s\t%s\n", $2, $3, $4
    }
    END { if (bad != "") { printf "MALFORMED\t%s\t\n", bad } }' "$CFGDATA" \
    | LC_ALL=C sort > "$STATE_ARRAYS"
if awk -F'\t' '$1 == "MALFORMED" { bad = 1 } END { exit bad ? 0 : 1 }' "$STATE_ARRAYS"; then
    unable A2-006 "$(rel "$A2/config.tsv")" \
        "a state_array row is malformed; each needs four tab-separated columns (state_array<TAB>state type<TAB>field name<TAB>bytes), bytes being an integer literal. The packed-size cross-check cannot run against a table it cannot read"
    : > "$STATE_ARRAYS"
fi

RPC_FRAMING="$(cfg rpc_framing_allowance_bytes)"
MSG_CEILING="$(cfg message_max_size_ceiling_bytes)"
EVIDENCE_DEFAULT_LOG="$(cfg evidence_log)"
EVIDENCE_ERR_PAT="$(cfg evidence_error_pattern)"
EVIDENCE_WARN_PAT="$(cfg evidence_warning_pattern)"

# --------------------------------------------------- shared: parse simulation code
#
# FIELD records are: file(2) line(3) owner(4) mods(5) type(6) name(7) simfield(8) form(9)

SIM_PARSED=0
SIM_FILES="$WORK/sim-files.txt"

parse_simulation() {
    if [ ! -d "$SIM_ROOT" ]; then
        unable A2-001 "$(rel "$SIM_ROOT")" "simulation root does not exist"
        unable A2-002 "$(rel "$SIM_ROOT")" "simulation root does not exist"
        return 1
    fi
    find "$SIM_ROOT" -type f -name '*.cs' | LC_ALL=C sort > "$SIM_FILES"
    if [ ! -s "$SIM_FILES" ]; then
        unable A2-001 "$(rel "$SIM_ROOT")" "no .cs files under the simulation root"
        unable A2-002 "$(rel "$SIM_ROOT")" "no .cs files under the simulation root"
        return 1
    fi
    mkdir -p "$WORK/stripped"
    : > "$WORK/stripped/index.tsv"
    _i=0
    while IFS= read -r f; do
        _i=$((_i + 1))
        awk -f "$LIB_DIR/strip-cs.awk" "$f" > "$WORK/stripped/$_i.cs"
        printf '%s\t%s\n' "$_i" "$(rel "$f")" >> "$WORK/stripped/index.tsv"
        if ! awk -v file="$(rel "$f")" -f "$LIB_DIR/scan-cs.awk" "$WORK/stripped/$_i.cs" >> "$RECORDS"; then
            unable A2-002 "$(rel "$f")" "the declaration scanner could not follow this file"
        fi
    done < "$SIM_FILES"
    SIM_PARSED=1
    return 0
}

enum_members()   { awk -F'\t' -v o="$1" '$1 == "ENUMV" && $4 == o { print $5 }' "$RECORDS"; }
enum_exists()    { awk -F'\t' -v o="$1" '$1 == "ENUM"  && $4 == o { f = 1 } END { exit f ? 0 : 1 }' "$RECORDS"; }
const_value()    { awk -F'\t' -v o="$1" -v n="$2" '$1 == "CONST" && $4 == o && $6 == n { print $7; exit }' "$RECORDS"; }
is_enum_member() { enum_members "$1" | awk -v v="$2" '$0 == v { f = 1 } END { exit f ? 0 : 1 }'; }

# enum_names_of_value ENUM VALUE — every member of ENUM with that numeric value, space
# separated. More than one is an A2-004 defect; the caller reports it rather than
# picking one, because "which name did the asset mean" has no answer when two share it.
enum_names_of_value() {
    awk -F'\t' -v o="$1" -v v="$2" \
        '$1 == "ENUMV" && $4 == o && $6 == v { printf "%s%s", (n++ ? " " : ""), $5 } END { print "" }' "$RECORDS"
}

# ---------------------------------------------------------- A2-001  forbidden APIs

check_forbidden_apis() {
    _pat="$A2/forbidden-apis.tsv"
    require_tsv A2-001 "$_pat" "$(printf 'id\tpattern\twhat\tinstead')" 4 || return 0
    if [ "$SIM_PARSED" != "1" ]; then return 0; fi

    # The assembly definition is part of the dependency contract. §C1 keeps this
    # assembly engine-free; an asmdef that quietly re-adds an engine reference defeats
    # every pattern below by making the forbidden types available again.
    if [ ! -f "$SIM_ASMDEF" ]; then
        unable A2-001 "$(rel "$SIM_ASMDEF")" "the simulation assembly definition is missing"
    else
        if ! "$RG" -q '"noEngineReferences"[ \t]*:[ \t]*true' "$SIM_ASMDEF"; then
            emit A2-001 "$(rel "$SIM_ASMDEF")" 0 \
                "asmdef does not set noEngineReferences: true — the simulation assembly must not see UnityEngine (§C1)"
        fi
        _refs="$("$RG" -o -N -r '$1' '"references"[ \t]*:[ \t]*\[([^]]*)\]' "$SIM_ASMDEF" 2>/dev/null | tr -d ' \t\n' || true)"
        if [ -n "$_refs" ]; then
            emit A2-001 "$(rel "$SIM_ASMDEF")" 0 \
                "asmdef references other assemblies ($_refs) — simulation receives capabilities through SimContext, not references (§C4)"
        fi
    fi

    while IFS=$'\t' read -r id pat what instead; do
        if [ -z "$id" ]; then continue; fi
        if ! rg_compiles "$pat"; then
            unable A2-001 "$(rel "$_pat")" "the pattern for $id does not compile: $pat"
            continue
        fi
        while IFS=$'\t' read -r idx relpath; do
            "$RG" -n -e "$pat" "$WORK/stripped/$idx.cs" 2>/dev/null | while IFS= read -r hit; do
                emit A2-001 "$relpath" "${hit%%:*}" "$id: $what — use $instead"
            done
        done < "$WORK/stripped/index.tsv"
    done < <(tsv_data "$_pat")
}

# ----------------------------------------------------- A2-002  field classification

# awk_regex_ok PATTERN — false when awk rejects the ERE, so a pattern that can never
# match is reported instead of quietly classifying nothing as mutable.
awk_regex_ok() {
    awk -v p="$1" 'BEGIN { if ("" ~ p) x = 1 }' </dev/null >/dev/null 2>&1
}

check_sim_fields() {
    _adv="$A2/simfield-advice.tsv"
    _mc="$A2/mutable-containers.tsv"
    require_tsv A2-002 "$_adv" "$(printf 'file\towner\tfield\tsuggested_class\tnote')" 5 || return 0
    require_tsv A2-002 "$_mc"  "$(printf 'id\tpattern\twhat')" 3 || return 0
    if [ "$SIM_PARSED" != "1" ]; then return 0; fi

    if ! enum_exists SimFieldClass; then
        unable A2-002 "$(rel "$SIM_ROOT")" "SimFieldClass is not declared; classifications cannot be validated"
        return 0
    fi

    tsv_data "$_mc" > "$WORK/containers.tsv"
    if [ ! -s "$WORK/containers.tsv" ]; then
        unable A2-002 "$(rel "$_mc")" \
            "no mutable-container patterns; every readonly field would silently count as immutable"
        return 0
    fi
    _bad=0
    while IFS=$'\t' read -r cid cpat cwhat; do
        if [ -z "$cid" ]; then continue; fi
        if [ -z "$cpat" ]; then
            unable A2-002 "$(rel "$_mc")" "the pattern for $cid is empty — a row that matches every type is not an allowlist"
            _bad=1
        elif ! awk_regex_ok "$cpat"; then
            unable A2-002 "$(rel "$_mc")" "the pattern for $cid does not compile: $cpat"
            _bad=1
        fi
    done < "$WORK/containers.tsv"
    if [ "$_bad" = "1" ]; then return 0; fi

    # What counts as classifiable mutable state.
    #
    #   not const, not readonly           the plain case
    #   readonly, mutable container type  `readonly` pins the BINDING. A readonly
    #                                     List/Dictionary/HashSet/array is a field that
    #                                     cannot be repointed and whose contents change
    #                                     every tick, which is exactly the state §C6
    #                                     exists to classify. The type patterns live in
    #                                     mutable-containers.tsv so the judgement is
    #                                     reviewable data, not a buried regex.
    #
    # Columns: file owner name line simfield form reason type
    awk -F'\t' -v pf="$WORK/containers.tsv" '
        BEGIN {
            np = 0
            while ((getline l < pf) > 0) {
                if (split(l, f, "\t") < 3) continue
                np++; pre[np] = f[2]; pwhat[np] = f[3]
            }
        }
        $1 == "FIELD" {
            if ($5 ~ /(^|,)const(,|$)/) next
            reason = "-"
            if ($5 ~ /(^|,)readonly(,|$)/) {
                reason = ""
                for (i = 1; i <= np; i++) if ($6 ~ pre[i]) { reason = pwhat[i]; break }
                if (reason == "") next
            }
            printf "%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n", $2, $4, $7, $3, $8, $9, reason, $6
        }' "$RECORDS" > "$WORK/mutable.tsv"
    tsv_data "$_adv" > "$WORK/advice.tsv"

    # A [SimField(...)] argument that is not a SimFieldClass value is a typo, not a
    # classification, and would otherwise read as one.
    awk -F'\t' '$1 == "FIELD" && $8 != "-" { printf "%s\t%s\t%s\t%s\t%s\n", $2, $3, $4, $7, $8 }' "$RECORDS" \
        | while IFS=$'\t' read -r f ln owner name arg; do
            _m="${arg#SimFieldClass.}"
            if ! is_enum_member SimFieldClass "$_m"; then
                emit A2-002 "$f" "$ln" "$owner.$name is classified [SimField($arg)], but $_m is not a SimFieldClass value"
            fi
        done

    # No exemptions. simfield-advice.tsv supplies the suggested class and nothing else:
    # a row in it never suppresses a finding. §C6 says "an unclassified mutable field in
    # a simulation component fails the build", and a ratchet that lets eight of them
    # through is a rule that fails the build for everyone except the code that already
    # broke it.
    while IFS=$'\t' read -r f owner name ln simf form reason type; do
        if [ -z "$f" ] || [ "$simf" != "-" ]; then continue; fi
        _extra=""
        if [ "$form" = "MULTI" ]; then
            _extra=" (multi-declarator field; the scanner does not split it, so it counts as unclassified)"
        fi
        _sug="$(awk -F'\t' -v a="$f" -v b="$owner" -v c="$name" \
                    '$1 == a && $2 == b && $3 == c { print $4; exit }' "$WORK/advice.tsv")"
        if [ -n "$_sug" ]; then
            _extra="$_extra — suggested: [SimField(SimFieldClass.$_sug)]"
        fi
        if [ "$reason" = "-" ]; then
            emit A2-002 "$f" "$ln" \
                "$owner.$name is a mutable simulation field with no [SimField(...)] classification (§C6)$_extra"
        else
            emit A2-002 "$f" "$ln" \
                "$owner.$name is readonly, but $type is a mutable $reason — readonly pins the reference, not the contents, so this is simulation state with no [SimField(...)] classification (§C6)$_extra"
        fi
    done < "$WORK/mutable.tsv"

    # An advice row that no longer matches an unclassified field is stale: it points a
    # reader at a fix that has already happened, or at a field that has been renamed.
    while IFS=$'\t' read -r f owner name cls note; do
        if [ -z "$f" ]; then continue; fi
        if ! is_enum_member SimFieldClass "$cls"; then
            emit A2-002 "$(rel "$_adv")" 0 \
                "advice row $f $owner.$name suggests class '$cls', which is not a SimFieldClass value"
        fi
        if ! awk -F'\t' -v a="$f" -v b="$owner" -v c="$name" \
                 '$1 == a && $2 == b && $3 == c && $5 == "-" { h = 1 } END { exit h ? 0 : 1 }' "$WORK/mutable.tsv"; then
            emit A2-002 "$(rel "$_adv")" 0 \
                "advice row $f $owner.$name no longer matches an unclassified mutable field — delete the row"
        fi
    done < "$WORK/advice.tsv"
}

# ------------------------------------------------------------- shared: GUID index

build_guid_index() {
    if [ ! -d "$ROOT/Assets" ]; then return 0; fi
    find "$ROOT/Assets" -type f -name '*.prefab.meta' -print0 > "$WORK/metas.0" 2>/dev/null || true
    if [ ! -s "$WORK/metas.0" ]; then return 0; fi
    xargs -0 "$RG" -o -N -H -r '$1' 'guid: ([0-9a-f]{32})' < "$WORK/metas.0" 2>/dev/null \
        | while IFS= read -r line; do
            _p="${line%%:*}"
            _g="${line##*:}"
            printf '%s\t%s\n' "$_g" "$(rel "${_p%.meta}")"
        done | LC_ALL=C sort -u > "$WORK/guid-index.tsv"
}

guid_to_path() { awk -F'\t' -v g="$1" '$1 == g { print $2; exit }' "$WORK/guid-index.tsv"; }

path_to_guid() {
    if [ ! -f "$ROOT/$1.meta" ]; then return 1; fi
    "$RG" -o -N -r '$1' 'guid: ([0-9a-f]{32})' "$ROOT/$1.meta" 2>/dev/null | head -1
}

# -------------------------------------------------------- A2-003  network prefabs

check_network_prefabs() {
    _tsv="$A2/network-prefabs.tsv"
    require_tsv A2-003 "$_tsv" \
        "$(printf 'prefab_path\tstable_id\tauthority\tsimulation\treplication\tpersistence\tvisibility\tlifecycle\trelevance\tnote')" 10 \
        || return 0

    for e in EntityAuthorityPolicy EntitySimulationPolicy EntityReplicationPolicy \
             EntityPersistencePolicy EntityVisibilityPolicy EntityLifecyclePolicy \
             EntityRelevancePolicy; do
        if ! enum_exists "$e"; then
            unable A2-003 "$(rel "$SIM_ROOT")" "$e is not declared; entity policies cannot be validated"
            return 0
        fi
    done

    if [ ! -f "$NET_PREFAB_LIST" ]; then
        unable A2-003 "$(rel "$NET_PREFAB_LIST")" \
            "the Netcode prefab list is missing, so the set of network-relevant prefabs is unknown"
        return 0
    fi

    tsv_data "$_tsv" > "$WORK/netprefabs.tsv"

    # A listing is a claim about an ASSET, and this rule used to check the claim against
    # two other text files only. The component Netcode itself looks for is NetworkObject:
    # NetworkPrefabs.Initialize() drops any entry whose prefab has none, logging "invalid
    # network prefab" once at startup, and the prefab then never spawns for anybody. A
    # forge that registers a prefab it forgot to give an identity therefore produces a
    # green tree, a green gate and a vehicle that does not exist in multiplayer.
    _netobj_ok=1
    case "$NETWORK_OBJECT_SCRIPT_GUID" in
        ????????????????????????????????)
            case "$NETWORK_OBJECT_SCRIPT_GUID" in
                *[!0-9a-f]*) _netobj_ok=0 ;;
            esac ;;
        *) _netobj_ok=0 ;;
    esac
    if [ "$_netobj_ok" = "0" ]; then
        unable A2-003 "$(rel "$CFG")" \
            "network_object_script_guid '$NETWORK_OBJECT_SCRIPT_GUID' is not 32 lowercase hex digits, so no listed prefab's NetworkObject can be found"
    fi

    "$RG" -o -N -r '$1' '^[ \t]*(?:Prefab|OverridingTargetPrefab): \{fileID: [0-9]+, guid: ([0-9a-f]{32})' \
        "$NET_PREFAB_LIST" 2>/dev/null | LC_ALL=C sort -u > "$WORK/netprefab-guids.txt" || true

    while IFS= read -r g; do
        if [ -z "$g" ]; then continue; fi
        _p="$(guid_to_path "$g")"
        if [ -z "$_p" ]; then
            emit A2-003 "$(rel "$NET_PREFAB_LIST")" 0 \
                "prefab GUID $g resolves to no asset — Netcode will spawn something this repository cannot identify"
            continue
        fi
        if ! awk -F'\t' -v p="$_p" '$1 == p { h = 1 } END { exit h ? 0 : 1 }' "$WORK/netprefabs.tsv"; then
            emit A2-003 "$_p" 0 \
                "is in $(rel "$NET_PREFAB_LIST") but declares no stable ID and no entity policy (§C11) — add a row to $(rel "$_tsv")"
        fi
        if [ "$_netobj_ok" = "1" ] && [ -f "$ROOT/$_p" ]; then
            _norc=0
            "$RG" -q -F "$NETWORK_OBJECT_SCRIPT_GUID" "$ROOT/$_p" >/dev/null 2>&1 || _norc=$?
            if [ "$_norc" -eq 1 ]; then
                emit A2-003 "$_p" 0 \
                    "is in $(rel "$NET_PREFAB_LIST") but serializes no NetworkObject (script GUID $NETWORK_OBJECT_SCRIPT_GUID) — Netcode discards the entry as an invalid network prefab at startup, so this prefab cannot spawn in any session. The forge that registers it must give it its identity too (Assets/Scripts/Editor/Build/NetworkIdentityForge.cs)"
            elif [ "$_norc" -gt 1 ]; then
                unable A2-003 "$_p" \
                    "the NetworkObject sweep could not read this prefab (rg exit $_norc)"
            fi
        fi
    done < "$WORK/netprefab-guids.txt"

    _check_policy() {  # path field value enum
        if [ -z "$3" ]; then
            emit A2-003 "$1" 0 "entity policy is incomplete: $2 is empty (§C11 validates the combination, so no field is optional)"
            return 1
        elif ! is_enum_member "$4" "$3"; then
            emit A2-003 "$1" 0 "$2 '$3' is not a value of $4"
            return 1
        fi
        return 0
    }

    # ---- the asset side. Everything above this line compares the table with itself.
    #
    # The §C11 policy that matters is the one serialized into the prefab: that is what
    # NetworkEntityPolicyAuthoring.BuildPolicy() hands the simulation at runtime. A row
    # in this file is a claim about that asset, and an unchecked claim is a comment.
    _POLICY_GUID=""
    _POLICY_KEYS="$ENTITY_POLICY_ID_FIELD authority simulation replication persistence visibility lifecycle relevance"
    if [ ! -f "$ROOT/$ENTITY_POLICY_SCRIPT" ]; then
        unable A2-003 "$ENTITY_POLICY_SCRIPT" \
            "the entity-policy authoring script is missing, so no prefab's serialized policy can be read"
    else
        _POLICY_GUID="$(path_to_guid "$ENTITY_POLICY_SCRIPT" || true)"
        if [ -z "$_POLICY_GUID" ]; then
            unable A2-003 "$ENTITY_POLICY_SCRIPT" \
                "no .meta GUID for the entity-policy authoring script, so its serialized components cannot be found"
        fi
    fi

    # A policy serialized into a prefab that no inventory tracks is the same defect in
    # the other direction: a §C11 classification nobody reviews.
    if [ -n "$_POLICY_GUID" ] && [ -d "$ROOT/Assets" ]; then
        _rgrc=0
        "$RG" -l -F "$_POLICY_GUID" -g '*.prefab' "$ROOT/Assets" > "$WORK/policy-hits.txt" 2>/dev/null || _rgrc=$?
        # rg exits 1 for "no matches", which is a legitimate answer. Anything else means
        # the sweep did not happen, and a sweep that did not happen found nothing for
        # reasons that have nothing to do with the tree.
        if [ "$_rgrc" -gt 1 ]; then
            unable A2-003 "$(rel "$ROOT/Assets")" \
                "the reverse sweep for serialized entity policies failed (rg exit $_rgrc)"
        fi
        while IFS= read -r hit; do
                if [ -z "$hit" ]; then continue; fi
                _hp="$(rel "$hit")"
            if ! awk -F'\t' -v p="$_hp" '$1 == p { h = 1 } END { exit h ? 0 : 1 }' "$WORK/netprefabs.tsv"; then
                emit A2-003 "$_hp" 0 \
                    "carries a serialized entity policy but has no row in $(rel "$_tsv") — a §C11 classification that no inventory tracks, and that A2-004 cannot check for a duplicated stable ID"
            fi
        done < "$WORK/policy-hits.txt"
    fi

    # _check_serialized  path field declared enum
    #   Compares one declared cell against the integer the prefab actually serializes.
    #   Reads $WORK/policy-fields.tsv, which the caller fills per prefab.
    _check_serialized() {
        _sv="$(awk -F'\t' -v k="$2" '$1 == k { print $2; exit }' "$WORK/policy-fields.tsv")"
        if [ -z "$_sv" ]; then
            emit A2-003 "$1" 0 \
                "the serialized policy component does not set '$2' — $(rel "$ENTITY_POLICY_SCRIPT") declares it, so a prefab written without it is stale or hand-edited"
            return
        fi
        case "$_sv" in
            ''|*[!0-9]*)
                emit A2-003 "$1" 0 "serialized $2 is '$_sv', which is not an integer — a $4 is serialized as its numeric value"
                return ;;
        esac
        _names="$(enum_names_of_value "$4" "$_sv")"
        case "$_names" in
            "")
                emit A2-003 "$1" 0 \
                    "serialized $2 is $_sv, which is not a value of $4 — EntityPolicy's constructor throws on it, so this prefab cannot spawn" ;;
            *\ *)
                emit A2-003 "$1" 0 \
                    "serialized $2 is $_sv, which $4 gives to more than one member ($_names) — the asset's intent is unrecoverable" ;;
            "$3") : ;;
            *)
                emit A2-003 "$1" 0 \
                    "serialized $2 is $_sv ($_names) but $(rel "$_tsv") declares $3 — the asset is the authority §C11 validates, so either the prefab or the row is wrong" ;;
        esac
    }

    while IFS=$'\t' read -r path sid auth sim rep per vis life relv note; do
        if [ -z "$path" ]; then continue; fi
        _exists=1
        if [ ! -f "$ROOT/$path" ]; then
            emit A2-003 "$(rel "$_tsv")" 0 "row declares $path, which does not exist"
            _exists=0
        fi
        _sid_ok=1
        case "$sid" in
            ''|*[!0-9]*) emit A2-003 "$path" 0 "stable_id '$sid' is not a positive integer — §C8: identity is never a path or a name"; _sid_ok=0 ;;
            0)           emit A2-003 "$path" 0 "stable_id 0 is reserved (StableContentId throws on it)"; _sid_ok=0 ;;
        esac
        _cells_ok=1
        _check_policy "$path" authority   "$auth" EntityAuthorityPolicy   || _cells_ok=0
        _check_policy "$path" simulation  "$sim"  EntitySimulationPolicy  || _cells_ok=0
        _check_policy "$path" replication "$rep"  EntityReplicationPolicy || _cells_ok=0
        _check_policy "$path" persistence "$per"  EntityPersistencePolicy || _cells_ok=0
        _check_policy "$path" visibility  "$vis"  EntityVisibilityPolicy  || _cells_ok=0
        _check_policy "$path" lifecycle   "$life" EntityLifecyclePolicy   || _cells_ok=0
        _check_policy "$path" relevance   "$relv" EntityRelevancePolicy   || _cells_ok=0

        if [ -z "$_POLICY_GUID" ] || [ "$_exists" != "1" ]; then continue; fi

        awk -v guid="$_POLICY_GUID" -v keys="$_POLICY_KEYS" \
            -f "$LIB_DIR/scan-prefab.awk" "$ROOT/$path" > "$WORK/policy-raw.tsv" 2>/dev/null || {
                unable A2-003 "$path" "the prefab scanner could not read this asset"
                continue
            }

        awk -F'\t' '$1 == "OVER" { printf "%s\t%s\n", $2, $3 }' "$WORK/policy-raw.tsv" \
            | while IFS=$'\t' read -r oln okey; do
                if [ -z "$okey" ]; then continue; fi
                emit A2-003 "$path" "$oln" \
                    "a PrefabInstance modification overrides '$okey', so the policy this asset ships is not the one written in its own document — this gate resolves no overrides and will not guess (§C11)"
            done

        _ndoc="$(awk -F'\t' '$1 == "DOC" { n++ } END { print n + 0 }' "$WORK/policy-raw.tsv")"
        if [ "$_ndoc" -eq 0 ]; then
            emit A2-003 "$path" 0 \
                "has a row in $(rel "$_tsv") but serializes no $(basename "$ENTITY_POLICY_SCRIPT" .cs) component — §C11: 'an unclassified gameplay prefab fails CI', and a row in a text file is not a classification the runtime can read"
            continue
        fi
        if [ "$_ndoc" -gt 1 ]; then
            emit A2-003 "$path" 0 \
                "serializes $_ndoc $(basename "$ENTITY_POLICY_SCRIPT" .cs) components — one prefab, one stable identity; which policy the spawn uses is ambiguous"
            continue
        fi

        awk -F'\t' '$1 == "FLD" { printf "%s\t%s\n", $3, $4 }' "$WORK/policy-raw.tsv" > "$WORK/policy-fields.tsv"

        _ssid="$(awk -F'\t' -v k="$ENTITY_POLICY_ID_FIELD" '$1 == k { print $2; exit }' "$WORK/policy-fields.tsv")"
        if [ -z "$_ssid" ]; then
            emit A2-003 "$path" 0 \
                "the serialized policy component does not set '$ENTITY_POLICY_ID_FIELD' — BuildPolicy() throws on a zero stable ID, so this prefab cannot spawn"
        elif [ "$_sid_ok" = "1" ] && [ "$_ssid" != "$sid" ]; then
            emit A2-003 "$path" 0 \
                "serializes $ENTITY_POLICY_ID_FIELD $_ssid but $(rel "$_tsv") declares stable_id $sid — §C8 identity must be one number, and A2-004 checked the wrong one"
        fi

        # A cell that is not a valid enum member has nothing to compare against; that
        # finding is already filed, and a second one saying so adds noise, not proof.
        if [ "$_cells_ok" = "1" ]; then
            _check_serialized "$path" authority   "$auth" EntityAuthorityPolicy
            _check_serialized "$path" simulation  "$sim"  EntitySimulationPolicy
            _check_serialized "$path" replication "$rep"  EntityReplicationPolicy
            _check_serialized "$path" persistence "$per"  EntityPersistencePolicy
            _check_serialized "$path" visibility  "$vis"  EntityVisibilityPolicy
            _check_serialized "$path" lifecycle   "$life" EntityLifecyclePolicy
            _check_serialized "$path" relevance   "$relv" EntityRelevancePolicy
        fi
    done < "$WORK/netprefabs.tsv"
}

# ------------------------------------------------------- A2-005  content manifest

check_content_manifest() {
    _src="$A2/content-sources.tsv"
    _man="$A2/content-manifest.tsv"
    require_tsv A2-005 "$_src" "$(printf 'class\tkind\tsource_kind\tlocator\tnote')" 5 || return 0
    require_tsv A2-005 "$_man" "$(printf 'stable_id\tkind\tschema_version\tsource_path')" 4 || return 0

    if ! enum_exists SimulationContentKind; then
        unable A2-005 "$(rel "$SIM_ROOT")" "SimulationContentKind is not declared; manifest kinds cannot be validated"
        return 0
    fi

    tsv_data "$_src" > "$WORK/sources.tsv"
    tsv_data "$_man" > "$WORK/manifest.tsv"

    # Every ScriptableObject subclass, to a fixpoint. That is how the four
    # WeaponDefinition subclasses are found without naming a base class here — and how
    # a definition type added two levels down still has to be classified.
    : > "$WORK/so-classes.txt"
    if [ -d "$CONTENT_SCRIPT_ROOT" ]; then
        printf 'ScriptableObject\n' > "$WORK/so-frontier.txt"
        _round=0
        while [ -s "$WORK/so-frontier.txt" ] && [ "$_round" -lt 8 ]; do
            _round=$((_round + 1))
            : > "$WORK/so-next.txt"
            while IFS= read -r base; do
                if [ -z "$base" ]; then continue; fi
                "$RG" -o -N --no-filename -r '$1' \
                    'class[ \t]+([A-Za-z_][A-Za-z0-9_]*)[ \t]*:[ \t]*'"$base"'([ \t,{]|$)' \
                    -g '*.cs' "$CONTENT_SCRIPT_ROOT" 2>/dev/null >> "$WORK/so-next.txt" || true
            done < "$WORK/so-frontier.txt"
            LC_ALL=C sort -u "$WORK/so-next.txt" -o "$WORK/so-next.txt"
            comm -23 "$WORK/so-next.txt" "$WORK/so-classes.txt" > "$WORK/so-frontier.txt"
            cat "$WORK/so-frontier.txt" >> "$WORK/so-classes.txt"
            LC_ALL=C sort -u "$WORK/so-classes.txt" -o "$WORK/so-classes.txt"
        done
    fi

    while IFS= read -r cls; do
        if [ -z "$cls" ]; then continue; fi
        if ! awk -F'\t' -v c="$cls" '$1 == c { h = 1 } END { exit h ? 0 : 1 }' "$WORK/sources.tsv"; then
            emit A2-005 "$(rel "$_src")" 0 \
                "$cls derives from ScriptableObject but is not classified — every definition type is content, or is argued in writing not to be (§C8)"
        fi
    done < "$WORK/so-classes.txt"

    : > "$WORK/expected-assets.tsv"
    : > "$WORK/content-guids.tsv"
    while IFS=$'\t' read -r cls kind skind locator note; do
        if [ -z "$cls" ]; then continue; fi
        case "$kind" in
            Presentation|Unclassified)
                if [ -z "$note" ]; then
                    emit A2-005 "$(rel "$_src")" 0 "$cls is classified $kind with no reason given"
                fi ;;
            *)
                if ! is_enum_member SimulationContentKind "$kind"; then
                    emit A2-005 "$(rel "$_src")" 0 \
                        "$cls declares kind '$kind', which is neither a SimulationContentKind value nor Presentation/Unclassified"
                fi ;;
        esac

        case "$skind" in
            script)
                case "$cls" in
                    _*) emit A2-005 "$(rel "$_src")" 0 "$cls: a script source names a real class, not an underscore label" ;;
                esac
                if [ ! -f "$ROOT/$locator" ]; then
                    emit A2-005 "$(rel "$_src")" 0 "$cls: script $locator does not exist"
                    continue
                fi
                if [ "$kind" = "Presentation" ]; then continue; fi
                _g="$(path_to_guid "$locator" || true)"
                if [ -z "$_g" ]; then
                    unable A2-005 "$locator" "no .meta GUID for $cls, so its asset instances cannot be found"
                    continue
                fi
                printf '%s\t%s\n' "$_g" "$kind" >> "$WORK/content-guids.tsv"
                ;;
            file)
                case "$cls" in
                    _*) ;;
                    *)  emit A2-005 "$(rel "$_src")" 0 "$cls: a file source uses an underscore label, not a class name" ;;
                esac
                if [ ! -f "$ROOT/$locator" ]; then
                    emit A2-005 "$(rel "$_src")" 0 "$cls: $locator does not exist"
                    continue
                fi
                if [ "$kind" = "Presentation" ]; then continue; fi
                printf '%s\t%s\n' "$locator" "$kind" >> "$WORK/expected-assets.tsv"
                ;;
            *) emit A2-005 "$(rel "$_src")" 0 "$cls: source_kind '$skind' is neither script nor file" ;;
        esac
    done < "$WORK/sources.tsv"

    # One pass over every .asset, mapping each to the definition script it instantiates.
    if [ -s "$WORK/content-guids.tsv" ] && [ -d "$CONTENT_ASSET_ROOT" ]; then
        find "$CONTENT_ASSET_ROOT" -type f -name '*.asset' -print0 > "$WORK/assets.0" 2>/dev/null || true
        if [ -s "$WORK/assets.0" ]; then
            xargs -0 "$RG" -o -N -H -r '$1' 'm_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})' \
                < "$WORK/assets.0" 2>/dev/null \
                | while IFS= read -r line; do
                    _p="${line%%:*}"; _g="${line##*:}"
                    _k="$(awk -F'\t' -v g="$_g" '$1 == g { print $2; exit }' "$WORK/content-guids.tsv")"
                    if [ -n "$_k" ]; then printf '%s\t%s\n' "$(rel "$_p")" "$_k"; fi
                done >> "$WORK/expected-assets.tsv"
        fi
    fi
    LC_ALL=C sort -u "$WORK/expected-assets.tsv" -o "$WORK/expected-assets.tsv"

    while IFS=$'\t' read -r path kind; do
        if [ -z "$path" ]; then continue; fi
        if ! awk -F'\t' -v p="$path" '$4 == p { h = 1 } END { exit h ? 0 : 1 }' "$WORK/manifest.tsv"; then
            emit A2-005 "$path" 0 \
                "simulation-sensitive content ($kind) is missing from $(rel "$_man") — §C8 freezes every network-sensitive definition at match start"
        else
            _mk="$(awk -F'\t' -v p="$path" '$4 == p { print $2; exit }' "$WORK/manifest.tsv")"
            if [ "$_mk" != "$kind" ]; then
                emit A2-005 "$path" 0 "manifest kind '$_mk' disagrees with the content-sources kind '$kind'"
            fi
        fi
    done < "$WORK/expected-assets.tsv"

    _unclassified=0
    while IFS=$'\t' read -r sid kind sver path; do
        if [ -z "$sid" ]; then continue; fi
        case "$sid" in
            ''|*[!0-9]*) emit A2-005 "$(rel "$_man")" 0 "stable_id '$sid' is not a positive integer" ;;
            0)           emit A2-005 "$(rel "$_man")" 0 "stable_id 0 is reserved" ;;
        esac
        case "$sver" in
            ''|*[!0-9]*) emit A2-005 "$(rel "$_man")" 0 "$path: schema_version '$sver' is not an integer" ;;
            0)           emit A2-005 "$(rel "$_man")" 0 "$path: schema_version 0 is reserved (SimulationContentEntry throws on it)" ;;
        esac
        if [ ! -f "$ROOT/$path" ]; then
            emit A2-005 "$(rel "$_man")" 0 "$path does not exist — the inventory is stale"
        fi
        if [ "$kind" = "Unclassified" ]; then
            _unclassified=$((_unclassified + 1))
        elif ! is_enum_member SimulationContentKind "$kind"; then
            emit A2-005 "$(rel "$_man")" 0 "$path: kind '$kind' is not a SimulationContentKind value"
        fi
        if ! awk -F'\t' -v p="$path" '$1 == p { h = 1 } END { exit h ? 0 : 1 }' "$WORK/expected-assets.tsv"; then
            emit A2-005 "$(rel "$_man")" 0 "$path is inventoried but no content source claims it — a stale or hand-added entry"
        fi
    done < "$WORK/manifest.tsv"

    if [ "$_unclassified" -gt "$UNCLASSIFIED_MAX" ]; then
        emit A2-005 "$(rel "$_man")" 0 \
            "$_unclassified entries have kind Unclassified, above the ceiling of $UNCLASSIFIED_MAX — give SimulationContentKind a value for them (a §C8 content version change)"
    fi
}

# ------------------------------------------------------ shared: network messages

NET_PARSED=0

parse_network_code() {
    if [ ! -d "$NET_CODE_ROOT" ]; then
        unable A2-007 "$(rel "$NET_CODE_ROOT")" "the network code root does not exist"
        return 1
    fi
    find "$NET_CODE_ROOT" -type f -name '*.cs' | LC_ALL=C sort > "$WORK/net-files.txt"
    while IFS= read -r f; do
        if [ -z "$f" ]; then continue; fi
        awk -f "$LIB_DIR/strip-cs.awk" "$f" \
            | awk -v file="$(rel "$f")" -v owner="$(basename "$f" .cs)" -f "$LIB_DIR/scan-net.awk" \
            >> "$NET_RECORDS"
    done < "$WORK/net-files.txt"
    NET_PARSED=1
    return 0
}

# wire_size TYPELIST MODE. MODE=rpc bills every bit-packed value a whole byte, which
# is what Netcode does per parameter; MODE=struct packs them together, which is what
# PlayerMovementStateCodec.PackFlags does. Prints ERR:<type> for an unknown type —
# never zero, because silently sizing an unrecognised type at nothing would pass
# exactly the change this exists to catch.
wire_size() {
    printf '%s' "$1" | tr ';' '\n' | awk -v mode="$2" -v sizes="$WORK/sizes.tsv" '
        BEGIN {
            while ((getline line < sizes) > 0) { split(line, f, "\t"); b[f[1]] = f[2]; p[f[1]] = f[3] }
        }
        { t = $0
          gsub(/^[ \t]+/, "", t); gsub(/[ \t]+$/, "", t)
          if (t == "" || t == "-") next
          # =N is a per-field width the caller resolved from config.tsv state_array rows
          # (fixed-capacity arrays, whose width is a property of the FIELD, not the type).
          if (t ~ /^=[0-9]+$/) { bytes += substr(t, 2) + 0; next }
          if (!(t in b)) { print "ERR:" t; err = 1; exit }
          if (p[t] == "1") { if (mode == "rpc") bytes += 1; else bits += 1 } else bytes += b[t] }
        END { if (err) exit
              if (bits > 0) bytes += int((bits + 7) / 8)
              print bytes + 0 }'
}

load_sizes() {
    _s="$A2/codec-sizes.tsv"
    require_tsv A2-007 "$_s" "$(printf 'type\tbytes\tbitpacked\tnote')" 4 || return 1
    tsv_data "$_s" | awk -F'\t' '{ printf "%s\t%s\t%s\n", $1, $2, $3 }' > "$WORK/sizes.tsv"
    return 0
}

MSG_LOADED=0
MSG_TSV=""

# load_messages — the message table, the wire members the code actually declares, and
# the canonical schema of each. Split out of check_messages because A2-006 needs the
# same three things: the protocol surface is not complete without the messages on it.
#
# The canonical schema of a member is derived from the DECLARATION, never from the
# table: kind, member name, SendTo, delivery, and the declared parameter types in
# order. Its fingerprint is the first 16 hex digits of SHA-256 over that text. A
# hand-written fingerprint is a number somebody typed; this one cannot disagree with
# the signature, because it is a function of it.
load_messages() {
    MSG_TSV="$A2/protocol-messages.tsv"
    require_tsv A2-007 "$MSG_TSV" \
        "$(printf 'message_id\tmember\tmax_size_bytes\tdelivery\tschema_fingerprint\tnote')" 6 || return 1
    if [ "$NET_PARSED" != "1" ]; then return 1; fi

    tsv_data "$MSG_TSV" > "$WORK/messages.tsv"

    # member(1) kind(2) file(3) line(4) sendto(5) delivery(6) payload(7)
    awk -F'\t' '$1 == "RPC"    { printf "%s\trpc\t%s\t%s\t%s\t%s\t%s\n", $4, $2, $3, $5, $6, $7 }
                $1 == "NETVAR" { printf "%s\tnetvar\t%s\t%s\t-\tReliableSequenced\t%s\n", $4, $2, $3, $5 }' \
        "$NET_RECORDS" > "$WORK/wire-members.tsv"

    : > "$WORK/wire-fp.tsv"
    while IFS=$'\t' read -r member kind file ln sendto delivery payload; do
        if [ -z "$member" ]; then continue; fi
        _canon="$kind|$member|sendto=$sendto|delivery=$delivery|params=$payload"
        _fp="$(printf '%s' "$_canon" | sha256_stdin | cut -c1-16)"
        printf '%s\t%s\t%s\n' "$member" "$_canon" "$_fp" >> "$WORK/wire-fp.tsv"
    done < "$WORK/wire-members.tsv"

    # The message section of the protocol surface: the union of what the code declares
    # and what the table declares, so adding a message, removing one, changing its
    # signature, its delivery, its ID or its size budget all move the fingerprint.
    printf 'msgs %s\n' "$(cut -f1 "$WORK/wire-fp.tsv" | LC_ALL=C sort -u | wc -l | tr -d ' ')" \
        > "$WORK/msg-surface.txt"
    { cut -f1 "$WORK/wire-fp.tsv"; cut -f2 "$WORK/messages.tsv"; } \
        | grep -v '^$' | LC_ALL=C sort -u \
        | while IFS= read -r m; do
            _id="$(awk -F'\t' -v m="$m" '$2 == m { print $1; exit }' "$WORK/messages.tsv")"
            _mx="$(awk -F'\t' -v m="$m" '$2 == m { print $3; exit }' "$WORK/messages.tsv")"
            _cn="$(awk -F'\t' -v m="$m" '$1 == m { print $2; exit }' "$WORK/wire-fp.tsv")"
            _sf="$(awk -F'\t' -v m="$m" '$1 == m { print $3; exit }' "$WORK/wire-fp.tsv")"
            if [ -z "$_id" ]; then _id="-"; fi
            if [ -z "$_mx" ]; then _mx="-"; fi
            if [ -z "$_cn" ]; then _cn="$m|<not declared in code>"; fi
            if [ -z "$_sf" ]; then _sf="-"; fi
            printf 'msg id=%s max=%s %s schema=%s\n' "$_id" "$_mx" "$_cn" "$_sf"
        done >> "$WORK/msg-surface.txt"

    MSG_LOADED=1
    return 0
}

check_messages() {
    _tsv="$MSG_TSV"
    if ! enum_exists NetworkDeliveryPolicy; then
        unable A2-007 "$(rel "$SIM_ROOT")" "NetworkDeliveryPolicy is not declared; delivery policies cannot be validated"
        return 0
    fi
    if [ "$MSG_LOADED" != "1" ] || [ ! -s "$WORK/sizes.tsv" ]; then return 0; fi

    while IFS=$'\t' read -r member kind file ln sendto delivery params; do
        if [ -z "$member" ]; then continue; fi
        if ! awk -F'\t' -v m="$member" '$2 == m { h = 1 } END { exit h ? 0 : 1 }' "$WORK/messages.tsv"; then
            emit A2-007 "$file" "$ln" \
                "$member puts bytes on the wire but declares no maximum size and no delivery policy — add a row to $(rel "$_tsv")"
            continue
        fi
        _row="$(awk -F'\t' -v m="$member" '$2 == m { print; exit }' "$WORK/messages.tsv")"
        _dd="$(printf '%s' "$_row" | cut -f4)"
        _dm="$(printf '%s' "$_row" | cut -f3)"
        if [ "$_dd" != "$delivery" ]; then
            emit A2-007 "$file" "$ln" "$member declares delivery '$_dd' but the code says '$delivery'"
        fi
        _payload="$(wire_size "$params" rpc)"
        case "$_payload" in
            ERR:*)
                emit A2-007 "$file" "$ln" \
                    "$member has a parameter of type ${_payload#ERR:}, which has no declared size in $(rel "$A2/codec-sizes.tsv")" ;;
            *)
                case "$_dm" in
                    ''|*[!0-9]*|0) : ;;
                    *)
                        _need=$((_payload + RPC_FRAMING))
                        if [ "$_dm" -lt "$_need" ]; then
                            emit A2-007 "$file" "$ln" \
                                "$member declares max_size_bytes $_dm, but its parameters are $_payload bytes plus $RPC_FRAMING framing = $_need"
                        fi ;;
                esac ;;
        esac
    done < "$WORK/wire-members.tsv"

    while IFS=$'\t' read -r mid member maxb delivery fp note; do
        if [ -z "$mid" ]; then continue; fi
        case "$mid" in
            ''|*[!0-9]*) emit A2-007 "$(rel "$_tsv")" 0 "$member: message_id '$mid' is not a positive integer" ;;
            0)           emit A2-007 "$(rel "$_tsv")" 0 "$member: message_id 0 is reserved" ;;
        esac
        case "$maxb" in
            ''|*[!0-9]*) emit A2-007 "$(rel "$_tsv")" 0 "$member: max_size_bytes '$maxb' is not an integer — §C9 requires a declared maximum" ;;
            0)           emit A2-007 "$(rel "$_tsv")" 0 "$member: max_size_bytes is 0 — ProtocolMessageDescriptor rejects zero, and an unbounded message has no §C12 budget" ;;
            *)  if [ "$maxb" -gt "$MSG_CEILING" ]; then
                    emit A2-007 "$(rel "$_tsv")" 0 "$member: max_size_bytes $maxb is above the $MSG_CEILING-byte ceiling — it will fragment"
                fi ;;
        esac
        if [ -z "$delivery" ]; then
            emit A2-007 "$(rel "$_tsv")" 0 "$member: no delivery policy declared"
        elif ! is_enum_member NetworkDeliveryPolicy "$delivery"; then
            emit A2-007 "$(rel "$_tsv")" 0 "$member: delivery '$delivery' is not a NetworkDeliveryPolicy value"
        fi
        case "$fp" in
            ''|*[!0-9a-f]*)   emit A2-007 "$(rel "$_tsv")" 0 "$member: schema_fingerprint '$fp' is not lowercase hex" ;;
            0000000000000000) emit A2-007 "$(rel "$_tsv")" 0 "$member: schema_fingerprint is zero, which ProtocolMessageDescriptor rejects" ;;
            *)  if [ ${#fp} -ne 16 ]; then
                    emit A2-007 "$(rel "$_tsv")" 0 "$member: schema_fingerprint must be 16 hex digits, got ${#fp}"
                fi ;;
        esac
        if ! awk -F'\t' -v m="$member" '$1 == m { h = 1 } END { exit h ? 0 : 1 }' "$WORK/wire-members.tsv"; then
            emit A2-007 "$(rel "$_tsv")" 0 \
                "$member is declared but no [Rpc] method or NetworkVariable of that name exists — a stale declaration"
            continue
        fi

        # A fingerprint that stands for the field layout must be a function of the field
        # layout. Sixteen hex digits chosen by hand are sixteen hex digits that stay put
        # while the signature moves underneath them — which is the one failure this
        # column exists to make impossible.
        _dfp="$(awk -F'\t' -v m="$member" '$1 == m { print $3; exit }' "$WORK/wire-fp.tsv")"
        if [ "$fp" != "$_dfp" ]; then
            _dcn="$(awk -F'\t' -v m="$member" '$1 == m { print $2; exit }' "$WORK/wire-fp.tsv")"
            emit A2-007 "$(rel "$_tsv")" 0 \
                "$member: schema_fingerprint is $fp, but the declared wire signature [$_dcn] hashes to $_dfp — the fingerprint is derived from the signature, never chosen; write $_dfp"
        fi
    done < "$WORK/messages.tsv"
}

# ------------------------------------------------------------- A2-004  duplicates

dup_report() {  # stdin | file | label
    LC_ALL=C sort | uniq -d | while IFS= read -r d; do
        if [ -n "$d" ]; then emit A2-004 "$1" 0 "duplicate $2: $d"; fi
    done
}

check_duplicates() {
    if [ -s "$WORK/netprefabs.tsv" ] || [ -s "$WORK/manifest.tsv" ]; then
        cat <(cut -f2 "$WORK/netprefabs.tsv") <(cut -f1 "$WORK/manifest.tsv") \
            | grep -v '^$' \
            | dup_report "$(rel "$A2")" "stable content ID across network-prefabs.tsv and content-manifest.tsv"
    else
        unable A2-004 "$(rel "$A2")" "neither inventory parsed; stable IDs cannot be checked for duplicates"
    fi

    cut -f4 "$WORK/manifest.tsv"   | grep -v '^$' | dup_report "$(rel "$A2/content-manifest.tsv")" "source_path"
    cut -f1 "$WORK/netprefabs.tsv" | grep -v '^$' | dup_report "$(rel "$A2/network-prefabs.tsv")"  "prefab_path"

    if [ -s "$WORK/messages.tsv" ]; then
        cut -f1 "$WORK/messages.tsv" | grep -v '^$' | dup_report "$(rel "$A2/protocol-messages.tsv")" "message ID"
        cut -f2 "$WORK/messages.tsv" | grep -v '^$' | dup_report "$(rel "$A2/protocol-messages.tsv")" "message member"
        cut -f5 "$WORK/messages.tsv" | grep -v '^$' | dup_report "$(rel "$A2/protocol-messages.tsv")" "schema fingerprint"
    else
        unable A2-004 "$(rel "$A2/protocol-messages.tsv")" "the message table did not parse; message IDs cannot be checked for duplicates"
    fi

    # Protocol-visible enums are append-only and never renumbered (§C8, and the
    # comment on SimStage says so in as many words): two members sharing a value is
    # the same defect as a duplicated stable ID.
    if [ "$SIM_PARSED" = "1" ]; then
        awk -F'\t' '$1 == "ENUMV" { print $4 "\t" $6 }' "$RECORDS" | LC_ALL=C sort | uniq -d \
            | while IFS=$'\t' read -r owner val; do
                _names="$(awk -F'\t' -v o="$owner" -v v="$val" \
                    '$1 == "ENUMV" && $4 == o && $6 == v { printf "%s ", $5 }' "$RECORDS")"
                emit A2-004 "$(rel "$SIM_ROOT")" 0 \
                    "enum $owner gives value $val to more than one member ($_names) — protocol-visible numbering is append-only (§C8)"
            done
    fi
}

# -------------------------------------- shared: the §C8 SimulationConfig field layout
#
# §C8: "At match start, freeze an immutable SimulationConfig from every network-sensitive
# definition and setting ... Connection approval REJECTS a client whose protocol or
# simulation-content hash differs." That makes this struct's field layout protocol, in
# exactly the sense §C9 means when it says a schema change needs a version bump.
#
# The surface did not contain it. docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md §6.3 recorded
# the consequence: "adding a §C8-relevant field to it moves no fingerprint and needs no
# version bump. Several bundles here deliberately park tuning values there specifically
# to stay lane-free." A value parked on SimulationConfig is inside the §C8 hash whether
# or not the gate can see it, so the escape hatch was a hole rather than a design.
#
# CANONICAL FORM. Every INSTANCE field, in DECLARATION ORDER — the order is the layout,
# so this section is never sorted — as index:classification:type:name, joined with |:
#
#   simconfig|SimulationConfig|1:-:ushort:ProtocolVersion|2:-:ushort:TickRate|...
#
# Its first 16 SHA-256 digits are a SimulationConfigLayout golden row, for the same
# reason the message schemas are golden rows: nothing in a movement vector and nothing
# in a message signature moves when SimulationConfig gains a field, so without a row of
# its own "bump the version AND regenerate the goldens" would be an instruction to touch
# an unrelated file. `const` and `static` are excluded — neither is per-instance state,
# so neither is in the frozen config — and a `const` already reaches the surface through
# the constants section, so including it here would only double-count it.
#
# FAIL CLOSED, AND NOT BY ASSERTION. The failure this section has to survive is not a
# wrong answer, it is a field the scanner cannot see: a silently absent field is a
# surface that stays still while the protocol moves, which is the whole hole being
# closed. So the type body is read a SECOND time here, by a scanner whose policy is the
# inverse of scan-cs.awk's — scan-cs drops a declaration it cannot follow, this one
# REFUSES — and the two field lists must then agree name for name, in order. A
# disagreement means one of them saw a declaration the other did not, and neither is
# trusted. Each of these is `unable A2-006`, exit 2, and --print-surface refuses:
#
#   the type is not declared, or is declared more than once (partial: declaration order
#   is then not a property of any one file) · a preprocessor directive inside the body,
#   because #if regions ARE analysed here and a conditionally compiled field is not a
#   layout · a multi-declarator `int a, b;`, which the scanner does not split · a
#   parenthesised declarator, i.e. a tuple-typed field, which scan-cs drops without a
#   record · a pointer type · a declarator the scanner cannot name (`fixed byte Buf[8]`)
#   · a C# 11 raw string literal anywhere in the file, which strip-cs.awk mis-blanks · a
#   type still holding whitespace after normalisation, i.e. one this normaliser does not
#   model.

SIMCFG_LOADED=0
SIMCFG_CANON=""
SIMCFG_FP=""
SIMCFG_COUNT=0

load_simconfig() {
    if [ "$SIM_PARSED" != "1" ]; then return 1; fi
    _t="$PROTOCOL_CONFIG_TYPE"

    _ndecl="$(awk -F'\t' -v t="$_t" '$1 == "TYPE" && $5 == t { n++ } END { print n + 0 }' "$RECORDS")"
    if [ "$_ndecl" -eq 0 ]; then
        unable A2-006 "$(rel "$SIM_ROOT")" \
            "$_t is not declared in the simulation assembly, so the §C8 match config has no canonical layout — the surface does not get to omit a section it is defined to cover (a C# 12 primary constructor on the type reads as a method and lands here too; set protocol_config_type in config.tsv if it was renamed)"
        return 1
    fi
    if [ "$_ndecl" -gt 1 ]; then
        _where="$(awk -F'\t' -v t="$_t" '$1 == "TYPE" && $5 == t { printf "%s:%s ", $2, $3 }' "$RECORDS")"
        unable A2-006 "$(rel "$SIM_ROOT")" \
            "$_t is declared $_ndecl times ($_where) — across partial or duplicated declarations the declaration order of the fields is not a property of any one file, so there is no layout to pin"
        return 1
    fi

    _file="$(awk -F'\t' -v t="$_t" '$1 == "TYPE" && $5 == t { print $2; exit }' "$RECORDS")"
    _idx="$(awk -F'\t' -v p="$_file" '$2 == p { print $1; exit }' "$WORK/stripped/index.tsv")"
    if [ -z "$_idx" ] || [ ! -f "$WORK/stripped/$_idx.cs" ]; then
        unable A2-006 "$_file" "the stripped source of the file declaring $_t is not available, so its layout cannot be read"
        return 1
    fi
    if "$RG" -q -F '"""' "$ROOT/$_file" 2>/dev/null; then
        unable A2-006 "$_file" \
            "this file contains a C# 11 raw string literal, which strip-cs.awk does not understand — anything read out of the mis-blanked text, the $_t layout included, is not trustworthy"
        return 1
    fi

    # ---- the second view. Accounts for every member-level statement in the type body,
    # and refuses on any form it cannot classify where scan-cs.awk would drop it.
    if ! awk -v want="$_t" '
        BEGIN {
            depth = 0; bodydepth = -1; inbody = 0; ndecl = 0
            pend = ""; pline = 0; idx = 0; pendinit = 0
            split("public private protected internal static readonly const volatile unsafe extern partial abstract virtual override sealed async required fixed ref", ml, " ")
            for (mi = 1; mi in ml; mi++) modword[ml[mi]] = 1
        }
        {
            # A directive inside the body is already a refusal; carrying on would also
            # report the statement the directive text fused itself into, which is a
            # second, misleading reason for the same defect.
            if (inbody && $0 ~ /^[ \t]*#/) {
                if (!sawpp)
                    bad(NR, "a preprocessor directive inside the type body, and this gate analyses #if regions, so a conditionally compiled field is not a layout", $0)
                sawpp = 1
            }
            n = length($0)
            for (ci = 1; ci <= n; ci++) {
                ch = substr($0, ci, 1)
                if (ch == "{") { ob(NR); continue }
                if (ch == "}") { cb(NR); continue }
                if (ch == ";") { sm(NR); continue }
                if (pend == "" && (ch == " " || ch == "\t")) continue
                if (pend == "") pline = NR
                pend = pend ch
            }
            if (pend != "") pend = pend " "
        }
        END { printf "DECLS\t%d\n", ndecl }

        function ob(ln,   s, t) {
            s = trim(pend)
            if (is_decl(s)) {
                ndecl++
                t = strip_attrs(s)
                if (t ~ /(^|[^A-Za-z0-9_])partial([^A-Za-z0-9_]|$)/)
                    bad(pline > 0 ? pline : ln, "a partial declaration of the protocol config type", s)
                if (ndecl == 1) { inbody = 1; bodydepth = depth + 1 }
            } else if (inbody && depth == bodydepth) {
                mb(s, pline > 0 ? pline : ln)
            }
            depth++
            pend = ""; pline = 0
        }
        function cb(ln) {
            if (depth > 0) depth--
            if (inbody && depth < bodydepth) inbody = 0
            else if (inbody && depth == bodydepth) pendinit = 1
            pend = ""; pline = 0
        }
        function sm(ln) {
            if (inbody && depth == bodydepth) member_stmt(trim(pend), pline > 0 ? pline : ln)
            pend = ""; pline = 0
        }

        # A member-level block: a method or constructor body, a property accessor list,
        # a nested type, or a field initializer. Only the last carries layout.
        function mb(s, ln,   t) {
            t = strip_attrs(s)
            if (t == "") return
            if (top_level_eq(t) > 0) { member_stmt(s, ln); return }
            if (index(t, "(") > 0) return
            if (t ~ /(^|[^A-Za-z0-9_])(class|struct|interface|record|enum)([^A-Za-z0-9_]|$)/) return
            pendinit = 1
        }

        function member_stmt(s, ln,   t, eq, decl, ntok, toks, i, name, refmod) {
            if (sawpp) return
            t = strip_attrs(s)
            if (t == "") return
            eq = top_level_eq(t)
            decl = trim(eq > 0 ? substr(t, 1, eq - 1) : t)
            if (decl == "") {
                # `= 5;` closing a property accessor list is legal and carries no layout.
                if (pendinit) { pendinit = 0; return }
                bad(ln, "an assignment with no declarator", s)
                return
            }
            pendinit = 0
            if (index(decl, "=>") > 0) return
            if (decl ~ /(^|[^A-Za-z0-9_])(delegate|event)([^A-Za-z0-9_]|$)/) return
            if (decl ~ /\)[ \t]*$/) return
            if (index(decl, "(") > 0 || index(decl, ")") > 0) {
                bad(ln, "a parenthesised declarator — a tuple-typed field, which scan-cs.awk drops without a record", s); return
            }
            if (top_level_comma(decl) > 0) {
                bad(ln, "a multi-declarator field, which the scanner does not split, so per-declarator order and type are unknown", s); return
            }
            if (index(decl, ":") > 0) { bad(ln, "a colon in a member-level declaration", s); return }
            if (index(decl, "*") > 0) { bad(ln, "a pointer type", s); return }
            if (decl ~ /(^|[^A-Za-z0-9_])(class|struct|interface|record|enum|namespace|using)([^A-Za-z0-9_]|$)/) {
                bad(ln, "a type or directive terminated by a semicolon at member level", s); return
            }
            ntok = split(decl, toks, /[ \t]+/)
            i = 1
            refmod = 0
            while (i <= ntok && (toks[i] in modword)) {
                if (toks[i] == "ref") refmod = 1
                i++
            }
            if (refmod) {
                bad(ln, "a ref field, whose by-reference storage is not modelled by this canonical type grammar", s); return
            }
            if (ntok - i + 1 < 2) { bad(ln, "a declaration carrying no type and name", s); return }
            name = toks[ntok]
            if (name !~ /^[A-Za-z_][A-Za-z0-9_]*$/) {
                bad(ln, "a declarator this scanner cannot name (" name "), such as a fixed buffer", s); return
            }
            idx++
            printf "FLD\t%d\t%d\t%s\n", idx, ln, name
        }

        function bad(ln, why, txt,   t) {
            t = txt
            gsub(/[ \t]+/, " ", t)
            sub(/^ /, "", t); sub(/ $/, "", t)
            if (length(t) > 110) t = substr(t, 1, 107) "..."
            printf "BAD\t%d\t%s\t%s\n", ln, why, t
        }

        function is_decl(s,   t) {
            t = strip_attrs(s)
            if (index(t, "(") > 0) return 0
            if (t ~ /(^|[^A-Za-z0-9_])enum([^A-Za-z0-9_]|$)/) return 0
            if (t !~ /(^|[^A-Za-z0-9_])(class|struct|interface|record)([^A-Za-z0-9_]|$)/) return 0
            return (tname(t) == want)
        }
        function tname(t,   kw, nk, k, re, rest, toks, ntok, w) {
            nk = split("class struct interface record", kw, " ")
            for (k = 1; k <= nk; k++) {
                re = "(^|[^A-Za-z0-9_])" kw[k] "([^A-Za-z0-9_]|$)"
                if (match(t, re)) {
                    rest = substr(t, RSTART + RLENGTH - 1)
                    ntok = split(trim(rest), toks, /[ \t]+/)
                    if (ntok < 1) return "-"
                    w = toks[1]
                    sub(/[<:{].*$/, "", w)
                    return w
                }
            }
            return "-"
        }

        function strip_attrs(s,   i, n, d) {
            while (substr(s, 1, 1) == "[") {
                n = length(s); d = 0; i = 1
                while (i <= n) {
                    if (substr(s, i, 1) == "[") d++
                    else if (substr(s, i, 1) == "]") { d--; if (d == 0) break }
                    i++
                }
                if (d != 0) return s
                s = trim(substr(s, i + 1))
            }
            return s
        }
        function top_level_eq(s,   i, n, c, p, q, a, r, b) {
            n = length(s); a = 0; r = 0; b = 0
            for (i = 1; i <= n; i++) {
                c = substr(s, i, 1)
                if (c == "<") a++
                else if (c == ">") { if (a > 0) a-- }
                else if (c == "(") r++
                else if (c == ")") { if (r > 0) r-- }
                else if (c == "[") b++
                else if (c == "]") { if (b > 0) b-- }
                else if (c == "=" && a == 0 && r == 0 && b == 0) {
                    p = (i > 1) ? substr(s, i - 1, 1) : ""
                    q = (i < n) ? substr(s, i + 1, 1) : ""
                    if (q == "=" || q == ">") { i++; continue }
                    if (p != "" && index("=<>!+-*/%&|^", p) > 0) continue
                    return i
                }
            }
            return 0
        }
        function top_level_comma(s,   i, n, c, a, r, b) {
            n = length(s); a = 0; r = 0; b = 0
            for (i = 1; i <= n; i++) {
                c = substr(s, i, 1)
                if (c == "<") a++
                else if (c == ">") { if (a > 0) a-- }
                else if (c == "(") r++
                else if (c == ")") { if (r > 0) r-- }
                else if (c == "[") b++
                else if (c == "]") { if (b > 0) b-- }
                else if (c == "," && a == 0 && r == 0 && b == 0) return i
            }
            return 0
        }
        function trim(s) { sub(/^[ \t]+/, "", s); sub(/[ \t]+$/, "", s); return s }
    ' "$WORK/stripped/$_idx.cs" > "$WORK/simcfg-body.tsv" 2>"$WORK/simcfg-body.err"; then
        unable A2-006 "$_file" "the $_t layout scanner failed: $(tr '\n' ' ' < "$WORK/simcfg-body.err")"
        return 1
    fi

    _refused=0
    while IFS=$'\t' read -r _tag _bln _why _txt; do
        if [ "$_tag" != "BAD" ]; then continue; fi
        unable A2-006 "$_file" \
            "$_t line $_bln is $_why — [$_txt]. The layout is refused rather than pinned without it (§C8)"
        _refused=1
    done < "$WORK/simcfg-body.tsv"
    if [ "$_refused" = "1" ]; then return 1; fi

    _body_decls="$(awk -F'\t' '$1 == "DECLS" { print $2; exit }' "$WORK/simcfg-body.tsv")"
    if [ "${_body_decls:-0}" != "1" ]; then
        unable A2-006 "$_file" \
            "the source-order scanner found ${_body_decls:-0} declarations of $_t after the declaration scanner found one — the layout is not trusted"
        return 1
    fi

    # ---- the two views must agree on the complete field set. RECORDS is globally
    # sorted for the rest of this gate, so it cannot be an authority for declaration
    # order. simcfg-body.tsv is the independent, source-order view; below it supplies
    # the order while RECORDS supplies each named field's parsed metadata.
    awk -F'\t' -v t="$_t" '$1 == "FIELD" && $4 == t { print $7 }' "$RECORDS" > "$WORK/simcfg-a.txt"
    awk -F'\t' '$1 == "FLD" { print $4 }' "$WORK/simcfg-body.tsv" > "$WORK/simcfg-b.txt"
    LC_ALL=C sort "$WORK/simcfg-a.txt" > "$WORK/simcfg-a-sorted.txt"
    LC_ALL=C sort "$WORK/simcfg-b.txt" > "$WORK/simcfg-b-sorted.txt"
    if ! cmp -s "$WORK/simcfg-a-sorted.txt" "$WORK/simcfg-b-sorted.txt"; then
        unable A2-006 "$_file" \
            "the two scanners disagree about $_t: scan-cs.awk sees [$(tr '\n' ' ' < "$WORK/simcfg-a.txt")] and the source-order layout scanner sees [$(tr '\n' ' ' < "$WORK/simcfg-b.txt")] — one of them saw a declaration the other did not, so neither field set is trusted"
        return 1
    fi

    _dups="$(LC_ALL=C sort "$WORK/simcfg-b.txt" | uniq -d | tr '\n' ' ')"
    if [ -n "$_dups" ]; then
        unable A2-006 "$_file" \
            "$_t repeats field name(s) [${_dups% }] — the source-order/metadata join is keyed by name and refuses an ambiguous declaration instead of dropping both fields"
        return 1
    fi

    # ---- normalise. Whitespace beside <>,[]? is formatting; whitespace between two
    # identifiers is a type this normaliser does not model, and is refused below.
    awk -F'\t' -v t="$_t" '
        function ntype(s,   out, i, n, c, j, prev, nxt) {
            gsub(/\t/, " ", s)
            n = length(s); out = ""
            for (i = 1; i <= n; i++) {
                c = substr(s, i, 1)
                if (c != " ") { out = out c; continue }
                j = i
                while (j <= n && substr(s, j, 1) == " ") j++
                prev = (out == "") ? "" : substr(out, length(out), 1)
                nxt = (j <= n) ? substr(s, j, 1) : ""
                if (prev != "" && nxt != "" && index("<>,[]?", prev) == 0 && index("<>,[]?", nxt) == 0)
                    out = out " "
                i = j - 1
            }
            return out
        }
        function nclass(s) {
            if (s == "-") return s
            gsub(/[ \t]/, "", s)
            return s
        }
        NR == FNR {
            if ($1 == "FIELD" && $4 == t) {
                count[$7]++
                mods[$7] = $5
                rawtype[$7] = $6
                simfield[$7] = $8
                form[$7] = $9
            }
            next
        }
        $1 == "FLD" {
            name = $4
            if (count[name] != 1) next
            if (mods[name] ~ /(^|,)const(,|$)/ || mods[name] ~ /(^|,)static(,|$)/) next
            printf "%d\t%s\t%s\t%s\t%s\t%s\n", ++i, nclass(simfield[name]), ntype(rawtype[name]), name, form[name], rawtype[name]
        }' "$RECORDS" "$WORK/simcfg-body.tsv" > "$WORK/simcfg-fields.tsv"

    _expected="$(awk -F'\t' -v t="$_t" \
        '$1 == "FIELD" && $4 == t && $5 !~ /(^|,)const(,|$)/ && $5 !~ /(^|,)static(,|$)/ { n++ } END { print n + 0 }' \
        "$RECORDS")"
    _joined="$(awk 'END { print NR + 0 }' "$WORK/simcfg-fields.tsv")"
    if [ "$_joined" != "$_expected" ]; then
        unable A2-006 "$_file" \
            "the canonical join produced $_joined instance fields from $_expected parsed declarations — at least one field would be absent from the surface"
        return 1
    fi

    _canon="simconfig|$_t"
    _n=0
    : > "$WORK/simcfg-lines.txt"
    while IFS=$'\t' read -r _fi _simf _nty _name _form _raw; do
        if [ -z "$_fi" ]; then continue; fi
        if [ "$_form" = "MULTI" ]; then
            unable A2-006 "$_file" \
                "$_t.$_name is a multi-declarator field; the scanner does not split it, so its position and its type in the layout are unknown"
            return 1
        fi
        case "$_nty" in
            ''|*' '*)
                unable A2-006 "$_file" \
                    "$_t.$_name has type [$_raw], which still holds whitespace after normalisation — this normaliser models generic, array and nullable spacing and nothing else, so the type is refused rather than folded into the fingerprint as written"
                return 1 ;;
        esac
        case "$_simf" in
            -) ;;
            SimFieldClass.*)
                _cmember="${_simf#SimFieldClass.}"
                case "$_cmember" in
                    ''|[0-9]*|*[!A-Za-z0-9_]*)
                        unable A2-006 "$_file" \
                            "$_t.$_name carries [SimField($_simf)], which is not the supported SimFieldClass.<member> classification form"
                        return 1 ;;
                esac
                if ! is_enum_member SimFieldClass "$_cmember"; then
                    unable A2-006 "$_file" \
                        "$_t.$_name carries [SimField($_simf)], but $_cmember is not a declared SimFieldClass value — the surface refuses an unknown classification"
                    return 1
                fi ;;
            *)
                unable A2-006 "$_file" \
                    "$_t.$_name carries [SimField($_simf)], which is not the supported SimFieldClass.<member> classification form"
                return 1 ;;
        esac
        _n=$((_n + 1))
        _canon="$_canon|$_fi:$_simf:$_nty:$_name"
        printf 'simconfig %s[%s] %s %s %s\n' "$_t" "$_fi" "$_simf" "$_nty" "$_name" >> "$WORK/simcfg-lines.txt"
    done < "$WORK/simcfg-fields.tsv"

    SIMCFG_COUNT="$_n"
    SIMCFG_CANON="$_canon"
    SIMCFG_FP="$(printf '%s' "$_canon" | sha256_stdin | cut -c1-16)"
    { printf 'simconfig %s %s layout=%s\n' "$_t" "$_n" "$SIMCFG_FP"
      cat "$WORK/simcfg-lines.txt"; } > "$WORK/simcfg-surface.txt"
    SIMCFG_LOADED=1
    return 0
}

# ------------------------------------------------- A2-006  protocol surface lock

# The canonical protocol surface: every compile-time constant, every protocol-visible
# enum value, the movement state's field layout, the §C8 SimulationConfig layout, and
# every network message. Sorted where order carries no meaning, kept in declaration
# order where the order IS the protocol.
#
# The message section is the fix for what protocol-history.tsv used to concede: "NOT
# covered by the fingerprint: protocol-messages.tsv". Leaving it out meant an RPC could
# gain a parameter, change its delivery or disappear entirely without the protocol
# version noticing — a schema change by any reading of §C8, invisible to the one rule
# that exists to catch schema changes.
protocol_surface() {
    awk -F'\t' '$1 == "CONST" { printf "const %s.%s=%s\n", $4, $6, $7 }
                $1 == "ENUM"  { printf "enumdecl %s:%s\n", $4, $5 }
                $1 == "ENUMV" { printf "enumv %s.%s=%s\n", $4, $5, $6 }' "$RECORDS" | LC_ALL=C sort
    while IFS=$'\t' read -r _st _ct _sc _fr; do
        [ -n "$_st" ] || continue
        awk -F'\t' -v t="$_st" \
            '$1 == "FIELD" && $4 == t && $5 !~ /const/ { printf "field %s[%d] %s %s %s\n", t, ++i, $8, $6, $7 }' "$RECORDS"
    done < "$GOVERNED_STRUCTS"
    cat "$WORK/simcfg-surface.txt"
    cat "$WORK/msg-surface.txt"
}

protocol_fingerprint() { protocol_surface | sha256_stdin | cut -c1-16; }

check_protocol_lock() {
    _hist="$A2/protocol-history.tsv"
    _gold="$A2/golden/protocol-vectors.tsv"
    require_tsv A2-006 "$_hist" "$(printf 'protocol_version\tsurface_fingerprint\tgolden_sha256\tnote')" 4 || return 0
    require_tsv A2-006 "$_gold" "$(printf 'id\ttype\thex\tinputs')" 4 || return 0
    if [ "$SIM_PARSED" != "1" ]; then return 0; fi
    if [ "$MSG_LOADED" != "1" ]; then
        unable A2-006 "$(rel "$A2/protocol-messages.tsv")" \
            "the message table did not load, so the protocol surface is missing its message schema and cannot be compared"
        return 0
    fi
    # load_simconfig has already filed the reason under A2-006; a surface missing its
    # §C8 config layout is a different surface, and comparing its fingerprint with the
    # recorded one would report a schema change that nobody made.
    if [ "$SIMCFG_LOADED" != "1" ]; then return 0; fi

    _version="$(const_value "$PROTOCOL_TYPE" "$PROTOCOL_VERSION_CONST")"
    if [ -z "$_version" ]; then
        unable A2-006 "$(rel "$SIM_ROOT")" "$PROTOCOL_TYPE.$PROTOCOL_VERSION_CONST is not declared; the protocol version is unknown"
        return 0
    fi
    # Per governed struct (R19): the declared fields must add up to the declared byte
    # size, and the struct must have a golden vector of its own. Adding a field and
    # forgetting the codec is precisely what the first catches; a governed struct with no
    # golden is a struct whose bytes nobody ever pinned.
    : > "$WORK/struct-sizes.tsv"
    while IFS=$'\t' read -r _st _ct _sc _fr; do
        [ -n "$_st" ] || continue

        _bytesize="$(const_value "$_ct" "$_sc")"
        if [ -z "$_bytesize" ]; then
            unable A2-006 "$(rel "$SIM_ROOT")" "$_ct.$_sc is not declared; the codec size is unknown"
            return 0
        fi
        # The size const must be a LITERAL. An additive expression is readable and it is
        # also unusable: every comparison below is shell arithmetic, so an expression made
        # `[ "$_packed" -ne "$_bytesize" ]` abort with "integer expression expected" and the
        # packed-size cross-check silently did not run for that struct — measured on
        # HealthState, which shipped `SimStateBytes.HeaderSize + 4 + 1 + 4 + 8 + 8` in C5
        # milestone 1a and went ungoverned for four milestones. A gate that cannot run is
        # not a gate that passed, so this refuses by name instead. Keep the arithmetic as
        # the adjacent comment; the const itself is a number.
        case "$_bytesize" in
            ''|*[!0-9]*)
                emit A2-006 "$(rel "$SIM_ROOT")" 0 \
                    "$_ct.$_sc is '$_bytesize', not an integer literal — a governed state struct's size const must be a literal, or the packed-size cross-check cannot run and this rule silently stops governing $_st"
                continue ;;
        esac
        printf '%s\t%s\t%s\t%s\n' "$_st" "$_ct" "$_sc" "$_bytesize" >> "$WORK/struct-sizes.tsv"

        if [ -s "$WORK/sizes.tsv" ]; then
            # Each field contributes its TYPE, unless config.tsv declared a per-field
            # width for it (fixed-capacity arrays), in which case it contributes the
            # literal `=N` token wire_size understands.
            _types="$(awk -F'\t' -v t="$_st" -v arrays="$STATE_ARRAYS" '
                BEGIN {
                    while ((getline line < arrays) > 0) {
                        split(line, a, "\t")
                        if (a[1] == t) width[a[2]] = a[3]
                    }
                }
                $1 == "FIELD" && $4 == t && $5 !~ /const/ {
                    printf "%s;", ($7 in width) ? "=" width[$7] : $6
                }' "$RECORDS")"
            _packed="$(wire_size "$_types" struct)"
            # FRAMING, declared per struct in config.tsv column 5, because the two governed
            # codecs genuinely disagree: PlayerMovementStateCodec writes fields only, while
            # HealthStateCodec opens with SimStateBytes.WriteHeader (its schema-version
            # word) and sizes itself accordingly. The pre-R23bis rule modelled only the
            # headerless shape, so the first headered struct to reach it would have been
            # reported as "a field moved without the codec" by exactly HeaderSize — a false
            # positive nobody saw, because the same struct's non-literal size const was
            # already aborting this comparison. Declared, not inferred: which framing a
            # codec uses is a contract, and a gate that guesses it is the previous bug with
            # extra steps.
            _frame=0
            if [ "$_fr" = "header" ]; then
                _frame="$(const_value "$STATE_HEADER_TYPE" "$STATE_HEADER_CONST")"
                case "$_frame" in
                    ''|*[!0-9]*)
                        unable A2-006 "$(rel "$SIM_ROOT")" \
                            "$_st declares 'header' framing but $STATE_HEADER_TYPE.$STATE_HEADER_CONST is '$_frame', not an integer literal; the framed size cannot be computed"
                        return 0 ;;
                esac
            fi
            case "$_packed" in
                ERR:*) emit A2-006 "$(rel "$SIM_ROOT")" 0 \
                         "$_st has a field of type ${_packed#ERR:} with no declared size in codec-sizes.tsv" ;;
                *) _expect=$((_packed + _frame))
                   if [ "$_expect" -ne "$_bytesize" ]; then
                       emit A2-006 "$(rel "$SIM_ROOT")" 0 \
                           "$_st packs to $_packed bytes plus $_frame of framing ($_fr) = $_expect, but $_ct.$_sc is $_bytesize — a field moved without the codec"
                   fi ;;
            esac
        fi

        # Golden row per governed struct. A struct may be governed and unpinned only for
        # as long as nobody says it is governed.
        if ! tsv_data "$_gold" | awk -F'\t' -v t="$_st" '$2 == t { found = 1 } END { exit found ? 0 : 1 }'; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$_st is a governed state struct with no golden vector row — every struct in config.tsv's state_struct table needs one"
        fi
    done < "$GOVERNED_STRUCTS"

    while IFS=$'\t' read -r id type hex inputs; do
        if [ -z "$id" ]; then continue; fi
        case "$hex" in
            ''|*[!0-9a-f]*) emit A2-006 "$(rel "$_gold")" 0 "$id: the golden vector is not lowercase hex"; continue ;;
        esac
        _len=${#hex}
        if [ $((_len % 2)) -ne 0 ]; then
            emit A2-006 "$(rel "$_gold")" 0 "$id: odd number of hex digits"
            continue
        fi
        _row="$(awk -F'\t' -v t="$type" '$1 == t { print; exit }' "$WORK/struct-sizes.tsv")"
        if [ -n "$_row" ]; then
            _gct="$(printf '%s' "$_row" | cut -f2)"
            _gsc="$(printf '%s' "$_row" | cut -f3)"
            _gsz="$(printf '%s' "$_row" | cut -f4)"
            if [ $((_len / 2)) -ne "$_gsz" ]; then
                emit A2-006 "$(rel "$_gold")" 0 \
                    "$id: the vector is $((_len / 2)) bytes but $_gct.$_gsc is $_gsz — regenerate the goldens"
            fi
        fi
    done < <(tsv_data "$_gold")

    # Message schemas are goldens too. Without them "bump the version AND regenerate the
    # goldens" would be an instruction to touch an unrelated file: nothing in a movement
    # vector moves when an RPC gains a parameter, so the golden digest would only change
    # because somebody edited a byte to make the gate quiet.
    tsv_data "$_gold" | awk -F'\t' '$2 == "ProtocolMessageSchema" { printf "%s\t%s\t%s\n", $1, $3, $4 }' \
        > "$WORK/gold-msgs.tsv"

    while IFS=$'\t' read -r member canon fp; do
        if [ -z "$member" ]; then continue; fi
        # DUPLICATE-ID GUARD (D-1). The lookup below is first-match-wins and stops
        # (`$1 == m { print; exit }`), so a SECOND row for the same wire member is never read:
        # the stale first row stays the one compared, the gate stays red, and nothing reports
        # why. SimulationConfigLayout has had this guard since it gained its golden row; a
        # message schema is the same shape of golden and had none, which is exactly the trap a
        # CHANGED-member bump walks into when it appends instead of replacing. Fixture:
        # fixtures/rule-6w-message-golden-row-duplicate.
        _nmrow="$(awk -F'\t' -v m="$member" '$1 == m { n++ } END { print n + 0 }' "$WORK/gold-msgs.tsv")"
        if [ "$_nmrow" -gt 1 ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$member has $_nmrow ProtocolMessageSchema golden rows — one message, one schema; the lookup is first-match-wins, so every row after the first is unreadable and which one the version was recorded against is unrecoverable. A CHANGED message is a REPLACE in place, never an append."
            continue
        fi
        _grow="$(awk -F'\t' -v m="$member" '$1 == m { print; exit }' "$WORK/gold-msgs.tsv")"
        if [ -z "$_grow" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$member is on the wire but has no ProtocolMessageSchema golden row — append: $member | ProtocolMessageSchema | $fp | $canon"
            continue
        fi
        _ghex="$(printf '%s' "$_grow" | cut -f2)"
        _gin="$(printf '%s' "$_grow" | cut -f3)"
        if [ "$_ghex" != "$fp" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$member: the golden schema is $_ghex but the declaration now hashes to $fp — the message changed shape; bump $PROTOCOL_TYPE.$PROTOCOL_VERSION_CONST, update this row to $fp | $canon, and record it in $(rel "$_hist")"
        elif [ "$_gin" != "$canon" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$member: the golden fingerprint matches but its inputs read [$_gin] where the declaration is [$canon] — the inputs column must be the text that was hashed"
        fi
    done < "$WORK/wire-fp.tsv"

    while IFS=$'\t' read -r gid ghex gin; do
        if [ -z "$gid" ]; then continue; fi
        if ! awk -F'\t' -v m="$gid" '$1 == m { h = 1 } END { exit h ? 0 : 1 }' "$WORK/wire-fp.tsv"; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$gid has a ProtocolMessageSchema golden row but no [Rpc] method or NetworkVariable of that name exists — removing a message is a §C8 schema change, not a deletion from one file"
        fi
    done < "$WORK/gold-msgs.tsv"

    # The §C8 config layout is a golden of the same kind, for the same reason: nothing
    # in a movement vector and nothing in a message signature moves when
    # SimulationConfig gains a field, so without a row of its own the golden half of
    # "bump the version AND regenerate the goldens" would be a byte touched to keep the
    # gate quiet rather than a record of what changed.
    tsv_data "$_gold" | awk -F'\t' '$2 == "SimulationConfigLayout" { printf "%s\t%s\t%s\n", $1, $3, $4 }' \
        > "$WORK/gold-simcfg.tsv"

    _ncrow="$(awk -F'\t' -v m="$PROTOCOL_CONFIG_TYPE" '$1 == m { n++ } END { print n + 0 }' "$WORK/gold-simcfg.tsv")"
    if [ "$_ncrow" -eq 0 ]; then
        emit A2-006 "$(rel "$_gold")" 0 \
            "$PROTOCOL_CONFIG_TYPE is frozen into the §C8 match config but has no SimulationConfigLayout golden row — append: $PROTOCOL_CONFIG_TYPE | SimulationConfigLayout | $SIMCFG_FP | $SIMCFG_CANON"
    elif [ "$_ncrow" -gt 1 ]; then
        emit A2-006 "$(rel "$_gold")" 0 \
            "$PROTOCOL_CONFIG_TYPE has $_ncrow SimulationConfigLayout golden rows — one type, one layout; which one the version was recorded against is unrecoverable"
    else
        _crow="$(awk -F'\t' -v m="$PROTOCOL_CONFIG_TYPE" '$1 == m { print; exit }' "$WORK/gold-simcfg.tsv")"
        _chex="$(printf '%s' "$_crow" | cut -f2)"
        _cin="$(printf '%s' "$_crow" | cut -f3)"
        if [ "$_chex" != "$SIMCFG_FP" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$PROTOCOL_CONFIG_TYPE: the golden layout is $_chex but the declaration now hashes to $SIMCFG_FP — a §C8 config field was added, removed, reordered, retyped or reclassified; bump $PROTOCOL_TYPE.$PROTOCOL_VERSION_CONST, update this row to $SIMCFG_FP | $SIMCFG_CANON, and record it in $(rel "$_hist")"
        elif [ "$_cin" != "$SIMCFG_CANON" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$PROTOCOL_CONFIG_TYPE: the golden fingerprint matches but its inputs read [$_cin] where the declaration is [$SIMCFG_CANON] — the inputs column must be the text that was hashed"
        fi
    fi

    while IFS=$'\t' read -r gid ghex gin; do
        if [ -z "$gid" ]; then continue; fi
        if [ "$gid" != "$PROTOCOL_CONFIG_TYPE" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "$gid has a SimulationConfigLayout golden row but $PROTOCOL_CONFIG_TYPE is the declared §C8 config type — a stale row, or a config type that was renamed without renaming its golden"
        fi
    done < "$WORK/gold-simcfg.tsv"

    _fp="$(protocol_fingerprint)"
    _gsha="$(sha256_of "$_gold")"

    # VERSION/GOLDEN POLICY. In an ordinary protocol change, update the relevant golden
    # rows, bump SimulationProtocol.Version, and APPEND the resulting triple. Rows are
    # strictly increasing, and a bump with byte-identical goldens is rejected.
    #
    # This is a tree validator, so it cannot distinguish an append from rewriting the
    # only/last row. It therefore mechanically accepts a coordinated same-version
    # restatement whose current source, goldens and last triple all agree. Repository
    # policy permits that only for a pre-shipment correction to the DEFINITION of the
    # surface, with no Assets change; after a version ships, every change is a bump and
    # append. rule-6m pins that narrow mechanical acceptance, while rule-6n pins that a
    # version bump with frozen goldens remains red. Review of the diff/shipping record
    # is the authority for the two facts a snapshot cannot prove.
    if [ "$(tsv_data "$_hist" | wc -l | tr -d ' ')" -eq 0 ]; then
        unable A2-006 "$(rel "$_hist")" "no protocol version has ever been recorded"
        return 0
    fi
    _prev=""
    while IFS=$'\t' read -r v f g note; do
        if [ -z "$v" ]; then continue; fi
        case "$v" in ''|*[!0-9]*) emit A2-006 "$(rel "$_hist")" 0 "protocol_version '$v' is not an integer"; continue ;; esac
        if [ ${#f} -ne 16 ]; then emit A2-006 "$(rel "$_hist")" 0 "version $v: surface_fingerprint must be 16 hex digits"; fi
        if [ ${#g} -ne 64 ]; then emit A2-006 "$(rel "$_hist")" 0 "version $v: golden_sha256 must be 64 hex digits"; fi
        if [ -n "$_prev" ] && [ "$v" -le "$_prev" ]; then
            emit A2-006 "$(rel "$_hist")" 0 "protocol versions must strictly increase down this file; $v follows $_prev"
        fi
        _prev="$v"
    done < <(tsv_data "$_hist")

    _last="$(tsv_data "$_hist" | tail -1)"
    _lv="$(printf '%s' "$_last" | cut -f1)"
    _lf="$(printf '%s' "$_last" | cut -f2)"
    _lg="$(printf '%s' "$_last" | cut -f3)"

    if [ "$_fp" = "$_lf" ] && [ "$_version" = "$_lv" ] && [ "$_gsha" = "$_lg" ]; then
        return 0
    fi

    if [ "$_fp" != "$_lf" ]; then
        if [ "$_version" = "$_lv" ]; then
            emit A2-006 "$(rel "$SIM_ROOT")" 0 \
                "the protocol surface changed (fingerprint $_lf -> $_fp) while $PROTOCOL_TYPE.$PROTOCOL_VERSION_CONST is still $_version — §C8 makes this a version change: bump it, regenerate the golden vectors, and append a row to $(rel "$_hist")"
        elif [ "$_gsha" = "$_lg" ]; then
            emit A2-006 "$(rel "$_gold")" 0 \
                "the surface changed and the version moved to $_version, but the golden vectors are byte-identical — §C6 requires vectors for the new schema"
        else
            emit A2-006 "$(rel "$_hist")" 0 \
                "version $_version / surface $_fp / goldens $_gsha are not recorded — append the row: $_version|$_fp|$_gsha|<why it changed>"
        fi
        return 0
    fi

    if [ "$_version" != "$_lv" ]; then
        emit A2-006 "$(rel "$_hist")" 0 \
            "$PROTOCOL_TYPE.$PROTOCOL_VERSION_CONST is $_version but the last recorded version is $_lv, with an identical surface — record the bump, or revert it"
    fi
    if [ "$_gsha" != "$_lg" ]; then
        emit A2-006 "$(rel "$_gold")" 0 \
            "the golden vectors changed but the protocol surface did not — goldens are frozen unless the schema moves (§C6)"
    fi
}

# --------------------------------------------------------------- A2-008  evidence

EVIDENCE_STATUS="skipped"

check_evidence() {
    _base="$A2/evidence-baseline.tsv"
    require_tsv A2-008 "$_base" "$(printf 'severity\tmax_count\tpattern\tnote')" 4 || return 0
    tsv_data "$_base" > "$WORK/evidence-baseline.tsv"

    _ok=1
    while IFS=$'\t' read -r sev maxc pat note; do
        if [ -z "$sev" ]; then continue; fi
        case "$sev" in
            error|warning) ;;
            *) emit A2-008 "$(rel "$_base")" 0 "severity '$sev' is neither error nor warning"; _ok=0 ;;
        esac
        case "$maxc" in
            ''|*[!0-9]*) emit A2-008 "$(rel "$_base")" 0 "max_count '$maxc' is not a non-negative integer"; _ok=0 ;;
        esac
        if [ -z "$pat" ]; then
            emit A2-008 "$(rel "$_base")" 0 "empty pattern — a row that matches everything is not an allowlist"
            _ok=0
        elif ! rg_compiles "$pat"; then
            emit A2-008 "$(rel "$_base")" 0 "pattern does not compile: $pat"
            _ok=0
        fi
    done < "$WORK/evidence-baseline.tsv"

    for p in "$EVIDENCE_ERR_PAT" "$EVIDENCE_WARN_PAT"; do
        if ! rg_compiles "$p"; then
            unable A2-008 "$(rel "$CFG")" "the evidence classifier pattern does not compile: $p"
            return 0
        fi
    done

    _log="$EVIDENCE_LOG"
    if [ -z "$_log" ]; then _log="$ROOT/$EVIDENCE_DEFAULT_LOG"; fi
    if [ ! -f "$_log" ]; then
        if [ "$REQUIRE_EVIDENCE" = "1" ]; then
            unable A2-008 "$(rel "$_log")" \
                "no evidence log, and --require-evidence was given: §C9 says no build counts as evidence without one"
        fi
        EVIDENCE_STATUS="skipped"
        return 0
    fi
    if [ "$_ok" != "1" ]; then EVIDENCE_STATUS="baseline malformed"; return 0; fi

    EVIDENCE_STATUS="checked"
    "$RG" -N -e "$EVIDENCE_ERR_PAT"  "$_log" > "$WORK/ev-errors.txt"   2>/dev/null || true
    "$RG" -N -e "$EVIDENCE_WARN_PAT" "$_log" > "$WORK/ev-warnings.txt" 2>/dev/null || true

    _allowed() {  # line severity
        awk -F'\t' -v sev="$2" '$1 == sev { print $3 }' "$WORK/evidence-baseline.tsv" > "$WORK/ev-pats.txt"
        while IFS= read -r p; do
            if [ -z "$p" ]; then continue; fi
            if printf '%s\n' "$1" | "$RG" -q -e "$p" 2>/dev/null; then return 0; fi
        done < "$WORK/ev-pats.txt"
        return 1
    }

    while IFS= read -r line; do
        if [ -z "$line" ]; then continue; fi
        if ! _allowed "$line" error; then
            emit A2-008 "$(rel "$_log")" 0 "unexpected error in the console — §C9 allows zero: $line"
        fi
    done < "$WORK/ev-errors.txt"

    while IFS= read -r line; do
        if [ -z "$line" ]; then continue; fi
        if ! _allowed "$line" warning; then
            emit A2-008 "$(rel "$_log")" 0 "warning text not in the allowlist — new warning text fails the run (§C9): $line"
        fi
    done < "$WORK/ev-warnings.txt"

    : > "$WORK/ev-counts.tsv"
    while IFS=$'\t' read -r sev maxc pat note; do
        if [ "$sev" != "warning" ]; then continue; fi
        _c="$("$RG" -c -e "$pat" "$WORK/ev-warnings.txt" 2>/dev/null || true)"
        if [ -z "$_c" ]; then _c=0; fi
        if [ "$_c" -gt "$maxc" ]; then
            emit A2-008 "$(rel "$_log")" 0 "'$pat' occurs $_c times, above the baseline of $maxc"
        fi
        printf '%s\t%s\t%s\n' "$pat" "$_c" "$maxc" >> "$WORK/ev-counts.tsv"
    done < "$WORK/evidence-baseline.tsv"
}

# ------------------------------------------------------- A2-009  §C14 feature record

# The standalone validator owns the closed schema and inventory closure. This wrapper
# translates its 0 / 1 / 2 states into this gate's OK / FAIL / UNABLE contract. An
# absent interpreter or validator is UNABLE, never a quiet A2-009 pass.
check_feature_dod() {
    _validator="$SELF_DIR/boundary/a2/feature_dod_validator.py"
    _table="$A2/feature-dod.tsv"
    if [ ! -f "$_validator" ]; then
        unable A2-009 "Tools/boundary/a2/feature_dod_validator.py" \
            "the §C14 validator is missing"
        return 0
    fi
    if ! command -v "$PYTHON" >/dev/null 2>&1; then
        unable A2-009 "$(rel "$_table")" \
            "Python 3 is unavailable (set PYTHON=/path/to/python3)"
        return 0
    fi

    _out="$WORK/feature-dod-validator.out"
    _structured="$WORK/feature-dod-validator.tsv"
    _rc=0
    "$PYTHON" -B "$_validator" --root "$ROOT" --format tsv > "$_out" 2>&1 || _rc=$?
    awk -F'\t' '$1 ~ /^F1-DOD-[0-9][0-9][0-9]$/ && NF >= 3 { print }' \
        "$_out" > "$_structured"

    case "$_rc" in
        0)
            if [ -s "$_structured" ]; then
                unable A2-009 "$(rel "$_table")" \
                    "the §C14 validator emitted findings but exited 0"
            fi
            ;;
        1)
            if [ ! -s "$_structured" ]; then
                _why="$(awk '{ gsub(/\t/, " "); printf "%s%s", (n++ ? " / " : ""), $0 }' "$_out")"
                unable A2-009 "$(rel "$_table")" \
                    "the §C14 validator exited 1 without a structured finding${_why:+: $_why}"
                return 0
            fi
            while IFS=$'\t' read -r _fcode _subject _detail; do
                emit A2-009 "$(rel "$_table")" 0 "$_fcode $_subject: $_detail"
            done < "$_structured"
            ;;
        2)
            _why="$(awk '{ gsub(/\t/, " "); printf "%s%s", (n++ ? " / " : ""), $0 }' "$_out")"
            unable A2-009 "$(rel "$_table")" \
                "${_why:-the §C14 validator could not read its authority tables}"
            ;;
        *)
            _why="$(awk '{ gsub(/\t/, " "); printf "%s%s", (n++ ? " / " : ""), $0 }' "$_out")"
            unable A2-009 "$(rel "$_table")" \
                "the §C14 validator exited unexpectedly with status $_rc${_why:+: $_why}"
            ;;
    esac
}

# ----------------------------------------------------------------------- reporting

report() {
    _total="$(wc -l < "$FINDINGS" | tr -d ' ')"

    if [ "$FORMAT" = "tsv" ]; then
        cat "$FINDINGS"
        return
    fi

    if [ "$FORMAT" = "github" ]; then
        while IFS=$'\t' read -r code file line msg; do
            if [ -z "$code" ]; then continue; fi
            if [ "$line" = "0" ]; then
                printf '::error file=%s,title=%s::%s — %s\n' "$file" "$code" "$(rule_title "$code")" "$msg"
            else
                printf '::error file=%s,line=%s,title=%s::%s — %s\n' "$file" "$line" "$code" "$(rule_title "$code")" "$msg"
            fi
        done < "$FINDINGS"
    fi

    printf '\nTarsiege simulation boundary — §C9 phase A2 (rg)\n\n'
    printf '  root  %s\n' "$ROOT"
    printf '  %s simulation files · %s declarations · %s wire members · %s content entries\n\n' \
        "$(wc -l < "$SIM_FILES" | tr -d ' ')" \
        "$(wc -l < "$RECORDS" | tr -d ' ')" \
        "$(wc -l < "$WORK/wire-members.tsv" | tr -d ' ')" \
        "$(wc -l < "$WORK/manifest.tsv" | tr -d ' ')"

    printf '  Rule     Title                                                   Findings  Status\n'
    printf   '  ──────── ────────────────────────────────────────────────────── ───────── ───────\n'
    for r in $ALL_RULES; do
        _c="$(awk -F'\t' -v r="$r" '$1 == r { n++ } END { print n + 0 }' "$FINDINGS")"
        if rule_unable "$r"; then _st="UNABLE"
        elif [ "$_c" -gt 0 ]; then _st="FAIL"
        elif [ "$r" = "A2-008" ] && [ "$EVIDENCE_STATUS" = "skipped" ]; then _st="OK/SKIP"
        else _st="OK"; fi
        printf '  %-8s %-54s %9s  %s\n' "$r" "$(rule_title "$r")" "$_c" "$_st"
    done
    printf '\n'

    if [ "$EVIDENCE_STATUS" = "skipped" ]; then
        printf '  A2-008: the allowlist and count baseline were validated; no evidence log was\n'
        printf '          presented, so nothing was measured against them. SKIPPED is not a pass.\n'
        printf '          Pass --evidence-log FILE, or --require-evidence to make absence fail.\n\n'
    fi

    if [ "$_total" -gt 0 ]; then
        printf '  Findings\n\n'
        while IFS=$'\t' read -r code file line msg; do
            if [ -z "$code" ]; then continue; fi
            if [ "$line" = "0" ]; then printf '  %s  %s\n' "$code" "$file"
            else                       printf '  %s  %s:%s\n' "$code" "$file" "$line"; fi
            printf '            %s\n' "$msg"
        done < "$FINDINGS"
        printf '\n'
    fi

    if [ -s "$UNABLE" ]; then
        printf '  One or more rules COULD NOT RUN, and a rule that cannot run has not passed.\n'
        printf '  This run proves nothing about: %s\n\n' "$(LC_ALL=C sort -u "$UNABLE" | tr '\n' ' ')"
    elif [ "$_total" -eq 0 ]; then
        printf '  All nine §C9 rules ran. No findings.\n\n'
    fi
}

# ---------------------------------------------------------------------- self-test

run_self_test() {
    if [ ! -d "$FIXTURE_DIR/valid" ]; then
        printf 'self-test: no fixtures at %s\n' "$FIXTURE_DIR" >&2
        exit 2
    fi

    _fail=0
    _cases=0

    _run_fixture() {  # overlay-dir-or-empty  label  expect-file
        _tmp="$(mktemp -d "${TMPDIR:-/tmp}/a2fix.XXXXXX")"
        cp -R "$FIXTURE_DIR/valid/." "$_tmp/"
        if [ -n "$1" ]; then cp -R "$1/." "$_tmp/"; fi
        rm -f "$_tmp/EXPECT" "$_tmp/SURFACE_REFUSED"
        _out="$("$SELF" --root "$_tmp" --format tsv 2>&1 || true)"
        _got="$(printf '%s\n' "$_out" | awk -F'\t' '$1 ~ /^A2-00[0-9]$/ { print $1 }' | LC_ALL=C sort -u | tr '\n' ' ')"
        _got="${_got% }"
        _want="$(grep -v '^#' "$3" 2>/dev/null | grep -v '^[ \t]*$' | LC_ALL=C sort -u | tr '\n' ' ' || true)"
        _want="${_want% }"
        _cases=$((_cases + 1))
        if [ "$_got" = "$_want" ]; then
            printf '  PASS  %-32s fired [%s]\n' "$2" "${_got:-none}"
        else
            _fail=$((_fail + 1))
            printf '  FAIL  %-32s expected [%s] got [%s]\n' "$2" "${_want:-none}" "${_got:-none}"
            printf '%s\n' "$_out" | sed 's/^/          /' | head -20
        fi
        rm -rf "$_tmp"
    }

    printf '\nA2 boundary self-test\n\n'
    printf '  Each fixture is the valid tree with exactly one planted violation overlaid on it.\n'
    printf '  A fixture passes only when the set of codes that fired is EXACTLY the set it\n'
    printf '  declares: a rule firing on the wrong fixture is as much a failure as one that\n'
    printf '  stays silent, because a gate that always fires proves nothing either.\n\n'

    : > "$WORK/none.txt"
    _run_fixture "" "valid (nothing planted)" "$WORK/none.txt"

    for d in "$FIXTURE_DIR"/rule-*; do
        if [ ! -d "$d" ]; then continue; fi
        _run_fixture "$d" "$(basename "$d")" "$d/EXPECT"
    done

    # The unable-* fixtures break an INPUT rather than the tree: a missing script, a
    # regex that does not compile, a table with no rows. Each must exit 2 and name the
    # rule it defeated, because "the rule could not run" is the one outcome a gate must
    # never round down to a pass. Matching the code alone would not prove that — an
    # ordinary finding carries the same code — so this asserts the exit status and the
    # RULE COULD NOT RUN marker as well.
    for d in "$FIXTURE_DIR"/unable-*; do
        if [ ! -d "$d" ]; then continue; fi
        _want="$(grep -v '^#' "$d/EXPECT" 2>/dev/null | grep -v '^[ \t]*$' | LC_ALL=C sort -u || true)"
        _cases=$((_cases + 1))
        _tmp="$(mktemp -d "${TMPDIR:-/tmp}/a2fix.XXXXXX")"
        cp -R "$FIXTURE_DIR/valid/." "$_tmp/"
        cp -R "$d/." "$_tmp/"
        rm -f "$_tmp/EXPECT" "$_tmp/SURFACE_REFUSED"
        _rc=0
        _out="$("$SELF" --root "$_tmp" --format tsv 2>&1)" || _rc=$?

        # Every expected code must be present AND marked unable. Matching the code
        # alone would not distinguish "could not run" from an ordinary finding, which
        # is the whole distinction these fixtures exist to hold.
        _missing=""
        for _w in $_want; do
            _n="$(printf '%s\n' "$_out" | awk -F'\t' -v w="$_w" '$1 == w && $4 ~ /RULE COULD NOT RUN/ { n++ } END { print n + 0 }')"
            if [ "$_n" -eq 0 ]; then _missing="$_missing $_w"; fi
        done

        # A tree whose protocol inputs are broken must refuse to PRINT a surface, not
        # print a shorter one: the fingerprint of a partial surface is the fingerprint
        # of nothing, and it would be printed at exactly the moment somebody is about to
        # paste it into protocol-history.tsv.
        _src=0
        _srcwant=0
        if [ -f "$d/SURFACE_REFUSED" ]; then
            _srcwant=2
            "$SELF" --root "$_tmp" --print-surface >/dev/null 2>&1 || _src=$?
        fi

        if [ "$_rc" = "2" ] && [ -z "$_missing" ] && [ "$_src" = "$_srcwant" ]; then
            printf '  PASS  %-32s could not run [%s]; exit 2%s\n' \
                "$(basename "$d")" "$(printf '%s' "$_want" | tr '\n' ' ' | sed 's/ $//')" \
                "$([ "$_srcwant" = "2" ] && printf ', surface refused' || printf '')"
        else
            _fail=$((_fail + 1))
            printf '  FAIL  %-32s exit %s (want 2); unmarked codes [%s]; surface exit %s (want %s)\n' \
                "$(basename "$d")" "$_rc" "${_missing# }" "$_src" "$_srcwant"
            printf '%s\n' "$_out" | sed 's/^/          /' | head -10
        fi
        rm -rf "$_tmp"
    done

    # The evidence log is an artifact rather than a file in the tree, so it gets its
    # own cases: a clean log must pass, a dirty one must fail.
    for pair in "clean:0" "dirty:1"; do
        _lg="${pair%%:*}"; _want="${pair##*:}"
        _f="$FIXTURE_DIR/evidence/$_lg.log"
        if [ ! -f "$_f" ]; then continue; fi
        _cases=$((_cases + 1))
        _tmp="$(mktemp -d "${TMPDIR:-/tmp}/a2fix.XXXXXX")"
        cp -R "$FIXTURE_DIR/valid/." "$_tmp/"
        _out="$("$SELF" --root "$_tmp" --format tsv --evidence-log "$_f" 2>&1 || true)"
        _got="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-008" { n++ } END { if (n > 0) print 1; else print 0 }')"
        if [ "$_got" = "$_want" ]; then
            printf '  PASS  %-32s A2-008 fired: %s\n' "evidence log ($_lg)" "$_got"
        else
            _fail=$((_fail + 1))
            printf '  FAIL  %-32s expected fired=%s got %s\n' "evidence log ($_lg)" "$_want" "$_got"
            printf '%s\n' "$_out" | sed 's/^/          /' | head -10
        fi
        rm -rf "$_tmp"
    done

    printf '\n  %s exact-code cases, %s failed\n\n' "$_cases" "$_fail"

    _layout_test="$SELF_DIR/boundary/a2/test-boundary-fixtures.sh"
    if [ ! -f "$_layout_test" ]; then
        printf 'self-test: missing declaration-order harness %s\n' "$_layout_test" >&2
        exit 2
    fi
    _layout_rc=0
    bash "$_layout_test" || _layout_rc=$?

    if [ "$_fail" -ne 0 ] || [ "$_layout_rc" -ne 0 ]; then exit 1; fi
    exit 0
}

# ------------------------------------------------------------------------- driver

if [ "$MODE" = "selftest" ]; then run_self_test; fi

parse_simulation || true
parse_network_code || true
load_sizes || true
load_messages || true
load_simconfig || true

# The surface now spans both parsers, so printing it needs both to have run. A partial
# surface prints a fingerprint that is not the fingerprint of anything — and it would
# print it in exactly the situation where somebody is about to paste it into
# protocol-history.tsv.
if [ "$MODE" = "surface" ] || [ "$MODE" = "fingerprint" ]; then
    if [ -s "$UNABLE" ]; then
        printf 'check-simulation-boundary: the protocol surface cannot be computed.\n' >&2
        printf '  These rules could not run: %s\n' "$(LC_ALL=C sort -u "$UNABLE" | tr '\n' ' ')" >&2
        cut -f4 "$FINDINGS" | sed 's/^/  /' >&2
        exit 2
    fi
fi
if [ "$MODE" = "surface" ]; then protocol_surface; exit 0; fi
if [ "$MODE" = "fingerprint" ]; then
    printf 'protocol_version\t%s\n'     "$(const_value "$PROTOCOL_TYPE" "$PROTOCOL_VERSION_CONST")"
    printf 'surface_fingerprint\t%s\n'  "$(protocol_fingerprint)"
    printf 'golden_sha256\t%s\n'        "$(sha256_of "$A2/golden/protocol-vectors.tsv")"
    exit 0
fi

build_guid_index

check_forbidden_apis
check_sim_fields
check_network_prefabs
check_content_manifest
check_messages
check_duplicates
check_protocol_lock
check_evidence
check_feature_dod

report

if [ -s "$UNABLE" ]; then exit 2; fi
if [ -s "$FINDINGS" ]; then exit 1; fi
exit 0
