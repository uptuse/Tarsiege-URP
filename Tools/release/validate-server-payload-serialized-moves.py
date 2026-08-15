#!/usr/bin/env python3
"""Validate GUID-preserving Unity moves and their Editor/test compile consumers."""

from __future__ import annotations

import argparse
import csv
from pathlib import Path
import re
import sys


MOVE_COLUMNS = (
    "source_path", "destination_path", "meta_guid", "serialized_reference_assets",
)
DEPENDENCY_COLUMNS = (
    "source_path", "type_name", "active_editor_sources", "active_test_sources",
)
GUID_RE = re.compile(r"^guid: ([0-9a-f]{32})$", re.MULTILINE)


class MoveError(Exception):
    pass


def read_tsv(path: Path, columns: tuple[str, ...]) -> list[dict[str, str]]:
    if not path.is_file():
        raise MoveError(f"missing TSV: {path}")
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        if tuple(reader.fieldnames or ()) != columns:
            raise MoveError(f"schema mismatch: {path}")
        rows = list(reader)
    if not rows or any(not all(row.get(column, "") for column in columns) for row in rows):
        raise MoveError(f"empty TSV or blank cell: {path}")
    return rows


def split_paths(value: str) -> list[str]:
    return [] if value == "-" else [item for item in value.split(";") if item]


def read_guid(meta: Path) -> str:
    if not meta.is_file():
        raise MoveError(f"script meta is missing: {meta}")
    match = GUID_RE.search(meta.read_text(encoding="utf-8"))
    if match is None:
        raise MoveError(f"script meta has no Unity GUID: {meta}")
    return match.group(1)


def validate(root: Path, moves: list[dict[str, str]],
             dependencies: list[dict[str, str]]) -> None:
    sources = [row["source_path"] for row in moves]
    destinations = [row["destination_path"] for row in moves]
    guids = [row["meta_guid"] for row in moves]
    if len(sources) != len(set(sources)):
        raise MoveError("duplicate source path")
    if len(destinations) != len(set(destinations)):
        raise MoveError("duplicate destination path")
    if len(guids) != len(set(guids)):
        raise MoveError("duplicate script GUID")

    for row in moves:
        source = root / row["source_path"]
        destination = root / row["destination_path"]
        existing = [path for path in (source, destination) if path.is_file()]
        if len(existing) != 1:
            raise MoveError(
                f"exactly one source/destination must exist: {row['source_path']}")
        if read_guid(Path(str(existing[0]) + ".meta")) != row["meta_guid"]:
            raise MoveError(f"GUID drift: {existing[0]}")
        if not row["destination_path"].startswith("Assets/Scripts/Presentation/"):
            raise MoveError(f"destination is not Presentation-owned: {destination}")
        for relative in split_paths(row["serialized_reference_assets"]):
            asset = root / relative
            if not asset.is_file():
                raise MoveError(f"serialized reference asset missing: {relative}")
            if row["meta_guid"] not in asset.read_text(encoding="utf-8"):
                raise MoveError(
                    f"serialized asset lost GUID {row['meta_guid']}: {relative}")

    dep_sources = [row["source_path"] for row in dependencies]
    if len(dep_sources) != len(set(dep_sources)) or set(dep_sources) != set(sources):
        raise MoveError("Editor/test dependency coverage differs from move manifest")
    editor_root = root / "Assets/Scripts/Editor"
    editor_text = "\n".join(
        path.read_text(encoding="utf-8") for path in editor_root.rglob("*.cs"))
    for row in dependencies:
        expected_type = Path(row["source_path"]).stem
        if row["type_name"] != expected_type:
            raise MoveError(f"type/file mismatch: {row['source_path']}")
        if row["source_path"] in editor_text:
            raise MoveError(f"Editor source hardcodes old script path: {row['source_path']}")
        for column in ("active_editor_sources", "active_test_sources"):
            for relative in split_paths(row[column]):
                consumer = root / relative
                if not consumer.is_file():
                    raise MoveError(f"type consumer missing: {relative}")
                if row["type_name"] not in consumer.read_text(encoding="utf-8"):
                    raise MoveError(
                        f"type consumer no longer names {row['type_name']}: {relative}")


def main(argv: list[str] | None = None) -> int:
    default_root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=default_root)
    parser.add_argument("--moves", type=Path)
    parser.add_argument("--dependencies", type=Path)
    args = parser.parse_args(argv)
    root = args.root.resolve()
    moves_path = (
        args.moves or root / "Tools/release/docs/server-payload-serialized-moves.tsv"
    ).resolve()
    dependencies_path = (
        args.dependencies
        or root / "Tools/release/docs/server-payload-editor-type-dependencies.tsv"
    ).resolve()
    print("§C1 dedicated-server serialized move safety")
    try:
        moves = read_tsv(moves_path, MOVE_COLUMNS)
        dependencies = read_tsv(dependencies_path, DEPENDENCY_COLUMNS)
        validate(root, moves, dependencies)
    except (OSError, UnicodeError, MoveError) as error:
        print(f"  FAIL — {error}", file=sys.stderr)
        return 1
    referenced = sum(bool(split_paths(row["serialized_reference_assets"])) for row in moves)
    print(f"  scripts:              {len(moves)}")
    print(f"  scripts with refs:    {referenced}")
    print(f"  uninstantiated:       {len(moves) - referenced}")
    print("  PASS — every move retains one live unique GUID and every recorded asset still binds it")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
