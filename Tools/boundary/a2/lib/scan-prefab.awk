# scan-prefab.awk — read the §C11 entity policy a prefab ACTUALLY serializes.
#
# A2-003 used to compare Tools/boundary/a2/network-prefabs.tsv against nothing but
# itself: it checked that every listed prefab had a row and that every cell named a
# real enum member, and then trusted the row. A table that agrees with a table proves
# nothing about the asset Netcode spawns. This reads the asset.
#
# Input:  one Unity prefab (YAML, "Force Text" serialization).
# Args:   -v guid=<32-hex GUID of the authoring MonoBehaviour's script>
#         -v keys=<space-separated serialized field names to extract>
# Output: tab-separated records:
#
#   DOC   line docid            a YAML document whose m_Script is that GUID
#   FLD   docid key value       one requested serialized field inside such a document
#   OVER  line key              a PrefabInstance modification that overrides one of
#                               those fields, so the effective value is not the one
#                               written in the document below
#
# Absence is the caller's problem, and deliberately so: no DOC record means the prefab
# carries no policy component, which is a §C11 finding rather than a silent pass. Two
# DOC records mean two components and an ambiguous identity, which is also a finding.
# Neither is resolved here.
#
# What this does NOT do: follow a prefab variant to its base, or apply an override to
# the value it overrides. Both are why OVER exists — an override on a policy field is
# reported as unresolvable rather than guessed at. See docs/MULTIPLAYER_A2_LINT.md
# § Limitations.
#
# Portability: POSIX awk only.

BEGIN {
    nk = split(keys, kk, " ")
    for (ki = 1; ki <= nk; ki++) want[kk[ki]] = 1
    doc = 0
    nbuf = 0
    if (guid == "") guid = "@none@"
}

/^--- / {
    flushdoc()
    doc++
    docline = NR
    nbuf = 0
    next
}

{
    if (doc == 0) next            # the %YAML / %TAG preamble carries no document
    nbuf++
    buf[nbuf] = $0
    bufln[nbuf] = NR
}

END { flushdoc() }

function flushdoc(    i, isours, isinstance, k, v, p) {
    if (doc == 0) return

    isours = 0
    isinstance = 0
    for (i = 1; i <= nbuf; i++) {
        if (buf[i] ~ ("m_Script:[ \t]*\\{fileID:[ \t]*[0-9]+,[ \t]*guid:[ \t]*" guid)) isours = 1
        if (buf[i] ~ /^PrefabInstance:[ \t]*$/) isinstance = 1
    }

    # An override lives in a PrefabInstance document, never in the MonoBehaviour it
    # overrides, so this is scoped to instance documents: a component that happens to
    # serialize a field called "visibility" is not mistaken for a policy override.
    if (isinstance) {
        for (i = 1; i <= nbuf; i++) {
            if (match(buf[i], /^[ \t]*propertyPath:[ \t]*/)) {
                p = substr(buf[i], RSTART + RLENGTH)
                sub(/[ \t\r]+$/, "", p)
                if (p in want) printf "OVER\t%d\t%s\n", bufln[i], p
            }
        }
    }

    if (!isours) return

    printf "DOC\t%d\t%d\n", docline, doc
    for (i = 1; i <= nbuf; i++) {
        # Serialized fields sit at exactly one level of indentation under the type key.
        # A nested mapping (`  foo:` then `    bar: 1`) never reaches this.
        if (match(buf[i], /^  [A-Za-z_][A-Za-z0-9_]*:/)) {
            k = substr(buf[i], 3, RLENGTH - 3)
            if (!(k in want)) continue
            v = substr(buf[i], RSTART + RLENGTH)
            sub(/^[ \t]+/, "", v)
            sub(/[ \t\r]+$/, "", v)
            if (v == "") v = "-"
            printf "FLD\t%d\t%s\t%s\n", doc, k, v
        }
    }
}
