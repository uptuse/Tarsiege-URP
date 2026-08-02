#!/usr/bin/env bash
#
# check-server-strip.sh — the §C1 dedicated-server stripping gate, host-portable half.
#
# §C1 makes a claim that nothing in this repository currently checks:
#
#     "Networking → Presentation is forbidden, or dedicated-server stripping stays a
#      convention rather than compiler-enforced architecture."
#
# It is a convention. This script is the check that turns it back into architecture, and
# on the tree as it stands it FAILS — see server-strip-baseline.tsv for the exact set of
# violations that exist today and the note above each one explaining why it is there.
#
# NO UNITY, NO BUILD, NO LINUX. asmdefs are JSON and sources are text, so all three of
# this script's rule kinds run on any developer machine in under a second. That is the
# entire argument for writing it now rather than after a server build exists: the
# architectural half of dedicated-server stripping is provable today, and only the ELF
# half — Tools/release/verify-server-elf.sh — needs an artifact and a Linux host.
#
# RATCHETED, following Tools/boundary exactly. .github/workflows/boundary.yml states the
# reasoning for that tool and it applies unchanged here: "It fails only on debt ABOVE
# baseline.json, so it is safe to make required today against the existing pile: it
# blocks new violations, never the old ones." A gate that fails on day one is a gate
# somebody disables on day two.
#
# FAIL-CLOSED. A missing policy table, an unparseable asmdef, a regex that will not
# compile, a missing rg — each exits 2 under the RULE COULD NOT RUN marker, never 0. The
# failure mode this class of tool is most exposed to is not a wrong answer; it is a rule
# that stopped running and kept reporting OK.
#
# Exit codes:  0  every rule ran; no finding above the baseline
#              1  findings above the baseline
#              2  a rule could not run (missing input, malformed data, missing tool)
#
# Usage:
#   check-server-strip.sh [options]
#     --root DIR         analyse this tree (default: the repository this script is in)
#     --scan DIR         subtree holding the assemblies to police, relative to --root.
#                        Default `Assets`. DELIBERATELY NOT the whole tree: Unity's
#                        Library/PackageCache holds hundreds of third-party asmdefs whose
#                        internal edges we neither own nor can change, and folding them
#                        into the closure would report Cinemachine's dependency on URP as
#                        a Tarsiege violation. The scope is printed on every run so the
#                        narrowing is visible rather than assumed.
#     --policy FILE      policy table (default: alongside this script)
#     --baseline FILE    accepted existing debt (default: alongside this script)
#     --assemblies       run only the asmdef reference rules
#     --symbols          run only the source symbol rules
#     --local-only       run only the §C14 Local-only stripping rule
#     --format text|tsv|github
#     --write-baseline   print a baseline table matching the current tree, to stdout.
#                        NEVER writes the file: regenerating a baseline must be a
#                        deliberate redirect that shows up in a diff, because a tool that
#                        silently rewrites its own baseline has no baseline.
#     --no-baseline      ignore the baseline; report every violation. This is the honest
#                        view and the one to read first.

set -u
set -o pipefail

usage() {
  echo "usage: $0 [--root DIR] [--scan DIR] [--policy FILE] [--baseline FILE]" >&2
  echo "          [--assemblies]" >&2
  echo "          [--symbols] [--local-only] [--format text|tsv|github]" >&2
  echo "          [--write-baseline] [--no-baseline]" >&2
}

script_dir="$(cd "$(dirname "$0")" && pwd -P)"
root=""
policy="$script_dir/server-strip-policy.tsv"
scan="Assets"
baseline="$script_dir/server-strip-baseline.tsv"
format="text"
use_baseline=true
write_baseline=false
only=""

CANNOT_RUN_MARKER="RULE COULD NOT RUN"

