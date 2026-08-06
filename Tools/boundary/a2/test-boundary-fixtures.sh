#!/usr/bin/env bash
#
# test-boundary-fixtures.sh — the A2-006 assertions that set equality cannot make.
#
# `check-simulation-boundary.sh --self-test` asks one question of each fixture: did
# exactly the declared set of rule codes fire? That is the right question for most of
# them, and it is not enough for the §C8 SimulationConfig layout, because every one of
# the layout overlays answers it the same way — A2-006 — whether the canonicaliser is
# reading declaration order or throwing it away, whether it is normalising types or
# hashing whitespace, whether it excludes `const` or quietly counts it.
#
# rule-6h-simconfig-field-reordered is the case that makes the point. It swaps two
# fields and changes nothing else, so a canonicaliser that SORTED its fields — the way
# the constant and enum sections legitimately do — would emit a byte-identical section
# and A2-006 would stay silent. The self-test would report that as a fixture failure,
# which is correct but uninformative: it would say "a code did not fire", not "order is
# not in the fingerprint". This file says the second thing.
#
# So these are assertions about the SURFACE TEXT and the LAYOUT FINGERPRINT, not about
# which codes fired:
#
#   1  the repository's own section is well formed, and the fingerprint printed on it is
#      the one committed to golden/protocol-vectors.tsv, recomputed here from the
#      printed lines with shasum rather than taken from the gate
#   2  `const` and `static` are excluded, and a `const` still reaches the surface
#      through the constants section — the exclusion is a filter, not a deletion
#   3  a type is normalised before it is hashed, so reformatting is not a protocol change
#   4  every layout mutation moves the section AND the layout fingerprint, and all six
#      fingerprints are distinct — no mutation collides with another or with the baseline
#   5  reordering alone moves it, with an identical multiset of fields
#   6  reclassifying alone moves it, with an identical field list
#   7  every unsupported-syntax overlay refuses in all three ways: exit 2, a marked
#      A2-006 RULE COULD NOT RUN, and --print-surface exiting 2 rather than printing a
#      surface with a section silently missing
#   8  the restate-or-bump decision behaves as documented in protocol-history.tsv
#
# Usage:  Tools/boundary/a2/test-boundary-fixtures.sh
# Exit:   0 all assertions hold · 1 an assertion failed · 2 the harness could not run
#
# Portability: bash 3.2 (macOS system bash), POSIX awk, and either shasum or sha256sum.

set -eu

HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../../.." && pwd)"
GATE="$ROOT/Tools/check-simulation-boundary.sh"
FIX="$HERE/fixtures"
GOLD="$HERE/golden/protocol-vectors.tsv"

for p in "$GATE" "$FIX/valid" "$GOLD"; do
    if [ ! -e "$p" ]; then
        printf 'test-boundary-fixtures: missing %s\n' "$p" >&2
        exit 2
    fi
done

if command -v shasum >/dev/null 2>&1;      then sha_stdin() { shasum -a 256 | awk '{ print $1 }'; }
elif command -v sha256sum >/dev/null 2>&1; then sha_stdin() { sha256sum    | awk '{ print $1 }'; }
else printf 'test-boundary-fixtures: neither shasum nor sha256sum found.\n' >&2; exit 2
fi

WORK="$(mktemp -d "${TMPDIR:-/tmp}/a2cfgtest.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT INT TERM

CASES=0
FAILED=0

