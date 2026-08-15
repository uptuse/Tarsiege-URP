#!/usr/bin/env python3
"""Validate the exact post-freeze migration plan against payload-root attribution."""

from __future__ import annotations

import argparse
import csv
from pathlib import Path
import sys


ATTRIBUTION_COLUMNS = (
    "payload", "freeze_state", "root_kind", "owner", "path", "needle",
    "dependency_chain",
)
MANIFEST_COLUMNS = (
    "source_path", "freeze_state", "migration_kind", "core_destination",
    "presentation_or_integration_destination", "contract_direction",
    "expected_payloads", "prerequisite", "implementation_note",
)
MIGRATION_KINDS = {
    "assembly-prune", "core-contract-extraction", "integration-split",
    "presentation-move",
}
PREREQUISITES = {
    "after-all-runtime-source-migrations", "after-network-owner-split",
    "operator-v11-freeze", "post-freeze-batch",
}


class ManifestError(Exception):
    pass


def read_tsv(path: Path, columns: tuple[str, ...]) -> list[dict[str, str]]:
    if not path.is_file():
        raise ManifestError(f"missing TSV: {path}")
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        if tuple(reader.fieldnames or ()) != columns:
            raise ManifestError(f"schema mismatch: {path}")
        rows = list(reader)
    if not rows:
        raise ManifestError(f"empty TSV: {path}")
    if any(not all(row.get(column, "") for column in columns) for row in rows):
        raise ManifestError(f"blank cell: {path}")
    return rows


def attributed_project_roots(rows: list[dict[str, str]]) -> dict[str, dict[str, object]]:
    roots: dict[str, dict[str, object]] = {}
    for row in rows:
        if row["freeze_state"] == "package" or row["path"].startswith("package:"):
            continue
        entry = roots.setdefault(row["path"], {"states": set(), "payloads": set()})
        entry["states"].add(row["freeze_state"])
        entry["payloads"].add(row["payload"])
    return roots


def validate(attribution: list[dict[str, str]], manifest: list[dict[str, str]]) -> None:
    expected = attributed_project_roots(attribution)
    paths = [row["source_path"] for row in manifest]
    if len(paths) != len(set(paths)):
        raise ManifestError("migration manifest contains duplicate source_path rows")
    actual_paths = set(paths)
    expected_paths = set(expected)
    if actual_paths != expected_paths:
        raise ManifestError(
            "migration coverage drift: "
            f"missing={sorted(expected_paths - actual_paths)}, "
            f"extra={sorted(actual_paths - expected_paths)}")

    for row in manifest:
        source = row["source_path"]
        root = expected[source]
        states = root["states"]
        expected_state = "pinned" if "pinned" in states else "unpinned"
        if row["freeze_state"] != expected_state:
            raise ManifestError(f"freeze state drift: {source}")
        payloads = {item for item in row["expected_payloads"].split(";") if item}
        if payloads != root["payloads"]:
            raise ManifestError(f"payload set drift: {source}")
        if row["migration_kind"] not in MIGRATION_KINDS:
            raise ManifestError(f"invalid migration kind: {source}")
        if row["prerequisite"] not in PREREQUISITES:
            raise ManifestError(f"invalid prerequisite: {source}")
        if expected_state == "pinned" and row["prerequisite"] != "operator-v11-freeze":
            raise ManifestError(f"pinned source lacks operator-v11-freeze prerequisite: {source}")
        if row["migration_kind"] == "presentation-move":
            if row["core_destination"] != "-":
                raise ManifestError(f"presentation move retains a core destination: {source}")
        elif row["core_destination"] != source:
            raise ManifestError(f"core-preserving migration changed source path: {source}")
        destination = row["presentation_or_integration_destination"]
        if not destination.startswith("Assets/Scripts/Presentation/"):
            raise ManifestError(f"client destination is not Presentation-owned: {source}")
        direction = row["contract_direction"]
        if source.endswith(".cs") and (
                "Presentation" not in direction
                or not ({"Runtime", "Networking"} & set(direction.replace(";", " ").split()))):
            raise ManifestError(f"contract direction does not name both sides: {source}")


def main(argv: list[str] | None = None) -> int:
    root_default = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=root_default)
    parser.add_argument("--attribution", type=Path)
    parser.add_argument("--manifest", type=Path)
    args = parser.parse_args(argv)
    root = args.root.resolve()
    attribution_path = (
        args.attribution or root / "Tools/release/server-payload-roots.tsv").resolve()
    manifest_path = (
        args.manifest
        or root / "Tools/release/docs/server-payload-post-freeze-migration.tsv"
    ).resolve()
    print("§C1 dedicated-server post-freeze migration manifest")
    try:
        attribution = read_tsv(attribution_path, ATTRIBUTION_COLUMNS)
        manifest = read_tsv(manifest_path, MANIFEST_COLUMNS)
        validate(attribution, manifest)
    except (OSError, ManifestError) as error:
        print(f"  FAIL — {error}", file=sys.stderr)
        return 1
    roots = attributed_project_roots(attribution)
    print(f"  roots:       {len(roots)}")
    print(f"  migrations:  {len(manifest)}")
    print("  PASS — every project-owned payload root has one exact post-freeze migration")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