while (($# > 0)); do
  case "$1" in
    --root)     (($# >= 2)) || { usage; exit 64; }; root="$2"; shift 2 ;;
    --scan)     (($# >= 2)) || { usage; exit 64; }; scan="$2"; shift 2 ;;
    --policy)   (($# >= 2)) || { usage; exit 64; }; policy="$2"; shift 2 ;;
    --baseline) (($# >= 2)) || { usage; exit 64; }; baseline="$2"; shift 2 ;;
    --format)   (($# >= 2)) || { usage; exit 64; }; format="$2"; shift 2 ;;
    --assemblies) [[ -z "$only" ]] || { usage; exit 64; }; only="ref"; shift ;;
    --symbols)    [[ -z "$only" ]] || { usage; exit 64; }; only="sym"; shift ;;
    --local-only) [[ -z "$only" ]] || { usage; exit 64; }; only="dod"; shift ;;
    --write-baseline) write_baseline=true; use_baseline=false; shift ;;
    --no-baseline)    use_baseline=false; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "unknown argument: $1" >&2; usage; exit 64 ;;
  esac
done

case "$format" in text|tsv|github) ;; *) usage; exit 64 ;; esac

if [[ -z "$root" ]]; then
  root="$(cd "$script_dir/../.." && pwd -P)"
fi
[[ -d "$root" ]] || { echo "$CANNOT_RUN_MARKER: root not a directory: $root" >&2; exit 2; }
scan_dir="$root/$scan"
[[ -d "$scan_dir" ]] || {
  echo "$CANNOT_RUN_MARKER: scan directory not found: $scan_dir" >&2; exit 2; }
[[ -f "$policy" ]] || { echo "$CANNOT_RUN_MARKER: policy table not found: $policy" >&2; exit 2; }
if [[ "$use_baseline" == true && ! -f "$baseline" ]]; then
  echo "$CANNOT_RUN_MARKER: baseline table not found: $baseline" >&2
  echo "  Use --no-baseline for a deliberate zero-violation scan; a missing ratchet" >&2
  echo "  baseline is not permission to silently change the meaning of the default gate." >&2
  exit 2
fi

# Tool presence is checked up front, not at the call site, so a missing tool is a refusal
# rather than a rule that quietly matched nothing. check-simulation-boundary.sh refuses to
# fall back from rg to grep for the same reason.
command -v python3 >/dev/null 2>&1 || {
  echo "$CANNOT_RUN_MARKER: python3 not found; asmdefs are JSON and this gate parses them" >&2
  exit 2
}

findings_file="$(mktemp)" || exit 2
records_file="$(mktemp)" || exit 2
trap 'rm -f "$findings_file" "$records_file"' EXIT

# finding: rule_id, subject, locus, message
emit() {
  printf '%s\t%s\t%s\t%s\n' "$1" "$2" "$3" "$4" >> "$findings_file"
}
record() {
  printf '%s\t%s\t%s\t%s\n' "$1" "$2" "$3" "$4" >> "$records_file"
}

# ---------------------------------------------------------------------------------
# Policy table. Read once, in the repository's TSV dialect.
# ---------------------------------------------------------------------------------
POLICY_HEADER="rule_id	kind	subject	value	severity	contract	note"

policy_rows() {
  # Strips comments and blanks, validates the header, and enforces the column count.
  awk -F'\t' -v header="$POLICY_HEADER" -v marker="$CANNOT_RUN_MARKER" -v path="$policy" '
    /^#/ || /^[[:space:]]*$/ { next }
    !seen {
      if ($0 != header) {
        printf "%s: %s: header drifted\n  expected: %s\n  found:    %s\n",
               marker, path, header, $0 > "/dev/stderr"
        exit 2
      }
      seen = 1
      next
    }
    NF != 7 {
      printf "%s: %s:%d: expected 7 columns, found %d\n", marker, path, NR, NF > "/dev/stderr"
      exit 2
    }
    {
      for (i = 1; i <= NF; i++) if ($i == "") {
        printf "%s: %s:%d: empty column %d\n", marker, path, NR, i > "/dev/stderr"
        bad = 1
      }
      if ($2 !~ /^(forbidden-ref|forbidden-transitive|forbidden-symbol|elf-forbidden-lib)$/) {
        printf "%s: %s:%d: unknown rule kind %s\n", marker, path, NR, $2 > "/dev/stderr"
        bad = 1
      }
      if ($5 != "fail" && $5 != "record") {
        printf "%s: %s:%d: severity must be fail or record, got %s\n", marker, path, NR, $5 > "/dev/stderr"
        bad = 1
      }
      if (id[$1]++) {
        printf "%s: %s:%d: duplicate rule_id %s\n", marker, path, NR, $1 > "/dev/stderr"
        bad = 1
      }
      rows++
      print
    }
    END {
      if (!seen) {
        printf "%s: %s: no header row\n", marker, path > "/dev/stderr"
        exit 2
      }
      if (seen && rows == 0) {
        printf "%s: %s: header present, no data rows\n", marker, path > "/dev/stderr"
        bad = 1
      }
      if (bad) exit 2
    }
  ' "$policy"
}

