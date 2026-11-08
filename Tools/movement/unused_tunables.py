#!/usr/bin/env python3
"""Find tuning knobs that are declared and forged but never READ.

The failure this exists for, in one sentence: on 2026-08-05 a whole-tree WIP
snapshot deleted the three lines that enforced PlayerMotor's jetVerticalSoftCap
and jetForwardSoftCap, and left the fields, their tooltips, AssetForge's
tuning rationale and a "resolved" row in the playtest ledger all standing. The
tree went on documenting a ceiling it no longer had for two weeks, and the one
test that noticed was blessed into the red set against the wrong commit.

A knob nobody reads is worse than a missing knob: someone tunes it, re-forges,
plays, and measures nothing. This is the cheap structural check that catches it
— declared public field, zero read sites in the whole of Assets/Scripts.

Reads vs writes. `a.field = x` and `field = x` are WRITES (a forge stamping a
value is not a consumer). Anything else that mentions the identifier — a
comparison, an argument, an interpolation, a compound assignment `+=` — is a
READ. A field with writes and no reads is the exact shape of the bug above.

stdlib only. JSON out with a top-level verdict. Exit 0 clean / 1 findings /
2 could-not-run.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]

# Files whose public fields are gameplay tuning knobs. Adding a row here is how
# a new tunable-bearing class joins the check.
WATCHED = [
    "Assets/Scripts/Runtime/Movement/PlayerMotor.cs",
    "Assets/Scripts/Runtime/Movement/ArmorDefinition.cs",
    "Assets/Scripts/Runtime/Movement/GroundProbe.cs",
]

# Two classes of reader, and the distinction is the whole point. A knob read only
# from Assets/Tests is a knob the GAME does not use — a test asserting a ceiling
# the motor stopped enforcing. That is the exact shape of the 2026-08-05
# regression: jetVerticalSoftCap had one reader, MovementTests, which duly went
# red and was blessed into the expected-failures set against the wrong commit.
PRODUCT_ROOTS = ["Assets/Scripts"]
TEST_ROOTS = ["Assets/Tests"]
SEARCH_ROOTS = PRODUCT_ROOTS + TEST_ROOTS

DECL = re.compile(
    r"^\s*public\s+(?:readonly\s+)?"
    r"(?P<type>[A-Za-z_][\w<>,\[\]\.\? ]*?)\s+"
    r"(?P<name>[A-Za-z_]\w*)\s*(?:=[^;]*)?;\s*$"
)
# A trailing `// note` on the declaration line must not hide the declaration.
# This is not hypothetical: `public float jetVerticalSoftCap = 14f;  // glide-jet
# pass: was 30` is written exactly that way, and a parser that skipped it would
# have missed the one regression this tool exists to catch.
TRAILING_COMMENT = re.compile(r"//(?![^\"]*\")[^\"]*$")


def code_only(line: str) -> str:
    """The line with a trailing // comment stripped, unless it sits in a string."""
    if line.count('"') % 2:
        return line                      # unbalanced quotes: leave it alone
    cut = -1
    in_string = False
    i = 0
    while i < len(line) - 1:
        c = line[i]
        if c == '\\' and in_string:
            i += 2
            continue
        if c == '"':
            in_string = not in_string
        elif c == '/' and line[i + 1] == '/' and not in_string:
            cut = i
            break
        i += 1
    return line if cut < 0 else line[:cut].rstrip()
# `public X Foo { get; }` and `public X Foo => expr;` are properties, not
# serialized tunables. The expression-bodied form is the sneaky one: it ends in
# `;` like a field and its `=>` reads as an initialiser to a naive field regex.
PROPERTY = re.compile(r"^\s*public\s+.*(\{\s*(get|set)|=>)")
METHOD = re.compile(r"^\s*public\s+[\w<>,\[\]\.\? ]+\s+\w+\s*\(")


def declarations(path: Path) -> list[tuple[str, int]]:
    found = []
    for lineno, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        line = code_only(line)
        if PROPERTY.search(line) or METHOD.search(line):
            continue
        m = DECL.match(line)
        if not m:
            continue
        if m.group("type").split()[0] in ("class", "struct", "enum", "const", "event"):
            continue
        found.append((m.group("name"), lineno))
    return found


def sources(root: Path) -> list[Path]:
    out = []
    for base in SEARCH_ROOTS:
        d = root / base
        if not d.is_dir():
            continue
        out.extend(p for p in d.rglob("*.cs") if "~" not in str(p))
    return out


def is_test(rel: str) -> bool:
    return any(rel.startswith(t) for t in TEST_ROOTS)


def classify(root: Path, names: set[str], declared_in: dict[str, Path]):
    """Return {name: {'reads', 'test_reads', 'writes'}} over the search tree."""
    tally = {n: {"reads": [], "test_reads": [], "writes": 0} for n in names}
    patterns = {n: re.compile(r"(?<![\w])" + re.escape(n) + r"(?![\w])") for n in names}
    # `name =` but not `==`, `>=`, `<=`, `!=`, and not `+=`/`-=`/`*=` (those read).
    writes = {n: re.compile(re.escape(n) + r"\s*=(?!=)") for n in names}
    for path in sources(root):
        try:
            text = path.read_text(encoding="utf-8")
        except OSError:
            continue
        rel = str(path.relative_to(root))
        for name in names:
            if name not in text:
                continue
            for lineno, line in enumerate(text.splitlines(), 1):
                if not patterns[name].search(line):
                    continue
                line = code_only(line)
                stripped = line.strip()
                if not stripped or stripped.startswith("///") or stripped.startswith("*"):
                    continue          # a comment is documentation, not a consumer
                if not patterns[name].search(line):
                    continue          # the mention was inside the stripped comment
                if path == declared_in[name] and DECL.match(line):
                    continue          # the declaration itself
                bare = writes[name].search(line)
                if bare and not re.search(
                        r"[-+*/|&]\s*=", line[bare.start():bare.start() + len(name) + 3]):
                    tally[name]["writes"] += 1
                    # `a = b.field = c` is pathological; treat a lone write as a write.
                    if not re.search(re.escape(name) + r"\s*=[^;]*" + re.escape(name), line):
                        continue
                site = f"{rel}:{lineno}"
                key = "test_reads" if is_test(rel) else "reads"
                tally[name][key].append(site)
    return tally


