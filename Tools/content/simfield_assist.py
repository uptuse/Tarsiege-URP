#!/usr/bin/env python3
"""simfield_assist.py — find unclassified mutable fields in sim-adjacent code.

Every field in sim-adjacent classes carries [SimField(SimFieldClass.X)]; the
A2-002 gate enforces it for Simulation/**. This assistant runs EARLIER and
WIDER: any class that already carries one [SimField] is sim-adjacent, so its
other mutable instance fields must be classified too. Proposes a class from
Tools/boundary/a2/simfield-advice.tsv precedent when a row matches.

Usage:
  python3 Tools/content/simfield_assist.py            # scan sim-adjacent dirs
  python3 Tools/content/simfield_assist.py --paths <file.cs> [...]
  python3 Tools/content/simfield_assist.py --self-test

Exit: 0 clean · 1 unclassified fields found · 2 tool error. Read-only.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
ADVICE = os.path.join(ROOT, "Tools", "boundary", "a2", "simfield-advice.tsv")
SCAN_DIRS = ("Assets/Scripts/Simulation", "Assets/Scripts/SimulationUnity",
             "Assets/Scripts/Runtime")

RE_SIMFIELD = re.compile(r"\[SimField\(")
RE_FIELD = re.compile(
    r"^\s*(?:public|internal|protected|private)?\s*"
    r"(?!(?:const|static|readonly|event|delegate|class|struct|enum|interface|using|namespace)\b)"
    r"(?:readonly\s+)?"
    r"[A-Za-z_][\w<>,\[\]\. ]*?\s+([a-z_]\w*)\s*(?:=[^;]*)?;", re.M)


def load_advice():
    rows = []
    try:
        with open(ADVICE, encoding="utf-8") as fh:
            for line in fh:
                if line.startswith("#") or not line.strip():
                    continue
                cols = line.rstrip("\n").split("\t")
                if len(cols) >= 4 and cols[0] != "file":
                    rows.append({"file": cols[0], "field": cols[2],
                                 "suggested": cols[3]})
    except OSError:
        pass
    return rows


def scan_file(path, rel, advice):
    with open(path, encoding="utf-8", errors="replace") as fh:
        text = fh.read()
    if not RE_SIMFIELD.search(text):
        return []
    text_nocomment = re.sub(r"//[^\n]*", "", text)
    findings = []
    lines = text_nocomment.split("\n")
    for i, line in enumerate(lines):
        m = RE_FIELD.match(line)
        if not m:
            continue
        if "const " in line or " static " in line or line.strip().startswith("static"):
            continue
        # Classified only when SimField sits in this field's OWN attribute
        # block: contiguous attribute lines directly above (an attribute
        # belongs to exactly one member — the previous field's [SimField]
        # must not shield this one).
        if "[SimField(" in line:
            continue
        classified = False
        j = i - 1
        while j >= 0 and lines[j].strip().startswith("["):
            if "[SimField(" in lines[j]:
                classified = True
                break
            j -= 1
        if classified:
            continue
        # Locals inside methods produce false hits; crude scope check — field
        # declarations in this codebase sit at 8-space class-member indent.
        indent = len(line) - len(line.lstrip())
        if indent > 8:
            continue
        field = m.group(1)
        suggestion = None
        for row in advice:
            if row["field"] == field and (row["file"] in rel or rel in row["file"]):
                suggestion = row["suggested"]
                break
        findings.append({"file": rel, "line": i + 1, "field": field,
                         "suggested_class": suggestion})
    return findings


def run(paths):
    advice = load_advice()
    findings = []
    for path in paths:
        rel = os.path.relpath(path, ROOT).replace("\\", "/")
        if os.path.isfile(path) and path.endswith(".cs"):
            findings.extend(scan_file(path, rel, advice))
    return findings


def default_paths():
    for d in SCAN_DIRS:
        for dirpath, _dn, filenames in os.walk(os.path.join(ROOT, d)):
            for f in filenames:
                if f.endswith(".cs") and not f.endswith("Tests.cs"):
                    yield os.path.join(dirpath, f)


def self_test():
    import tempfile
    failures = []
    with tempfile.TemporaryDirectory() as tmp:
        good = os.path.join(tmp, "Good.cs")
        with open(good, "w", encoding="utf-8") as fh:
            fh.write("class Good {\n"
                     "        [SimField(SimFieldClass.SimState)]\n"
                     "        int hp;\n"
                     "        [SimField(SimFieldClass.Presentation)]\n"
                     "        float glow;\n}")
        bad = os.path.join(tmp, "Bad.cs")
        with open(bad, "w", encoding="utf-8") as fh:
            fh.write("class Bad {\n"
                     "        [SimField(SimFieldClass.SimState)]\n"
                     "        int hp;\n"
                     "        float driftVelocity;\n"
                     "        const int MaxThing = 3;\n"
                     "        static int counter;\n}")
        unrelated = os.path.join(tmp, "Plain.cs")
        with open(unrelated, "w", encoding="utf-8") as fh:
            fh.write("class Plain {\n        int whatever;\n}")
        if run([good]):
            failures.append("fully-classified file flagged")
        got = run([bad])
        if [f["field"] for f in got] != ["driftVelocity"]:
            failures.append("expected only driftVelocity, got %r" % got)
        if run([unrelated]):
            failures.append("non-sim-adjacent file flagged")
    print(json.dumps({"verdict": "pass" if not failures else "fail",
                      "failures": failures}))
    return 0 if not failures else 2


def main(argv):
    args = argv[1:]
    if args == ["--self-test"]:
        return self_test()
    if args[:1] == ["--paths"]:
        paths = [os.path.join(ROOT, p) if not os.path.isabs(p) else p
                 for p in args[1:]]
    else:
        paths = list(default_paths())
    try:
        findings = run(paths)
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    print(json.dumps({"verdict": "clean" if not findings else "findings",
                      "count": len(findings), "findings": findings[:50]},
                     indent=1))
    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
