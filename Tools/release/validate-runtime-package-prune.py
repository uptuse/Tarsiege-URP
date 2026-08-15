#!/usr/bin/env python3
"""Fail-closed preflight for the Runtime -> Presentation package reversal."""

from __future__ import annotations

import argparse
import csv
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import sys


COLUMNS = ("source_path", "packages", "disposition", "targets", "prerequisite", "note")
PACKAGE_ORDER = ("Cinemachine", "InputSystem", "URP")
PACKAGE_PATTERNS = {
    "Cinemachine": re.compile(r"\bUnity\.Cinemachine\b|\bCinemachine[A-Za-z0-9_]+\b"),
    "InputSystem": re.compile(
        r"\bUnityEngine\.InputSystem\b|\bInputAction(?:Map|Type)?\b|"
        r"\b(?:Keyboard|Mouse|Gamepad)\.current\b"),
    "URP": re.compile(r"\bUnityEngine\.Rendering\.Universal\b"),
}
DISPOSITIONS = {
    "presentation-move", "companion-move", "core-contract", "core-retarget", "input-port"
}
PRUNE_REFS = {
    "Unity.Cinemachine", "Unity.InputSystem", "Unity.RenderPipelines.Universal.Runtime"
}


class CensusError(Exception):
    pass


def strip_non_code(text: str) -> str:
    """Blank C# comments and literals while preserving token separation/newlines."""
    out = []
    i = 0
    state = "code"
    while i < len(text):
        c = text[i]
        n = text[i + 1] if i + 1 < len(text) else ""
        if state == "code":
            if c == "/" and n == "/":
                out.extend("  "); i += 2; state = "line"; continue
            if c == "/" and n == "*":
                out.extend("  "); i += 2; state = "block"; continue
            if c == "@" and n == '"':
                out.extend("  "); i += 2; state = "verbatim"; continue
            if c in "$" and n == '"':
                out.extend("  "); i += 2; state = "string"; continue
            if c == '"':
                out.append(" "); i += 1; state = "string"; continue
            if c == "'":
                out.append(" "); i += 1; state = "char"; continue
            out.append(c); i += 1; continue
        if state == "line":
            if c == "\n": out.append("\n"); state = "code"
            else: out.append(" ")
            i += 1; continue
        if state == "block":
            if c == "*" and n == "/":
                out.extend("  "); i += 2; state = "code"; continue
            out.append("\n" if c == "\n" else " "); i += 1; continue
        if state == "verbatim":
            if c == '"' and n == '"':
                out.extend("  "); i += 2; continue
            if c == '"': out.append(" "); i += 1; state = "code"; continue
            out.append("\n" if c == "\n" else " "); i += 1; continue
        if c == "\\" and state in {"string", "char"} and n:
            out.extend("\n " if n == "\n" else "  "); i += 2; continue
        terminal = '"' if state == "string" else "'"
        if c == terminal: out.append(" "); i += 1; state = "code"; continue
        out.append("\n" if c == "\n" else " "); i += 1
    return "".join(out)


def package_symbols(path: Path) -> set[str]:
    code = strip_non_code(path.read_text(encoding="utf-8"))
    return {name for name, pattern in PACKAGE_PATTERNS.items() if pattern.search(code)}


def read_census(path: Path) -> list[dict[str, str]]:
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        if tuple(reader.fieldnames or ()) != COLUMNS:
            raise CensusError("census header does not match the schema")
        rows = list(reader)
    if not rows:
        raise CensusError("census is empty")
    if any(not all(row.get(column, "") for column in COLUMNS) for row in rows):
        raise CensusError("census contains a blank cell")
    paths = [row["source_path"] for row in rows]
    if len(paths) != len(set(paths)):
        raise CensusError("census contains a duplicate source path")
    return rows