policy_data="$(policy_rows)" || exit 2
[[ -n "$policy_data" ]] || { echo "$CANNOT_RUN_MARKER: $policy: no data rows" >&2; exit 2; }

# ---------------------------------------------------------------------------------
# The assembly graph. Built once from every .asmdef under the tree.
#
# Emits one line per edge: `<assembly>\t<direct|transitive>\t<referenced>\t<via>`.
# Unity resolves references by name or by GUID (`GUID:xxxx`); both are handled, because a
# tree that uses GUID references would otherwise produce an empty graph and a green tick,
# which is the exact fail-open this script exists to avoid.
# ---------------------------------------------------------------------------------
build_graph() {
  python3 - "$scan_dir" <<'PYTHON'
import json, sys
from pathlib import Path

root = Path(sys.argv[1])
by_name, by_guid, refs = {}, {}, {}

# utf-8-sig, not utf-8. Unity writes some asmdefs with a BOM — several in
# Library/PackageCache do — and json.loads rejects one with a message about column 1
# that reads like a corrupt file rather than an encoding detail.
asmdefs = sorted(root.rglob("*.asmdef"))
if not asmdefs:
    print(f"RULE COULD NOT RUN: no .asmdef found under {root}; the assembly graph "
          "would be empty and every reference rule would pass for the wrong reason",
          file=sys.stderr)
    sys.exit(2)

for path in asmdefs:
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError) as exc:
        print(f"RULE COULD NOT RUN: {path}: {exc}", file=sys.stderr)
        sys.exit(2)
    name = data.get("name")
    if not name:
        print(f"RULE COULD NOT RUN: {path}: asmdef has no name", file=sys.stderr)
        sys.exit(2)
    if name in by_name:
        print(f"RULE COULD NOT RUN: duplicate assembly name {name}: "
              f"{by_name[name]} and {path}", file=sys.stderr)
        sys.exit(2)
    raw_refs = data.get("references") or []
    if not isinstance(raw_refs, list) or not all(isinstance(r, str) for r in raw_refs):
        print(f"RULE COULD NOT RUN: {path}: references must be an array of strings",
              file=sys.stderr)
        sys.exit(2)
    by_name[name] = path
    refs[name] = list(raw_refs)
    meta = path.with_suffix(path.suffix + ".meta")
    if meta.exists():
        for line in meta.read_text(encoding="utf-8", errors="replace").splitlines():
            if line.strip().startswith("guid:"):
                guid = line.split(":", 1)[1].strip()
                if guid in by_guid and by_guid[guid] != name:
                    print(f"RULE COULD NOT RUN: duplicate asmdef guid {guid}: "
                          f"{by_guid[guid]} and {name}", file=sys.stderr)
                    sys.exit(2)
                by_guid[guid] = name
                break

def resolve(ref: str) -> str:
    if ref.startswith("GUID:"):
        guid = ref[5:]
        if guid not in by_guid:
            print(f"RULE COULD NOT RUN: unresolved asmdef GUID reference {ref}; "
                  "the graph cannot prove which assembly is reached", file=sys.stderr)
            sys.exit(2)
        return by_guid[guid]
    return ref

# Node list first. An assembly with no references emits no edges, so existence cannot be
# inferred from the edge list — and Tarsiege.Simulation, which references nothing, is
# exactly that case. Testing existence against edges would have reported the tree's
# best-behaved assembly as missing.
for name in sorted(refs):
    print(f"{name}\tnode\t-\t-")

# Direct edges.
edges = {name: [resolve(r) for r in rs] for name, rs in refs.items()}
for name, targets in sorted(edges.items()):
    for t in targets:
        print(f"{name}\tdirect\t{t}\t-")

