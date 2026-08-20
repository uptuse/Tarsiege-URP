#!/usr/bin/env python3
"""tsv_lint.py — schema lint for the governed TSV tables.

Every generator that appends rows runs this first; fail-closed authoring for
the tables that gates and runners consume. Covers:

  Tools/boundary/a2/content-manifest.tsv   4 cols, kind↔block match, source exists
  Tools/boundary/a2/network-prefabs.tsv    10 cols, 7000-block, no empty policy cell
  Tools/testledger/expected-failures.tsv   5 cols, mode enum, ISO expiry
  Tools/forge-graph.tsv                    7 cols, kinds, chain members defined,
                                           Table<->graph drift in BOTH directions

Joint stable-id uniqueness across the two a2 tables (A2-004's cheap mirror —
the real gate remains check-simulation-boundary.sh).

Usage: python3 Tools/content/tsv_lint.py [--self-test]
Exit: 0 clean · 1 findings · 2 tool error.  Stdlib only, read-only.
"""
import datetime
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))

KIND_BLOCKS = {
    "Armor": (1001, 1999), "Weapon": (2001, 2999), "Pack": (3001, 3999),
    "Vehicle": (4001, 4999), "TurretBarrel": (5001, 5999),
    # Kinds the live table actually uses in the 6000/6100 blocks:
    "PhysicsSettings": (6001, 6099), "MapColliderRevision": (6101, 6199),
    # Aspirational names kept for the kind-migrate follow-up (catalog #112):
    "Setting": (6001, 6099), "Map": (6101, 6199),
    "Unclassified": (1, 9999),
}


def rows_of(path):
    with open(path, encoding="utf-8") as fh:
        for n, line in enumerate(fh, 1):
            stripped = line.rstrip("\n")
            if not stripped.strip() or stripped.lstrip().startswith("#"):
                continue
            yield n, stripped.split("\t")


def lint_content_manifest(path, findings, ids, root):
    header_seen = False
    for n, cols in rows_of(path):
        if not header_seen and cols[0].strip() == "stable_id":
            header_seen = True
            continue
        if len(cols) != 4:
            findings.append("%s:%d: expected 4 columns, got %d" % (path, n, len(cols)))
            continue
        sid_raw, kind, schema_version, source = [c.strip() for c in cols]
        if not re.fullmatch(r"\d+", sid_raw):
            findings.append("%s:%d: stable_id %r not an integer" % (path, n, sid_raw))
            continue
        sid = int(sid_raw)
        if sid in ids:
            findings.append("%s:%d: duplicate stable_id %d (also %s)"
                            % (path, n, sid, ids[sid]))
        ids[sid] = "%s:%d" % (os.path.basename(path), n)
        if kind not in KIND_BLOCKS:
            findings.append("%s:%d: unknown kind %r" % (path, n, kind))
        else:
            lo, hi = KIND_BLOCKS[kind]
            if not lo <= sid <= hi:
                findings.append("%s:%d: id %d outside %s block %d..%d"
                                % (path, n, sid, kind, lo, hi))
        if not re.fullmatch(r"\d+", schema_version):
            findings.append("%s:%d: schema_version %r not an integer"
                            % (path, n, schema_version))
        if not os.path.exists(os.path.join(root, source)):
            findings.append("%s:%d: source path missing: %s" % (path, n, source))


def lint_network_prefabs(path, findings, ids, root):
    header_seen = False
    for n, cols in rows_of(path):
        if not header_seen and cols[0].strip() == "prefab_path":
            header_seen = True
            continue
        if len(cols) != 10:
            findings.append("%s:%d: expected 10 columns, got %d" % (path, n, len(cols)))
            continue
        prefab, sid_raw = cols[0].strip(), cols[1].strip()
        policy = [c.strip() for c in cols[2:9]]
        if not re.fullmatch(r"\d+", sid_raw):
            findings.append("%s:%d: stable_id %r not an integer" % (path, n, sid_raw))
            continue
        sid = int(sid_raw)
        if sid in ids:
            findings.append("%s:%d: duplicate stable_id %d (also %s)"
                            % (path, n, sid, ids[sid]))
        ids[sid] = "%s:%d" % (os.path.basename(path), n)
        if not 7001 <= sid <= 7999:
            findings.append("%s:%d: id %d outside network-prefab block 7001..7999"
                            % (path, n, sid))
        if any(not p for p in policy):
            findings.append("%s:%d: empty policy cell (all 7 must be deliberate)"
                            % (path, n))
        if not os.path.exists(os.path.join(root, prefab)):
            findings.append("%s:%d: prefab missing: %s" % (path, n, prefab))


