#!/usr/bin/env python3
"""Fail-closed R6 security-scope and direct-dependency closure checks."""

from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Sequence


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
SCOPE = HERE / "security-scope.tsv"
DEPENDENCIES = HERE / "dependency-policy.tsv"
MANIFEST = ROOT / "Packages/manifest.json"
THIRD_PARTY = ROOT / "THIRD_PARTY.md"
EXIT_OK, EXIT_FINDINGS, EXIT_CANNOT_RUN = 0, 1, 2
TOKEN = re.compile(r"[a-z0-9][a-z0-9_.-]*\Z")


class CannotRun(Exception):
    pass


def rows(path: Path, header: tuple[str, ...]) -> list[tuple[dict[str, str], int]]:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CannotRun(f"cannot read {path}: {exc}") from exc
    out: list[tuple[dict[str, str], int]] = []
    seen = False
    for line, raw in enumerate(text.splitlines(), 1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not seen:
            if tuple(cells) != header:
                raise CannotRun(f"{path}:{line}: header drifted")
            seen = True
            continue
        if len(cells) != len(header) or any(not cell for cell in cells):
            raise CannotRun(f"{path}:{line}: malformed row")
        out.append((dict(zip(header, cells)), line))
    if not seen or not out:
        raise CannotRun(f"{path}: missing header or data")
    return out


def scope_findings(path: Path = SCOPE) -> list[str]:
    parsed = rows(path, ("surface", "classification", "threat", "control", "verification"))
    findings: list[str] = []
    seen: set[str] = set()
    classes: set[str] = set()
    for row, line in parsed:
        surface = row["surface"]
        if surface in seen:
            findings.append(f"R6-001 {path}:{line}: duplicate surface {surface}")
        seen.add(surface)
        classification = row["classification"]
        classes.add(classification)
        if classification not in {"covered", "external", "out-of-scope"}:
            findings.append(f"R6-002 {path}:{line}: unknown classification {classification}")
        for field in ("surface", "threat", "control", "verification"):
            if not TOKEN.fullmatch(row[field]) or row[field] in {"todo", "tbd", "unknown", "none"}:
                findings.append(f"R6-003 {path}:{line}: invalid or placeholder {field}")
    for required in ("covered", "external", "out-of-scope"):
        if required not in classes:
            findings.append(f"R6-004: security scope has no {required} row")
    return findings


def dependency_findings(policy: Path = DEPENDENCIES, manifest: Path = MANIFEST,
                        third_party: Path = THIRD_PARTY) -> list[str]:
    rules = rows(policy, ("package", "owner", "license_family", "record"))
    try:
        data = json.loads(manifest.read_text(encoding="utf-8"))
        attribution = third_party.read_text(encoding="utf-8")
    except (OSError, UnicodeError, json.JSONDecodeError) as exc:
        raise CannotRun(f"cannot read dependency inputs: {exc}") from exc
    deps = data.get("dependencies")
    if not isinstance(deps, dict) or not deps:
        raise CannotRun(f"{manifest}: dependencies is absent or empty")
    findings: list[str] = []
    exact = {r["package"]: r for r, _ in rules if not r["package"].endswith("*")}
    prefixes = [(r["package"][:-1], r) for r, _ in rules if r["package"].endswith("*")]
    for package in sorted(deps):
        matches = ([exact[package]] if package in exact else []) + [r for prefix, r in prefixes if package.startswith(prefix)]
        if len(matches) != 1:
            findings.append(f"R6-010 {package}: matched {len(matches)} dependency policies")
            continue
        rule = matches[0]
        if rule["record"] == "THIRD_PARTY.md" and rule["owner"] not in attribution:
            findings.append(f"R6-011 {package}: owner {rule['owner']} absent from THIRD_PARTY.md")
        if rule["record"] == "package_metadata":
            value = str(deps[package])
            if not value.startswith("https://") or "#" not in value:
                findings.append(f"R6-012 {package}: git dependency is not revision-pinned")
    unused = []
    for row, _ in rules:
        pattern = row["package"]
        if pattern.endswith("*"):
            hit = any(name.startswith(pattern[:-1]) for name in deps)
        else:
            hit = pattern in deps
        if not hit:
            unused.append(pattern)
    for pattern in unused:
        findings.append(f"R6-013 {pattern}: dependency policy matches no direct dependency")
    return findings


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--deps", action="store_true")
    parser.add_argument("--scope", type=Path, default=SCOPE)
    parser.add_argument("--policy", type=Path, default=DEPENDENCIES)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    parser.add_argument("--third-party", type=Path, default=THIRD_PARTY)
    args = parser.parse_args(argv)
    try:
        findings = (dependency_findings(args.policy, args.manifest, args.third_party)
                    if args.deps else scope_findings(args.scope))
    except CannotRun as exc:
        print(f"RULE COULD NOT RUN: {exc}", file=sys.stderr)
        return EXIT_CANNOT_RUN
    if findings:
        print("\n".join(findings), file=sys.stderr)
        return EXIT_FINDINGS
    print("security dependency closure OK" if args.deps else "security scope closure OK")
    return EXIT_OK


if __name__ == "__main__":
    raise SystemExit(main())
