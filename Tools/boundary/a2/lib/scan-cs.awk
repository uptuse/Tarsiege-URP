# scan-cs.awk — one bounded C# declaration scanner, feeding several §C9 rules.
#
# Input:  a single .cs file already passed through strip-cs.awk (so comments and
#         literals are blank, and line numbers still line up with the original).
# Args:   -v file=<repo-relative path used in the emitted records>
# Output: tab-separated records, one per declaration found:
#
#   TYPE  file line kind name             kind ∈ class|struct|interface|record
#   ENUM  file line name basetype         basetype "-" when unspecified
#   ENUMV file line owner name value      value explicit or auto-incremented
#   FIELD file line owner mods type name simfield form
#   CONST file line owner type name value
#
#   mods     comma-joined subset of const,static,readonly,volatile ("-" if none)
#   simfield the [SimField(...)] argument text, or "-"
#   form     OK, or MULTI for a multi-declarator field (`int a, b;`) which this
#            scanner does not split — rules treat MULTI as unclassified, so an
#            unsupported declarator fails the gate rather than slipping past it.
#
# This is a HEURISTIC, deliberately bounded. It is a brace/statement scanner, not a
# parser: it tracks nesting, decides at each `{` whether the block is a type body or
# any other block, and only considers statements that terminate at member level. What
# it cannot see is written down in docs/MULTIPLAYER_A2_LINT.md § Limitations, and the
# §C9 graduation path for all of it is the Roslyn tool in Tools/boundary.
#
# Portability: POSIX awk only. No gensub, no \s, no length(array), no arrays passed
# to functions except as locals.

BEGIN {
    depth = 0
    kind[0] = "file"
    nm[0] = "-"
    pend = ""
    pline = 0
    if (file == "") file = "-"

    split("public private protected internal static readonly const volatile unsafe extern partial abstract virtual override sealed async required fixed ref", mlist, " ")
    for (mi = 1; mi in mlist; mi++) modword[mlist[mi]] = 1

    split("const static readonly volatile", klist, " ")
    for (ki = 1; ki in klist; ki++) keepmod[klist[ki]] = 1
}

{
    n = length($0)
    for (ci = 1; ci <= n; ci++) {
        ch = substr($0, ci, 1)

        if (ch == "{") { open_brace(NR); continue }
        if (ch == "}") { close_brace(NR); continue }
        if (ch == ";") { flush_member(pend, NR); pend = ""; pline = 0; continue }
        if (ch == "," && kind[depth] == "enum") {
            flush_enum(pend, NR); pend = ""; pline = 0; continue
        }

        if (pend == "" && (ch == " " || ch == "\t")) continue
        if (pend == "") pline = NR
        pend = pend ch
    }
    # Newline becomes a token separator so `readonly Foo` + `_bar` do not fuse.
    if (pend != "") pend = pend " "
}

END {
    # An unterminated trailing statement is a truncated or malformed file. Say so on
    # stderr and exit non-zero: a scanner that silently ignores the tail of a file it
    # could not follow is exactly the fail-open behaviour this gate exists to avoid.
    if (depth != 0) {
        printf "scan-cs: %s: unbalanced braces (depth %d at EOF)\n", file, depth > "/dev/stderr"
        exit 2
    }
}

function open_brace(ln,    s, k) {
    s = trim(pend)
    k = classify(s)

    # A field whose initializer opens a brace (object/collection initializer, lambda)
    # loses its declarator at this `{`, so emit it here. Only statements carrying a
    # top-level `=` can be fields: `public int Count {` is a property, not a field.
    if (kind[depth] == "type" && k == "block" && top_level_eq(strip_attrs(s)) > 0)
        try_field(s, pline > 0 ? pline : ln)

    depth++
    kind[depth] = k
    nm[depth] = gname
    if (k == "enum") {
        enumnext[depth] = 0
        printf "ENUM\t%s\t%d\t%s\t%s\n", file, (pline > 0 ? pline : ln), gname, gbase
    } else if (k == "type") {
        printf "TYPE\t%s\t%d\t%s\t%s\n", file, (pline > 0 ? pline : ln), gtypekind, gname
    }
    pend = ""
    pline = 0
}

function close_brace(ln) {
    if (kind[depth] == "enum" && trim(pend) != "") flush_enum(pend, ln)
    if (depth > 0) depth--
    pend = ""
    pline = 0
}

function flush_member(s, ln) {
    if (kind[depth] == "enum") { flush_enum(s, ln); return }
    if (kind[depth] != "type") return
    try_field(s, pline > 0 ? pline : ln)
}

function flush_enum(s, ln,    t, eq, name, val) {
    t = trim(strip_attrs(s))
    if (t == "") return
    eq = top_level_eq(t)
    if (eq > 0) {
        name = trim(substr(t, 1, eq - 1))
        val = norm(substr(t, eq + 1))
        if (val ~ /^-?[0-9]+$/) enumnext[depth] = val + 1
        else enumnext[depth] = "?"
    } else {
        name = t
        val = enumnext[depth]
        if (val ~ /^-?[0-9]+$/) enumnext[depth] = val + 1
    }
    if (name !~ /^[A-Za-z_][A-Za-z0-9_]*$/) return
    printf "ENUMV\t%s\t%d\t%s\t%s\t%s\n", file, (pline > 0 ? pline : ln), nm[depth], name, val
}