def lint_expected_failures(path, findings, _ids, _root):
    for n, cols in rows_of(path):
        if len(cols) < 5:
            findings.append("%s:%d: expected 5 columns, got %d" % (path, n, len(cols)))
            continue
        mode, expiry = cols[1].strip(), cols[4].strip()
        if mode not in ("EditMode", "PlayMode", "any"):
            findings.append("%s:%d: mode %r not EditMode|PlayMode|any" % (path, n, mode))
        try:
            datetime.date.fromisoformat(expiry)
        except ValueError:
            findings.append("%s:%d: expiry %r not ISO YYYY-MM-DD" % (path, n, expiry))


def pipeline_step_table(root, cs_path=None):
    """Step names registered in PipelineSteps.Table (the C# dispatch table).

    Returns None when the file can't be read — callers treat that as
    "cannot cross-check" rather than "no steps exist". cs_path overrides the
    real file so the self-test can plant a fixture table.
    """
    if cs_path is None:
        cs_path = os.path.join(root, "Assets", "Scripts", "Editor", "Build",
                               "PipelineSteps.cs")
    try:
        with open(cs_path, encoding="utf-8") as fh:
            text = fh.read()
    except OSError:
        return None
    start = text.find("Dictionary<string, Action> Table")
    if start < 0:
        return None
    end = text.find("ValidationExclusions", start)
    region = text[start:end if end > 0 else len(text)]
    return set(re.findall(r'\{\s*"(\w+)"\s*,', region))


def lint_forge_graph(path, findings, _ids, root, cs_path=None):
    steps, chains = set(), {}
    parsed = []
    for n, cols in rows_of(path):
        if cols[0].strip() == "name":
            continue
        if len(cols) != 7:
            # Consumers (forge.sh, and this lint until 2026-08-03) pad short rows to 7,
            # so a lost tab parses fine and stays invisible. That tolerance belongs in
            # the RUNNER, not in authoring: a dropped tab is exactly how a chain loses
            # its members, which the heuristic further down could only catch after the
            # fact. Report it here where it is cheap to fix.
            findings.append("%s:%d: expected 7 columns, got %d (a lost tab; consumers "
                            "pad so it parses, but the row is out of schema)"
                            % (path, n, len(cols)))
            # Pad and keep parsing rather than `continue` — dropping the row would
            # unregister the step and cascade into bogus after-edge findings that bury
            # the one real problem.
            while len(cols) < 7:
                cols.append("")
        name, kind, gpu = cols[0].strip(), cols[1].strip(), cols[2].strip()
        if kind not in ("step", "chain"):
            findings.append("%s:%d: kind %r not step|chain" % (path, n, kind))
            continue
        if gpu not in ("0", "1"):
            findings.append("%s:%d: gpu %r not 0|1" % (path, n, gpu))
        if kind == "step":
            steps.add(name)
        else:
            chains[name] = [m.strip() for m in cols[5].split(",") if m.strip()]
        parsed.append((n, name, kind, cols))
    for n, name, kind, cols in parsed:
        for dep in [d.strip() for d in cols[3].split(",") if d.strip()]:
            if dep not in steps:
                findings.append("%s:%d: after-edge to unknown step %r" % (path, n, dep))
    for cname, members in chains.items():
        if not members:
            findings.append("%s: chain %r has no members (tab-count bug?)"
                            % (path, cname))
        for m in members:
            if m not in steps:
                findings.append("%s: chain %r references unknown step %r"
                                % (path, cname, m))
    # Cross-file drift: a graph step with no PipelineSteps.Table entry costs a
    # whole Unity boot before RunSteps reports "Unknown step".
    table = pipeline_step_table(root, cs_path)
    # Fail CLOSED on a missing or unparseable table: a silent skip here is how
    # the whole cross-check evaporates green (renamed file, moved parser anchor).
    if table is None:
        findings.append("%s: PipelineSteps.cs unreadable — Table<->graph "
                        "cross-check COULD NOT RUN (drift, not clean)" % path)
    elif not table:
        findings.append("%s: parsed ZERO steps from PipelineSteps.Table — parser "
                        "anchor moved; cross-check is vacuous" % path)
    else:
        for name in sorted(steps - table):
            findings.append("%s: step %r has no PipelineSteps.Table entry "
                            "(forge.sh would plan it, RunSteps would refuse it)"
                            % (path, name))
        # The reverse direction went ungated until 2026-08-20, when ForgeReliquary
        # sat in the Table with no graph row: forge.sh answered "unknown step"
        # while scene-inventory.tsv told operators to run it (graph row 41's note
        # records the incident).
        for name in sorted(table - steps - set(chains)):
            findings.append("%s: PipelineSteps.Table step %r has no forge-graph "
                            "row (forge.sh answers 'unknown step' at invocation)"
                            % (path, name))
        for name in sorted(table & set(chains)):
            findings.append("%s: %r is a PipelineSteps.Table step but a graph "
                            "CHAIN — forge.sh expands the chain and the Table "
                            "entry is unreachable" % (path, name))