ok()   { CASES=$((CASES + 1)); printf '  PASS  %s\n' "$1"; }
bad()  { CASES=$((CASES + 1)); FAILED=$((FAILED + 1)); printf '  FAIL  %s\n' "$1"
         if [ $# -gt 1 ]; then printf '%s\n' "$2" | sed 's/^/          /'; fi; }
want() { if [ "$2" = "$3" ]; then ok "$1"; else bad "$1" "expected [$3] got [$2]"; fi; }
diff2() { if [ "$2" != "$3" ]; then ok "$1"; else bad "$1" "both sides are [$2]"; fi; }

# tree NAME — the valid fixture with overlay NAME applied, printed as a path. "" is the
# valid tree untouched. Each call gets its own directory so nothing leaks between cases.
tree() {
    _d="$WORK/t$CASES.$RANDOM"
    mkdir -p "$_d"
    cp -R "$FIX/valid/." "$_d/"
    if [ -n "$1" ]; then cp -R "$FIX/$1/." "$_d/"; fi
    rm -f "$_d/EXPECT" "$_d/SURFACE_REFUSED"
    printf '%s' "$_d"
}

# section TREE — the simconfig section of a tree's canonical surface.
section() { "$GATE" --root "$1" --print-surface 2>/dev/null | awk '/^simconfig /'; }
# body TREE — its per-field lines only, without the header that carries the fingerprint.
body()    { section "$1" | awk '/\[/'; }
# layout_fp TREE — the fingerprint the header advertises.
layout_fp() { section "$1" | awk '/layout=/ { sub(/^.*layout=/, "", $0); print; exit }'; }

printf '\nA2-006 — the §C8 SimulationConfig layout\n\n'
printf '  Assertions about the surface text and the layout fingerprint. --self-test asks\n'
printf '  whether the right code fired; these ask whether it fired for the right reason.\n\n'

# ---------------------------------------------------------------- 1. the repository

printf '  repository\n'

REPO_SEC="$WORK/repo-section.txt"
if ! "$GATE" --print-surface > "$WORK/repo-surface.txt" 2>"$WORK/repo-surface.err"; then
    bad "repository surface prints" "$(cat "$WORK/repo-surface.err")"
else
    ok "repository surface prints"
fi
awk '/^simconfig /' "$WORK/repo-surface.txt" > "$REPO_SEC" || true

_hdr="$(awk '/layout=/ { print $3; exit }' "$REPO_SEC")"
_rows="$(awk '/\[/' "$REPO_SEC" | wc -l | tr -d ' ')"
if [ -z "$_hdr" ]; then
    bad "repository section has a header" "no `simconfig <type> <n> layout=<fp>` line"
else
    want "header count matches the field lines" "$_rows" "$_hdr"
fi

# Recompute the canonical text from the PRINTED lines and hash it here. The gate builds
# the canonical string and the surface lines in one pass, so this is the only place the
# two are derived independently and compared — and it compares against the committed
# golden row rather than against the gate, so a stale commit fails.
_canon="$(awk '
    /layout=/ { printf "simconfig|%s", $2; next }
    /\[/      { printf "|%d:%s:%s:%s", ++i, $3, $4, $5 }
    END       { printf "\n" }' "$REPO_SEC")"
_recomputed="$(printf '%s' "$_canon" | sha_stdin | cut -c1-16)"
_committed="$(awk -F'\t' '$2 == "SimulationConfigLayout" { print $3; exit }' "$GOLD")"
_committed_in="$(awk -F'\t' '$2 == "SimulationConfigLayout" { print $4; exit }' "$GOLD")"
want "printed layout rehashes to the committed golden" "$_recomputed" "$_committed"
want "printed layout equals the committed inputs"      "$_canon"      "$_committed_in"

_advertised="$(awk '/layout=/ { sub(/^.*layout=/, "", $0); print; exit }' "$REPO_SEC")"
want "header fingerprint equals the recomputed one" "$_advertised" "$_recomputed"

# Every field line must be exactly five whitespace-separated tokens. A type that
# survived normalisation with a space in it would land here as six, and the gate is
# supposed to have refused it long before.
_illformed="$(awk '/\[/ && NF != 5 { printf "%s / ", $0 }' "$REPO_SEC")"
want "every field line is well formed" "${_illformed:-none}" "none"

# ---------------------------------------------------------------- 2. the valid tree

printf '\n  fixture baseline\n'

VALID="$(tree "")"
section "$VALID" > "$WORK/valid-section.txt"
body    "$VALID" > "$WORK/valid-body.txt"
VALID_FP="$(layout_fp "$VALID")"

want "baseline layout has five fields" \
     "$(wc -l < "$WORK/valid-body.txt" | tr -d ' ')" "5"

# const and static are not per-instance state, so they are not in the struct §C8 freezes.
_leak="$(awk '/LayoutVersion|DefaultTickRate/ { printf "%s / ", $0 }' "$WORK/valid-section.txt")"
want "const and static are excluded from the layout" "${_leak:-none}" "none"

# ...but excluding them from the LAYOUT must not delete them from the SURFACE. A const
# is a compile-time constant and belongs in the constants section; if the exclusion also
# lost it there, changing it would become free.
if "$GATE" --root "$VALID" --print-surface 2>/dev/null | grep -q '^const SimulationConfig\.LayoutVersion='; then
    ok "an excluded const still reaches the constants section"
else
    bad "an excluded const still reaches the constants section" \
        "the layout filter deleted it from the surface entirely"
fi

# Normalisation: the fixture declares `IReadOnlyList< int >` and uses the full
# `[SimFieldAttribute( SimFieldClass . SimConfig )]` spelling on purpose.
if grep -q 'IReadOnlyList<int>' "$WORK/valid-body.txt" && ! grep -q 'IReadOnlyList< int >' "$WORK/valid-body.txt"; then
    ok "a type is normalised before it is hashed"
else
    bad "a type is normalised before it is hashed" "$(cat "$WORK/valid-body.txt")"
fi
if grep -q 'SimFieldClass.SimConfig byte MovementSubsteps' "$WORK/valid-body.txt" &&
   ! grep -q 'SimFieldClass \. SimConfig' "$WORK/valid-body.txt"; then
    ok "the relevant SimField classification is normalised before it is hashed"
else
    bad "the relevant SimField classification is normalised before it is hashed" \
        "$(cat "$WORK/valid-body.txt")"
fi

# --------------------------------------------------------- 3. the layout mutations

printf '\n  layout mutations move the fingerprint\n'

printf '%s\n' "$VALID_FP" > "$WORK/fps.txt"

for m in rule-6f-simconfig-field-added \
         rule-6g-simconfig-field-removed \
         rule-6h-simconfig-field-reordered \
         rule-6i-simconfig-field-retyped \
         rule-6j-simconfig-classification-changed; do
    _t="$(tree "$m")"
    section "$_t" > "$WORK/$m.section"
    body    "$_t" > "$WORK/$m.body"
    _fp="$(layout_fp "$_t")"
    printf '%s\n' "$_fp" >> "$WORK/fps.txt"

    if cmp -s "$WORK/valid-body.txt" "$WORK/$m.body"; then
        bad "$m moves the section" "the section is byte-identical to the baseline"
    else
        ok "$m moves the section"
    fi
    diff2 "$m moves the layout fingerprint" "$_fp" "$VALID_FP"
    rm -rf "$_t"
done

_dupes="$(LC_ALL=C sort "$WORK/fps.txt" | uniq -d | tr '\n' ' ')"
want "all six layout fingerprints are distinct" "${_dupes:-none}" "none"

# ------------------------------------------- 4. reorder and reclassify, specifically

printf '\n  what each mutation proves\n'

# Reorder: identical multiset of (classification, type, name), different section. This
# is the assertion that the section is emitted in declaration order and never sorted.
_vm="$(awk '{ print $3, $4, $5 }' "$WORK/valid-body.txt" | LC_ALL=C sort | sha_stdin)"
_hm="$(awk '{ print $3, $4, $5 }' "$WORK/rule-6h-simconfig-field-reordered.body" | LC_ALL=C sort | sha_stdin)"
want "reorder keeps the multiset of fields identical" "$_hm" "$_vm"
if cmp -s "$WORK/valid-body.txt" "$WORK/rule-6h-simconfig-field-reordered.body"; then
    bad "reorder still moves the section" "declaration order is not in the fingerprint"
else
    ok "reorder still moves the section"
fi

# Reclassify: mask the classification token and the two sections must coincide, so the
# only thing that moved is the §C6 claim about the field.
_mask() { sed 's/SimFieldClass\.[A-Za-z_][A-Za-z0-9_]*/CLASS/' "$1" | sha_stdin; }
want "reclassify changes nothing but the classification" \
     "$(_mask "$WORK/rule-6j-simconfig-classification-changed.body")" \
     "$(_mask "$WORK/valid-body.txt")"
if cmp -s "$WORK/valid-body.txt" "$WORK/rule-6j-simconfig-classification-changed.body"; then
    bad "reclassify still moves the section" "the classification is not in the fingerprint"
else
    ok "reclassify still moves the section"
fi

want "add makes the layout six fields" \
     "$(wc -l < "$WORK/rule-6f-simconfig-field-added.body" | tr -d ' ')" "6"
want "remove makes the layout four fields" \
     "$(wc -l < "$WORK/rule-6g-simconfig-field-removed.body" | tr -d ' ')" "4"
want "retype changes the type token only" \
     "$(awk '$5 == "TickRate" { print $4 }' "$WORK/rule-6i-simconfig-field-retyped.body")" "uint"

# ------------------------------------------------- 5. unsupported syntax fails closed

printf '\n  unsupported syntax fails closed\n'

for u in unable-7-simconfig-type-missing \
         unable-8-simconfig-multi-declarator \
         unable-9-simconfig-tuple-field \
         unable-10-simconfig-partial \
         unable-11-simconfig-preprocessor \
         unable-12-simconfig-fixed-buffer; do
    _t="$(tree "$u")"
    _rc=0
    _out="$("$GATE" --root "$_t" --format tsv 2>&1)" || _rc=$?
    _marked="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /RULE COULD NOT RUN/ { n++ } END { print n + 0 }')"
    _src=0
    "$GATE" --root "$_t" --print-surface >/dev/null 2>&1 || _src=$?

    if [ "$_rc" = "2" ] && [ "$_marked" -ge 1 ] && [ "$_src" = "2" ]; then
        ok "$u refuses (exit 2, marked A2-006, no surface)"
    else
        bad "$u refuses (exit 2, marked A2-006, no surface)" \
            "gate exit $_rc (want 2); marked A2-006 unable lines $_marked (want >=1); surface exit $_src (want 2)"
    fi
    rm -rf "$_t"
done

# A refusal must not be reachable by accident from the baseline: the valid tree prints a
# surface. Without this, every assertion above would also pass if the gate refused
# everything.
_src=0
"$GATE" --root "$VALID" --print-surface >/dev/null 2>&1 || _src=$?
want "the baseline still prints a surface" "$_src" "0"

# ---------------------------------------------------- 6. the restate-or-bump decision

printf '\n  the restate-or-bump decision\n'

_t="$(tree rule-6m-simconfig-restated-at-same-version)"
_rc=0
"$GATE" --root "$_t" --format tsv >/dev/null 2>&1 || _rc=$?
if [ "$_rc" = "0" ]; then
    ok "a restatement at an unshipped version is accepted (rule-6m)"
else
    bad "a restatement at an unshipped version is accepted (rule-6m)" \
        "exit $_rc — the documented decision in protocol-history.tsv no longer matches the gate"
fi
rm -rf "$_t"

_t="$(tree rule-6n-simconfig-bumped-goldens-frozen)"
_rc=0
_out="$("$GATE" --root "$_t" --format tsv 2>&1)" || _rc=$?
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" { n++ } END { print n + 0 }')"
if [ "$_rc" = "1" ] && [ "$_n" -ge 1 ]; then
    ok "a bump that records nothing is still a finding (rule-6n)"
else
    bad "a bump that records nothing is still a finding (rule-6n)" \
        "exit $_rc (want 1), A2-006 findings $_n (want >=1)"
fi
rm -rf "$_t"

# ------------------------------------------------- 7. state-struct size, R23bis
#
# Both new fixtures fire A2-006, and so does every overlay that touches a const, so set
# equality cannot tell them apart. These assert the MESSAGE — the only way to know the
# rule fired for the reason the fixture plants rather than for the fingerprint drift the
# same edit also causes.

printf '\n  state-struct size and framing (R23bis)\n'

_t="$(tree rule-6s-state-struct-size-not-literal)"
_out="$("$GATE" --root "$_t" --format tsv 2>&1 || true)"
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /not an integer literal/ { n++ } END { print n + 0 }')"
want "a non-literal size const is refused by name (rule-6s)" "$_n" "1"
# And it must name the struct it stopped governing: "the rule could not run" is only
# useful when it says on what.
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /stops governing DemoHealthState/ { n++ } END { print n + 0 }')"
want "the refusal names the struct it stopped governing (rule-6s)" "$_n" "1"
rm -rf "$_t"

_t="$(tree rule-6t-state-struct-header-framing-unaccounted)"
_out="$("$GATE" --root "$_t" --format tsv 2>&1 || true)"
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /plus 2 of framing \(header\) = 14, but DemoHealthStateCodec.ByteSize is 12/ { n++ } END { print n + 0 }')"
want "declared header framing is added to the packed size (rule-6t)" "$_n" "1"
rm -rf "$_t"

# The converse, and the assertion that stops rule-6t from passing for a lazy reason: the
# VALID tree declares framing 'none' for the same struct and must stay silent about size.
# Without this, a rule that added the header unconditionally would pass rule-6t and break
# every headerless codec in the repository.
_n="$("$GATE" --root "$VALID" --format tsv 2>&1 | awk -F'\t' '$1 == "A2-006" && $4 ~ /of framing/ { n++ } END { print n + 0 }')"
want "framing 'none' adds nothing (valid tree)" "$_n" "0"

# ------------------------------- 8. fixed-capacity array fields (C5 milestone 5)
#
# Both fixtures fire A2-006 and so does any overlay that adds a field, so set equality
# cannot distinguish them — and here it matters more than usual, because BOTH of these
# fired A2-006 on the PRE-CHANGE checker too, for the wrong reason: it billed every array
# as an unknown type and refused. The message is the whole difference between "the rule
# ran and disagreed" and "the rule could not run", so the message is what is asserted.

printf '\n  fixed-capacity array fields (C5 milestone 5)\n'

_t="$(tree rule-6u-state-array-width-wrong)"
_out="$("$GATE" --root "$_t" --format tsv 2>&1 || true)"
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /DemoHealthState packs to 44 bytes/ { n++ } END { print n + 0 }')"
want "a wrongly declared array width moves the packed size (rule-6u)" "$_n" "1"
# ...and it must be the ARITHMETIC that fired, not the old unknown-type refusal.
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /no declared size in codec-sizes/ { n++ } END { print n + 0 }')"
want "a declared array width is not reported as unknown (rule-6u)" "$_n" "0"
rm -rf "$_t"

_t="$(tree rule-6v-state-array-undeclared)"
_out="$("$GATE" --root "$_t" --format tsv 2>&1 || true)"
_n="$(printf '%s\n' "$_out" | awk -F'\t' '$1 == "A2-006" && $4 ~ /field of type ulong\[\] with no declared size/ { n++ } END { print n + 0 }')"
want "an undeclared array width still refuses by name (rule-6v)" "$_n" "1"
rm -rf "$_t"

# The converse, and the assertion that stops the widening from passing for a lazy reason:
# the VALID tree has no state_array rows and no array fields, so nothing may be billed
# from that table. A rule that defaulted an undeclared field to some width would pass
# rule-6u while silently sizing every future array wrong.
_n="$("$GATE" --root "$VALID" --format tsv 2>&1 | awk -F'\t' '$1 == "A2-006" && $4 ~ /packs to/ { n++ } END { print n + 0 }')"
want "no array rows, no size disagreement (valid tree)" "$_n" "0"

rm -rf "$VALID"

# The third condition of the restatement rule — "nothing under Assets/ changed in the
# same commit" — is a property of a DIFF, not of a tree, and this harness only ever sees
# a tree. It is deliberately not faked here: `git diff HEAD -- Assets/Scripts/Simulation`
# would report clean in this repository because that directory is still UNTRACKED, so
# the check would be a green tick that means nothing. Reviewing the commit is the check.

printf '\n  %s assertions, %s failed\n\n' "$CASES" "$FAILED"
if [ "$FAILED" -ne 0 ]; then exit 1; fi
exit 0
