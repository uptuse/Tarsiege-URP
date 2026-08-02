# scan-net.awk — find the things that actually put bytes on the wire.
#
# Input:  a single .cs file already passed through strip-cs.awk.
# Args:   -v file=<repo-relative path>  -v owner=<file basename without .cs>
# Output: tab-separated records:
#
#   RPC    file line member sendto delivery paramtypes
#   NETVAR file line member type
#
#   member      <owner>.<name> — Unity ties a MonoBehaviour's name to its file name,
#               so this is unambiguous without a semantic model.
#   sendto      the SendTo.X argument, or "-"
#   delivery    the RpcDelivery.X argument; "Reliable" when the attribute omits it,
#               which is Netcode's default
#   paramtypes  semicolon-joined declared parameter types, in order, modifiers and
#               default values removed. Empty list is "-".
#
# Multi-line attributes and signatures are joined before matching, so a wrapped
# parameter list is read whole rather than truncated at the line break.
#
# Portability: POSIX awk only.

{ n++; lines[n] = $0 }

END {
    if (file == "") file = "-"
    if (owner == "") owner = "-"

    for (i = 1; i <= n; i++) {
        L = lines[i]

        if (L ~ /\[[ \t]*(Rpc|ServerRpc|ClientRpc)([^A-Za-z0-9_]|$)/) {
            j = i
            attr = lines[j]
            while (bal(attr, "[", "]") != 0 && j < n && j < i + 4) { j++; attr = attr " " lines[j] }

            # Everything after the attribute's closing bracket is the declaration.
            rest = after_last_close(attr)
            k = j
            sig = rest
            while (!sig_complete(sig) && k < n && k < j + 12) { k++; sig = sig " " lines[k] }

            name = method_name(sig)
            if (name != "") {
                sendto = arg_of(attr, "SendTo")
                delivery = arg_of(attr, "RpcDelivery")
                if (delivery == "-") delivery = "Reliable"
                printf "RPC\t%s\t%d\t%s.%s\t%s\t%s\t%s\n", \
                    file, i, owner, name, sendto, delivery, param_types(sig)
            }
            i = k
            continue
        }

        if (L ~ /NetworkVariable[ \t]*</) {
            joined = L
            m = i
            while (m < n && m < i + 3 && !netvar_complete(joined)) { m++; joined = joined " " lines[m] }
            emit_netvar(joined, i)
        }
    }
}

function bal(s, o, c,    i, d) {
    d = 0
    for (i = 1; i <= length(s); i++) {
        if (substr(s, i, 1) == o) d++
        else if (substr(s, i, 1) == c) d--
    }
    return d
}

function after_last_close(s,    i, last) {
    last = 0
    for (i = 1; i <= length(s); i++) if (substr(s, i, 1) == "]") last = i
    return (last == 0) ? s : substr(s, last + 1)
}

# A signature is complete once it has an opening paren and the parens balance.
function sig_complete(s) {
    return (index(s, "(") > 0 && bal(s, "(", ")") == 0)
}

function method_name(s,    p, head, ntok, toks) {
    p = index(s, "(")
    if (p == 0) return ""
    head = substr(s, 1, p - 1)
    gsub(/[ \t]+$/, "", head)
    ntok = split(head, toks, /[^A-Za-z0-9_]+/)
    if (ntok < 1) return ""
    return toks[ntok]
}

function arg_of(s, kw,    re, rest, w) {
    re = kw "[ \t]*\\.[ \t]*[A-Za-z_][A-Za-z0-9_]*"
    if (!match(s, re)) return "-"
    rest = substr(s, RSTART, RLENGTH)
    sub(/^[^.]*\.[ \t]*/, "", rest)
    w = rest
    if (w !~ /^[A-Za-z_][A-Za-z0-9_]*$/) return "-"
    return w
}

function param_types(s,    p, q, body, i, d, parts, cur, out, t) {
    p = index(s, "(")
    if (p == 0) return "-"
    # Find the matching close paren.
    d = 0
    for (i = p; i <= length(s); i++) {
        if (substr(s, i, 1) == "(") d++
        else if (substr(s, i, 1) == ")") { d--; if (d == 0) break }
    }
    body = substr(s, p + 1, i - p - 1)
    if (trim2(body) == "") return "-"

    out = ""
    cur = ""
    d = 0
    for (i = 1; i <= length(body); i++) {
        c = substr(body, i, 1)
        if (c == "<" || c == "(" || c == "[") d++
        else if (c == ">" || c == ")" || c == "]") { if (d > 0) d-- }
        if (c == "," && d == 0) { out = out (out == "" ? "" : ";") one_type(cur); cur = ""; continue }
        cur = cur c
    }
    if (trim2(cur) != "") out = out (out == "" ? "" : ";") one_type(cur)
    return (out == "" ? "-" : out)
}

# "in RngState state = default" -> "RngState"
function one_type(s,    eq, ntok, toks, i, t) {
    eq = index(s, "=")
    if (eq > 0) s = substr(s, 1, eq - 1)
    gsub(/\[[ \t]*\]/, "[]", s)
    ntok = split(trim2(s), toks, /[ \t]+/)
    if (ntok < 2) return (ntok == 1 ? toks[1] : "?")
    i = 1
    while (i <= ntok && toks[i] ~ /^(in|ref|out|params|this|scoped|readonly)$/) i++
    if (ntok - i < 1) return "?"
    t = toks[i]
    for (i = i + 1; i < ntok; i++) t = t " " toks[i]
    return t
}

function netvar_complete(s) {
    return (s ~ /NetworkVariable[ \t]*<[^>]*>[ \t]+[A-Za-z_][A-Za-z0-9_]*/)
}

function emit_netvar(s, ln,    m, t, name, rest) {
    if (!match(s, /NetworkVariable[ \t]*<[^>]*>[ \t]+[A-Za-z_][A-Za-z0-9_]*/)) return
    m = substr(s, RSTART, RLENGTH)
    # Skip the constructor call form: `new NetworkVariable<double>(...)`.
    if (substr(s, RSTART - 4, 4) ~ /new[ \t]$/) return
    t = m
    sub(/^NetworkVariable[ \t]*<[ \t]*/, "", t)
    sub(/>.*$/, "", t)
    name = m
    sub(/^.*>[ \t]+/, "", name)
    printf "NETVAR\t%s\t%d\t%s.%s\t%s\n", file, ln, owner, name, trim2(t)
}

function trim2(s) {
    sub(/^[ \t]+/, "", s)
    sub(/[ \t]+$/, "", s)
    return s
}