TARGETS = [
    ("Tools/boundary/a2/content-manifest.tsv", lint_content_manifest),
    ("Tools/boundary/a2/network-prefabs.tsv", lint_network_prefabs),
    ("Tools/testledger/expected-failures.tsv", lint_expected_failures),
    ("Tools/forge-graph.tsv", lint_forge_graph),
]


def run(root):
    findings = []
    ids = {}
    for rel, fn in TARGETS:
        path = os.path.join(root, rel)
        if not os.path.exists(path):
            findings.append("%s: missing" % rel)
            continue
        fn(path, findings, ids, root)
    return findings


def self_test():
    """Planted fixtures: every lint class must fire on its bad fixture."""
    fixture_root = os.path.join(HERE, "fixtures", "tsv-lint")
    findings = []
    ids = {}
    lint_content_manifest(os.path.join(fixture_root, "bad-manifest.tsv"),
                          findings, ids, fixture_root)
    # Cross-check against a FIXTURE PipelineSteps table (fixture-pipeline-steps.cs)
    # so both drift directions are planted: NotInCsTable is absent from the fixture
    # table (graph→Table fires), OnlyInCsTable is absent from bad-graph.tsv
    # (Table→graph fires), and ShadowChain is a chain there (shadow rule fires).
    lint_forge_graph(os.path.join(fixture_root, "bad-graph.tsv"),
                     findings, ids, ROOT,
                     cs_path=os.path.join(fixture_root,
                                          "fixture-pipeline-steps.cs"))
    # Fail-closed plants: an unreadable table and a zero-entry table must each
    # surface as findings, never as a silent skip of the cross-check.
    lint_forge_graph(os.path.join(fixture_root, "bad-graph.tsv"),
                     findings, ids, ROOT,
                     cs_path=os.path.join(fixture_root, "no-such-table.cs"))
    lint_forge_graph(os.path.join(fixture_root, "bad-graph.tsv"),
                     findings, ids, ROOT,
                     cs_path=os.path.join(fixture_root,
                                          "fixture-pipeline-steps-empty.cs"))
    expected_substrings = [
        "duplicate stable_id", "outside Weapon block", "source path missing",
        "chain 'broken' has no members", "unknown step 'Ghost'",
        "step 'NotInCsTable' has no PipelineSteps.Table entry",
        "Table step 'OnlyInCsTable' has no forge-graph row",
        "'ShadowChain' is a PipelineSteps.Table step but a graph CHAIN",
        "cross-check COULD NOT RUN",
        "parsed ZERO steps",
        # A short row must be reported, not silently padded. The live ForgeGrass row
        # sat at 5 columns for as long as this lint claimed to enforce 7, because the
        # check padded first and compared never.
        "expected 7 columns, got 5",
    ]
    missing = [s for s in expected_substrings
               if not any(s in f for f in findings)]
    ok = not missing
    print(json.dumps({"verdict": "pass" if ok else "fail",
                      "planted_findings": len(findings),
                      "not_detected": missing}))
    return 0 if ok else 2


def main(argv):
    if argv[1:] == ["--self-test"]:
        return self_test()
    try:
        findings = run(ROOT)
    except Exception as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    print(json.dumps({"verdict": "clean" if not findings else "findings",
                      "count": len(findings), "findings": findings}))
    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