def run(root: Path) -> dict:
    declared_in: dict[str, Path] = {}
    order: list[tuple[str, str, int]] = []
    for rel in WATCHED:
        path = root / rel
        if not path.is_file():
            return {"verdict": "could-not-run", "error": f"missing watched file: {rel}"}
        for name, lineno in declarations(path):
            if name in declared_in:
                continue          # same knob name in two watched files: first wins
            declared_in[name] = path
            order.append((name, rel, lineno))

    tally = classify(root, set(declared_in), declared_in)
    findings = []
    for name, rel, lineno in order:
        if tally[name]["reads"]:
            continue
        test_reads = tally[name]["test_reads"]
        if test_reads:
            note = ("read ONLY by tests — the game ignores it while a test asserts "
                    "it. This is a live behaviour regression, not a dead knob: "
                    + ", ".join(test_reads[:3]))
            severity = "regression"
        elif tally[name]["writes"]:
            note = "declared and written but never read — a knob that measures nothing"
            severity = "dead-knob"
        else:
            note = "declared and never referenced at all"
            severity = "dead-knob"
        findings.append({
            "field": name,
            "declared": f"{rel}:{lineno}",
            "writes": tally[name]["writes"],
            "severity": severity,
            "note": note,
        })
    findings.sort(key=lambda f: (f["severity"] != "regression", f["field"]))
    return {
        "verdict": "findings" if findings else "clean",
        "watched": WATCHED,
        "fields_checked": len(order),
        "regressions": sum(1 for f in findings if f["severity"] == "regression"),
        "dead_knobs": sum(1 for f in findings if f["severity"] == "dead-knob"),
        "findings": findings,
    }


def self_test() -> int:
    """Plant an unread field, prove it is caught, prove a read one is not."""
    import tempfile, shutil
    with tempfile.TemporaryDirectory() as tmp:
        fake = Path(tmp)
        motor = fake / WATCHED[0]
        motor.parent.mkdir(parents=True, exist_ok=True)
        motor.write_text(
            "public class PlayerMotor {\n"
            "    public float plantedUnread = 3f;   // trailing comment, as the real\n"
            "    public float plantedRead = 4f;     // declarations are written\n"
            "    public float plantedCommentOnly = 5f;\n"
            "    public float plantedTestOnly = 6f;\n"
            "}\n", encoding="utf-8")
        for rel in WATCHED[1:]:
            p = fake / rel
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_text("public class Stub { }\n", encoding="utf-8")
        consumer = fake / "Assets/Scripts/Runtime/Consumer.cs"
        consumer.parent.mkdir(parents=True, exist_ok=True)
        # A write-only site for the planted-unread field, to prove writes don't count.
        consumer.write_text(
            "class C { void M(PlayerMotor m) {\n"
            "    m.plantedUnread = 9f;\n"
            "    float x = m.plantedRead * 2f;\n"
            "    // m.plantedCommentOnly is only mentioned in this comment\n"
            "} }\n", encoding="utf-8")
        test = fake / "Assets/Tests/PlayMode/FakeTests.cs"
        test.parent.mkdir(parents=True, exist_ok=True)
        test.write_text(
            "class T { void M(PlayerMotor m) {\n"
            "    Assert.AreEqual(m.plantedTestOnly, 6f);\n"
            "} }\n", encoding="utf-8")
        result = run(fake)
        names = [f["field"] for f in result["findings"]]
        expected = ["plantedTestOnly", "plantedCommentOnly", "plantedUnread"]
        if names != expected:
            print(json.dumps({"verdict": "self-test-failed",
                              "expected": expected,
                              "got": names,
                              "detail": result}, indent=2))
            return 2
        if result["findings"][0]["severity"] != "regression":
            print(json.dumps({"verdict": "self-test-failed",
                              "reason": "test-only reader not classed as a regression",
                              "detail": result}, indent=2))
            return 2
        planted_unread = next(f for f in result["findings"]
                              if f["field"] == "plantedUnread")
        if planted_unread["writes"] != 1:
            print(json.dumps({"verdict": "self-test-failed",
                              "reason": "write site not counted",
                              "detail": result}, indent=2))
            return 2
    print(json.dumps({
        "verdict": "self-test-passed",
        "proved": [
            "an unread-but-written field is reported",
            "a read field is not",
            "a trailing // comment on the declaration does not hide it",
            "a mention that appears only inside a comment does not count as a read",
            "a field read ONLY from Assets/Tests is reported as a regression",
        ]}))
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--root", default=str(REPO))
    args = ap.parse_args()
    if args.self_test:
        return self_test()
    try:
        result = run(Path(args.root))
    except Exception as exc:                     # noqa: BLE001 — exit 2 means could-not-run
        print(json.dumps({"verdict": "could-not-run", "error": str(exc)}, indent=2))
        return 2
    print(json.dumps(result, indent=2))
    if result["verdict"] == "could-not-run":
        return 2
    return 1 if result["findings"] else 0


if __name__ == "__main__":
    sys.exit(main())