# Transitive closure, breadth-first, recording the first hop that reached each target so
# the finding can say HOW the edge exists rather than merely that it does.
for name in sorted(edges):
    seen = {name}
    frontier = [(t, t) for t in edges.get(name, [])]
    for t, _ in frontier:
        seen.add(t)
    while frontier:
        nxt = []
        for target, via in frontier:
            for t in edges.get(target, []):
                if t in seen:
                    continue
                seen.add(t)
                print(f"{name}\ttransitive\t{t}\t{via}")
                nxt.append((t, via))
        frontier = nxt
PYTHON
}

graph="$(build_graph)" || exit 2

# Source files per assembly: everything under the asmdef's own directory tree that is not
# claimed by a nested asmdef. That is Unity's own rule, and getting it wrong in the
# permissive direction would attribute another assembly's files to this one.
assembly_dir() {
  python3 - "$scan_dir" "$1" <<'PYTHON'
import json, sys
from pathlib import Path
root, want = Path(sys.argv[1]), sys.argv[2]
for path in sorted(root.rglob("*.asmdef")):
    try:
        if json.loads(path.read_text(encoding="utf-8-sig")).get("name") == want:
            print(path.parent)
            break
    except (OSError, json.JSONDecodeError):
        continue
PYTHON
}

assembly_sources() {
  local asm="$1" dir
  dir="$(assembly_dir "$asm")"
  [[ -n "$dir" && -d "$dir" ]] || return 1
  python3 - "$dir" <<'PYTHON'
import sys
from pathlib import Path
top = Path(sys.argv[1])
nested = {p.parent for p in top.rglob("*.asmdef") if p.parent != top}
for cs in sorted(top.rglob("*.cs")):
    if any(parent in nested for parent in cs.parents):
        continue
    print(cs)
PYTHON
}

# ---------------------------------------------------------------------------------
# Rule kinds
# ---------------------------------------------------------------------------------

matches_value() {
  # Exact, or prefix when the declared value ends in '*'.
  local declared="$1" actual="$2"
  if [[ "$declared" == *'*' ]]; then
    [[ "$actual" == "${declared%\*}"* ]]
  else
    [[ "$declared" == "$actual" ]]
  fi
}

run_ref_rules() {
  local kind_wanted="$1"
  while IFS=$'\t' read -r rule_id kind subject value severity _contract _note; do
    [[ "$kind" == "$kind_wanted" ]] || continue
    local want_direct="direct"
    [[ "$kind" == "forbidden-transitive" ]] && want_direct="transitive"

    local hit=0
    while IFS=$'\t' read -r asm edge target via; do
      [[ "$asm" == "$subject" ]] || continue
      [[ "$edge" == "$want_direct" ]] || continue   # 'node' lines never match
      matches_value "$value" "$target" || continue
      hit=1
      local where="$subject.asmdef"
      local msg="references $target"
      [[ "$edge" == "transitive" ]] && msg="reaches $target via $via"
      if [[ "$severity" == "record" ]]; then
        record "$rule_id" "$subject" "$where" "$msg"
      else
        emit "$rule_id" "$subject" "$where" "$msg"
      fi
    done <<< "$graph"

    # A rule whose subject assembly does not exist has not passed — it did not run. This
    # is the difference between "Tarsiege.Presentation is clean" and "Tarsiege.
    # Presentation does not exist yet", and §C1's diagram contains two assemblies
    # (Tarsiege.Presentation, Tarsiege.Simulation.Unity) that are in the design and not in
    # the tree.
    if ! grep -qF "$(printf '%s\tnode' "$subject")" <<< "$graph"; then
      echo "$CANNOT_RUN_MARKER: $rule_id: assembly '$subject' not found in the tree." >&2
      echo "  §C1's assembly table names Tarsiege.Presentation and Tarsiege.Simulation.Unity;" >&2
      echo "  neither exists yet. A rule against an absent assembly is not a rule that passed." >&2
      return 2
    fi
    : "$hit"
  done <<< "$policy_data"
  return 0
}