# Decides what a `{` opens. Anything with parentheses is a method, a control-flow
# block or a generic constraint (`where T : struct`), never a type declaration here —
# C# 12 primary constructors would break that and are not used in this codebase.
function classify(s,    t, i, toks, ntok) {
    gname = "-"; gbase = "-"; gtypekind = "-"
    t = strip_attrs(s)
    if (t ~ /\(/) return "block"
    if (t ~ /(^|[^A-Za-z0-9_])enum([^A-Za-z0-9_]|$)/) {
        gname = word_after(t, "enum")
        gbase = after_colon(t)
        return "enum"
    }
    ntok = split("class struct interface record", toks, " ")
    for (i = 1; i <= ntok; i++) {
        if (t ~ ("(^|[^A-Za-z0-9_])" toks[i] "([^A-Za-z0-9_]|$)")) {
            gtypekind = toks[i]
            gname = word_after(t, toks[i])
            return "type"
        }
    }
    return "block"
}

function try_field(s, ln,    simf, t, eq, decl, mods, ntok, toks, i, name, type, form, m) {
    simf = "-"
    # C# permits both [SimField(...)] and the attribute type's full
    # [SimFieldAttribute(...)] spelling. They are the same classification and must
    # canonicalise identically; otherwise a spelling-only edit would erase the
    # classification from the protocol surface.
    if (match(s, /SimField(Attribute)?[ \t]*\([^)]*\)/)) {
        m = substr(s, RSTART, RLENGTH)
        sub(/^SimField(Attribute)?[ \t]*\([ \t]*/, "", m)
        sub(/[ \t]*\)$/, "", m)
        simf = norm_class(m)
        if (simf == "") simf = "?"
    }

    t = strip_attrs(s)
    eq = top_level_eq(t)
    decl = trim((eq > 0) ? substr(t, 1, eq - 1) : t)
    if (decl == "") return 0
    if (decl ~ /[(){}]/) return 0
    if (decl ~ /=>/) return 0
    if (decl ~ /:/) return 0
    if (decl ~ /(^|[^A-Za-z0-9_])(class|struct|interface|record|enum|namespace|delegate|event|operator|where|using|return|throw|if|else|for|foreach|while|do|switch|case|break|continue|goto|lock|try|catch|finally|checked|unchecked|yield|new|this|base|get|set|add|remove)([^A-Za-z0-9_]|$)/) return 0

    form = top_level_comma(decl) > 0 ? "MULTI" : "OK"

    ntok = split(decl, toks, /[ \t]+/)
    mods = ""
    i = 1
    while (i <= ntok && (toks[i] in modword)) {
        if (toks[i] in keepmod) mods = (mods == "" ? toks[i] : mods "," toks[i])
        i++
    }
    if (ntok - i + 1 < 2) return 0

    name = toks[ntok]
    if (name !~ /^[A-Za-z_][A-Za-z0-9_]*$/) return 0

    type = toks[i]
    for (i = i + 1; i < ntok; i++) type = type " " toks[i]
    if (type == "") return 0

    if (mods == "") mods = "-"
    printf "FIELD\t%s\t%d\t%s\t%s\t%s\t%s\t%s\t%s\n", \
        file, ln, nm[depth], mods, type, name, simf, form

    if (index("," mods ",", ",const,") > 0)
        printf "CONST\t%s\t%d\t%s\t%s\t%s\t%s\n", \
            file, ln, nm[depth], type, name, (eq > 0 ? norm(substr(t, eq + 1)) : "-")
    return 1
}

# ---------------------------------------------------------------- small utilities

function strip_attrs(s,    i, n, d, out) {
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

# Index of the first assignment `=` outside <>, () and [], skipping ==, =>, <=, >=, !=
# and the compound assignment operators.
function top_level_eq(s,    i, n, c, p, q, a, r, b) {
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
            if (index("=<>!+-*/%&|^", p) > 0 && p != "") continue
            return i
        }
    }
    return 0
}

function top_level_comma(s,    i, n, c, a, r, b) {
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

function word_after(s, kw,    re, rest, toks, ntok, w) {
    re = "(^|[^A-Za-z0-9_])" kw "([^A-Za-z0-9_]|$)"
    if (!match(s, re)) return "-"
    rest = substr(s, RSTART + RLENGTH - 1)
    ntok = split(trim(rest), toks, /[ \t]+/)
    if (ntok < 1) return "-"
    w = toks[1]
    sub(/[<:{].*$/, "", w)
    if (w !~ /^[A-Za-z_][A-Za-z0-9_]*$/) return "-"
    return w
}

function after_colon(s,    i, w, toks, ntok) {
    i = index(s, ":")
    if (i == 0) return "-"
    ntok = split(trim(substr(s, i + 1)), toks, /[ \t]+/)
    if (ntok < 1) return "-"
    w = toks[1]
    sub(/[,{].*$/, "", w)
    return (w == "" ? "-" : w)
}

function trim(s) {
    sub(/^[ \t]+/, "", s)
    sub(/[ \t]+$/, "", s)
    return s
}

function norm(s) {
    gsub(/[ \t]+/, " ", s)
    return trim(s)
}

# Attribute arguments are enum-member expressions. Horizontal whitespace around a
# qualification dot is insignificant C# formatting, so it is removed before any rule
# validates or fingerprints the classification.
function norm_class(s) {
    s = norm(s)
    gsub(/[ \t]*\.[ \t]*/, ".", s)
    return s
}