def asmdef_references(path: Path) -> set[str]:
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError) as error:
        raise CensusError(f"cannot parse asmdef {path}: {error}") from error
    refs = data.get("references")
    if not isinstance(refs, list) or not all(isinstance(item, str) for item in refs):
        raise CensusError(f"asmdef references are malformed: {path}")
    return set(refs)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def write_evidence(path: Path, root: Path, census: Path,
                   rows: int, direct: int, moves: int, expectation: str) -> None:
    evidence = {
        "gate_id": "strip.runtime-prune-preflight",
        "outcome": "pass",
        "meaning": ("transaction-classified-not-pruned" if expectation == "preflight"
                    else "runtime-package-dependency-pruned"),
        "runner": "Tools/release/validate-runtime-package-prune.py",
        "recorded_at": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
        "census_rows": rows,
        "live_package_roots": direct,
        "planned_guid_moves": moves,
        "expectation": expectation,
        "prune_references": sorted(PRUNE_REFS),
        "inputs": {
            "census": {
                "path": "Tools/release/runtime-package-prune-census.tsv",
                "sha256": sha256_file(census),
            },
            "runtime_asmdef": {
                "path": "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef",
                "sha256": sha256_file(
                    root / "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef"),
            },
            "presentation_asmdef": {
                "path": "Assets/Scripts/Presentation/Tarsiege.Presentation.asmdef",
                "sha256": sha256_file(
                    root / "Assets/Scripts/Presentation/Tarsiege.Presentation.asmdef"),
            },
            "validator": {
                "path": "Tools/release/validate-runtime-package-prune.py",
                "sha256": sha256_file(Path(__file__).resolve()),
            },
        },
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    os.replace(temporary, path)


def validate(root: Path, census_path: Path, expectation: str = "preflight") -> tuple[int, int, int]:
    if expectation not in {"preflight", "clean"}:
        raise CensusError(f"invalid expectation: {expectation}")
    rows = read_census(census_path)
    by_path = {row["source_path"]: row for row in rows}
    runtime = root / "Assets/Scripts/Runtime"
    if not runtime.is_dir():
        raise CensusError(f"Runtime source root is missing: {runtime}")

    live: dict[str, set[str]] = {}
    for source in sorted(runtime.rglob("*.cs")):
        packages = package_symbols(source)
        if packages:
            live[source.relative_to(root).as_posix()] = packages
    missing = sorted(set(live) - set(by_path))
    if missing:
        raise CensusError(f"unclassified Runtime package symbols: {missing}")

    move_targets: set[str] = set()
    direct_rows = 0
    for recorded, row in by_path.items():
        source = root / recorded
        disposition = row["disposition"]
        if disposition not in DISPOSITIONS:
            raise CensusError(f"invalid disposition for {recorded}: {disposition}")
        expected = set() if row["packages"] == "-" else set(row["packages"].split(";"))
        if expected - set(PACKAGE_ORDER):
            raise CensusError(f"invalid package set for {recorded}: {row['packages']}")
        if row["packages"] != "-" and row["packages"] != ";".join(
                item for item in PACKAGE_ORDER if item in expected):
            raise CensusError(f"package set is not canonical for {recorded}")
        if expected:
            direct_rows += 1

        targets = row["targets"].split(";")
        if disposition.endswith("move"):
            if len(targets) != 1 or not targets[0].startswith("Assets/Scripts/Presentation/"):
                raise CensusError(f"move target is not client Presentation: {recorded}")
            if Path(targets[0]).name != source.name:
                raise CensusError(f"move target changes the script filename/GUID seam: {recorded}")
            if targets[0] in move_targets:
                raise CensusError(f"duplicate move target: {targets[0]}")
            move_targets.add(targets[0])
            active = source if expectation == "preflight" else root / targets[0]
            inactive = root / targets[0] if expectation == "preflight" else source
            if not active.is_file():
                raise CensusError(f"expected transaction asset is missing: {active}")
            if inactive.exists():
                raise CensusError(f"both sides of move exist: {recorded} -> {targets[0]}")
            actual = package_symbols(active)
        else:
            if any(not target.startswith("Assets/Scripts/Runtime/") or
                   not target.endswith(".cs") for target in targets):
                raise CensusError(f"core target escapes Runtime: {recorded}")
            if not source.is_file():
                raise CensusError(f"planned source is missing: {recorded}")
            actual = package_symbols(source)
            if expectation == "clean":
                for target in targets:
                    if not (root / target).is_file():
                        raise CensusError(f"implemented core target is missing: {target}")

        wanted = expected if expectation == "preflight" or disposition.endswith("move") else set()
        if actual != wanted:
            raise CensusError(
                f"package symbol drift for {recorded}: expected={sorted(wanted)}, "
                f"actual={sorted(actual)}")

    moved_symbols = {
        Path(row["source_path"]).stem
        for row in rows if row["disposition"].endswith("move")
    }
    for source in sorted(runtime.rglob("*.cs")):
        recorded = source.relative_to(root).as_posix()
        code = strip_non_code(source.read_text(encoding="utf-8"))
        # A moved type is normally referenced unqualified in this namespace. Excluding a
        # preceding dot avoids treating enum members such as MenuLayerId.PhotoMode as a
        # dependency on the PhotoMode component.
        references = {symbol for symbol in moved_symbols
                      if re.search(rf"(?<![A-Za-z0-9_.]){re.escape(symbol)}\b", code)}
        own = Path(recorded).stem
        references.discard(own)
        if references and recorded not in by_path:
            raise CensusError(
                f"unclassified Runtime caller of moved symbols: {recorded} -> "
                f"{sorted(references)}")

    runtime_refs = asmdef_references(root / "Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef")
    if expectation == "preflight" and not PRUNE_REFS.issubset(runtime_refs):
        raise CensusError(
            f"preflight package refs drifted: missing={sorted(PRUNE_REFS - runtime_refs)}")
    if expectation == "clean" and PRUNE_REFS & runtime_refs:
        raise CensusError(
            f"Runtime still owns pruned refs: {sorted(PRUNE_REFS & runtime_refs)}")
    presentation_refs = asmdef_references(
        root / "Assets/Scripts/Presentation/Tarsiege.Presentation.asmdef")
    if not PRUNE_REFS.issubset(presentation_refs):
        raise CensusError(
            f"Presentation does not own all reversed refs: "
            f"missing={sorted(PRUNE_REFS - presentation_refs)}")
    networking_refs = asmdef_references(
        root / "Assets/Scripts/Networking/Tarsiege.Networking.asmdef")
    outward = sorted(ref for ref in networking_refs if ref.startswith("Tarsiege.Presentation"))
    if outward:
        raise CensusError(f"Networking has outward Presentation refs: {outward}")
    return len(rows), direct_rows, len(move_targets)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    default_root = Path(__file__).resolve().parents[2]
    parser.add_argument("--root", type=Path, default=default_root)
    parser.add_argument("--census", type=Path)
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--expect", choices=("preflight", "clean"), default="preflight")
    args = parser.parse_args(argv)
    root = args.root.resolve()
    census = (args.census or root / "Tools/release/runtime-package-prune-census.tsv").resolve()
    print("§C1 Runtime package-prune preflight")
    print(f"  root:       {root}")
    print(f"  census:     {census}")
    try:
        rows, direct, moves = validate(root, census, args.expect)
    except (OSError, CensusError) as error:
        print(f"  FAIL — {error}", file=sys.stderr)
        return 1
    print(f"  rows:       {rows}")
    print(f"  live roots: {direct}")
    print(f"  moves:      {moves}")
    if args.evidence is not None:
        evidence = args.evidence.resolve()
        write_evidence(evidence, root, census, rows, direct, moves, args.expect)
        print(f"  evidence:   {evidence}")
    print("  PASS — every Runtime package symbol and moved-type caller has an exact disposition")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