run_symbol_rules() {
  local status=0
  while IFS=$'\t' read -r rule_id kind subject value severity _contract _note; do
    [[ "$kind" == "forbidden-symbol" ]] || continue

    local sources
    if ! sources="$(assembly_sources "$subject")"; then
      echo "$CANNOT_RUN_MARKER: $rule_id: no source directory for assembly '$subject'" >&2
      status=2
      continue
    fi
    [[ -n "$sources" ]] || {
      echo "$CANNOT_RUN_MARKER: $rule_id: assembly '$subject' has no .cs files" >&2
      status=2
      continue
    }

    # A regex that will not compile is a rule that cannot run, and it must say so rather
    # than matching nothing. This is the unable-* half of the boundary lint's self-test,
    # applied here.
    printf '%s\n' "" | grep -E -- "$value" >/dev/null 2>&1
    regex_status=$?
    if ((regex_status > 1)); then
      echo "$CANNOT_RUN_MARKER: $rule_id: regex will not compile: $value" >&2
      status=2
      continue
    fi

    while IFS= read -r src; do
      # Comment lines are excluded before matching. A rule that fires on the sentence
      # explaining why the coupling exists teaches people to delete the explanation.
      local hits
      hits="$(grep -nE -- "$value" "$src" 2>/dev/null \
              | grep -vE '^[0-9]+:[[:space:]]*(//|\*|/\*)' || true)"
      [[ -n "$hits" ]] || continue
      while IFS= read -r hit; do
        local lineno="${hit%%:*}"
        local rel="${src#"$root"/}"
        if [[ "$severity" == "record" ]]; then
          record "$rule_id" "$subject" "$rel:$lineno" "matches /$value/"
        else
          emit "$rule_id" "$subject" "$rel:$lineno" "matches /$value/"
        fi
      done <<< "$hits"
    done <<< "$sources"
  done <<< "$policy_data"
  return "$status"
}

# §C14's Local-only clause: "it is stripped or provably inert on the dedicated server."
# The table that would answer it per feature is F1's feature-dod.tsv, which does not
# exist. This rule refuses rather than passing — an unanswered §C14 item is a failing
# state, not deferred debt, and that is the section's own wording.
run_local_only_rule() {
  local dod="$root/Tools/boundary/a2/feature-dod.tsv"
  if [[ ! -f "$dod" ]]; then
    echo "$CANNOT_RUN_MARKER: R2-DOD-001: $dod not found." >&2
    echo "  §C14 requires every Local-only feature to answer 'is it stripped or provably" >&2
    echo "  inert on the dedicated server'. F1 owns that table and it does not exist yet," >&2
    echo "  so this rule cannot run. It is not passing." >&2
    return 2
  fi
  # When F1 lands, the rule is: every row classified Local-only answers the stripping
  # item, and the answer names either a define, an asmdef platform exclusion, or a test.
  awk -F'\t' '
    /^#/ || /^[[:space:]]*$/ { next }
    !seen { seen = 1; for (i = 1; i <= NF; i++) col[$i] = i; next }
    $col["classification"] == "Local-only" && $col["server_stripped"] == "" {
      printf "R2-DOD-001\t%s\t%s\tLocal-only feature does not answer the §C14 stripping item\n",
             $1, FILENAME
    }
  ' "$dod" >> "$findings_file"
  return 0
}

# ---------------------------------------------------------------------------------
# Run
# ---------------------------------------------------------------------------------
cannot_run=0

if [[ -z "$only" || "$only" == "ref" ]]; then
  run_ref_rules "forbidden-ref"        || cannot_run=1
  run_ref_rules "forbidden-transitive" || cannot_run=1
fi
if [[ -z "$only" || "$only" == "sym" ]]; then
  run_symbol_rules || cannot_run=1
fi
if [[ "$only" == "dod" ]]; then
  run_local_only_rule || cannot_run=1
fi

((cannot_run == 0)) || exit 2

sort -o "$findings_file" "$findings_file" 2>/dev/null || true
sort -o "$records_file" "$records_file" 2>/dev/null || true

# ---------------------------------------------------------------------------------
# Baseline comparison — BY COUNT PER (rule, assembly, file), never by line number.
#
# Tools/boundary/baseline.json records `{file: {SIM001: 2}}` and Tools/boundary/a2/
# evidence-baseline.tsv records `severity, max_count, pattern`. Both are counts, and for
# the same reason: a line-anchored baseline stops matching the moment somebody adds an
# import above the violation, and a ratchet that resets itself on unrelated edits is a
# ratchet that only ever moves up. Detail output keeps the line numbers, because that is
# what a person needs to go and fix it; the COMPARISON does not.
# ---------------------------------------------------------------------------------
counts_file="$(mktemp)" || exit 2
trap 'rm -f "$findings_file" "$records_file" "$counts_file" "${accepted:-}"' EXIT

