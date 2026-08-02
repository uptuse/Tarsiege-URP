# strip-cs.awk — blank out C# comments and literals, preserving line structure.
#
# Why this exists: Tools/boundary/README.md records that the old grep-based counter
# reported 80 hits where the compiler saw 76, the four extras being doc comments and
# identifiers. Assets/Scripts/Simulation/DeterministicRng.cs is the live example — it
# mentions `UnityEngine.Random` and `UnityEngine` twice, both inside `///` prose
# explaining why the file must never reference them. A raw rg over that file reports
# two forbidden-API violations in the one file most careful about not having any.
#
# Every emitted line has the same line number as its input line, so a match found
# downstream still points at the real source location. Comment and literal characters
# are replaced with spaces rather than deleted, so column offsets survive too.
#
# Handled: // line comments, /* */ block comments (multi-line), "regular strings"
# with backslash escapes, @"verbatim strings" with "" escapes, $"interpolated"
# strings (blanked whole, which keeps brace balance because interpolation holes are
# themselves balanced), and 'char' literals.
#
# NOT handled: C# 11 raw string literals (""" ... """). None exist in this codebase;
# see docs/MULTIPLAYER_A2_LINT.md § Limitations.
#
# Portability: POSIX awk only — no gensub, no \s, no length(array). Runs on macOS
# one-true-awk and on gawk unchanged.

BEGIN { in_block = 0; in_verbatim = 0 }

{
    line = $0
    n = length(line)
    out = ""
    i = 1

    while (i <= n) {
        c = substr(line, i, 1)
        d = (i < n) ? substr(line, i + 1, 1) : ""

        if (in_block) {
            if (c == "*" && d == "/") { in_block = 0; out = out "  "; i += 2 }
            else { out = out " "; i += 1 }
            continue
        }

        if (in_verbatim) {
            if (c == "\"" && d == "\"") { out = out "  "; i += 2 }
            else if (c == "\"") { in_verbatim = 0; out = out " "; i += 1 }
            else { out = out " "; i += 1 }
            continue
        }

        # Line comment: the remainder of the line is prose.
        if (c == "/" && d == "/") { break }

        if (c == "/" && d == "*") { in_block = 1; out = out "  "; i += 2; continue }

        # @"verbatim" and @$"..." / $@"..." combinations.
        if ((c == "@" || c == "$") && d == "\"") {
            if (c == "@") { in_verbatim = 1; out = out "  "; i += 2; continue }
            # $"interpolated": consume as a regular string below.
            out = out " "
            i += 1
            c = "\""
            d = (i < n) ? substr(line, i + 1, 1) : ""
        }
        if (c == "@" && d == "$" && substr(line, i + 2, 1) == "\"") {
            in_verbatim = 1; out = out "   "; i += 3; continue
        }
        if (c == "$" && d == "@" && substr(line, i + 2, 1) == "\"") {
            in_verbatim = 1; out = out "   "; i += 3; continue
        }

        if (c == "\"") {
            out = out " "
            i += 1
            while (i <= n) {
                e = substr(line, i, 1)
                if (e == "\\") { out = out "  "; i += 2; continue }
                if (e == "\"") { out = out " "; i += 1; break }
                out = out " "
                i += 1
            }
            continue
        }

        if (c == "'") {
            out = out " "
            i += 1
            while (i <= n) {
                e = substr(line, i, 1)
                if (e == "\\") { out = out "  "; i += 2; continue }
                if (e == "'") { out = out " "; i += 1; break }
                out = out " "
                i += 1
            }
            continue
        }

        out = out c
        i += 1
    }

    print out
}
