#!/usr/bin/env python3
"""generator_coverage.py — the forge-durability gate.

This repository is generator-first: prefabs, ScriptableObjects and the sandbox
scene are OUTPUTS. Re-running a forge rebuilds them from scratch. Anything a
forge does not author is therefore not "saved" — it is a hand-edit living on
borrowed time, and it disappears the next time somebody runs that step.

That failure is silent by construction: the rebuilt asset looks complete, the
forge logs a pass, and the loss only surfaces later as a broken gate or a bug
nobody can reproduce. F0053 is the worked example — NetworkEntityPolicyAuthoring
was hand-attached to Player.prefab, no forge knew about it, and the first
ForgePrefabs run since dropped it and broke A2-003.

This gate makes that class of loss impossible to introduce quietly. For every
committed artifact under a forge-owned path it reads back the component scripts
actually serialized into the file, and asserts that some generator under
Assets/Scripts/Editor/ names that type. A component nobody generates is a
component nobody can regenerate.

Static only: no Unity, no licence, no GPU. Reads YAML text and .meta files.

Exit codes: 0 pass · 1 fail · 2 could-not-run (a failure, never a skip).
"""

import argparse
import json
import os
import re
import sys

# Artifact roots that forges own outright. A file here is a build output.
ARTIFACT_ROOTS = ("Assets/Resources", "Assets/Scenes")
ARTIFACT_EXTS = (".prefab", ".asset", ".unity")

# Where generators live. A component is "authored" if any file here names it.
GENERATOR_ROOTS = ("Assets/Scripts/Editor",)

# Our own scripts. Types outside this tree come from imported third-party
# packages, which forges chain in wholesale rather than naming component by
# component, so absence from generator source proves nothing about them.
OWN_SCRIPT_ROOT = "Assets/Scripts"

SCRIPT_REF = re.compile(r"m_Script:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})")
META_GUID = re.compile(r"^guid:\s*([0-9a-f]{32})", re.M)


def walk(root, exts=None):
    for dirpath, _dirnames, filenames in os.walk(root):
        for name in filenames:
            if exts is None or name.endswith(exts):
                yield os.path.join(dirpath, name)


def build_guid_index(repo):
    """guid -> path, for every .cs in the project (ours and third-party)."""
    index = {}
    scripts_root = os.path.join(repo, "Assets")
    for path in walk(scripts_root, (".cs.meta",)):
        try:
            with open(path, "r", encoding="utf-8", errors="replace") as fh:
                m = META_GUID.search(fh.read())
        except OSError:
            continue
        if m:
            index[m.group(1)] = os.path.relpath(path[: -len(".meta")], repo)
    return index


def generator_text(repo):
    """Every generator source concatenated once; membership is a substring test."""
    chunks = []
    for root in GENERATOR_ROOTS:
        abs_root = os.path.join(repo, root)
        if not os.path.isdir(abs_root):
            continue
        for path in walk(abs_root, (".cs",)):
            try:
                with open(path, "r", encoding="utf-8", errors="replace") as fh:
                    chunks.append(fh.read())
            except OSError:
                continue
    return "\n".join(chunks)


def type_name(script_path):
    return os.path.splitext(os.path.basename(script_path))[0]


def load_allowlist(path):
    """Rows: <type> <tab> <reason>. Blank lines and # comments ignored."""
    allowed = {}
    if not path or not os.path.exists(path):
        return allowed
    with open(path, "r", encoding="utf-8") as fh:
        for line in fh:
            line = line.rstrip("\n")
            if not line.strip() or line.lstrip().startswith("#"):
                continue
            parts = line.split("\t")
            if parts[0].strip():
                allowed[parts[0].strip()] = (parts[1].strip() if len(parts) > 1 else "")
    return allowed


def main():
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--repo", default=".", help="repository root")
    ap.add_argument("--allow", default=None,
                    help="TSV of types deliberately not forge-authored (type<TAB>reason)")
    ap.add_argument("--json", action="store_true", help="machine-readable output only")
    args = ap.parse_args()

    repo = os.path.abspath(args.repo)
    if not os.path.isdir(os.path.join(repo, "Assets")):
        print(json.dumps({"verdict": "could-not-run",
                          "error": "no Assets/ under %s" % repo}))
        return 2

    allow_path = args.allow or os.path.join(repo, "Tools", "content",
                                            "generator-coverage-allow.tsv")
    allowed = load_allowlist(allow_path)

    guid_index = build_guid_index(repo)
    gen_text = generator_text(repo)
    if not gen_text:
        print(json.dumps({"verdict": "could-not-run",
                          "error": "no generator sources found under %s"
                                   % ", ".join(GENERATOR_ROOTS)}))
        return 2

    findings = []
    scanned = 0
    # type -> {"artifacts": [...], "script": path}
    orphans = {}

    for root in ARTIFACT_ROOTS:
        abs_root = os.path.join(repo, root)
        if not os.path.isdir(abs_root):
            continue
        for path in walk(abs_root, ARTIFACT_EXTS):
            scanned += 1
            rel = os.path.relpath(path, repo)
            try:
                with open(path, "r", encoding="utf-8", errors="replace") as fh:
                    text = fh.read()
            except OSError:
                continue
            for guid in set(SCRIPT_REF.findall(text)):
                script = guid_index.get(guid)
                if not script:
                    continue  # unresolvable guid is A2-003's job, not ours
                if not script.startswith(OWN_SCRIPT_ROOT):
                    continue  # third-party, chained in wholesale
                name = type_name(script)
                if name in allowed:
                    continue
                # The generator must name the type somewhere. Word-boundary so
                # "Health" does not match "HealthBarElement".
                if re.search(r"\b%s\b" % re.escape(name), gen_text):
                    continue
                entry = orphans.setdefault(name, {"script": script, "artifacts": []})
                if rel not in entry["artifacts"]:
                    entry["artifacts"].append(rel)

    for name in sorted(orphans):
        entry = orphans[name]
        findings.append({
            "type": name,
            "script": entry["script"],
            "artifacts": sorted(entry["artifacts"]),
            "detail": ("serialized into %d generated artifact(s) but no generator "
                       "under %s names it — the next re-forge of those artifacts "
                       "drops it silently"
                       % (len(entry["artifacts"]), ", ".join(GENERATOR_ROOTS))),
        })

    verdict = "pass" if not findings else "fail"
    report = {
        "verdict": verdict,
        "scanned_artifacts": scanned,
        "own_scripts_indexed": sum(1 for p in guid_index.values()
                                   if p.startswith(OWN_SCRIPT_ROOT)),
        "allowlisted": sorted(allowed),
        "findings": findings,
    }
    print(json.dumps(report, indent=2))

    if not args.json and findings:
        sys.stderr.write(
            "\ngenerator_coverage: %d component type(s) live only in generated\n"
            "artifacts. Either author them in the forge that builds the artifact,\n"
            "or add a row to %s explaining why the loss is acceptable.\n"
            % (len(findings), os.path.relpath(allow_path, repo)))

    return 0 if verdict == "pass" else 1


if __name__ == "__main__":
    sys.exit(main())