# rule_id, subject, file  ->  count
awk -F'\t' '{ split($3, p, ":"); key = $1 "\t" $2 "\t" p[1]; n[key]++ }
     END { for (k in n) print k "\t" n[k] }' "$findings_file" | sort > "$counts_file"

if [[ "$write_baseline" == true ]]; then
  echo "# server-strip-baseline.tsv — accepted §C1 stripping debt."
  echo "#"
  echo "# GENERATED by check-server-strip.sh --write-baseline, and never written by it."
  echo "# A tool that rewrites its own baseline has no baseline."
  echo "#"
  echo "# Every row is a count of docs/MULTIPLAYER_DESIGN.md §C1 violations that exist in"
  echo "# the tree today, per rule, per assembly, per file. The gate fails on anything"
  echo "# ABOVE these counts, which makes it safe to require immediately — the same"
  echo "# argument .github/workflows/boundary.yml makes for Tools/boundary/baseline.json:"
  echo "# \"it blocks new violations, never the old ones.\""
  echo "#"
  echo "# Counts, not line numbers, matching Tools/boundary/baseline.json. A line-anchored"
  echo "# baseline stops matching when an unrelated edit shifts the file, and a ratchet"
  echo "# that resets itself is a ratchet that only moves up."
  echo "#"
  echo "# THE WHOLE OF THIS FILE IS THE COST OF §C1 BEING A CONVENTION. Every row is a"
  echo "# place where Tarsiege.Networking reaches into presentation, so a dedicated-server"
  echo "# build strips by luck rather than by construction. Rows come OUT as the coupling"
  echo "# is removed; a row going IN is a regression and needs its reason in the diff."
  printf 'rule_id\tsubject\tfile\tmax_count\n'
  cat "$counts_file"
  exit 0
fi

above=0
declined=""
new_findings=""
if [[ "$use_baseline" == true ]]; then
  accepted="$(mktemp)" || exit 2
  awk -F'\t' -v marker="$CANNOT_RUN_MARKER" -v path="$baseline" '
    /^#/ || /^[[:space:]]*$/ { next }
    !seen {
      if ($0 != "rule_id\tsubject\tfile\tmax_count") {
        printf "%s: %s: baseline header drifted\n", marker, path > "/dev/stderr"; exit 2
      }
      seen = 1; next
    }
    NF != 4 { printf "%s: %s:%d: expected 4 columns, found %d\n", marker, path, NR, NF > "/dev/stderr"; exit 2 }
    $1 == "" || $2 == "" || $3 == "" || $4 !~ /^[0-9]+$/ {
      printf "%s: %s:%d: invalid baseline row\n", marker, path, NR > "/dev/stderr"; bad = 1
    }
    {
      key = $1 SUBSEP $2 SUBSEP $3
      if (seenkey[key]++) {
        printf "%s: %s:%d: duplicate baseline key %s/%s/%s\n", marker, path, NR, $1, $2, $3 > "/dev/stderr"
        bad = 1
      }
      rows++
      print
    }
    END {
      if (!seen) { printf "%s: %s: no header row\n", marker, path > "/dev/stderr"; bad = 1 }
      if (bad) exit 2
    }
  ' "$baseline" | sort > "$accepted" || exit 2

  # Compare counts. Three outcomes, and the third is the one people forget.
  while IFS=$'\t' read -r rule_id subject file count; do
    [[ -n "${rule_id:-}" ]] || continue
    allowed="$(awk -F'\t' -v r="$rule_id" -v s="$subject" -v f="$file" \
                   '$1 == r && $2 == s && $3 == f { print $4; found = 1 }
                    END { if (!found) print 0 }' "$accepted")"
    if ((count > allowed)); then
      above=$((above + count - allowed))
      new_findings+="$rule_id	$subject	$file	$count > $allowed allowed"$'\n'
    fi
  done < "$counts_file"

  # A baseline row whose violations are GONE. Either the coupling was removed, in which
  # case the row should come out, or the rule stopped matching, in which case the gate has
  # quietly weakened. Identical signature, opposite meanings, so neither is assumed.
  while IFS=$'\t' read -r rule_id subject file allowed; do
    [[ -n "${rule_id:-}" ]] || continue
    actual="$(awk -F'\t' -v r="$rule_id" -v s="$subject" -v f="$file" \
                  '$1 == r && $2 == s && $3 == f { print $4; found = 1 }
                   END { if (!found) print 0 }' "$counts_file")"
    if ((actual < allowed)); then
      declined+="$rule_id	$subject	$file	$actual < $allowed recorded"$'\n'
    fi
  done < "$accepted"
else
  while IFS=$'\t' read -r rule_id subject file count; do
    [[ -n "${rule_id:-}" ]] || continue
    above=$((above + count))
    new_findings+="$rule_id	$subject	$file	$count"$'\n'
  done < "$counts_file"
fi

total="$(grep -c . "$findings_file" || true)"
recorded="$(grep -c . "$records_file" || true)"

case "$format" in
  tsv)
    printf '%s' "$new_findings"
    ;;
  github)
    # Annotated at the first offending line, which the detail file still carries even
    # though the comparison does not use it.
    while IFS=$'\t' read -r rule_id subject file message; do
      [[ -n "${rule_id:-}" ]] || continue
      line="$(awk -F'\t' -v r="$rule_id" -v f="$file" \
                  '$1 == r && index($3, f ":") == 1 { split($3, p, ":"); print p[2]; exit }' \
                  "$findings_file")"
      echo "::error file=$file,line=${line:-1},title=$rule_id::$message"
    done <<< "$new_findings"
    ;;
  text)
    echo "§C1 dedicated-server stripping — assemblies and sources"
    echo "  tree:     $root"
    echo "  scope:    $scan_dir  (project assemblies only; package internals excluded)"
    echo "  policy:   $policy"
    if [[ "$use_baseline" == true && -f "$baseline" ]]; then
      echo "  baseline: $baseline"
    else
      echo "  baseline: (not applied — every violation is shown)"
    fi
    echo
    echo "  violations in tree:        $total"
    echo "  accepted by the baseline:  $((total - above))"
    echo "  ABOVE the baseline:        $above"
    echo "  recorded, non-failing:     $recorded"
    if [[ -n "$new_findings" ]]; then
      echo
      echo "  above the baseline:"
      printf '%s' "$new_findings" | while IFS=$'\t' read -r r s f m; do
        [[ -n "${r:-}" ]] && echo "    $r  $s  $f  $m"
      done
      echo
      echo "  offending lines:"
      while IFS=$'\t' read -r r s l m; do
        [[ -n "${r:-}" ]] && echo "    $r  $l  $m"
      done < "$findings_file"
    fi
    if [[ -n "$declined" ]]; then
      echo
      echo "  recorded in the baseline and no longer reproducing. Remove the row if the"
      echo "  coupling was removed; investigate if it was not — a rule that stopped"
      echo "  matching looks exactly like a fix:"
      printf '%s' "$declined" | while IFS=$'\t' read -r r s f m; do
        [[ -n "${r:-}" ]] && echo "    $r  $s  $f  $m"
      done
    fi
    if [[ -s "$records_file" ]]; then
      echo
      echo "  recorded (never fails):"
      while IFS=$'\t' read -r r s l m; do
        [[ -n "${r:-}" ]] && echo "    $r  $s  $l  $m"
      done < "$records_file"
    fi
    echo
    if ((above > 0)); then
      echo "  FAIL — $above violation(s) above the baseline"
    else
      if [[ "$use_baseline" == true ]]; then
        echo "  RATCHET PASS — no violation above the accepted baseline"
        echo "  NOT ZERO-VIOLATION PROOF: $total live violation(s) remain accepted."
        echo "  Run --no-baseline; only exit 0 there proves the §C1 boundary is clean."
      else
        echo "  ZERO-VIOLATION PROOF — all source/asmdef rules ran with no baseline"
      fi
    fi
    ;;
esac

((above > 0)) && exit 1
exit 0
